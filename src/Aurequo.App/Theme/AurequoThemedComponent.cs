using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aurequo.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Styling;

/// <summary>
/// Declarative render snapshot produced by <see cref="AurequoThemedComponent.UseAurequoBackdrop"/>
/// so windows and transition veils update purely through Reactor state without imperative refs.
/// </summary>
public readonly record struct BackdropRenderState(
    Func<SystemBackdrop> BackdropFactory,
    BackdropPreset VisualPreset,
    bool IsVeilVisible,
    double VeilOpacity,
    TimeSpan VeilOpacityTransitionDuration,
    Brush VeilBrush);

/// <summary>
/// Base component exposing Reactor custom hooks that keep a window's theme, DWM immersive dark mode,
/// and system backdrop in sync with app settings and live Windows Light/Dark switches in both directions.
/// </summary>
public abstract class AurequoThemedComponent : Component
{
    private enum BackdropTransitionPhase
    {
        Idle,
        Covering,
        Swapped,
        Revealing
    }

    private readonly record struct BackdropMachineState(
        BackdropPreset AppliedPreset,
        SeasonalThemeKind AppliedSeasonal,
        BackdropTransitionPhase Phase);

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int CoverCommitDelayMs = 28;
    private const int SolidCommitDelayMs = 24;
    private const int DwmWarmupDelayMs = 100;
    private const int VeilRevealDurationMs = 125;
    private const int VeilRevealSettleDelayMs = 135;
    private static readonly object[] NoDeps = [];
    private static readonly ConditionalWeakTable<ComboBox, object> s_hookedComboBoxes = new();
    private static readonly ConditionalWeakTable<Popup, StrongBox<int>> s_popupSyncedEpoch = new();
    private static readonly Windows.UI.ViewManagement.UISettings? s_uiSettings = TryCreateUiSettings();
    private static int s_themeResourceEpoch;

    private static Windows.UI.ViewManagement.UISettings? TryCreateUiSettings()
    {
        try
        {
            return new Windows.UI.ViewManagement.UISettings();
        }
        catch
        {
            return null;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    /// <summary>
    /// Resolves the "System" / "Light" / "Dark" setting to an explicit <see cref="ElementTheme"/>
    /// (tracking live OS theme switches in both directions), syncs <c>DWMWA_USE_IMMERSIVE_DARK_MODE</c>,
    /// and applies it to the hosting window's root content and realized popup/control templates.
    /// </summary>
    protected ElementTheme UseAurequoTheme(string? settingTheme)
    {
        bool osIsDark = UseExternalStore(SystemTheme.Subscribe, static () => SystemTheme.IsDark);
        var resolved = SystemTheme.ResolveTheme(settingTheme, osIsDark);
        var window = UseWindow();
        var lastDwmDarkRef = UseRef<bool?>(null);
        var prevResolvedThemeRef = UseRef<ElementTheme?>(null);

        UseEffect(() =>
        {
            bool isDark = resolved == ElementTheme.Dark;
            bool isRuntimeSwitch = prevResolvedThemeRef.Current is { } prev && prev != resolved;
            prevResolvedThemeRef.Current = resolved;

            if (isRuntimeSwitch)
            {
                Interlocked.Increment(ref s_themeResourceEpoch);
            }

            if (window?.NativeWindow?.Content is FrameworkElement root)
            {
                if (root.RequestedTheme != resolved)
                {
                    root.RequestedTheme = resolved;
                }

                SyncVisualTreeTheme(root, resolved, forceControlRefresh: isRuntimeSwitch);

                if (isRuntimeSwitch && root.DispatcherQueue is { } dq)
                {
                    // Re-sync after DropDownClosed / layout completes when switching themes from inside a ComboBox.
                    dq.TryEnqueue(DispatcherQueuePriority.Low, () =>
                        SyncVisualTreeTheme(root, resolved, forceControlRefresh: true));
                }
            }

            if (lastDwmDarkRef.Current != isDark)
            {
                lastDwmDarkRef.Current = isDark;
                SyncDwmImmersiveDarkMode(window, isDark);
            }
        }, resolved, window);

        // Reconcile against live OS theme when the window is activated,
        // recovering even if an external auto-theme switcher updates AppsUseLightTheme silently.
        UseEffect(() =>
        {
            var nativeWindow = window?.NativeWindow;
            if (nativeWindow is null)
            {
                return static () => { };
            }

            void OnWindowActivated(object sender, WindowActivatedEventArgs args)
            {
                if (args.WindowActivationState != WindowActivationState.Deactivated)
                {
                    SystemTheme.Refresh();
                }
            }

            nativeWindow.Activated += OnWindowActivated;

            return () =>
            {
                nativeWindow.Activated -= OnWindowActivated;
            };
        }, window);

        return resolved;
    }

    /// <summary>
    /// Synchronizes WinUI 3 Fluent 2 accent color resources with either Windows system accent color
    /// or the user's selected custom accent color immediately at runtime (no restart).
    /// </summary>
    protected string UseAurequoAccent(AppSettings settings, ElementTheme resolvedTheme)
    {
        SeasonalThemeKind activeSeasonal = SeasonalThemeResolver.Resolve(settings.SeasonalTheme);
        string normalizedHex = settings.UseSystemAccentColor
            ? $"sys:{activeSeasonal}:{resolvedTheme}"
            : $"custom:{settings.CustomAccentColor}:{activeSeasonal}:{resolvedTheme}";
        var window = UseWindow();
        var prevAccentKeyRef = UseRef<string?>(null);

        UseEffect(() =>
        {
            AccentColorService.Apply(settings, resolvedTheme);

            string? prev = prevAccentKeyRef.Current;
            prevAccentKeyRef.Current = normalizedHex;
            if (prev is not null
                && !string.Equals(prev, normalizedHex, StringComparison.Ordinal)
                && window?.NativeWindow?.Content is FrameworkElement root
                && resolvedTheme != ElementTheme.Default)
            {
                Interlocked.Increment(ref s_themeResourceEpoch);
                PulseThemeRoots(root, resolvedTheme);
                SyncVisualTreeTheme(root, resolvedTheme, forceControlRefresh: true);

                if (root.DispatcherQueue is { } dq)
                {
                    dq.TryEnqueue(DispatcherQueuePriority.Low, () =>
                        SyncVisualTreeTheme(root, resolvedTheme, forceControlRefresh: true));
                }
            }
        }, normalizedHex);

        return normalizedHex;
    }

    /// <summary>
    /// Checks whether Windows user animations are enabled.
    /// </summary>
    protected static bool AreAnimationsEnabled()
    {
        try
        {
            return s_uiSettings?.AnimationsEnabled ?? true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Returns a declarative <see cref="BackdropRenderState"/> bound to one <see cref="AurequoSystemBackdrop"/>
    /// instance per window. Same-family switches update the live controller in place, while cross-family switches
    /// (Acrylic ↔ Mica ↔ None) and Mica seasonal clears sequence through pure Reactor state so the transition veil
    /// covers on frame 0 and fades out only after DWM warms up the new material.
    /// </summary>
    protected BackdropRenderState UseAurequoBackdrop(
        BackdropPreset preset,
        bool keepLitWhenInactive,
        ElementTheme theme,
        SeasonalThemeKind seasonalTheme = SeasonalThemeKind.None)
    {
        var window = UseWindow();
        var backdropRef = UseRef<AurequoSystemBackdrop?>(null);
        var initializedRef = UseRef(false);
        var (machine, setMachine) = UseState(new BackdropMachineState(
            preset,
            seasonalTheme,
            BackdropTransitionPhase.Idle));

        if (backdropRef.Current is null)
        {
            // Adopt the first-frame backdrop created by WindowSpec so mounting never swaps materials.
            backdropRef.Current = window?.NativeWindow?.SystemBackdrop as AurequoSystemBackdrop
                ?? new AurequoSystemBackdrop(preset, keepLitWhenInactive, theme, seasonalTheme);
        }

        var factory = UseMemo<Func<SystemBackdrop>>(() =>
        {
            var current = backdropRef;
            return () => current.Current!;
        }, NoDeps);

        bool familyChanged = AurequoSystemBackdrop.IsFamilyChange(machine.AppliedPreset, preset);
        bool micaResettingSeasonal = AurequoSystemBackdrop.GetFamily(machine.AppliedPreset) == 1
            && AurequoSystemBackdrop.GetFamily(preset) == 1
            && machine.AppliedSeasonal != SeasonalThemeKind.None
            && seasonalTheme == SeasonalThemeKind.None;
        bool needsCrossFamilyTransition = familyChanged || micaResettingSeasonal;

        BackdropTransitionPhase effectivePhase = needsCrossFamilyTransition
            ? BackdropTransitionPhase.Covering
            : machine.Phase;
        BackdropPreset visualPreset = needsCrossFamilyTransition
            ? machine.AppliedPreset
            : preset;

        Color veilColor = AurequoSystemBackdrop.GetSolidBridgeColor(
            theme == ElementTheme.Dark,
            seasonalTheme);
        SolidColorBrush veilBrush = UseMemo(() => new SolidColorBrush(veilColor), veilColor);

        bool animationsEnabled = AreAnimationsEnabled();
        bool isVeilVisible = effectivePhase != BackdropTransitionPhase.Idle;
        double veilOpacity = effectivePhase == BackdropTransitionPhase.Revealing ? 0.0 : 1.0;
        TimeSpan veilTransitionDuration = effectivePhase switch
        {
            BackdropTransitionPhase.Swapped => preset != BackdropPreset.None && animationsEnabled
                ? TimeSpan.FromMilliseconds(VeilRevealDurationMs)
                : TimeSpan.Zero,
            BackdropTransitionPhase.Revealing => animationsEnabled
                ? TimeSpan.FromMilliseconds(VeilRevealDurationMs)
                : TimeSpan.Zero,
            _ => TimeSpan.Zero
        };

        UseEffect(() =>
        {
            var backdrop = backdropRef.Current;
            if (backdrop is null)
            {
                return static () => { };
            }

            if (!initializedRef.Current)
            {
                initializedRef.Current = true;
                backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);
                return static () => { };
            }

            DispatcherQueue? dispatcherQueue = window?.NativeWindow?.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();

            if (needsCrossFamilyTransition)
            {
                int coverDelayMs = machine.Phase == BackdropTransitionPhase.Revealing
                    ? VeilRevealDurationMs
                    : CoverCommitDelayMs;

                return ScheduleTimer(dispatcherQueue, coverDelayMs, () =>
                {
                    backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);
                    setMachine(new BackdropMachineState(
                        preset,
                        seasonalTheme,
                        BackdropTransitionPhase.Swapped));
                });
            }

            backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);

            if (machine.AppliedPreset != preset || machine.AppliedSeasonal != seasonalTheme)
            {
                setMachine(machine with
                {
                    AppliedPreset = preset,
                    AppliedSeasonal = seasonalTheme
                });
                return static () => { };
            }

            if (machine.Phase == BackdropTransitionPhase.Swapped)
            {
                if (preset == BackdropPreset.None)
                {
                    return ScheduleTimer(dispatcherQueue, SolidCommitDelayMs, () =>
                        setMachine(machine with { Phase = BackdropTransitionPhase.Idle }));
                }

                return ScheduleTimer(dispatcherQueue, DwmWarmupDelayMs, () =>
                    setMachine(machine with
                    {
                        Phase = AreAnimationsEnabled()
                            ? BackdropTransitionPhase.Revealing
                            : BackdropTransitionPhase.Idle
                    }));
            }

            if (machine.Phase == BackdropTransitionPhase.Revealing)
            {
                return ScheduleTimer(dispatcherQueue, VeilRevealSettleDelayMs, () =>
                    setMachine(machine with { Phase = BackdropTransitionPhase.Idle }));
            }

            return static () => { };
        },
        preset,
        keepLitWhenInactive,
        theme,
        seasonalTheme,
        machine.AppliedPreset,
        machine.AppliedSeasonal,
        machine.Phase);

        return new BackdropRenderState(
            factory,
            visualPreset,
            isVeilVisible,
            veilOpacity,
            veilTransitionDuration,
            veilBrush);
    }

    /// <summary>
    /// Renders a pure Reactor solid veil behind transparent shell surfaces to mask DWM controller swaps.
    /// </summary>
    protected static Element RenderBackdropVeil(
        BackdropRenderState state,
        string automationId,
        double cornerRadius = 0)
    {
        BorderElement veil = Border(Empty())
            .Background(state.VeilBrush)
            .Opacity(state.VeilOpacity)
            .OpacityTransition(state.VeilOpacityTransitionDuration)
            .IsVisible(state.IsVeilVisible)
            .IsHitTestVisible(false)
            .AutomationId(automationId);

        if (cornerRadius > 0)
        {
            veil = veil.CornerRadius(cornerRadius);
        }

        return veil;
    }

    private static Action ScheduleTimer(
        DispatcherQueue? dispatcherQueue,
        int delayMs,
        Action callback)
    {
        if (dispatcherQueue is null)
        {
            callback();
            return static () => { };
        }

        bool cancelled = false;
        DispatcherQueueTimer? timer = null;

        try
        {
            timer = dispatcherQueue.CreateTimer();
            timer.IsRepeating = false;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delayMs));
            timer.Tick += (_, _) =>
            {
                if (cancelled)
                {
                    return;
                }

                cancelled = true;
                callback();
            };
            timer.Start();
        }
        catch
        {
            if (!cancelled)
            {
                cancelled = true;
                callback();
            }
            return static () => { };
        }

        return () =>
        {
            if (cancelled)
            {
                return;
            }

            cancelled = true;
            if (timer is not null)
            {
                try { timer.Stop(); } catch { }
                timer = null;
            }
        };
    }

    private static void SyncVisualTreeTheme(FrameworkElement? root, ElementTheme resolved, bool forceControlRefresh)
    {
        if (root is null || resolved == ElementTheme.Default)
        {
            return;
        }

        ElementTheme opposite = resolved == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        var visited = new HashSet<DependencyObject>();
        var queue = new Queue<DependencyObject>();

        void Enqueue(DependencyObject? node)
        {
            if (node is not null && visited.Add(node))
            {
                queue.Enqueue(node);
            }
        }

        Enqueue(root);
        if (root.XamlRoot is { } xamlRoot)
        {
            try
            {
                foreach (Popup openPopup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
                {
                    Enqueue(openPopup);
                    Enqueue(openPopup.Child);
                }
            }
            catch
            {
            }
        }

        while (queue.Count > 0)
        {
            DependencyObject current = queue.Dequeue();

            if (current is ComboBox combo)
            {
                HookComboBoxDropDown(combo);
                if (forceControlRefresh && combo.RequestedTheme == ElementTheme.Default)
                {
                    PulseElementTheme(combo, opposite);
                }
            }
            else if (current is Popup popup)
            {
                if (popup.RequestedTheme != resolved)
                {
                    popup.RequestedTheme = resolved;
                }

                if (popup.Child is FrameworkElement popupChild)
                {
                    if (forceControlRefresh)
                    {
                        popupChild.RequestedTheme = opposite;
                        popupChild.RequestedTheme = resolved;
                    }
                    else if (popupChild.RequestedTheme != resolved)
                    {
                        popupChild.RequestedTheme = resolved;
                    }

                    Enqueue(popupChild);
                }
            }
            else if (forceControlRefresh)
            {
                switch (current)
                {
                    case ToggleSwitch ts:
                        if (ts.RequestedTheme == ElementTheme.Default)
                        {
                            PulseElementTheme(ts, opposite);
                        }
                        VisualStateManager.GoToState(ts, ts.IsOn ? "Off" : "On", false);
                        VisualStateManager.GoToState(ts, ts.IsOn ? "On" : "Off", false);
                        VisualStateManager.GoToState(ts, ts.IsEnabled ? "Disabled" : "Normal", false);
                        VisualStateManager.GoToState(ts, ts.IsEnabled ? "Normal" : "Disabled", false);
                        break;

                    case ComboBoxItem item:
                        if (item.RequestedTheme == ElementTheme.Default)
                        {
                            PulseElementTheme(item, opposite);
                        }
                        VisualStateManager.GoToState(item, item.IsSelected ? "SelectedUnfocused" : "Normal", false);
                        break;

                    case Microsoft.UI.Xaml.Controls.Expander exp when exp.RequestedTheme == ElementTheme.Default:
                    case Button btn when btn.RequestedTheme == ElementTheme.Default:
                    case NavigationView nav when nav.RequestedTheme == ElementTheme.Default:
                    case NavigationViewItem navItem when navItem.RequestedTheme == ElementTheme.Default:
                    case TextBox tb when tb.RequestedTheme == ElementTheme.Default:
                    case AutoSuggestBox asb when asb.RequestedTheme == ElementTheme.Default:
                        PulseElementTheme((FrameworkElement)current, opposite);
                        break;
                }
            }

            try
            {
                int childCount = VisualTreeHelper.GetChildrenCount(current);
                for (int i = 0; i < childCount; i++)
                {
                    Enqueue(VisualTreeHelper.GetChild(current, i));
                }
            }
            catch
            {
            }
        }
    }

    private static void HookComboBoxDropDown(ComboBox combo)
    {
        if (s_hookedComboBoxes.TryGetValue(combo, out _))
        {
            return;
        }

        s_hookedComboBoxes.Add(combo, new object());
        combo.DropDownOpened += OnComboBoxDropDownOpened;
    }

    private static void OnComboBoxDropDownOpened(object? sender, object e)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        ElementTheme target = combo.ActualTheme;
        if (target == ElementTheme.Default)
        {
            return;
        }

        ElementTheme opposite = target == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        SyncVisualTreeTheme(combo, target, forceControlRefresh: false);

        if (combo.XamlRoot is { } xamlRoot)
        {
            int epoch = Volatile.Read(ref s_themeResourceEpoch);
            try
            {
                foreach (Popup openPopup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
                {
                    openPopup.RequestedTheme = target;
                    StrongBox<int> box = s_popupSyncedEpoch.GetOrCreateValue(openPopup);
                    if (openPopup.Child is FrameworkElement child && (child.ActualTheme != target || box.Value != epoch))
                    {
                        box.Value = epoch;
                        child.RequestedTheme = opposite;
                        child.RequestedTheme = target;
                        SyncVisualTreeTheme(child, target, forceControlRefresh: true);
                    }
                }
            }
            catch
            {
            }
        }
    }

    private static void PulseThemeRoots(FrameworkElement root, ElementTheme resolvedTheme)
    {
        if (resolvedTheme == ElementTheme.Default)
        {
            return;
        }

        ElementTheme opposite = resolvedTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        var targets = new List<FrameworkElement>();
        var queue = new Queue<(DependencyObject Node, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (node, depth) = queue.Dequeue();
            if (node is FrameworkElement fe && fe.RequestedTheme == resolvedTheme)
            {
                targets.Add(fe);
            }

            if (depth >= 4)
            {
                continue;
            }

            try
            {
                int childCount = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < childCount; i++)
                {
                    queue.Enqueue((VisualTreeHelper.GetChild(node, i), depth + 1));
                }
            }
            catch
            {
            }
        }

        if (targets.Count == 0)
        {
            targets.Add(root);
        }

        foreach (FrameworkElement target in targets)
        {
            target.RequestedTheme = opposite;
            target.RequestedTheme = resolvedTheme;
        }
    }

    private static void PulseElementTheme(FrameworkElement element, ElementTheme opposite)
    {
        element.RequestedTheme = opposite;
        element.RequestedTheme = ElementTheme.Default;
    }

    private static void SyncDwmImmersiveDarkMode(ReactorWindow? window, bool isDark)
    {
        if (window is null)
        {
            return;
        }

        try
        {
            IntPtr hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(window.AppWindow.Id);
            if (hwnd != IntPtr.Zero)
            {
                int darkMode = isDark ? 1 : 0;
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int));
            }
        }
        catch
        {
        }
    }
}

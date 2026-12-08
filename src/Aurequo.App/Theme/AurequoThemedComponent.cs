using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aurequo.Core.Models;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Aurequo.App.Styling;

/// <summary>
/// Base component exposing Reactor custom hooks that keep a window's theme, DWM immersive dark mode,
/// and system backdrop in sync with app settings and live Windows Light/Dark switches in both directions.
/// </summary>
public abstract class AurequoThemedComponent : Component
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private static readonly object[] NoDeps = [];
    private static readonly ConditionalWeakTable<ComboBox, object> s_hookedComboBoxes = new();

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
                ElementTheme opposite = resolvedTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
                root.RequestedTheme = opposite;
                root.RequestedTheme = resolvedTheme;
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
            return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Returns a render-stable backdrop factory bound to one <see cref="AurequoSystemBackdrop"/> per window.
    /// Preset, inactive-lit, theme, and seasonal changes are pushed into that live instance via
    /// <see cref="AurequoSystemBackdrop.Update"/> instead of swapping <c>Window.SystemBackdrop</c>.
    /// Cross-family switches (Acrylic ↔ Mica ↔ None) or Mica seasonal clears are sequenced across
    /// rendered frames behind a solid DirectComposition veil so no DWM black/white frame flash appears.
    /// </summary>
    protected Func<SystemBackdrop> UseAurequoBackdrop(
        BackdropPreset preset,
        bool keepLitWhenInactive,
        ElementTheme theme,
        SeasonalThemeKind seasonalTheme = SeasonalThemeKind.None,
        Func<Border?>? getTransitionVeil = null)
    {
        var window = UseWindow();
        var backdropRef = UseRef<AurequoSystemBackdrop?>(null);
        var prevStateRef = UseRef<(BackdropPreset Preset, SeasonalThemeKind Seasonal)?>(null);
        var transitionVersionRef = UseRef(0);
        var cancelPendingRef = UseRef<Action?>(null);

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

        UseEffect(() =>
        {
            int version = ++transitionVersionRef.Current;
            cancelPendingRef.Current?.Invoke();
            cancelPendingRef.Current = null;

            var backdrop = backdropRef.Current;
            if (backdrop is null)
            {
                return static () => { };
            }

            if (prevStateRef.Current is not { } prev)
            {
                prevStateRef.Current = (preset, seasonalTheme);
                backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);
                return () =>
                {
                    transitionVersionRef.Current++;
                    cancelPendingRef.Current?.Invoke();
                    cancelPendingRef.Current = null;
                };
            }

            bool familyChanged = AurequoSystemBackdrop.IsFamilyChange(prev.Preset, preset);
            bool micaResettingSeasonal = AurequoSystemBackdrop.GetFamily(prev.Preset) == 1
                && AurequoSystemBackdrop.GetFamily(preset) == 1
                && prev.Seasonal != SeasonalThemeKind.None
                && seasonalTheme == SeasonalThemeKind.None;
            prevStateRef.Current = (preset, seasonalTheme);

            Border? veil = getTransitionVeil?.Invoke();
            if (!(familyChanged || micaResettingSeasonal) || veil is null)
            {
                backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);
                return () =>
                {
                    transitionVersionRef.Current++;
                    cancelPendingRef.Current?.Invoke();
                    cancelPendingRef.Current = null;
                };
            }

            // Stage 0 (before swapping controllers): lock opaque veil over the window.
            Visual? veilVisual = null;
            try
            {
                veilVisual = ElementCompositionPreview.GetElementVisual(veil);
                veilVisual.StopAnimation("Opacity");
                veilVisual.Opacity = 1.0f;
            }
            catch
            {
                veilVisual = null;
            }

            Color bridgeColor = AurequoSystemBackdrop.GetSolidBridgeColor(
                theme == ElementTheme.Dark,
                seasonalTheme);
            veil.Background = new SolidColorBrush(bridgeColor);
            veil.Visibility = Visibility.Visible;

            // Stage 1: after the veil frame commits to screen, swap the DWM backdrop controller.
            cancelPendingRef.Current = ScheduleAfterRenderedFrames(veil.DispatcherQueue, frameCount: 1, timeoutMs: 45, () =>
            {
                if (transitionVersionRef.Current != version)
                {
                    return;
                }

                backdrop.Update(preset, keepLitWhenInactive, theme, seasonalTheme);

                // Stage 2: wait for the new DWM controller surface to settle, then reveal smoothly.
                cancelPendingRef.Current = ScheduleAfterRenderedFrames(veil.DispatcherQueue, frameCount: 2, timeoutMs: 65, () =>
                {
                    if (transitionVersionRef.Current != version)
                    {
                        return;
                    }

                    cancelPendingRef.Current = null;

                    if (preset == BackdropPreset.None || veilVisual is null || !AreAnimationsEnabled())
                    {
                        if (veilVisual is not null)
                        {
                            try { veilVisual.Opacity = 0.0f; } catch { }
                        }
                        veil.Visibility = Visibility.Collapsed;
                        return;
                    }

                    try
                    {
                        var compositor = veilVisual.Compositor;
                        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
                        var easing = compositor.CreateCubicBezierEasingFunction(
                            new System.Numerics.Vector2(0.1f, 0.9f),
                            new System.Numerics.Vector2(0.2f, 1.0f));

                        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
                        opacityAnim.InsertKeyFrame(0.0f, 1.0f);
                        opacityAnim.InsertKeyFrame(1.0f, 0.0f, easing);
                        opacityAnim.Duration = TimeSpan.FromMilliseconds(140);

                        veilVisual.StartAnimation("Opacity", opacityAnim);
                        batch.Completed += (_, _) =>
                        {
                            if (transitionVersionRef.Current == version)
                            {
                                veil.Visibility = Visibility.Collapsed;
                            }
                        };
                        batch.End();
                    }
                    catch
                    {
                        veil.Visibility = Visibility.Collapsed;
                    }
                });
            });

            return () =>
            {
                transitionVersionRef.Current++;
                cancelPendingRef.Current?.Invoke();
                cancelPendingRef.Current = null;
            };
        }, preset, keepLitWhenInactive, theme, seasonalTheme);

        return factory;
    }

    private static Action ScheduleAfterRenderedFrames(
        DispatcherQueue? dispatcherQueue,
        int frameCount,
        int timeoutMs,
        Action callback)
    {
        bool completed = false;
        int remaining = Math.Max(1, frameCount);
        EventHandler<object>? renderingHandler = null;
        DispatcherQueueTimer? fallbackTimer = null;

        void Complete()
        {
            if (completed)
            {
                return;
            }
            completed = true;

            if (renderingHandler is not null)
            {
                try { CompositionTarget.Rendering -= renderingHandler; } catch { }
                renderingHandler = null;
            }

            if (fallbackTimer is not null)
            {
                try { fallbackTimer.Stop(); } catch { }
                fallbackTimer = null;
            }

            callback();
        }

        void Cancel()
        {
            if (completed)
            {
                return;
            }
            completed = true;

            if (renderingHandler is not null)
            {
                try { CompositionTarget.Rendering -= renderingHandler; } catch { }
                renderingHandler = null;
            }

            if (fallbackTimer is not null)
            {
                try { fallbackTimer.Stop(); } catch { }
                fallbackTimer = null;
            }
        }

        renderingHandler = (_, _) =>
        {
            if (completed)
            {
                return;
            }

            if (--remaining <= 0)
            {
                Complete();
            }
        };

        try
        {
            CompositionTarget.Rendering += renderingHandler;
        }
        catch
        {
            renderingHandler = null;
        }

        if (dispatcherQueue is not null)
        {
            try
            {
                fallbackTimer = dispatcherQueue.CreateTimer();
                fallbackTimer.IsRepeating = false;
                fallbackTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, timeoutMs));
                fallbackTimer.Tick += (_, _) => Complete();
                fallbackTimer.Start();
            }
            catch
            {
                fallbackTimer = null;
            }
        }

        if (renderingHandler is null && fallbackTimer is null)
        {
            Complete();
        }

        return Cancel;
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
                    case CommunityToolkit.WinUI.Controls.SettingsExpander sexp when sexp.RequestedTheme == ElementTheme.Default:
                    case CommunityToolkit.WinUI.Controls.SettingsCard scard when scard.RequestedTheme == ElementTheme.Default:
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
            try
            {
                foreach (Popup openPopup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
                {
                    openPopup.RequestedTheme = target;
                    if (openPopup.Child is FrameworkElement child && child.ActualTheme != target)
                    {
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

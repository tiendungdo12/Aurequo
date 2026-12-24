using System.Numerics;
using System.Runtime.InteropServices;
using Aurequo.App.Components.Tray;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace Aurequo.App.Shell;

/// <summary>
/// Manages standalone, borderless, DPI-aware popup windows for the Windows System Tray:
/// - Quick Flyout Widget (Agent Quick Switcher)
/// - Native MenuFlyout on a transparent tray anchor
/// Handles Per-Monitor DPI scaling, precise taskbar anchoring, Hidden Icons Overflow avoidance,
/// and instant light-dismiss behavior.
/// </summary>
public partial class TrayPopupWindowManager : IDisposable
{
    private const int FlyoutWidthDip = 420;
    private const int DefaultFlyoutHeightDip = 560;
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    private readonly AppStore _store;
    private readonly Action _onOpenMainWindow;
    private readonly Action _onExitApp;

    private ReactorWindow? _flyoutWindow;
    private TrayContextMenuComponent? _menuWindow;
    private bool _isDisposing;

    internal TrayContextMenuComponent? ContextMenu => _menuWindow;

    internal bool SuppressLightDismiss { get; set; }

    private long _lastDismissTick = 0;
    private long _lastDoubleClickTick = 0;

    private static readonly Windows.UI.ViewManagement.UISettings? s_uiSettings = TryCreateUiSettings();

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

    private static bool AnimationsEnabled()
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

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    public TrayPopupWindowManager(AppStore store, Action onOpenMainWindow, Action onExitApp)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _onOpenMainWindow = onOpenMainWindow ?? throw new ArgumentNullException(nameof(onOpenMainWindow));
        _onExitApp = onExitApp ?? throw new ArgumentNullException(nameof(onExitApp));
    }

    /// <summary>
    /// Records double-click timing to debounce following click events and opens MCP Servers.
    /// </summary>
    public void NotifyDoubleClick()
    {
        _lastDoubleClickTick = Environment.TickCount64;
        HideAll();
        _onOpenMainWindow();
        _store.RequestNavigate(AppRoute.Mcp);
    }

    /// <summary>
    /// Toggles the Quick Flyout widget window.
    /// </summary>
    public void ToggleFlyout()
    {
        // Debounce if double-click just occurred (< 350ms)
        if (Environment.TickCount64 - _lastDoubleClickTick < 350)
        {
            return;
        }

        // Debounce if light-dismiss occurred very recently (< 250ms)
        if (Environment.TickCount64 - _lastDismissTick < 250)
        {
            return;
        }

        bool flyoutJustCreated = _flyoutWindow is null;
        EnsureFlyoutCreated();

        if (_flyoutWindow is null) return;

        // Use AppWindow.IsVisible when toggling an existing flyout (never skip PositionAndShow on initial creation)
        if (!flyoutJustCreated && _flyoutWindow.AppWindow.IsVisible)
        {
            HideWindowImmediate(_flyoutWindow);
            return;
        }

        // Close context menu immediately if open
        _menuWindow?.Hide();

        SystemTheme.Refresh();
        PositionAndShow(_flyoutWindow, widthDip: FlyoutWidthDip, heightDip: PreferredFlyoutHeight());
    }

    /// <summary>
    /// Opens the Right-Click Context Menu popup window.
    /// </summary>
    public void ShowContextMenu()
    {
        if (_isDisposing || !GetCursorPos(out var pt)) return;
        HideWindowImmediate(_flyoutWindow);
        SystemTheme.Refresh();

        void Open(AppRoute route)
        {
            HideAll();
            _onOpenMainWindow();
            _store.RequestNavigate(route);
        }

        _menuWindow ??= new TrayContextMenuComponent(_store,
            onOpenMcp: () => Open(AppRoute.Mcp),
            onOpenSkills: () => Open(AppRoute.Skills),
            onRescan: () => { HideAll(); _store.TriggerRescan(); },
            onOpenSettings: () => Open(AppRoute.Settings),
            onExit: _onExitApp);
        _menuWindow.Show(new PointInt32(pt.X, pt.Y));
    }

    /// <summary>
    /// Hides all tray popup windows immediately.
    /// </summary>
    public void HideAll()
    {
        HideWindowImmediate(_flyoutWindow);
        _menuWindow?.Hide();
    }

    private int PreferredFlyoutHeight() => ComputeFlyoutHeight(_store.GetSnapshot());

    /// <summary>
    /// Computes a consistent quick-switcher flyout height in DIPs across devices, expanding slightly
    /// only when the conditional skill update banner is visible.
    /// </summary>
    internal static int ComputeFlyoutHeight(AppState state, int? itemCountOverride = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ = itemCountOverride;
        int bannerHeight = state.SkillUpdatesAvailableCount > 0 ? 24 : 0;
        return DefaultFlyoutHeightDip + bannerHeight;
    }

    private void EnsureFlyoutCreated()
    {
        SystemTheme.Refresh();
        var currentSettings = _store.GetSnapshot().Settings;
        ElementTheme resolvedTheme = SystemTheme.ResolveTheme(currentSettings);

        if (_flyoutWindow is null)
        {
            _flyoutWindow = ReactorApp.OpenWindow(
                new WindowSpec
                {
                    Key = WindowKey.Of("tray-flyout"),
                    Title = "Aurequo Quick Switcher",
                    Width = FlyoutWidthDip,
                    Height = PreferredFlyoutHeight(),
                    Style = WindowStyle.None,
                    Backdrop = AurequoTokens.ToBackdropChoice(
                        currentSettings.WidgetBackdrop,
                        keepLit: currentSettings.KeepBackdropLitWhenInactive,
                        fallback: BackdropPreset.AcrylicBase,
                        theme: resolvedTheme),
                    CornerStyle = WindowCornerStyle.Rounded,
                    Level = WindowLevel.AlwaysOnTop,
                    ResizeMode = WindowResizeMode.NoResize,
                    ShowInTaskbar = false,
                    StartPosition = WindowStartPosition.Default,
                    ActivateOnOpen = false
                },
                () => new TrayQuickFlyoutComponent(
                    _store,
                    onOpenMain: () =>
                    {
                        HideAll();
                        _onOpenMainWindow();
                        _store.RequestNavigate(AppRoute.Mcp);
                    },
                    onOpenSettings: () =>
                    {
                        HideAll();
                        _onOpenMainWindow();
                        _store.RequestNavigate(AppRoute.Settings);
                    },
                    onExit: _onExitApp,
                    onOpenSkills: () =>
                    {
                        HideAll();
                        _onOpenMainWindow();
                        _store.RequestNavigate(AppRoute.Skills);
                    }
                )
            );

            try
            {
                if (_flyoutWindow.AppWindow.Presenter is OverlappedPresenter flyoutPresenter)
                {
                    flyoutPresenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
                }
            }
            catch
            {
            }

            try
            {
                _flyoutWindow.AppWindow.IsShownInSwitchers = false;
            }
            catch
            {
            }

            HookLightDismiss(_flyoutWindow);
            _flyoutWindow.Hide();
        }
    }

    private void HookLightDismiss(ReactorWindow window)
    {
        window.Deactivated += (_, _) =>
        {
            if (SuppressLightDismiss)
            {
                return;
            }
            _lastDismissTick = Environment.TickCount64;
            HideWindowImmediate(window);
        };

        window.Closing += (_, e) =>
        {
            if (_isDisposing)
            {
                return;
            }

            // Never destroy popup host windows on close, just hide
            e.Cancel = true;
            HideWindowImmediate(window);
        };
    }

    private static void ResetVisual(Visual visual)
    {
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Offset");
        visual.StopAnimation("Scale.X");
        visual.StopAnimation("Scale.Y");
        visual.Opacity = 1.0f;
        visual.Offset = Vector3.Zero;
        visual.Scale = Vector3.One;
    }

    private void HideWindowImmediate(ReactorWindow? window)
    {
        if (window is null)
        {
            return;
        }

        if ((window.Host?.ContentTarget ?? window.NativeWindow?.Content) is UIElement rootElement)
        {
            try
            {
                ResetVisual(ElementCompositionPreview.GetElementVisual(rootElement));
            }
            catch
            {
            }
        }

        window.Hide();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private static double ResolveTargetScale(POINT pt, IntPtr hwnd)
    {
        try
        {
            IntPtr monitor = MonitorFromPoint(pt, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) == 0 && dpiX >= 96)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
        }

        uint windowDpi = GetDpiForWindow(hwnd);
        return windowDpi >= 96 ? windowDpi / 96.0 : 1.0;
    }

    private void PositionAndShow(ReactorWindow window, int widthDip, int heightDip)
    {
        GetCursorPos(out var pt);
        var displayArea = DisplayArea.GetFromPoint(new PointInt32(pt.X, pt.Y), DisplayAreaFallback.Nearest);
        var workArea = displayArea.WorkArea;

        var hwnd = Win32Interop.GetWindowFromWindowId(window.AppWindow.Id);
        double scale = ResolveTargetScale(pt, hwnd);
        uint currentDpi = GetDpiForWindow(hwnd);
        double currentScale = currentDpi >= 96 ? currentDpi / 96.0 : 1.0;
        if (Math.Abs(currentScale - scale) > 0.01)
        {
            // Move to the target monitor only when DPI differs so WinUI rasterizes cleanly without an unnecessary pre-move flash.
            window.AppWindow.Move(new PointInt32(workArea.X + 12, workArea.Y + 12));
            scale = ResolveTargetScale(pt, hwnd);
        }

        int maxProportionalHeightDip = Math.Max(420, (int)Math.Floor((workArea.Height / scale) * 0.80));
        int effectiveHeightDip = Math.Min(heightDip, maxProportionalHeightDip);

        int gapPx = Math.Min((int)Math.Round(12 * scale), Math.Min(workArea.Width, workArea.Height) / 4);
        int wPx = Math.Clamp((int)Math.Round(widthDip * scale), 1, workArea.Width - gapPx * 2);
        int hPx = Math.Clamp((int)Math.Round(effectiveHeightDip * scale), 1, workArea.Height - gapPx * 2);

        int xPx;
        int yPx;

        // Check if cursor was clicked inside the Windows 11 Hidden Icons Overflow tray
        bool isOverflowTray = pt.Y < (workArea.Y + workArea.Height - 32 * scale);

        if (isOverflowTray)
        {
            // Position neatly at bottom-right edge of work area
            xPx = workArea.X + workArea.Width - wPx - gapPx;
            yPx = workArea.Y + workArea.Height - hPx - gapPx;
        }
        else
        {
            // Anchor above taskbar centered on cursor
            xPx = Math.Clamp(pt.X - wPx / 2, workArea.X + gapPx, workArea.X + workArea.Width - wPx - gapPx);
            yPx = workArea.Y + workArea.Height - hPx - gapPx;
        }

        var target = new RectInt32(xPx, yPx, wPx, hPx);
        window.AppWindow.MoveAndResize(target);

        if ((window.Host?.ContentTarget ?? window.NativeWindow?.Content) is UIElement rootElement)
        {
            var visual = ElementCompositionPreview.GetElementVisual(rootElement);
            ResetVisual(visual);

            // Quick Switcher keeps Opacity = 1.0f and runs a crisp subtle upward Offset slide.
            if (AnimationsEnabled())
            {
                var compositor = visual.Compositor;
                var easing = compositor.CreateCubicBezierEasingFunction(
                    new Vector2(0.1f, 0.9f),
                    new Vector2(0.2f, 1.0f));

                float slideDistance = (float)(14 * scale);
                visual.Offset = new Vector3(0, slideDistance, 0);

                var slideAnim = compositor.CreateVector3KeyFrameAnimation();
                slideAnim.InsertKeyFrame(0.0f, new Vector3(0, slideDistance, 0));
                slideAnim.InsertKeyFrame(1.0f, Vector3.Zero, easing);
                slideAnim.Duration = TimeSpan.FromMilliseconds(160);

                visual.StartAnimation("Offset", slideAnim);
            }
        }

        window.Show();
        window.Activate();
        SetForegroundWindow(hwnd);
    }

    public void Dispose()
    {
        _isDisposing = true;
        try
        {
            _flyoutWindow?.Close();
            _flyoutWindow = null;
            _menuWindow?.Dispose();
            _menuWindow = null;
        }
        catch
        {
        }
    }
}

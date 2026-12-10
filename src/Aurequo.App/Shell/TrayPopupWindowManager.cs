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
/// - Context Menu (Real Acrylic Thin)
/// Handles Per-Monitor DPI scaling, precise taskbar anchoring, Hidden Icons Overflow avoidance,
/// and light-dismiss behavior.
/// </summary>
public class TrayPopupWindowManager : IDisposable
{
    private const int FlyoutWidthDip = 420;
    private const int DefaultFlyoutHeightDip = 560;
    private const int ContextMenuWidthDip = 196;
    private const int ContextMenuHeightDip = 194;
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    private readonly AppStore _store;
    private readonly Action _onOpenMainWindow;
    private readonly Action _onExitApp;

    private ReactorWindow? _flyoutWindow;
    private ReactorWindow? _menuWindow;
    private bool _isDisposing;

    internal bool SuppressLightDismiss { get; set; }

    private long _lastDismissTick = 0;
    private long _lastDoubleClickTick = 0;

    private static bool AnimationsEnabled()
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
        EnsureWindowsCreated();

        if (_flyoutWindow is null) return;

        // Use AppWindow.IsVisible when toggling an existing flyout (never skip PositionAndShow on initial creation)
        if (!flyoutJustCreated && _flyoutWindow.AppWindow.IsVisible)
        {
            _flyoutWindow.Hide();
            return;
        }

        // Close context menu if open
        _menuWindow?.Hide();

        SystemTheme.Refresh();
        PositionAndShow(_flyoutWindow, widthDip: FlyoutWidthDip, heightDip: PreferredFlyoutHeight(), animateEntrance: true, isContextMenu: false);
    }

    /// <summary>
    /// Opens the Right-Click Context Menu popup window.
    /// </summary>
    public void ShowContextMenu()
    {
        EnsureWindowsCreated();

        if (_menuWindow is null) return;

        // Close flyout if open
        _flyoutWindow?.Hide();

        SystemTheme.Refresh();
        PositionAndShow(_menuWindow, widthDip: ContextMenuWidthDip, heightDip: ContextMenuHeightDip, animateEntrance: true, isContextMenu: true);
    }

    /// <summary>
    /// Hides all tray popup windows.
    /// </summary>
    public void HideAll()
    {
        _flyoutWindow?.Hide();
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

    private void EnsureWindowsCreated()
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

        if (_menuWindow is null)
        {
            _menuWindow = ReactorApp.OpenWindow(
                new WindowSpec
                {
                    Key = WindowKey.Of("tray-menu"),
                    Title = "Aurequo Context Menu",
                    Width = ContextMenuWidthDip,
                    Height = ContextMenuHeightDip,
                    Style = WindowStyle.None,
                    Backdrop = AurequoTokens.ToBackdropChoice(
                        AurequoTokens.BackdropAcrylicThinLabel,
                        keepLit: true,
                        theme: resolvedTheme),
                    CornerStyle = WindowCornerStyle.Rounded,
                    Level = WindowLevel.AlwaysOnTop,
                    ResizeMode = WindowResizeMode.NoResize,
                    ShowInTaskbar = false,
                    StartPosition = WindowStartPosition.Default,
                    ActivateOnOpen = false
                },
                () => new TrayContextMenuComponent(
                    _store,
                    onOpenMcp: () =>
                    {
                        HideAll();
                        _onOpenMainWindow();
                        _store.RequestNavigate(AppRoute.Mcp);
                    },
                    onRescan: () =>
                    {
                        HideAll();
                        _store.TriggerRescan();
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
                if (_menuWindow.AppWindow.Presenter is OverlappedPresenter menuPresenter)
                {
                    menuPresenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
                    menuPresenter.IsResizable = false;
                }
            }
            catch
            {
            }

            try
            {
                _menuWindow.AppWindow.IsShownInSwitchers = false;
            }
            catch
            {
            }

            HookLightDismiss(_menuWindow);
            _menuWindow.Hide();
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
            window.Hide();
        };

        window.Closing += (_, e) =>
        {
            if (_isDisposing)
            {
                return;
            }

            // Never destroy popup host windows on close, just hide
            e.Cancel = true;
            window.Hide();
        };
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

    private static void PositionAndShow(ReactorWindow window, int widthDip, int heightDip, bool animateEntrance = true, bool isContextMenu = false)
    {
        GetCursorPos(out var pt);
        var displayArea = DisplayArea.GetFromPoint(new PointInt32(pt.X, pt.Y), DisplayAreaFallback.Nearest);
        var workArea = displayArea.WorkArea;

        var hwnd = Win32Interop.GetWindowFromWindowId(window.AppWindow.Id);
        // Move to the target monitor before sizing so WinUI rasterizes at target DPI cleanly.
        window.AppWindow.Move(new PointInt32(workArea.X + 12, workArea.Y + 12));
        double scale = ResolveTargetScale(pt, hwnd);

        int effectiveHeightDip = heightDip;
        if (isContextMenu && (window.Host?.ContentTarget ?? window.NativeWindow?.Content) is FrameworkElement menuRoot)
        {
            try
            {
                menuRoot.Measure(new Windows.Foundation.Size(widthDip, double.PositiveInfinity));
                int desiredHeight = (int)Math.Ceiling(menuRoot.DesiredSize.Height);
                if (desiredHeight >= 160 && desiredHeight <= 320)
                {
                    effectiveHeightDip = desiredHeight;
                }
            }
            catch
            {
            }
        }
        else if (!isContextMenu)
        {
            int maxProportionalHeightDip = Math.Max(420, (int)Math.Floor((workArea.Height / scale) * 0.80));
            effectiveHeightDip = Math.Min(heightDip, maxProportionalHeightDip);
        }

        int gapPx = Math.Min((int)Math.Round(12 * scale), Math.Min(workArea.Width, workArea.Height) / 4);
        int wPx = Math.Clamp((int)Math.Round(widthDip * scale), 1, workArea.Width - gapPx * 2);
        int hPx = Math.Clamp((int)Math.Round(effectiveHeightDip * scale), 1, workArea.Height - gapPx * 2);

        int xPx;
        int yPx;

        if (isContextMenu)
        {
            // Cursor-anchored positioning for context menu:
            // Prefer placing above cursor; if too close to top of work area, place below cursor
            int offsetY = (int)Math.Round(4 * scale);
            if (pt.Y - hPx - offsetY >= workArea.Y + gapPx)
            {
                yPx = pt.Y - hPx - offsetY;
            }
            else
            {
                yPx = pt.Y + offsetY;
            }

            // Horizontally center on cursor, clamped within work area
            xPx = Math.Clamp(pt.X - wPx / 2, workArea.X + gapPx, workArea.X + workArea.Width - wPx - gapPx);
            yPx = Math.Clamp(yPx, workArea.Y + gapPx, workArea.Y + workArea.Height - hPx - gapPx);
        }
        else
        {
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
        }

        window.AppWindow.MoveAndResize(new RectInt32(xPx, yPx, wPx, hPx));

        if (animateEntrance && AnimationsEnabled() && (window.Host?.ContentTarget ?? window.NativeWindow?.Content) is UIElement rootElement)
        {
            var visual = ElementCompositionPreview.GetElementVisual(rootElement);
            var compositor = visual.Compositor;

            // Fluent Motion Curve: CubicBezier(0.1, 0.9, 0.2, 1.0)
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1.0f));

            if (isContextMenu)
            {
                visual.Offset = Vector3.Zero;
                visual.CenterPoint = new Vector3((float)(wPx / 2.0), (float)(hPx / 2.0), 0);
                visual.Scale = new Vector3(0.98f, 0.98f, 1.0f);
                visual.Opacity = 0.0f;

                var scaleAnim = compositor.CreateScalarKeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0.0f, 0.98f);
                scaleAnim.InsertKeyFrame(1.0f, 1.00f, easing);
                scaleAnim.Duration = TimeSpan.FromMilliseconds(120);

                var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
                fadeAnim.InsertKeyFrame(0.0f, 0.0f);
                fadeAnim.InsertKeyFrame(1.0f, 1.0f, easing);
                fadeAnim.Duration = TimeSpan.FromMilliseconds(120);

                visual.StartAnimation("Scale.X", scaleAnim);
                visual.StartAnimation("Scale.Y", scaleAnim);
                visual.StartAnimation("Opacity", fadeAnim);
            }
            else
            {
                visual.Scale = Vector3.One;
                float slideDistance = (float)(24 * scale);

                // Zero-flicker: Set initial state BEFORE showing window
                visual.Offset = new Vector3(0, slideDistance, 0);
                visual.Opacity = 0.0f;

                var slideAnim = compositor.CreateVector3KeyFrameAnimation();
                slideAnim.InsertKeyFrame(0.0f, new Vector3(0, slideDistance, 0));
                slideAnim.InsertKeyFrame(1.0f, Vector3.Zero, easing);
                slideAnim.Duration = TimeSpan.FromMilliseconds(220);

                var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
                fadeAnim.InsertKeyFrame(0.0f, 0.0f);
                fadeAnim.InsertKeyFrame(1.0f, 1.0f, easing);
                fadeAnim.Duration = TimeSpan.FromMilliseconds(180);

                visual.StartAnimation("Offset", slideAnim);
                visual.StartAnimation("Opacity", fadeAnim);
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
            _menuWindow?.Close();
            _menuWindow = null;
        }
        catch
        {
        }
    }
}

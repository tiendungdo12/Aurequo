using System.ComponentModel;
using System.Runtime.InteropServices;
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Graphics;

namespace Aurequo.App.Components.Tray;

/// <summary>Owns a foreground XamlRoot independent of the possibly hidden main window.</summary>
internal sealed partial class TrayContextMenuComponent : IDisposable
{
    private readonly Window _host = new();
    private readonly Grid _anchor = new();
    private readonly IntPtr _hwnd;
    private readonly AppStore _store;
    private readonly Action[] _commands;
    private static readonly string[] Keys = ["OpenMcp", "OpenSkills", "Rescan", "Settings", "Exit"];
    private Action? _unsubscribe;
    private bool _disposed;

    internal Window Host => _host;
    internal MenuFlyout? Menu { get; private set; }

    internal TrayContextMenuComponent(AppStore store, Action onOpenMcp, Action onOpenSkills,
        Action onRescan, Action onOpenSettings, Action onExit)
    {
        _store = store;
        _commands = [onOpenMcp, onOpenSkills, onRescan, onOpenSettings, onExit];
        var window = _host.AppWindow;
        _hwnd = Win32Interop.GetWindowFromWindowId(window.Id);
        window.IsShownInSwitchers = false;
        // Native AOT can project the default presenter as only AppWindowPresenter.
        var presenter = OverlappedPresenter.Create();
        window.SetPresenter(presenter);
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;

        // Alpha applies only to this HWND, not WinUI's separate windowed popup.
        // Configure before first activation so even an unpainted client cannot flash.
        const int exStyle = -20, layered = 0x80000, toolWindow = 0x80, appWindow = 0x40000;
        SetWindowLongW(_hwnd, exStyle, (GetWindowLongW(_hwnd, exStyle) | layered | toolWindow) & ~appWindow);
        if (!SetLayeredWindowAttributes(_hwnd, 0, 0, 2))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            _host.Close();
            throw error;
        }

        _host.Content = _anchor;
        _anchor.Loaded += (_, _) => OpenPending();
        _host.Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) Hide();
        };
        window.Closing += (_, args) =>
        {
            if (_disposed) return;
            args.Cancel = true;
            Hide();
        };
    }

    internal static RectInt32 AnchorBounds(PointInt32 cursor, RectInt32 work) => new(
        Math.Clamp(cursor.X, work.X, work.X + work.Width - 1),
        Math.Clamp(cursor.Y, work.Y, work.Y + work.Height - 1), 1, 1);

    internal void Show(PointInt32 cursor)
    {
        Hide();
        var work = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Nearest).WorkArea;
        _host.AppWindow.MoveAndResize(AnchorBounds(cursor, work));
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        Menu = menu;
        var items = new MenuFlyoutItem[Keys.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var action = _commands[i];
            var item = items[i] = new MenuFlyoutItem { MinHeight = 28, Padding = new Thickness(10, 4, 10, 4) };
            AutomationProperties.SetAutomationId(item, "TrayMenu_" + Keys[i]);
            item.Click += (_, _) => action();
            if (i == items.Length - 1) menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(item);
        }

        var mcpIcon = new ImageIcon();
        items[0].Icon = mcpIcon;
        items[1].Icon = new FontIcon { Glyph = FluentIcons.Tool };
        items[2].Icon = new FontIcon { Glyph = FluentIcons.Refresh };
        items[3].Icon = new FontIcon { Glyph = FluentIcons.Settings };
        items[4].Icon = new FontIcon { Glyph = FluentIcons.Power };

        void UpdateMcpIcon()
        {
            if (AgentBrandIcon.TryCreateMcpIconSource(mcpIcon.ActualTheme, out var source))
                mcpIcon.Source = source;
        }
        mcpIcon.ActualThemeChanged += (_, _) => UpdateMcpIcon();
        UpdateMcpIcon();

        void Refresh()
        {
            if (Menu != menu) return;
            var state = _store.GetSnapshot();
            _anchor.RequestedTheme = SystemTheme.ResolveTheme(state.Settings);
            for (int i = 0; i < items.Length; i++)
                items[i].Text = AppStrings.Get(state.Settings.Language, "Tray.Menu." + Keys[i]);
            items[2].IsEnabled = !state.IsScanning;
        }

        menu.Closed += (_, _) =>
        {
            // A previous flyout can finish its exit after a second right click.
            if (Menu == menu) Hide();
        };
        var queue = _anchor.DispatcherQueue;
        _unsubscribe = _store.Subscribe(() => queue.TryEnqueue(Refresh));
        Refresh();
        _host.Activate();
        SetForegroundWindow(_hwnd);
        OpenPending();
    }

    private void OpenPending()
    {
        if (_anchor.IsLoaded && Menu is { IsOpen: false } menu)
            menu.ShowAt(_anchor, new FlyoutShowOptions { Position = new Windows.Foundation.Point(0, 0) });
    }

    internal void Hide()
    {
        if (Menu is not { } menu) return;
        Menu = null;
        _unsubscribe?.Invoke();
        _unsubscribe = null;
        if (menu.IsOpen) menu.Hide();
        _host.AppWindow.Hide();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Hide();
        _host.Close();
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}

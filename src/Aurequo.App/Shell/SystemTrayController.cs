using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.Core.Mcp;
using Microsoft.UI.Reactor;

namespace Aurequo.App.Shell;

/// <summary>
/// Controls the Windows System Tray icon and taskbar flyout interactions.
/// Uses multi-res <c>AppIcon.ico</c> and a live localized tooltip summarizing active MCP servers and updates.
/// </summary>
public partial class SystemTrayController : IDisposable
{
    private readonly AppStore _store;
    private readonly TrayPopupWindowManager _popupManager;
    private ReactorTrayIcon? _trayIcon;
    private Action? _unsubscribeStore;

    public SystemTrayController(AppStore store, TrayPopupWindowManager popupManager)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _popupManager = popupManager ?? throw new ArgumentNullException(nameof(popupManager));
    }

    /// <summary>
    /// Initializes and mounts the tray icon in the Windows notification area.
    /// </summary>
    public void Initialize()
    {
        var icon = WindowIcon.FromPath(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var spec = new TrayIconSpec(icon, BuildTooltip(_store.GetSnapshot()));

        _trayIcon = ReactorApp.OpenTrayIcon(spec);

        _trayIcon.Click += (_, _) => _popupManager.ToggleFlyout();
        _trayIcon.DoubleClick += (_, _) => _popupManager.NotifyDoubleClick();
        _trayIcon.RightClick += (_, _) => _popupManager.ShowContextMenu();

        _unsubscribeStore = _store.Subscribe(OnStoreChanged);
        OnStoreChanged();
    }

    /// <summary>
    /// Builds the live Windows tray icon tooltip text from current MCP inventory and update state.
    /// </summary>
    internal static string BuildTooltip(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        string lang = state.Settings.Language;

        string baseText;
        if (state.McpInventory is { } inventory)
        {
            int activeCount = inventory.ActiveInstancesCount;
            int activeAgentCount = inventory.Targets.Count(t =>
                !t.IsReadOnly &&
                inventory.Items.Any(i => i.GetState(t.TargetId) == McpTargetEntryState.Enabled));

            if (activeCount > 0)
            {
                string mcpPart = activeCount == 1
                    ? AppStrings.Get(lang, "Mcp.Stats.OneServer").Replace("server", "MCP", StringComparison.OrdinalIgnoreCase)
                    : $"{activeCount} MCPs";
                string agentPart = activeAgentCount == 1 ? "1 agent" : $"{activeAgentCount} agents";
                baseText = AppStrings.Format(lang, "Tray.Tooltip.Active", mcpPart, agentPart);
            }
            else if (inventory.TotalServers > 0)
            {
                baseText = AppStrings.Format(lang, "Tray.Tooltip.ConfiguredZero", $"{inventory.TotalServers} MCP");
            }
            else
            {
                baseText = AppStrings.Get(lang, "Tray.Tooltip.Base");
            }
        }
        else
        {
            baseText = state.IsScanning
                ? AppStrings.Get(lang, "Tray.Tooltip.Scanning")
                : AppStrings.Get(lang, "Tray.Tooltip.Base");
        }

        if (state.SkillUpdatesAvailableCount > 0)
        {
            string skillSummary = state.SkillUpdatesAvailableCount == 1
                ? AppStrings.Get(lang, "Shell.SkillsStatus.OneUpdate")
                : AppStrings.Format(lang, "Shell.SkillsStatus.ManyUpdates", state.SkillUpdatesAvailableCount);
            baseText += $" · {skillSummary}";
        }

        if (state.McpUpdatesAvailableCount > 0)
        {
            string mcpSummary = state.McpUpdatesAvailableCount == 1
                ? AppStrings.Get(lang, "Shell.McpStatus.OneUpdate")
                : AppStrings.Format(lang, "Shell.McpStatus.ManyUpdates", state.McpUpdatesAvailableCount);
            baseText += $" · {mcpSummary}";
        }

        return baseText;
    }

    private void OnStoreChanged()
    {
        if (_trayIcon is null)
        {
            return;
        }

        string tooltip = BuildTooltip(_store.GetSnapshot());
        if (!string.Equals(_trayIcon.Tooltip, tooltip, StringComparison.Ordinal))
        {
            _trayIcon.Tooltip = tooltip;
        }
    }

    public void Dispose()
    {
        _unsubscribeStore?.Invoke();
        _trayIcon?.Close();
        _trayIcon?.Dispose();
        _popupManager.Dispose();
    }
}

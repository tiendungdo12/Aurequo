using Aurequo.App.Services;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;

namespace Aurequo.App.State;

/// <summary>
/// Routes supported in the top-level Aurequo NavigationView.
/// </summary>
public enum AppRoute
{
    Mcp,
    Skills,
    Settings
}

/// <summary>Visual tone for transient in-app stacked toasts.</summary>
public enum AppToastTone
{
    Success,
    Info,
    Warning,
    Error
}

/// <summary>Immutable transient toast entry rendered by the shell's bottom-right overlay.</summary>
public sealed record AppToastItem(
    string Id,
    AppToastTone Tone,
    Func<string, string> ResolveTitle,
    Func<string, string>? ResolveMessage = null,
    int DurationMs = 4000,
    Func<string, string>? ResolveActionLabel = null,
    Action? OnAction = null,
    string? AutomationId = null);

/// <summary>
/// Immutable application-wide state snapshot consumed by UseExternalStore.
/// </summary>
public sealed record AppState(
    AppSettings Settings,
    bool IsScanning = false,
    int SkillUpdatesAvailableCount = 0,
    McpScanResult? McpInventory = null,
    int MissingSourceCount = 0,
    SkillsScanResult? SkillsInventory = null,
    int McpUpdatesAvailableCount = 0,
    IReadOnlyDictionary<string, McpUpdateCheckResult>? McpUpdateResults = null,
    IReadOnlySet<string>? ReadNotificationIds = null,
    IReadOnlySet<string>? DismissedNotificationIds = null,
    AppUpdateCheckResult? AppUpdateResult = null,
    bool IsCheckingAppUpdate = false,
    IReadOnlyList<AppToastItem>? Toasts = null,
    ScanProgress? McpScanProgress = null,
    ScanProgress? SkillsScanProgress = null
);

/// <summary>
/// Centralized immutable state store connecting AppSettingsService and multiple Reactor window hosts
/// with thread-safe atomic transitions. Ready for MCP inventory &amp; Agent Skills coordination.
/// </summary>
public partial class AppStore : IDisposable
{
    public static AppStore Current { get; internal set; } = null!;

    private readonly AppSettingsService _settingsService;
    private readonly InventorySnapshotStore _snapshotStore;
    private readonly object _lock = new();
    private readonly List<Action> _listeners = [];
    private Dictionary<string, SkillItem> _missingSourceSkills = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _clock;

    private AppState _state;
    private AppRoute? _pendingNavigation;
    private string? _pendingMcpServerId;
    private string? _pendingSkillCatalogKey;
    private bool _pendingSearchFocus;
    private bool _disposed;
    private long _backgroundAppUpdateGeneration;
    internal long BackgroundAppUpdateGeneration => Interlocked.Read(ref _backgroundAppUpdateGeneration);
    internal AppUpdateCoordinator AppUpdates { get; }

    /// <summary>Session-scoped UI state preserved across route transitions in NavigationHost.</summary>
    public bool SessionAboutExpanded { get; set; }
    public string SessionMcpSearchQuery { get; set; } = string.Empty;
    public string SessionMcpTargetFilter { get; set; } = "All";
    public string SessionMcpTransportFilter { get; set; } = "All";
    public string SessionMcpStatusFilter { get; set; } = "All";
    public string SessionSkillsSearchQuery { get; set; } = string.Empty;
    public string SessionSkillsTargetFilter { get; set; } = "All";
    public string SessionSkillsCategoryFilter { get; set; } = "All";
    public string SessionSkillsStatusFilter { get; set; } = "All";

    /// <summary>Current observation time, injectable for reproducible UI tests.</summary>
    public DateTimeOffset Now => _clock.GetUtcNow();

    public event Action<AppRoute>? NavigationRequested;

    /// <summary>
    /// Raised when the shell requests focusing the active page's search box (e.g., via <c>Ctrl+F</c>).
    /// </summary>
    public event Action? SearchFocusRequested;

    /// <summary>
    /// Raised when a manual or CLI/tray/JumpList rescan of MCP &amp; Skills configurations is requested.
    /// </summary>
    public event Action? RescanRequested;

    /// <summary>Raised with only newly missing source-backed skills for one-time notifications.</summary>
    public event Action<IReadOnlyList<SkillItem>>? MissingSourceDetected;

    /// <summary>Raised when a quick widget item requests opening and selecting a specific MCP server.</summary>
    public event Action<string>? McpServerOpenRequested;

    /// <summary>Raised when a quick widget item requests opening and selecting a specific Agent Skill.</summary>
    public event Action<string>? SkillOpenRequested;

    /// <summary>Raised when Settings requests reopening the one-step Quick Setup Dialog.</summary>
    public event Action? QuickSetupRequested;

    /// <summary><see langword="true"/> when no settings file existed before this store initialized.</summary>
    public bool IsFreshInstall => _settingsService.IsFreshInstall;

    /// <summary>Requests opening the one-step Quick Setup Dialog hosted by the shell.</summary>
    public void RequestOpenQuickSetup() => MarshalToUI(() => QuickSetupRequested?.Invoke());

    private long _toastSequence;
    private const int MaxVisibleToasts = 3;

    /// <summary>Pushes a transient in-app toast (stacked up to 3, FIFO eviction).</summary>
    public string ShowToast(
        AppToastTone tone,
        Func<string, string> resolveTitle,
        Func<string, string>? resolveMessage = null,
        int durationMs = 4000,
        Func<string, string>? resolveActionLabel = null,
        Action? onAction = null,
        string? automationId = null)
    {
        ArgumentNullException.ThrowIfNull(resolveTitle);
        string id = $"toast-{Interlocked.Increment(ref _toastSequence)}";
        var item = new AppToastItem(id, tone, resolveTitle, resolveMessage, durationMs, resolveActionLabel, onAction, automationId);

        lock (_lock)
        {
            if (_disposed) return id;
            var next = new List<AppToastItem>(_state.Toasts ?? []);
            if (!string.IsNullOrWhiteSpace(automationId))
            {
                // Replace any previous toast sharing the same semantic automation slot so rapid clicks stay tidy.
                next.RemoveAll(t => string.Equals(t.AutomationId, automationId, StringComparison.OrdinalIgnoreCase));
            }
            next.Add(item);
            while (next.Count > MaxVisibleToasts)
            {
                next.RemoveAt(0);
            }
            _state = _state with { Toasts = next.ToArray() };
        }

        NotifyListeners();
        return id;
    }

    /// <summary>Pushes a transient in-app toast with pre-resolved text.</summary>
    public string ShowToast(
        AppToastTone tone,
        string title,
        string? message = null,
        int durationMs = 4000,
        string? automationId = null) =>
        ShowToast(
            tone,
            _ => title,
            string.IsNullOrWhiteSpace(message) ? null : _ => message,
            durationMs,
            automationId: automationId);

    /// <summary>Dismisses a single transient toast by ID.</summary>
    public void DismissToast(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        bool changed = false;
        lock (_lock)
        {
            if (_disposed || _state.Toasts is not { Count: > 0 } current) return;
            var remaining = current.Where(t => !string.Equals(t.Id, id, StringComparison.Ordinal)).ToArray();
            if (remaining.Length != current.Count)
            {
                _state = _state with { Toasts = remaining };
                changed = true;
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>Clears all currently visible transient toasts.</summary>
    public void ClearToasts()
    {
        bool changed = false;
        lock (_lock)
        {
            if (_disposed || _state.Toasts is not { Count: > 0 }) return;
            _state = _state with { Toasts = [] };
            changed = true;
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    public AppStore(AppSettingsService settingsService, TimeProvider? clock = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _snapshotStore = InventorySnapshotStore.ForSettingsPath(_settingsService.SettingsFilePath);
        _clock = clock ?? TimeProvider.System;
        Current = this;

        AppSettings initialSettings = _settingsService.Current;
        InventorySnapshotStore.SnapshotDocument? cached = _snapshotStore.TryLoad(initialSettings);

        _state = new AppState(
            Settings: initialSettings,
            IsScanning: false,
            SkillUpdatesAvailableCount: cached?.Skills?.UpdateAvailableCount ?? 0,
            McpInventory: cached?.Mcp,
            MissingSourceCount: cached?.Skills?.MissingSourceCount ?? 0,
            SkillsInventory: cached?.Skills
        );

        AppUpdates = new(this);
        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>
    /// Gets the current immutable state snapshot.
    /// </summary>
    public AppState GetSnapshot()
    {
        lock (_lock)
        {
            return _state;
        }
    }

    /// <summary>
    /// Subscribes a listener callback (invoked on store changes).
    /// Compatible with UseExternalStore(subscribe, getSnapshot).
    /// </summary>
    public Action Subscribe(Action onStoreChanged)
    {
        lock (_lock)
        {
            _listeners.Add(onStoreChanged);
        }

        return () =>
        {
            lock (_lock)
            {
                _listeners.Remove(onStoreChanged);
            }
        };
    }

    /// <summary>
    /// Subscribes to inter-window navigation requests (e.g. from System Tray to Settings).
    /// </summary>
    public Action SubscribeNavigation(Action<AppRoute> onNavigate)
    {
        NavigationRequested += onNavigate;
        return () => NavigationRequested -= onNavigate;
    }

    /// <summary>
    /// Subscribes to rescan requests triggered by JumpList, CLI <c>--rescan</c>, tray menu, or shell shortcuts.
    /// </summary>
    public Action SubscribeRescan(Action onRescan)
    {
        RescanRequested += onRescan;
        return () => RescanRequested -= onRescan;
    }

    /// <summary>
    /// Subscribes to shell search-focus requests (e.g., <c>Ctrl+F</c>).
    /// </summary>
    public Action SubscribeSearchFocus(Action onFocus)
    {
        SearchFocusRequested += onFocus;
        return () => SearchFocusRequested -= onFocus;
    }

    /// <summary>
    /// Requests navigation to a specific route from any window or tray component.
    /// Buffers the route until the shell mounts if no listener is attached yet.
    /// </summary>
    public void RequestNavigate(AppRoute route)
    {
        lock (_lock)
        {
            _pendingNavigation = route;
        }

        MarshalToUI(() =>
        {
            var handler = NavigationRequested;
            if (handler is not null)
            {
                lock (_lock)
                {
                    _pendingNavigation = null;
                }
                handler.Invoke(route);
            }
        });
    }

    /// <summary>
    /// Consumes and clears any buffered navigation route requested before shell mount.
    /// </summary>
    public AppRoute? ConsumePendingNavigation()
    {
        lock (_lock)
        {
            var pending = _pendingNavigation;
            _pendingNavigation = null;
            return pending;
        }
    }

    /// <summary>
    /// Requests focusing the active page's search input (e.g., from <c>Ctrl+F</c>),
    /// preserving a pending flag if the target page mounts after navigation.
    /// </summary>
    public void RequestFocusSearch()
    {
        lock (_lock)
        {
            _pendingSearchFocus = true;
        }

        MarshalToUI(() =>
        {
            var handler = SearchFocusRequested;
            if (handler is not null)
            {
                lock (_lock)
                {
                    _pendingSearchFocus = false;
                }
                handler.Invoke();
            }
        });
    }

    /// <summary>
    /// Alias for <see cref="RequestFocusSearch"/> preserved for existing Skills page callers.
    /// </summary>
    public void RequestFocusSkillsSearch() => RequestFocusSearch();

    /// <summary>
    /// Consumes and clears any pending search focus request.
    /// </summary>
    public bool ConsumePendingSearchFocus()
    {
        lock (_lock)
        {
            bool pending = _pendingSearchFocus;
            _pendingSearchFocus = false;
            return pending;
        }
    }

    /// <summary>
    /// Updates whether an MCP / Skills inventory scan is currently running.
    /// </summary>
    public void SetIsScanning(bool isScanning)
    {
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = _state.IsScanning != isScanning;
            if (changed)
            {
                _state = _state with { IsScanning = isScanning };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>
    /// Updates the count of installed agent skills that have upstream updates available.
    /// </summary>
    public void SetSkillUpdatesAvailableCount(int count)
    {
        int normalized = Math.Max(0, count);
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = _state.SkillUpdatesAvailableCount != normalized;
            if (changed)
            {
                _state = _state with { SkillUpdatesAvailableCount = normalized };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>
    /// Updates the count of configured MCP servers that have upstream package updates available.
    /// </summary>
    public void SetMcpUpdatesAvailableCount(int count)
    {
        int normalized = Math.Max(0, count);
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = _state.McpUpdatesAvailableCount != normalized;
            if (changed)
            {
                _state = _state with { McpUpdatesAvailableCount = normalized };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>
    /// Updates configured MCP package/endpoint check results and synchronizes <see cref="AppState.McpUpdatesAvailableCount"/>.
    /// </summary>
    public void SetMcpUpdateResults(IReadOnlyDictionary<string, McpUpdateCheckResult>? results)
    {
        IReadOnlyDictionary<string, McpUpdateCheckResult>? normalized = results is { Count: > 0 }
            ? results
            : null;
        int updatesCount = normalized?.Values.Count(r => r.Status == McpUpdateStatus.UpdateAvailable) ?? 0;

        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = !ReferenceEquals(_state.McpUpdateResults, normalized)
                || _state.McpUpdatesAvailableCount != updatesCount;
            if (changed)
            {
                _state = _state with
                {
                    McpUpdateResults = normalized,
                    McpUpdatesAvailableCount = updatesCount
                };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>Updates the current missing-source set and publishes only newly missing skills.</summary>
    public void SetMissingSourceSkills(IEnumerable<SkillItem> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        var current = skills
            .Where(skill => skill.InstanceStatuses.Values.Any(status => status == SkillUpdateStatus.MissingSource))
            .GroupBy(skill => skill.CatalogKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        SkillItem[] newlyMissing;
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            newlyMissing = current
                .Where(entry => !_missingSourceSkills.ContainsKey(entry.Key))
                .Select(entry => entry.Value)
                .ToArray();
            changed = _missingSourceSkills.Count != current.Count
                || _missingSourceSkills.Keys.Any(key => !current.ContainsKey(key));
            _missingSourceSkills = current;
            if (_state.MissingSourceCount != current.Count)
            {
                _state = _state with { MissingSourceCount = current.Count };
                changed = true;
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
        if (newlyMissing.Length > 0)
        {
            SkillItem[] notifications = newlyMissing;
            MarshalToUI(() => MissingSourceDetected?.Invoke(notifications));
        }
    }

    /// <summary>
    /// Updates the latest scanned MCP server inventory shared across <see cref="Components.Pages.McpPage"/>
    /// and the System Tray quick switcher, and persists a cold-start disk snapshot.
    /// </summary>
    public void SetMcpInventory(McpScanResult? inventory, bool persistSnapshot = true)
    {
        bool changed;
        AppSettings? settingsForSave = null;
        lock (_lock)
        {
            if (_disposed) return;
            changed = !ReferenceEquals(_state.McpInventory, inventory) && !Equals(_state.McpInventory, inventory);
            if (changed)
            {
                _state = _state with { McpInventory = inventory };
            }

            if (persistSnapshot && inventory is not null)
            {
                settingsForSave = _state.Settings;
            }
        }

        if (changed)
        {
            NotifyListeners();
        }

        if (settingsForSave is not null && inventory is not null)
        {
            _ = Task.Run(() => _snapshotStore.SaveMcp(settingsForSave, inventory));
        }
    }

    /// <summary>
    /// Updates the latest scanned Agent Skills inventory shared across <see cref="Components.Pages.SkillsPage"/>
    /// and the System Tray quick switcher, and persists a cold-start disk snapshot.
    /// </summary>
    public void SetSkillsInventory(SkillsScanResult? inventory, bool persistSnapshot = true)
    {
        bool changed;
        AppSettings? settingsForSave = null;
        lock (_lock)
        {
            if (_disposed) return;
            changed = !ReferenceEquals(_state.SkillsInventory, inventory) && !Equals(_state.SkillsInventory, inventory);
            if (changed)
            {
                _state = _state with { SkillsInventory = inventory };
            }

            if (persistSnapshot && inventory is not null)
            {
                settingsForSave = _state.Settings;
            }
        }

        if (changed)
        {
            NotifyListeners();
        }

        if (settingsForSave is not null && inventory is not null)
        {
            _ = Task.Run(() => _snapshotStore.SaveSkills(settingsForSave, inventory));
        }
    }

    /// <summary>Updates the live MCP scan progress milestone (or <see langword="null"/> when idle).</summary>
    public void SetMcpScanProgress(ScanProgress? progress)
    {
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = !Equals(_state.McpScanProgress, progress);
            if (changed)
            {
                _state = _state with { McpScanProgress = progress };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>Updates the live Agent Skills scan progress milestone (or <see langword="null"/> when idle).</summary>
    public void SetSkillsScanProgress(ScanProgress? progress)
    {
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            changed = !Equals(_state.SkillsScanProgress, progress);
            if (changed)
            {
                _state = _state with { SkillsScanProgress = progress };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>
    /// Broadcasts a rescan request to mounted MCP and Skills subscribers.
    /// </summary>
    public void TriggerRescan()
    {
        bool changed = false;
        lock (_lock)
        {
            if (_disposed) return;
            if (_state.DismissedNotificationIds is { Count: > 0 } || _state.ReadNotificationIds is { Count: > 0 })
            {
                _state = _state with
                {
                    DismissedNotificationIds = null,
                    ReadNotificationIds = null
                };
                changed = true;
            }
        }

        if (changed)
        {
            NotifyListeners();
        }

        MarshalToUI(() => RescanRequested?.Invoke());
    }

    /// <summary>Marks one or more system notification entries as read or unread.</summary>
    public void MarkNotificationsRead(IEnumerable<string> ids, bool isRead = true)
    {
        ArgumentNullException.ThrowIfNull(ids);
        bool changed = false;
        lock (_lock)
        {
            if (_disposed) return;
            var next = _state.ReadNotificationIds is { Count: > 0 } existing
                ? new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string id in ids)
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                changed |= isRead ? next.Add(id) : next.Remove(id);
            }

            if (changed)
            {
                _state = _state with { ReadNotificationIds = next.Count > 0 ? next : null };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>Dismisses one or more system notification entries from the notification center until next rescan.</summary>
    public void DeleteNotifications(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        bool changed = false;
        lock (_lock)
        {
            if (_disposed) return;
            var nextDismissed = _state.DismissedNotificationIds is { Count: > 0 } existing
                ? new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string id in ids)
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                changed |= nextDismissed.Add(id);
            }

            if (changed)
            {
                HashSet<string>? nextRead = _state.ReadNotificationIds is { Count: > 0 } prevRead
                    ? new HashSet<string>(prevRead.Where(r => !nextDismissed.Contains(r)), StringComparer.OrdinalIgnoreCase)
                    : null;
                _state = _state with
                {
                    DismissedNotificationIds = nextDismissed,
                    ReadNotificationIds = nextRead is { Count: > 0 } ? nextRead : null
                };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    public Action SubscribeOpenMcpServer(Action<string> onOpenServer)
    {
        McpServerOpenRequested += onOpenServer;
        return () => McpServerOpenRequested -= onOpenServer;
    }

    public Action SubscribeOpenSkill(Action<string> onOpenSkill)
    {
        SkillOpenRequested += onOpenSkill;
        return () => SkillOpenRequested -= onOpenSkill;
    }

    public void RequestOpenMcpServer(string canonicalId)
    {
        if (string.IsNullOrWhiteSpace(canonicalId)) return;
        lock (_lock)
        {
            if (_disposed) return;
            _pendingMcpServerId = canonicalId;
        }

        MarshalToUI(() => McpServerOpenRequested?.Invoke(canonicalId));
    }

    public string? ConsumePendingMcpServerId()
    {
        lock (_lock)
        {
            string? pending = _pendingMcpServerId;
            _pendingMcpServerId = null;
            return pending;
        }
    }

    public void RequestOpenSkill(string catalogKey)
    {
        if (string.IsNullOrWhiteSpace(catalogKey)) return;
        lock (_lock)
        {
            if (_disposed) return;
            _pendingSkillCatalogKey = catalogKey;
        }

        MarshalToUI(() => SkillOpenRequested?.Invoke(catalogKey));
    }

    public string? ConsumePendingSkillCatalogKey()
    {
        lock (_lock)
        {
            string? pending = _pendingSkillCatalogKey;
            _pendingSkillCatalogKey = null;
            return pending;
        }
    }

    /// <summary>Updates application release check progress and result.</summary>
    public void SetAppUpdateState(bool isChecking, AppUpdateCheckResult? result = null, long? backgroundGeneration = null)
    {
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            bool acceptResult = backgroundGeneration is null
                || (_state.Settings.EnableBackgroundAppUpdateChecks && backgroundGeneration == _backgroundAppUpdateGeneration);
            AppUpdateCheckResult? nextResult = (acceptResult ? result : null) ?? _state.AppUpdateResult;
            changed = _state.IsCheckingAppUpdate != isChecking
                || !Equals(_state.AppUpdateResult, nextResult);
            if (changed)
            {
                _state = _state with
                {
                    IsCheckingAppUpdate = isChecking,
                    AppUpdateResult = nextResult
                };
            }
        }

        if (changed)
        {
            NotifyListeners();
        }
    }

    /// <summary>
    /// Updates application settings and propagates changes immediately.
    /// </summary>
    public void UpdateSettings(Func<AppSettings, AppSettings> transform)
    {
        _settingsService.Update(transform);
    }

    private void OnSettingsChanged(object? sender, AppSettings newSettings)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_state.Settings.EnableBackgroundAppUpdateChecks != newSettings.EnableBackgroundAppUpdateChecks)
            {
                Interlocked.Increment(ref _backgroundAppUpdateGeneration);
            }
            _state = _state with { Settings = newSettings };
        }

        NotifyListeners();
    }

    private void NotifyListeners()
    {
        MarshalToUI(() =>
        {
            List<Action> snapshot;
            lock (_lock)
            {
                snapshot = [.. _listeners];
            }

            foreach (var listener in snapshot)
            {
                try
                {
                    listener();
                }
                catch
                {
                }
            }
        });
    }

    private static void MarshalToUI(Action action)
    {
        try
        {
            if (ReactorApp.UIDispatcher is not null)
            {
                if (ReactorApp.UIDispatcher.HasThreadAccess) action();
                else ReactorApp.UIDispatcher.TryEnqueue(() => action());
                return;
            }
        }
        catch
        {
        }

        action();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _settingsService.SettingsChanged -= OnSettingsChanged;
        AppUpdates.Dispose();
    }
}

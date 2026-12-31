using System.Diagnostics;
using System.IO;
using System.Text;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Components.Common;
using Aurequo.App.Components.Pages.Mcp;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using static Aurequo.App.Components.Common.FluentSettingsControls;
using static Microsoft.UI.Reactor.Controls.Validation.FormFieldDsl;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages;

/// <summary>
/// MCP Servers management page (Home route) in 100% pure Microsoft.UI.Reactor.
/// Supports By Server and By Agent views, persisted search/filters, secret masking with reveal toggle,
/// native/stash enable/disable toggles, cross-agent sync, health checks, and Add/Edit (Form + Paste JSON).
/// </summary>
public class McpPage : Component
{
    private static readonly object[] EmptyDeps = [];
    private static readonly IReadOnlySet<string> EmptyIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, McpHealthCheckResult> EmptyHealthMap = new Dictionary<string, McpHealthCheckResult>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, McpUpdateCheckResult> EmptyUpdateMap = new Dictionary<string, McpUpdateCheckResult>(StringComparer.OrdinalIgnoreCase);
    private static readonly KvRow[] EmptyKvRows = [];

    private readonly record struct McpPageSlice(AppSettings Settings, McpScanResult? McpInventory);
    private sealed record McpFeedback(
        bool IsSuccess,
        Func<string, string> ResolveTitle,
        Func<string, string> ResolveMessage,
        bool IsWarning = false);
    private sealed record CheckUpdatesOutcome(McpScanResult Scan, IReadOnlyDictionary<string, McpUpdateCheckResult> Updates);
    private sealed record UpdateServerRequest(McpInventoryItem Item, McpUpdateCheckResult Check, IReadOnlyList<McpTargetInstance> Targets);
    private sealed record ToggleRequest(McpInventoryItem Item, McpTargetInstance Target, bool Enabled);
    private sealed record SyncRequest(McpInventoryItem Item, McpTargetInstance DestinationTarget);
    private sealed record RemoveRequest(McpInventoryItem Item, IReadOnlyList<McpTargetInstance> Targets);
    private sealed record BulkMcpRequest(
        BulkTargetOperation Operation,
        IReadOnlyList<McpInventoryItem> Items,
        IReadOnlyList<McpTargetInstance> Targets);
    private sealed record BulkMcpSummary(
        BulkTargetOperation Operation,
        int SucceededBindings,
        int TargetCount,
        int SkippedCount,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings);
    private sealed record RemoveConfirmState(McpInventoryItem Item, string? PreselectedTargetId, int Sequence);
    private sealed record RemoveMcpDialogProps(
        RemoveConfirmState? State,
        IReadOnlyList<McpTargetInstance> AllTargets,
        bool IsBusy,
        Action<RemoveRequest> OnConfirm,
        Action OnClose,
        string? Language = null);
    private sealed record McpEditorState(McpInventoryItem? EditingItem, string? PreselectedTargetId, int Sequence);
    private sealed record KvRow(int RowId, string Key, string Value);
    private sealed record SaveEditorRequest(
        IReadOnlyList<McpTargetInstance> Targets,
        IReadOnlyList<McpServerDefinition> Definitions,
        bool IsEdit);
    private sealed record SaveEditorSummary(
        int SucceededCount,
        int TargetCount,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings,
        IReadOnlyList<string> ServerNames);

    private sealed record AddEditDialogProps(
        McpEditorState? EditorState,
        IReadOnlyList<McpTargetInstance> WritableTargets,
        bool IsBusy,
        Func<SaveEditorRequest, Task<SaveEditorSummary>> OnSubmitAsync,
        Action OnClose,
        string? Language = null);

    private static bool SameDefinition(McpServerDefinition a, McpServerDefinition b) =>
        ReferenceEquals(a, b) || (a with { Args = b.Args, Env = b.Env, Headers = b.Headers, ExtraProperties = b.ExtraProperties }) == b
        && a.Args.SequenceEqual(b.Args)
        && a.Env.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(b.Env.OrderBy(p => p.Key, StringComparer.Ordinal))
        && a.Headers.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(b.Headers.OrderBy(p => p.Key, StringComparer.Ordinal))
        && a.ExtraProperties.Count == b.ExtraProperties.Count
        && a.ExtraProperties.All(p => b.ExtraProperties.TryGetValue(p.Key, out var value)
            && System.Text.Json.JsonElement.DeepEquals(p.Value, value));

    private static bool SameServer(McpInventoryItem a, McpInventoryItem b) =>
        ReferenceEquals(a, b) || a.CanonicalId == b.CanonicalId && a.IsBuiltIn == b.IsBuiltIn
        && SameDefinition(a.PrimaryDefinition, b.PrimaryDefinition)
        && a.TargetStates.Count == b.TargetStates.Count
        && a.TargetStates.Keys.All(id => b.TargetStates.ContainsKey(id) && a.GetNativeKey(id) == b.GetNativeKey(id)
            && SameDefinition(a.GetDefinition(id), b.GetDefinition(id)));

    private readonly string? _versionCachePath;
    private readonly AppStore _store;
    private readonly IMcpScannerService _scanner;
    private readonly IMcpSyncService _sync;
    private readonly IMcpUpdateService _updateService;
    private readonly Action<string> _openConfigFile;
    private readonly bool _enableConfigWatcher;

    public McpPage() : this(null, null, null, null, null) { }

    public McpPage(
        AppStore? store,
        IMcpScannerService? scanner = null,
        IMcpSyncService? sync = null,
        Action<string>? openConfigFile = null,
        IMcpUpdateService? updateService = null,
        string? versionCachePath = null)
    {
        _versionCachePath = versionCachePath;
        _store = store ?? AppStore.Current;
        _enableConfigWatcher = scanner is null;
        _scanner = scanner ?? new McpScannerService();
        _sync = sync ?? new McpSyncService();
        _updateService = updateService ?? new McpUpdateService(_sync, enableNetwork: scanner is null);
        _openConfigFile = openConfigFile ?? DefaultOpenConfigFile;
    }

    private McpPageSlice ReadMcpSlice()
    {
        var s = _store.GetSnapshot();
        return new McpPageSlice(s.Settings, s.McpInventory);
    }

    public override Element Render()
    {
        var state = UseExternalStore(_store.Subscribe, ReadMcpSlice);
        var settings = state.Settings;
        string lang = settings.Language;
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);
        string LiveL(string key) => AppStrings.Get(_store.GetSnapshot().Settings.Language, key);
        string LiveLf(string key, params object?[] args) => AppStrings.Format(_store.GetSnapshot().Settings.Language, key, args);

        var (langSyncNonce, bumpLangSyncNonce) = UseReducer(0);
        var renderedLangRef = UseRef(lang);
        renderedLangRef.Current = lang;
        _ = langSyncNonce;

        UseEffect(() => _store.SubscribeNavigation(route =>
        {
            if (route == AppRoute.Mcp
                && !string.Equals(renderedLangRef.Current, _store.GetSnapshot().Settings.Language, StringComparison.Ordinal))
            {
                bumpLangSyncNonce(n => n + 1);
            }
        }), EmptyDeps);

        var (selectedServerId, setSelectedServerId) = UseState<string?>(null);
        var (copiedServerId, setCopiedServerId) = UseState<string?>(null);
        var (sortColumn, setSortColumn) = UseState("server");
        var (sortAscending, setSortAscending) = UseState(true);
        var window = UseWindow();
        bool initialTabular = WindowBreakpoints.Matches(window, 1320);

        // Persisted search and filters (explicit PersistedScope.Application)
        var (persistedSearch, setPersistedSearch) = UsePersisted("mcp.searchQuery", string.Empty, PersistedScope.Application);
        var (persistedTarget, setPersistedTarget) = UsePersisted("mcp.targetFilter", "All", PersistedScope.Application);
        var (persistedTransport, setPersistedTransport) = UsePersisted("mcp.transportFilter", "All", PersistedScope.Application);
        var (persistedStatus, setPersistedStatus) = UsePersisted("mcp.statusFilter", "All", PersistedScope.Application);

        string searchQuery = !string.IsNullOrEmpty(_store.SessionMcpSearchQuery) ? _store.SessionMcpSearchQuery : persistedSearch;
        string selectedTargetFilter = _store.SessionMcpTargetFilter != "All" ? _store.SessionMcpTargetFilter : persistedTarget;
        string selectedTransportFilter = _store.SessionMcpTransportFilter != "All" ? _store.SessionMcpTransportFilter : persistedTransport;
        string selectedStatusFilter = _store.SessionMcpStatusFilter != "All" ? _store.SessionMcpStatusFilter : persistedStatus;

        void setSearchQuery(string val) { _store.SessionMcpSearchQuery = val; setPersistedSearch(val); }
        void setSelectedTargetFilter(string val) { _store.SessionMcpTargetFilter = val; setPersistedTarget(val); }
        void setSelectedTransportFilter(string val) { _store.SessionMcpTransportFilter = val; setPersistedTransport(val); }
        void setSelectedStatusFilter(string val) { _store.SessionMcpStatusFilter = val; setPersistedStatus(val); }

        var searchQueryRef = UseRef(string.Empty);
        searchQueryRef.Current = searchQuery;
        var searchBoxRef = this.UseElementRef<Microsoft.UI.Xaml.Controls.AutoSuggestBox>();
        UseEffect(() =>
        {
            void FocusSearch() => searchBoxRef.Current?.Focus(FocusState.Programmatic);
            if (_store.ConsumePendingSearchFocus())
            {
                FocusSearch();
            }

            return _store.SubscribeSearchFocus(FocusSearch);
        }, EmptyDeps);

        UseEffect(() =>
        {
            void OpenServer(string canonicalId)
            {
                if (string.IsNullOrWhiteSpace(canonicalId)) return;
                setSearchQuery(string.Empty);
                setSelectedTargetFilter("All");
                setSelectedTransportFilter("All");
                setSelectedStatusFilter("All");
                setSelectedServerId(canonicalId);
            }

            if (_store.ConsumePendingMcpServerId() is { } pendingServer)
            {
                OpenServer(pendingServer);
            }

            return _store.SubscribeOpenMcpServer(OpenServer);
        }, EmptyDeps);

        var operationGate = UseMemo(() => new SemaphoreSlim(1, 1), []);
        var (scanNonce, bumpScanNonce) = UseReducer(0);
        var latest = UseRef<CheckUpdatesOutcome?>(null);
        var (snapshot, setSnapshot) = UseState<CheckUpdatesOutcome?>(null, threadSafe: true);
        var (scanProgress, setScanProgress) = UseState<ScanProgress?>(null, threadSafe: true);
        var (showDelayedRefreshBar, setShowDelayedRefreshBar) = UseState(false, threadSafe: true);
        var (busyText, setBusyText) = UseState<string?>(null, threadSafe: true);
        var (feedback, setInlineFeedback) = UseState<McpFeedback?>(null, threadSafe: true);
        void setFeedback(McpFeedback? next)
        {
            if (next is { IsSuccess: true, IsWarning: false })
            {
                setInlineFeedback(null);
                _store.ShowToast(
                    AppToastTone.Success,
                    next.ResolveTitle,
                    next.ResolveMessage,
                    automationId: "Mcp_FeedbackToast");
                return;
            }

            setInlineFeedback(next);
        }
        var (revealedSecretIds, setRevealedSecretIds) = UseState(EmptyIdSet, threadSafe: true);
        var (healthResults, setHealthResults) = UseState(EmptyHealthMap, threadSafe: true);
        var updateResults = snapshot?.Updates ?? EmptyUpdateMap;
        var (versionCache, setVersionCache) = UseState(UseMemo(() => new McpVersionCache(), EmptyDeps), threadSafe: true);
        var (updateCheckRevision, bumpUpdateCheckRevision) = UseReducer(0);
        var (editorState, setEditorState) = UseState<McpEditorState?>(null, threadSafe: true);
        var (removingState, setRemovingState) = UseState<RemoveConfirmState?>(null, threadSafe: true);
        var (isSelectMode, setIsSelectMode) = UseState(false);
        var (selectedServerIds, setSelectedServerIds) = UseState(EmptyIdSet);
        var selectedServerIdsRef = UseRef(selectedServerIds);
        selectedServerIdsRef.Current = selectedServerIds;
        var (bulkDialogState, setBulkDialogState) = UseState<BulkTargetActionDialogState?>(null, threadSafe: true);
        var editorSeqRef = UseRef(0);
        var removeSeqRef = UseRef(0);
        var bulkSeqRef = UseRef(0);
        var lastSelfMutationTickRef = UseRef(0L);

        string settingsDepsKey = BuildSettingsDependencyKey(settings);

        // Publish inventory and its checks together, before releasing the operation gate.
        // A delayed mutation callback must never put an older scan back on screen.
        void Publish(CheckUpdatesOutcome next)
        {
            latest.Current = next;
            setSnapshot(next);
        }

        UseEffect(() =>
        {
            _store.SetMcpUpdateResults(updateResults.Count == 0 ? null : updateResults);
            bumpUpdateCheckRevision(r => r + 1);
        }, updateResults);

        async Task RefreshVersionsAsync(IEnumerable<McpInventoryItem> items, CancellationToken ct,
            IReadOnlyDictionary<string, McpUpdateCheckResult>? checks = null)
        {
            if (!_enableConfigWatcher && _versionCachePath is null) return;
            var versions = await Task.Run(() =>
            {
                if (checks != null) McpVersionCache.Save(items, checks, _versionCachePath);
                return McpVersionCache.LoadForScan(items, _versionCachePath, ct);
            }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            setVersionCache(versions);
        }

        var scanResource = UseResource(
            fetcher: async ct =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    long lastReportTick = 0;
                    ScanStage lastStage = (ScanStage)(-1);
                    var progress = new Progress<ScanProgress>(p =>
                    {
                        long now = Environment.TickCount64;
                        if (p.Stage != lastStage || p.Percent >= 100 || now - lastReportTick >= 45)
                        {
                            lastReportTick = now;
                            lastStage = p.Stage;
                            setScanProgress(p);
                            _store.SetMcpScanProgress(p);
                        }
                    });

                    var res = await Task.Run(() => _scanner.ScanAsync(settings, progress, ct), ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    await RefreshVersionsAsync(res.Items, ct).ConfigureAwait(false);
                    var retained = new Dictionary<string, McpUpdateCheckResult>(StringComparer.OrdinalIgnoreCase);
                    if (latest.Current is { Updates.Count: > 0 } previous)
                    {
                        var oldItems = previous.Scan.Items.ToDictionary(i => i.CanonicalId, StringComparer.OrdinalIgnoreCase);
                        foreach (var item in res.Items)
                            if (previous.Updates.TryGetValue(item.CanonicalId, out var check)
                                && oldItems.TryGetValue(item.CanonicalId, out var old) && SameServer(old, item))
                                retained[item.CanonicalId] = check;
                    }
                    Publish(new(res, retained.Count == 0 ? EmptyUpdateMap : retained));
                    return res;
                }
                finally
                {
                    setScanProgress(null);
                    _store.SetMcpScanProgress(null);
                    operationGate.Release();
                }
            },
            deps: [settingsDepsKey, scanNonce],
            options: new ResourceOptions(RefetchOnMount: true));

        McpScanResult? resourceScanResult = scanResource switch
        {
            AsyncValue<McpScanResult>.Data d => d.Value,
            AsyncValue<McpScanResult>.Reloading r => r.Previous,
            _ => null
        };
        McpScanResult? scanResult = snapshot?.Scan ?? resourceScanResult ?? state.McpInventory;

        bool isScanning = scanResource is AsyncValue<McpScanResult>.Loading
            or AsyncValue<McpScanResult>.Reloading;
        bool hasScanResult = scanResult is not null;

        // Delay SWR refresh bar by 250ms so sub-250ms background cache revalidations never flicker.
        UseEffect(() =>
        {
            if (!isScanning || !hasScanResult)
            {
                setShowDelayedRefreshBar(false);
                return static () => { };
            }

            var cts = new CancellationTokenSource();
            _ = Task.Delay(250, cts.Token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                {
                    setShowDelayedRefreshBar(true);
                }
            }, TaskScheduler.Default);

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, isScanning, hasScanResult);

        // Share live MCP inventory and scanning state across AppShell and TrayQuickFlyout
        UseEffect(() =>
        {
            if (scanResult is not null)
            {
                _store.SetMcpInventory(scanResult);
            }
        }, scanResult);

        UseEffect(() =>
        {
            _store.SetIsScanning(isScanning);
            return () => _store.SetIsScanning(false);
        }, isScanning);

        // Subscribe to JumpList / CLI --rescan / TitleBar Rescan / Tray Rescan
        var checkUpdatesActionRef = UseRef<Action>(() => { });
        // Subscribe to global Rescan / Check updates triggers (Ctrl+R, Tray, Notification Bell)
        UseEffect(() => _store.SubscribeRescan(() => checkUpdatesActionRef.Current()), EmptyDeps);

        // Close open modal dialogs when navigating away from MCP Servers (page stays cached by NavigationHost)
        UseEffect(() => _store.SubscribeNavigation(route =>
        {
            if (route != AppRoute.Mcp)
            {
                setEditorState(null);
                setRemovingState(null);
                setBulkDialogState(null);
            }
        }), EmptyDeps);

        // Debounced FileSystemWatcher refresh on live non-test runs
        var watcherRef = UseRef<McpConfigWatcher?>(null);
        UseEffect(() =>
        {
            if (!_enableConfigWatcher)
            {
                return static () => { };
            }

            var watcher = new McpConfigWatcher();
            watcher.ConfigsChanged += (_, _) =>
            {
                if (Environment.TickCount64 - lastSelfMutationTickRef.Current < 600)
                {
                    return;
                }

                MarshalToUi(() => bumpScanNonce(n => n + 1));
            };
            watcherRef.Current = watcher;

            return () =>
            {
                watcherRef.Current = null;
                watcher.Dispose();
            };
        }, EmptyDeps);

        UseEffect(() =>
        {
            if (_enableConfigWatcher && watcherRef.Current is { } watcher && scanResult?.Targets is { } currentTargets)
            {
                watcher.UpdateWatchedTargets(currentTargets);
            }
        }, scanResult?.Targets);

        var toggleMutation = UseMutation<ToggleRequest, McpMutationResult>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    string nativeKey = req.Item.GetNativeKey(req.Target.TargetId);
                    return await _sync.SetEnabledAsync(req.Target, nativeKey, req.Enabled, ct).ConfigureAwait(false);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<ToggleRequest, McpMutationResult>(
                OnOptimistic: req => setBusyText(LiveLf("Mcp.SyncingBusy", req.Item.DisplayName, req.Target.DisplayName)),
                OnSuccess: (res, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(new McpFeedback(
                        res.Success,
                        l => res.Success
                            ? (req.Enabled ? AppStrings.Get(l, "Common.Enabled") : AppStrings.Get(l, "Common.Disabled"))
                            : AppStrings.Get(l, "Mcp.ToggleFailedTitle"),
                        l =>
                        {
                            string fallbackMsg = res.Success
                                ? (req.Enabled ? AppStrings.Get(l, "Common.Enabled") : AppStrings.Get(l, "Common.Disabled")) + $": '{req.Item.DisplayName}' ({req.Target.DisplayName})."
                                : AppStrings.Get(l, "Mcp.ToggleFailedTitle");
                            return BuildResultMessage(res.Message ?? fallbackMsg, res.Warnings);
                        },
                        IsWarning: res.Success && res.Warnings.Count > 0));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(
                        false,
                        l => AppStrings.Get(l, "Mcp.ToggleFailedTitle"),
                        _ => $"'{req.Item.DisplayName}': {ex.Message}"));
                }));

        var syncMutation = UseMutation<SyncRequest, McpMutationResult>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    string? destNativeKey = req.Item.DefinitionsByTarget.ContainsKey(req.DestinationTarget.TargetId)
                        ? req.Item.GetNativeKey(req.DestinationTarget.TargetId)
                        : req.Item.PrimaryDefinition.Id;
                    return await _sync.SyncToTargetAsync(
                        req.Item.PrimaryDefinition,
                        req.DestinationTarget,
                        destNativeKey,
                        ct).ConfigureAwait(false);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<SyncRequest, McpMutationResult>(
                OnOptimistic: req => setBusyText(LiveLf("Mcp.SyncingBusy", req.Item.DisplayName, req.DestinationTarget.DisplayName)),
                OnSuccess: (res, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(new McpFeedback(
                        res.Success,
                        l => res.Success ? AppStrings.Get(l, "Mcp.SyncedTitle") : AppStrings.Get(l, "Mcp.SyncFailedTitle"),
                        l => BuildResultMessage(
                            res.Message ?? AppStrings.Format(l, "Mcp.SyncedBody", req.Item.DisplayName, req.DestinationTarget.DisplayName),
                            res.Warnings),
                        IsWarning: res.Success && res.Warnings.Count > 0));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(
                        false,
                        l => AppStrings.Get(l, "Mcp.SyncFailedTitle"),
                        _ => $"'{req.Item.DisplayName}': {ex.Message}"));
                }));

        var removeMutation = UseMutation<RemoveRequest, (int RemovedCount, int AttemptedCount, string? Error)>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var targetsToRemove = req.Targets
                        .Where(t => !t.IsReadOnly
                            && req.Item.GetState(t.TargetId) != McpTargetEntryState.NotInstalled
                            && !McpSafetyGuard.IsReadOnlyBuiltInServer(t, req.Item.GetNativeKey(t.TargetId), req.Item.GetDefinition(t.TargetId)))
                        .ToList();

                    int removed = 0;
                    var errors = new List<string>();
                    foreach (var target in targetsToRemove)
                    {
                        string nativeKey = req.Item.GetNativeKey(target.TargetId);
                        var res = await _sync.RemoveServerAsync(target, nativeKey, ct).ConfigureAwait(false);
                        if (res.Success)
                        {
                            removed++;
                        }
                        else if (!string.IsNullOrWhiteSpace(res.Message))
                        {
                            errors.Add(res.Message);
                        }
                    }

                    return (removed, targetsToRemove.Count, errors.Count > 0 ? string.Join(" ", errors) : null);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<RemoveRequest, (int RemovedCount, int AttemptedCount, string? Error)>(
                OnOptimistic: req => setBusyText(LiveLf("Mcp.RemovingBusy", req.Item.DisplayName)),
                OnSuccess: (res, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    if (res.RemovedCount > 0)
                    {
                        setFeedback(new McpFeedback(
                            true,
                            l => AppStrings.Get(l, "Mcp.RemovedTitle"),
                            l =>
                            {
                                string scopeLabel = req.Targets.Count == 1
                                    ? req.Targets[0].DisplayName
                                    : AppStrings.Format(l, "Mcp.TargetCountScope", res.RemovedCount);
                                return AppStrings.Format(l, "Mcp.RemovedBody", req.Item.DisplayName, scopeLabel);
                            }));
                    }
                    else
                    {
                        setFeedback(new McpFeedback(
                            false,
                            l => AppStrings.Get(l, "Mcp.RemoveSkippedTitle"),
                            l => res.Error ?? AppStrings.Format(l, "Mcp.RemoveSkippedBody", req.Item.DisplayName)));
                    }
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(
                        false,
                        l => AppStrings.Get(l, "Mcp.RemoveFailedTitle"),
                        _ => $"'{req.Item.DisplayName}': {ex.Message}"));
                }));

        var healthCheckMutation = UseMutation<McpInventoryItem, McpHealthCheckResult>(
            mutator: async (item, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await _sync.CheckHealthAsync(item.PrimaryDefinition, ct).ConfigureAwait(false);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<McpInventoryItem, McpHealthCheckResult>(
                OnOptimistic: item => setBusyText(LiveLf("Mcp.HealthCheckingBusy", item.DisplayName)),
                OnSuccess: (res, item) =>
                {
                    setBusyText(null);
                    var next = new Dictionary<string, McpHealthCheckResult>(healthResults, StringComparer.OrdinalIgnoreCase)
                    {
                        [item.CanonicalId] = res
                    };
                    setHealthResults(next);
                    string msg = string.IsNullOrWhiteSpace(res.Detail)
                        ? res.Summary
                        : $"{res.Summary} — {res.Detail}";
                    setFeedback(new McpFeedback(
                        res.IsHealthy,
                        l => res.IsHealthy
                            ? AppStrings.Format(l, "Mcp.HealthPassedTitle", item.DisplayName)
                            : AppStrings.Format(l, "Mcp.HealthFailedTitle", item.DisplayName),
                        _ => msg));
                },
                OnError: (ex, item) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(
                        false,
                        l => AppStrings.Format(l, "Mcp.HealthErrorTitle", item.DisplayName),
                        _ => ex.Message));
                }));

        var saveEditorMutation = UseMutation<SaveEditorRequest, SaveEditorSummary>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int succeeded = 0;
                    var errors = new List<string>();
                    var warnings = new List<string>();
                    var names = new List<string>();

                    foreach (var def in req.Definitions)
                    {
                        names.Add(def.Id);
                        foreach (var target in req.Targets)
                        {
                            try
                            {
                                var res = await _sync.UpsertServerAsync(target, def.Id, def, ct).ConfigureAwait(false);
                                if (res.Success)
                                {
                                    succeeded++;
                                }
                                else if (!string.IsNullOrWhiteSpace(res.Message))
                                {
                                    errors.Add($"{target.DisplayName}/{def.Id}: {res.Message}");
                                }

                                foreach (string w in res.Warnings)
                                {
                                    if (!warnings.Contains(w, StringComparer.Ordinal))
                                    {
                                        warnings.Add(w);
                                    }
                                }
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                errors.Add($"{target.DisplayName}/{def.Id}: {ex.Message}");
                            }
                        }
                    }

                    return new SaveEditorSummary(succeeded, req.Targets.Count, errors, warnings, names);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<SaveEditorRequest, SaveEditorSummary>(
                OnOptimistic: req => setBusyText(req.IsEdit
                    ? LiveL("Mcp.SavingBusy")
                    : LiveLf("Mcp.InstallingManyBusy", req.Definitions.Count)),
                OnSuccess: (summary, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    if (summary.Errors.Count == 0 && summary.SucceededCount > 0)
                    {
                        string joinedServers = string.Join(", ", summary.ServerNames.Distinct(StringComparer.OrdinalIgnoreCase));
                        setFeedback(new McpFeedback(
                            true,
                            l => req.IsEdit ? AppStrings.Get(l, "Mcp.SavedUpdatedTitle") : AppStrings.Get(l, "Mcp.SavedInstalledTitle"),
                            l => BuildResultMessage(
                                AppStrings.Format(l, "Mcp.SavedBody", joinedServers, summary.TargetCount),
                                summary.Warnings),
                            IsWarning: summary.Warnings.Count > 0));
                    }
                    else
                    {
                        setFeedback(new McpFeedback(
                            false,
                            l => AppStrings.Get(l, "Mcp.SaveErrorsTitle"),
                            _ => string.Join(" ", summary.Errors)));
                    }
                },
                OnError: (ex, _) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Get(l, "Mcp.SaveFailedTitle"), _ => ex.Message));
                }));

        var checkUpdatesMutation = UseMutation<AppSettings, CheckUpdatesOutcome>(
            mutator: async (currentSettings, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    _store.SetIsScanning(true);
                    McpScanResult scanned = await Task.Run(() => _scanner.ScanAsync(currentSettings, ct), ct)
                        .ConfigureAwait(false);
                    IReadOnlyDictionary<string, McpUpdateCheckResult> updates = await _updateService
                        .CheckUpdatesAsync(scanned.Items, ct)
                        .ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    await RefreshVersionsAsync(scanned.Items, ct, updates).ConfigureAwait(false);
                    var outcome = new CheckUpdatesOutcome(scanned, updates);
                    Publish(outcome);
                    return outcome;
                }
                finally
                {
                    _store.SetIsScanning(false);
                    operationGate.Release();
                }
            },
            options: new MutationOptions<AppSettings, CheckUpdatesOutcome>(
                OnOptimistic: _ => setBusyText(LiveL("Mcp.CheckingUpdatesBusy")),
                OnSuccess: (outcome, _) =>
                {
                    setBusyText(null);
                    if (!ReferenceEquals(latest.Current, outcome)) return;

                    int pkgCount = outcome.Updates.Values.Count(u => u.Ecosystem != McpPackageEcosystem.None);
                    int updatesAvailable = outcome.Updates.Values.Count(u => u.Status == McpUpdateStatus.UpdateAvailable);
                    int issueCount = outcome.Updates.Values.Count(u => u.Status == McpUpdateStatus.Error);
                    int skippedCount = Math.Max(0, outcome.Scan.TotalServers - pkgCount);

                    setFeedback(new McpFeedback(
                        true,
                        l => updatesAvailable > 0
                            ? AppStrings.Format(l, "Mcp.CheckSummary.UpdatesReadyTitle", updatesAvailable)
                            : AppStrings.Get(l, "Mcp.CheckSummary.CompleteTitle"),
                        l =>
                        {
                            if (pkgCount == 0)
                            {
                                return AppStrings.Get(l, "Mcp.CheckSummary.NoManagedPackages");
                            }

                            var parts = new List<string>
                            {
                                AppStrings.Format(l, "Mcp.CheckSummary.RegistryPart", pkgCount, updatesAvailable)
                            };
                            if (skippedCount > 0)
                            {
                                parts.Add(AppStrings.Format(l, "Mcp.CheckSummary.SkippedPart", skippedCount));
                            }
                            if (issueCount > 0)
                            {
                                parts.Add(AppStrings.Format(l, "Mcp.CheckSummary.IssuePart", issueCount));
                            }
                            return string.Join(" · ", parts) + ".";
                        },
                        IsWarning: updatesAvailable > 0 || issueCount > 0));
                },
                OnError: (ex, _) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Get(l, "Mcp.CheckFailedTitle"), _ => ex.Message));
                }));

        bool IsCurrent(UpdateServerRequest request) => latest.Current is { } current
            && current.Updates.GetValueOrDefault(request.Item.CanonicalId) == request.Check
            && current.Scan.Items.Any(i => SameServer(i, request.Item));

        var updateServerMutation = UseMutation<UpdateServerRequest, SaveEditorSummary>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int succeeded = 0;
                    var errors = new List<string>();
                    var warnings = new List<string>();
                    if (!IsCurrent(req)) return new SaveEditorSummary(0, req.Targets.Count, errors, warnings, new[] { req.Item.DisplayName });
                    foreach (McpTargetInstance target in req.Targets)
                    {
                        string nativeKey = req.Item.GetNativeKey(target.TargetId);
                        McpServerDefinition baseDef = req.Item.GetDefinition(target.TargetId);
                        McpServerDefinition? nextDef = _updateService.BuildUpdatedDefinition(baseDef, req.Check)
                            ?? _updateService.BuildUpdatedDefinition(req.Item.PrimaryDefinition, req.Check);
                        if (nextDef is null)
                        {
                            continue;
                        }

                        var res = await _sync.UpsertServerAsync(target, nativeKey, nextDef, ct).ConfigureAwait(false);
                        if (res.Success)
                        {
                            succeeded++;
                        }
                        else if (!string.IsNullOrWhiteSpace(res.Message))
                        {
                            errors.Add($"{target.DisplayName}: {res.Message}");
                        }
                        foreach (string w in res.Warnings)
                        {
                            if (!warnings.Contains(w, StringComparer.Ordinal))
                            {
                                warnings.Add(w);
                            }
                        }
                    }

                    return new SaveEditorSummary(succeeded, req.Targets.Count, errors, warnings, (string[])[req.Item.DisplayName]);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<UpdateServerRequest, SaveEditorSummary>(
                OnOptimistic: req => setBusyText(LiveLf("Mcp.UpdatingOneBusy", req.Item.DisplayName, req.Check.LatestVersion)),
                OnSuccess: (summary, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    if (summary.Errors.Count == 0 && summary.SucceededCount > 0)
                    {
                        setFeedback(new McpFeedback(
                            true,
                            l => AppStrings.Format(l, "Mcp.UpdatedOneTitle", req.Item.DisplayName),
                            l => BuildResultMessage(
                                AppStrings.Format(l, "Mcp.UpdatedOneBody", req.Item.DisplayName, req.Check.LatestVersion, summary.SucceededCount),
                                summary.Warnings),
                            IsWarning: summary.Warnings.Count > 0));
                    }
                    else
                    {
                        setFeedback(new McpFeedback(
                            false,
                            l => AppStrings.Format(l, "Mcp.UpdateOneFailedTitle", req.Item.DisplayName),
                            l => summary.Errors.Count > 0 ? string.Join(" ", summary.Errors) : AppStrings.Get(l, "Mcp.NoWritableUpdated")));
                    }
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Format(l, "Mcp.UpdateOneFailedTitle", req.Item.DisplayName), _ => ex.Message));
                }));

        var pinServerMutation = UseMutation<UpdateServerRequest, SaveEditorSummary>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int succeeded = 0;
                    var errors = new List<string>();
                    var warnings = new List<string>();
                    if (!IsCurrent(req)) return new SaveEditorSummary(0, req.Targets.Count, errors, warnings, new[] { req.Item.DisplayName });
                    foreach (McpTargetInstance target in req.Targets)
                    {
                        string nativeKey = req.Item.GetNativeKey(target.TargetId);
                        McpServerDefinition baseDef = req.Item.GetDefinition(target.TargetId);
                        McpServerDefinition? nextDef = _updateService.BuildPinnedDefinition(baseDef, req.Check)
                            ?? _updateService.BuildPinnedDefinition(req.Item.PrimaryDefinition, req.Check);
                        if (nextDef is null)
                        {
                            continue;
                        }

                        var res = await _sync.UpsertServerAsync(target, nativeKey, nextDef, ct).ConfigureAwait(false);
                        if (res.Success)
                        {
                            succeeded++;
                        }
                        else if (!string.IsNullOrWhiteSpace(res.Message))
                        {
                            errors.Add($"{target.DisplayName}: {res.Message}");
                        }
                        foreach (string w in res.Warnings)
                        {
                            if (!warnings.Contains(w, StringComparer.Ordinal))
                            {
                                warnings.Add(w);
                            }
                        }
                    }

                    return new SaveEditorSummary(succeeded, req.Targets.Count, errors, warnings, (string[])[req.Item.DisplayName]);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<UpdateServerRequest, SaveEditorSummary>(
                OnOptimistic: req => setBusyText(LiveLf("Mcp.Pin.Busy", req.Item.DisplayName, req.Check.LatestVersion)),
                OnSuccess: (summary, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    if (summary.Errors.Count == 0 && summary.SucceededCount > 0)
                    {
                        setFeedback(new McpFeedback(
                            true,
                            l => AppStrings.Format(l, "Mcp.Pin.SuccessTitle", req.Item.DisplayName),
                            l => BuildResultMessage(
                                AppStrings.Format(l, "Mcp.Pin.SuccessBody", req.Item.DisplayName, req.Check.LatestVersion, summary.SucceededCount),
                                summary.Warnings),
                            IsWarning: summary.Warnings.Count > 0));
                    }
                    else
                    {
                        setFeedback(new McpFeedback(
                            false,
                            l => AppStrings.Format(l, "Mcp.Pin.FailedTitle", req.Item.DisplayName),
                            l => summary.Errors.Count > 0 ? string.Join(" ", summary.Errors) : AppStrings.Get(l, "Mcp.Pin.NoneUpdated")));
                    }
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Format(l, "Mcp.Pin.FailedTitle", req.Item.DisplayName), _ => ex.Message));
                }));

        var recheckSingleMutation = UseMutation<McpInventoryItem, McpUpdateCheckResult>(
            mutator: async (item, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var result = await _updateService.CheckSingleServerAsync(item, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (latest.Current is { } current && current.Scan.Items.Any(i => SameServer(i, item)))
                    {
                        var checks = new Dictionary<string, McpUpdateCheckResult>(current.Updates, StringComparer.OrdinalIgnoreCase)
                        {
                            [item.CanonicalId] = result
                        };
                        await RefreshVersionsAsync(current.Scan.Items, ct, checks).ConfigureAwait(false);
                        Publish(current with { Updates = checks });
                    }
                    return result;
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<McpInventoryItem, McpUpdateCheckResult>(
                OnOptimistic: item => setBusyText(LiveLf("Mcp.Recheck.Busy", item.DisplayName)),
                OnSuccess: (res, item) =>
                {
                    setBusyText(null);
                    if (latest.Current?.Updates.GetValueOrDefault(item.CanonicalId) != res) return;
                    bool isIssue = res.Status == McpUpdateStatus.Error;
                    setFeedback(new McpFeedback(
                        !isIssue,
                        _ => $"{item.DisplayName}: {res.Summary}",
                        _ => res.Detail ?? res.Summary,
                        IsWarning: res.Status == McpUpdateStatus.UpdateAvailable));
                },
                OnError: (ex, item) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Format(l, "Mcp.Recheck.FailedTitle", item.DisplayName), _ => ex.Message));
                }));

        var updateAllMcpMutation = UseMutation<IReadOnlyList<UpdateServerRequest>, (int UpdatedServers, int UpdatedBindings, List<string> Errors, List<string> Warnings)>(
            mutator: async (requests, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int updatedServers = 0;
                    int updatedBindings = 0;
                    var errors = new List<string>();
                    var warnings = new List<string>();

                    foreach (UpdateServerRequest req in requests)
                    {
                        if (!IsCurrent(req)) continue;
                        int serverTargets = 0;
                        foreach (McpTargetInstance target in req.Targets)
                        {
                            string nativeKey = req.Item.GetNativeKey(target.TargetId);
                            McpServerDefinition baseDef = req.Item.GetDefinition(target.TargetId);
                            McpServerDefinition? nextDef = _updateService.BuildUpdatedDefinition(baseDef, req.Check)
                                ?? _updateService.BuildUpdatedDefinition(req.Item.PrimaryDefinition, req.Check);
                            if (nextDef is null) continue;

                            var res = await _sync.UpsertServerAsync(target, nativeKey, nextDef, ct).ConfigureAwait(false);
                            if (res.Success)
                            {
                                serverTargets++;
                                updatedBindings++;
                            }
                            else if (!string.IsNullOrWhiteSpace(res.Message))
                            {
                                errors.Add($"{req.Item.DisplayName}/{target.DisplayName}: {res.Message}");
                            }
                            foreach (string w in res.Warnings)
                            {
                                if (!warnings.Contains(w, StringComparer.Ordinal)) warnings.Add(w);
                            }
                        }

                        if (serverTargets > 0) updatedServers++;
                    }

                    return (updatedServers, updatedBindings, errors, warnings);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<IReadOnlyList<UpdateServerRequest>, (int UpdatedServers, int UpdatedBindings, List<string> Errors, List<string> Warnings)>(
                OnOptimistic: reqs => setBusyText(LiveLf("Mcp.UpdateAll.Busy", reqs.Count)),
                OnSuccess: (res, reqs) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);

                    setFeedback(new McpFeedback(
                        res.Errors.Count == 0 && res.UpdatedServers > 0,
                        l => res.Errors.Count == 0 ? AppStrings.Get(l, "Mcp.UpdateAll.DoneTitle") : AppStrings.Get(l, "Mcp.UpdateAll.PartialTitle"),
                        l => res.Errors.Count > 0
                            ? string.Join(" ", res.Errors.Take(3))
                            : BuildResultMessage(AppStrings.Format(l, "Mcp.UpdateAll.DoneBody", res.UpdatedServers, res.UpdatedBindings), res.Warnings),
                        IsWarning: res.Warnings.Count > 0 || res.Errors.Count > 0));
                },
                OnError: (ex, _) =>
                {
                    setBusyText(null);
                    setFeedback(new McpFeedback(false, l => AppStrings.Get(l, "Mcp.UpdateAll.FailedTitle"), _ => ex.Message));
                }));

        var bulkMcpMutation = UseMutation<BulkMcpRequest, BulkMcpSummary>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int succeeded = 0;
                    int skipped = 0;
                    var errors = new List<string>();
                    var warnings = new List<string>();

                    foreach (McpInventoryItem item in req.Items)
                    {
                        if (req.Operation != BulkTargetOperation.Delete && item.IsBuiltIn)
                        {
                            skipped++;
                            continue;
                        }

                        foreach (McpTargetInstance target in req.Targets)
                        {
                            McpTargetEntryState entryState = item.GetState(target.TargetId);
                            if (req.Operation == BulkTargetOperation.InstallTo)
                            {
                                if (target.IsReadOnly || entryState != McpTargetEntryState.NotInstalled)
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    McpMutationResult res = await _sync
                                        .SyncToTargetAsync(item.PrimaryDefinition, target, item.PrimaryDefinition.Id, ct)
                                        .ConfigureAwait(false);
                                    if (res.Success) succeeded++;
                                    else if (!string.IsNullOrWhiteSpace(res.Message)) errors.Add($"{item.DisplayName}/{target.DisplayName}: {res.Message}");
                                    foreach (string w in res.Warnings)
                                    {
                                        if (!warnings.Contains(w, StringComparer.Ordinal)) warnings.Add(w);
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{item.DisplayName}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                            else if (req.Operation == BulkTargetOperation.Sync)
                            {
                                string destKey = item.DefinitionsByTarget.ContainsKey(target.TargetId)
                                    ? item.GetNativeKey(target.TargetId)
                                    : item.PrimaryDefinition.Id;
                                bool locked = target.IsReadOnly
                                    || entryState == McpTargetEntryState.ReadOnlyBuiltIn
                                    || (entryState != McpTargetEntryState.NotInstalled
                                        && McpSafetyGuard.IsReadOnlyBuiltInServer(target, destKey, item.GetDefinition(target.TargetId)));
                                if (locked)
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    McpMutationResult res = await _sync
                                        .SyncToTargetAsync(item.PrimaryDefinition, target, destKey, ct)
                                        .ConfigureAwait(false);
                                    if (res.Success) succeeded++;
                                    else if (!string.IsNullOrWhiteSpace(res.Message)) errors.Add($"{item.DisplayName}/{target.DisplayName}: {res.Message}");
                                    foreach (string w in res.Warnings)
                                    {
                                        if (!warnings.Contains(w, StringComparer.Ordinal)) warnings.Add(w);
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{item.DisplayName}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                            else
                            {
                                string nativeKey = item.GetNativeKey(target.TargetId);
                                bool removable = !target.IsReadOnly
                                    && entryState != McpTargetEntryState.NotInstalled
                                    && entryState != McpTargetEntryState.ReadOnlyBuiltIn
                                    && !McpSafetyGuard.IsReadOnlyBuiltInServer(target, nativeKey, item.GetDefinition(target.TargetId));
                                if (!removable)
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    McpMutationResult res = await _sync
                                        .RemoveServerAsync(target, nativeKey, ct)
                                        .ConfigureAwait(false);
                                    if (res.Success) succeeded++;
                                    else if (!string.IsNullOrWhiteSpace(res.Message)) errors.Add($"{item.DisplayName}/{target.DisplayName}: {res.Message}");
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{item.DisplayName}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                        }
                    }

                    return new BulkMcpSummary(req.Operation, succeeded, req.Targets.Count, skipped, errors, warnings);
                }
                finally
                {
                    lastSelfMutationTickRef.Current = Environment.TickCount64;
                    operationGate.Release();
                }
            },
            options: new MutationOptions<BulkMcpRequest, BulkMcpSummary>(
                OnOptimistic: req =>
                {
                    string key = req.Operation switch
                    {
                        BulkTargetOperation.InstallTo => "Bulk.Mcp.Install.Busy",
                        BulkTargetOperation.Sync => "Bulk.Mcp.Sync.Busy",
                        _ => "Bulk.Mcp.Delete.Busy"
                    };
                    setBusyText(LiveLf(key, req.Items.Count, req.Targets.Count));
                },
                OnSuccess: (summary, _) =>
                {
                    setBusyText(null);
                    setBulkDialogState(null);
                    bumpScanNonce(n => n + 1);
                    if (summary.SucceededBindings > 0)
                    {
                        setIsSelectMode(false);
                        setSelectedServerIds(EmptyIdSet);
                    }

                    string opPrefix = summary.Operation switch
                    {
                        BulkTargetOperation.InstallTo => "Bulk.Mcp.Install",
                        BulkTargetOperation.Sync => "Bulk.Mcp.Sync",
                        _ => "Bulk.Mcp.Delete"
                    };

                    if (summary.SucceededBindings == 0 && summary.Errors.Count == 0)
                    {
                        setFeedback(new McpFeedback(
                            false,
                            l => AppStrings.Get(l, "Bulk.NoChangesTitle"),
                            l => AppStrings.Get(l, "Bulk.NoChangesBody")));
                        return;
                    }

                    bool isSuccess = summary.Errors.Count == 0 || summary.SucceededBindings > 0;
                    setFeedback(new McpFeedback(
                        isSuccess,
                        l => AppStrings.Get(l, $"{opPrefix}.DoneTitle"),
                        l =>
                        {
                            string baseMsg = summary.Operation == BulkTargetOperation.InstallTo
                                ? AppStrings.Format(l, $"{opPrefix}.DoneBody", summary.SucceededBindings, summary.TargetCount, summary.SkippedCount)
                                : AppStrings.Format(l, $"{opPrefix}.DoneBody", summary.SucceededBindings, summary.TargetCount);
                            if (summary.Errors.Count > 0)
                            {
                                baseMsg += AppStrings.Format(l, "Bulk.PartialErrorSuffix", summary.Errors.Count, string.Join(" ", summary.Errors.Take(2)));
                            }
                            return BuildResultMessage(baseMsg, summary.Warnings);
                        },
                        IsWarning: summary.Warnings.Count > 0 || summary.Errors.Count > 0));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setBulkDialogState(null);
                    setFeedback(new McpFeedback(
                        false,
                        l => AppStrings.Get(l, req.Operation == BulkTargetOperation.Delete ? "Mcp.RemoveFailedTitle" : "Mcp.SyncFailedTitle"),
                        _ => ex.Message));
                }));

        bool isMutating = toggleMutation.IsPending
            || syncMutation.IsPending
            || removeMutation.IsPending
            || bulkMcpMutation.IsPending
            || healthCheckMutation.IsPending
            || checkUpdatesMutation.IsPending
            || updateServerMutation.IsPending
            || pinServerMutation.IsPending
            || recheckSingleMutation.IsPending
            || updateAllMcpMutation.IsPending
            || saveEditorMutation.IsPending;
        bool isBusy = isMutating || isScanning;

        void TriggerToggle(McpInventoryItem item, McpTargetInstance target, bool enabled)
        {
            if (isBusy) return;
            _ = toggleMutation.RunAsync(new ToggleRequest(item, target, enabled));
        }

        void TriggerSync(McpInventoryItem item, McpTargetInstance destination)
        {
            if (isBusy) return;
            _ = syncMutation.RunAsync(new SyncRequest(item, destination));
        }

        void TriggerHealthCheck(McpInventoryItem item)
        {
            if (isBusy) return;
            _ = healthCheckMutation.RunAsync(item);
        }

        void TriggerUpdateServer(McpInventoryItem item, McpUpdateCheckResult checkResult, IReadOnlyList<McpTargetInstance> writableInstalled)
        {
            if (isBusy || writableInstalled.Count == 0) return;
            _ = updateServerMutation.RunAsync(new UpdateServerRequest(item, checkResult, writableInstalled));
        }

        void TriggerPinServer(McpInventoryItem item, McpUpdateCheckResult checkResult, IReadOnlyList<McpTargetInstance> writableInstalled)
        {
            if (isBusy || writableInstalled.Count == 0) return;
            _ = pinServerMutation.RunAsync(new UpdateServerRequest(item, checkResult, writableInstalled));
        }

        void TriggerRecheckSingle(McpInventoryItem item)
        {
            if (isBusy) return;
            _ = recheckSingleMutation.RunAsync(item);
        }

        void OpenAddDialog(string? preselectedTargetId = null)
        {
            int seq = ++editorSeqRef.Current;
            setEditorState(new McpEditorState(EditingItem: null, PreselectedTargetId: preselectedTargetId, Sequence: seq));
        }

        void OpenEditDialog(McpInventoryItem item)
        {
            int seq = ++editorSeqRef.Current;
            setEditorState(new McpEditorState(EditingItem: item, PreselectedTargetId: null, Sequence: seq));
        }

        void OpenRemoveDialog(McpInventoryItem item, string? preselectedTargetId = null)
        {
            int seq = ++removeSeqRef.Current;
            setRemovingState(new RemoveConfirmState(item, PreselectedTargetId: preselectedTargetId, Sequence: seq));
        }

        void ToggleRevealSecrets(string canonicalId)
        {
            var next = new HashSet<string>(revealedSecretIds, StringComparer.OrdinalIgnoreCase);
            if (!next.Add(canonicalId))
            {
                next.Remove(canonicalId);
            }
            setRevealedSecretIds(next);
        }

        var allItems = scanResult?.Items ?? (IReadOnlyList<McpInventoryItem>)[];
        var allTargets = scanResult?.Targets ?? (IReadOnlyList<McpTargetInstance>)[];
        var targetsById = allTargets.ToDictionary(t => t.TargetId, StringComparer.OrdinalIgnoreCase);
        var writableTargets = allTargets.Where(t => !t.IsReadOnly).ToList();

        // Dynamic target filter options
        var targetFilterItems = new List<(string Key, string Label)> { ("All", L("Mcp.Filter.AllTargets")) };
        foreach (McpTargetInstance target in allTargets)
        {
            if (target.IsReadOnly && !settings.ShowBuiltInMcps)
            {
                continue;
            }
            targetFilterItems.Add((target.TargetId, target.DisplayName));
        }
        int targetFilterIndex = Math.Max(0, targetFilterItems.FindIndex(t =>
            string.Equals(t.Key, selectedTargetFilter, StringComparison.OrdinalIgnoreCase)));

        (string Key, string Label)[] transportFilterItems =
        [
            ("All", L("Mcp.Filter.AllTransports")),
            (nameof(McpTransportKind.Stdio), "Stdio"),
            (nameof(McpTransportKind.StreamableHttp), "Streamable HTTP"),
            (nameof(McpTransportKind.Sse), "SSE")
        ];
        int transportFilterIndex = Math.Max(0, Array.FindIndex(transportFilterItems, t =>
            string.Equals(t.Key, selectedTransportFilter, StringComparison.OrdinalIgnoreCase)));

        (string Key, string Label)[] statusFilterItems =
        [
            ("All", L("Mcp.Filter.AllStatuses")),
            ("Enabled", L("Mcp.Filter.StatusEnabled")),
            ("Disabled", L("Mcp.Filter.StatusDisabled")),
            ("Built-in", L("Mcp.Filter.StatusReadOnly")),
            ("UpdatesAvailable", L("Mcp.Filter.StatusUpdates")),
            ("Issues", L("Mcp.Filter.StatusIssues"))
        ];
        int statusFilterIndex = Math.Max(0, Array.FindIndex(statusFilterItems, s =>
            string.Equals(s.Key, selectedStatusFilter, StringComparison.OrdinalIgnoreCase)));

        string activeTargetKey = targetFilterItems[targetFilterIndex].Key;
        string activeTransportKey = transportFilterItems[transportFilterIndex].Key;
        string activeStatusKey = statusFilterItems[statusFilterIndex].Key;

        // AutoSuggestBox suggestions
        string[] searchSuggestions = string.IsNullOrWhiteSpace(searchQuery)
            ? []
            : allItems
                .SelectMany(i => new[] { i.DisplayName, i.CanonicalId, i.PrimaryDefinition.Command ?? string.Empty, i.PrimaryDefinition.Url ?? string.Empty })
                .Where(val => !string.IsNullOrWhiteSpace(val) && val.Contains(searchQuery.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToArray();

        bool MatchesStateFilter(McpTargetEntryState entryState) => activeStatusKey switch
        {
            "Enabled" => entryState == McpTargetEntryState.Enabled,
            "Disabled" => entryState is McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed,
            "Built-in" => entryState == McpTargetEntryState.ReadOnlyBuiltIn,
            _ => entryState != McpTargetEntryState.NotInstalled
        };

        bool MatchesItemFilters(McpInventoryItem item, string? forcedTargetId = null)
        {
            if (!string.Equals(activeTransportKey, "All", StringComparison.OrdinalIgnoreCase)
                && Enum.TryParse<McpTransportKind>(activeTransportKey, out var expectedTransport)
                && item.Transport != expectedTransport)
            {
                return false;
            }

            string? scopeTarget = forcedTargetId ?? (string.Equals(activeTargetKey, "All", StringComparison.OrdinalIgnoreCase) ? null : activeTargetKey);
            if (scopeTarget is not null)
            {
                var st = item.GetState(scopeTarget);
                if (st == McpTargetEntryState.NotInstalled)
                {
                    return false;
                }

                if (!MatchesStateFilter(st))
                {
                    return false;
                }

                if (string.Equals(activeStatusKey, "UpdatesAvailable", StringComparison.OrdinalIgnoreCase)
                    && !(updateResults.TryGetValue(item.CanonicalId, out var ucs) && ucs.Status == McpUpdateStatus.UpdateAvailable))
                {
                    return false;
                }

                if (string.Equals(activeStatusKey, "Issues", StringComparison.OrdinalIgnoreCase)
                    && !(updateResults.TryGetValue(item.CanonicalId, out var ucis)
                         && ucis.Status == McpUpdateStatus.Error))
                {
                    return false;
                }
            }
            else if (!string.Equals(activeStatusKey, "All", StringComparison.OrdinalIgnoreCase))
            {
                bool anyMatch = activeStatusKey switch
                {
                    "Enabled" => item.IsEnabledAnywhere,
                    "Disabled" => item.IsDisabledAnywhere,
                    "Built-in" => item.IsBuiltIn || item.TargetStates.Values.Any(s => s == McpTargetEntryState.ReadOnlyBuiltIn),
                    "UpdatesAvailable" => updateResults.TryGetValue(item.CanonicalId, out var uc) && uc.Status == McpUpdateStatus.UpdateAvailable,
                    "Issues" => updateResults.TryGetValue(item.CanonicalId, out var uci)
                        && uci.Status == McpUpdateStatus.Error,
                    _ => true
                };
                if (!anyMatch)
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string q = searchQuery.Trim();
                bool matchesSearch = item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || item.CanonicalId.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (item.PrimaryDefinition.Command?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (item.PrimaryDefinition.Url?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                    || item.PrimaryDefinition.Args.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase))
                    || item.NativeKeyByTarget.Values.Any(k => k.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (!matchesSearch)
                {
                    return false;
                }
            }

            return true;
        }

        void ToggleSort(string column)
        {
            if (string.Equals(sortColumn, column, StringComparison.Ordinal))
            {
                setSortAscending(!sortAscending);
            }
            else
            {
                setSortColumn(column);
                setSortAscending(column != "agents");
            }
        }

        string serverListFilterKey = $"{searchQuery}\n{activeTargetKey}\n{activeTransportKey}\n{activeStatusKey}\n{sortColumn}\n{sortAscending}\n{updateCheckRevision}";
        var filteredServers = UseMemo(() =>
        {
            var filteredServersList = allItems
                .Where(item => MatchesItemFilters(item))
                .ToList();

            IEnumerable<McpInventoryItem> sortedQuery = (sortColumn, sortAscending) switch
            {
                ("transport", true)  => filteredServersList.OrderBy(i => FormatTransport(i.Transport), StringComparer.OrdinalIgnoreCase).ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
                ("transport", false) => filteredServersList.OrderByDescending(i => FormatTransport(i.Transport), StringComparer.OrdinalIgnoreCase).ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
                ("agents", true)     => filteredServersList.OrderBy(i => i.TargetStates.Values.Count(s => s != McpTargetEntryState.NotInstalled)).ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
                ("agents", false)    => filteredServersList.OrderByDescending(i => i.TargetStates.Values.Count(s => s != McpTargetEntryState.NotInstalled)).ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
                ("server", false)    => filteredServersList.OrderByDescending(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
                _                    => filteredServersList.OrderBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
            };
            return sortedQuery.ToList();
        }, scanResult, serverListFilterKey);

        Element RenderServerCard(McpInventoryItem item)
        {
            string safeId = SafeAutomationId(item.CanonicalId);

            var installedEntries = allTargets
                .Select(t => (Target: t, State: item.GetState(t.TargetId)))
                .Where(pair => pair.State != McpTargetEntryState.NotInstalled)
                .ToList();

            bool hasAnyWritableInstall = installedEntries.Any(e =>
                !e.Target.IsReadOnly &&
                e.State != McpTargetEntryState.ReadOnlyBuiltIn &&
                !McpSafetyGuard.IsReadOnlyBuiltInServer(e.Target, item.GetNativeKey(e.Target.TargetId), item.GetDefinition(e.Target.TargetId)));

            var metaBadges = new List<Element>
            {
                AurequoTokens.FluentBadge(FormatTransport(item.Transport), isAccent: true)
            };

            if (item.IsBuiltIn || !hasAnyWritableInstall)
            {
                metaBadges.Add(AurequoTokens.FluentBadge(L("Mcp.Filter.StatusReadOnly")));
            }

            if (installedEntries.Any(e => e.State == McpTargetEntryState.DisabledStashed))
            {
                metaBadges.Add(AurequoTokens.FluentBadge(L("Mcp.Detail.Stashed"), isCaution: true));
            }

            if (installedEntries.Any(e => e.State == McpTargetEntryState.DisabledNative))
            {
                metaBadges.Add(AurequoTokens.FluentBadge(L("Common.Disabled"), isCaution: true));
            }

            if (McpSafetyGuard.ContainsVsCodeInputVariables(item.PrimaryDefinition))
            {
                metaBadges.Add(AurequoTokens.FluentBadge("${input:...}", isCaution: true));
            }

            if (healthResults.TryGetValue(item.CanonicalId, out var hc))
            {
                metaBadges.Add(AurequoTokens.FluentBadge(hc.Summary, isSuccess: hc.IsHealthy, isCaution: !hc.IsHealthy));
            }

            updateResults.TryGetValue(item.CanonicalId, out McpUpdateCheckResult? updateCheck);
            if (updateCheck is not null)
            {
                BadgeTone updateTone = updateCheck.Status switch
                {
                    McpUpdateStatus.UpdateAvailable => BadgeTone.Caution,
                    McpUpdateStatus.UpToDate or McpUpdateStatus.RemoteOnline or McpUpdateStatus.LocalFound => BadgeTone.Success,
                    McpUpdateStatus.RemoteUnreachable or McpUpdateStatus.LocalMissing or McpUpdateStatus.Error => BadgeTone.Critical,
                    _ => BadgeTone.Neutral
                };
                Element badge = AurequoTokens.FluentBadge(updateCheck.Summary, updateTone);
                if (!string.IsNullOrWhiteSpace(updateCheck.Detail))
                {
                    badge = badge.ToolTip(updateCheck.Detail);
                }
                metaBadges.Add(badge);
            }

            // Per-agent interactive toggle + sync rows
            var agentBindingRows = new List<Element>();
            foreach (var target in allTargets)
            {
                var entryState = item.GetState(target.TargetId);
                string safeTargetId = SafeAutomationId(target.TargetId);
                string configName = Path.GetFileName(target.ConfigPath);

                if (entryState == McpTargetEntryState.NotInstalled)
                {
                    if (!item.IsBuiltIn && !target.IsReadOnly)
                    {
                        agentBindingRows.Add(Border(
                                Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                                    AgentBrandIcon.Render(target.TargetId, 28, 14).Grid(0, 0),
                                    VStack(2,
                                        BodyStrong(target.DisplayName).MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis),
                                        Caption(Lf("Mcp.Detail.NotAddedPrefix", configName))
                                            .MaxLines(1)
                                            .TextTrimming(TextTrimming.CharacterEllipsis)
                                            .ToolTip(target.ConfigPath)
                                            .Foreground(Theme.SecondaryText))
                                        .VAlign(VerticalAlignment.Center)
                                        .Grid(0, 1),
                                    Button(
                                            HStack(6, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Common.Sync"))),
                                            () => TriggerSync(item, target))
                                        .SubtleButton()
                                        .IsEnabled(!isBusy)
                                        .AutomationId($"Mcp_SyncBtn_{safeId}_{safeTargetId}")
                                        .AutomationName($"Sync {item.DisplayName} to {target.DisplayName}")
                                        .VAlign(VerticalAlignment.Center)
                                        .Grid(0, 2)) with
                                {
                                    ColumnSpacing = 10
                                })
                            .Padding(10, 6)
                            .CornerRadius(6)
                            .Background(Theme.LayerFill)
                            .BorderBrush(Theme.CardStroke)
                            .BorderThickness(1)
                            .HAlign(HorizontalAlignment.Stretch)
                            .WithKey($"sync:{target.TargetId}"));
                    }
                    continue;
                }

                string nativeKey = item.GetNativeKey(target.TargetId);
                var targetDef = item.GetDefinition(target.TargetId);
                bool isLocked = target.IsReadOnly
                    || entryState == McpTargetEntryState.ReadOnlyBuiltIn
                    || McpSafetyGuard.IsReadOnlyBuiltInServer(target, nativeKey, targetDef);
                bool isOn = entryState is McpTargetEntryState.Enabled or McpTargetEntryState.ReadOnlyBuiltIn;
                string stateSuffix = entryState switch
                {
                    McpTargetEntryState.Enabled => L("Common.Enabled"),
                    McpTargetEntryState.DisabledNative => L("Common.Disabled"),
                    McpTargetEntryState.DisabledStashed => L("Mcp.Detail.Stashed"),
                    McpTargetEntryState.ReadOnlyBuiltIn => L("Common.ReadOnly"),
                    _ => entryState.ToString()
                };

                string? stateLabel = entryState switch
                {
                    McpTargetEntryState.DisabledStashed => L("Mcp.Detail.Stashed"),
                    McpTargetEntryState.DisabledNative => L("Common.Disabled"),
                    McpTargetEntryState.ReadOnlyBuiltIn => L("Common.BuiltIn"),
                    _ => null
                };

                Element? openCfgBtn = target.ExistsOnDisk
                    ? Button(Icon(FontIcon(FluentIcons.OpenWindow, 12)), () => _openConfigFile(target.ConfigPath))
                        .SubtleButton()
                        .BorderThickness(0)
                        .Padding(6, 4)
                        .ToolTip($"Open {configName}")
                        .AutomationId($"Mcp_OpenCfgBtn_{safeId}_{safeTargetId}")
                        .AutomationName($"Open config file for {target.DisplayName}")
                    : null;

                agentBindingRows.Add(Border(
                        Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                            AgentBrandIcon.Render(target.TargetId, 28, 14).Grid(0, 0),
                            VStack(2,
                                FlexRow(
                                    BodyStrong(target.DisplayName),
                                    ifNotNull(stateLabel, lbl => AurequoTokens.FluentBadge(lbl, BadgeTone.Caution))) with
                                {
                                    Wrap = FlexWrap.Wrap,
                                    ColumnGap = 6,
                                    RowGap = 2,
                                    AlignItems = FlexAlign.Center
                                },
                                Caption(configName)
                                    .MaxLines(1)
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                                    .ToolTip(target.ConfigPath)
                                    .Foreground(Theme.SecondaryText))
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 1),
                            HStack(6,
                                openCfgBtn,
                                ifThen(isLocked, () =>
                                    FluentGlyph(FluentIcons.Shield, 12, Theme.SecondaryText)
                                        .ToolTip("Read-only built-in or plugin MCP server")),
                                ToggleSwitch(isOn,
                                        newVal => TriggerToggle(item, target, newVal),
                                        onContent: string.Empty,
                                        offContent: string.Empty)
                                    .MinWidth(0)
                                    .IsEnabled(!isLocked && !isBusy)
                                    .AutomationId($"Mcp_Toggle_{safeId}_{safeTargetId}")
                                    .AutomationName($"Toggle {item.DisplayName} on {target.DisplayName}; {stateSuffix}"))
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 2)) with
                        {
                            ColumnSpacing = 10
                        })
                    .Padding(10, 6)
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey($"t:{target.TargetId}"));
            }

            var installToActions = writableTargets
                .Where(destination => item.GetState(destination.TargetId) == McpTargetEntryState.NotInstalled)
                .Select(destination =>
                {
                    McpTargetInstance capturedDest = destination;
                    string destConfigName = Path.GetFileName(capturedDest.ConfigPath);
                    return new OverflowMenuAction(
                        Text: $"{capturedDest.DisplayName} ({destConfigName})",
                        OnClick: () => TriggerSync(item, capturedDest),
                        AutomationId: $"Mcp_SyncTarget_{safeId}_{SafeAutomationId(capturedDest.TargetId)}",
                        AgentIconTargetId: capturedDest.TargetId,
                        IsEnabled: !item.IsBuiltIn && !isBusy);
                })
                .ToArray();

            var updateOnActions = writableTargets
                .Where(destination => item.GetState(destination.TargetId) != McpTargetEntryState.NotInstalled)
                .Select(destination =>
                {
                    McpTargetInstance capturedDest = destination;
                    string destConfigName = Path.GetFileName(capturedDest.ConfigPath);
                    return new OverflowMenuAction(
                        Text: $"{capturedDest.DisplayName} ({destConfigName})",
                        OnClick: () => TriggerSync(item, capturedDest),
                        AutomationId: $"Mcp_SyncTarget_{safeId}_{SafeAutomationId(capturedDest.TargetId)}",
                        AgentIconTargetId: capturedDest.TargetId,
                        IsEnabled: !item.IsBuiltIn && !isBusy);
                })
                .ToArray();

            var openConfigActions = writableTargets
                .Select(target =>
                {
                    McpTargetInstance capturedTarget = target;
                    string safeTargetId = SafeAutomationId(capturedTarget.TargetId);
                    string targetConfigName = Path.GetFileName(capturedTarget.ConfigPath);
                    return new OverflowMenuAction(
                        Text: $"{capturedTarget.DisplayName} ({targetConfigName})",
                        OnClick: () => _openConfigFile(capturedTarget.ConfigPath),
                        AutomationId: $"Mcp_OpenConfig_{safeId}_{safeTargetId}",
                        AgentIconTargetId: capturedTarget.TargetId,
                        IsEnabled: capturedTarget.ExistsOnDisk);
                })
                .ToArray();

            var overflowEntries = new List<OverflowMenuEntry>
            {
                new OverflowMenuSubMenu(
                    Text: L("Mcp.Overflow.InstallTo"),
                    Children: installToActions,
                    AutomationId: $"Mcp_SubMenu_InstallTo_{safeId}",
                    Glyph: FluentIcons.Add,
                    IsEnabled: !item.IsBuiltIn && installToActions.Length > 0),
                new OverflowMenuSubMenu(
                    Text: L("Mcp.Overflow.UpdateOn"),
                    Children: updateOnActions,
                    AutomationId: $"Mcp_SubMenu_UpdateOn_{safeId}",
                    Glyph: FluentIcons.Sync,
                    IsEnabled: !item.IsBuiltIn && updateOnActions.Length > 0),
                new OverflowMenuSubMenu(
                    Text: L("Mcp.Overflow.OpenConfigMenu"),
                    Children: openConfigActions,
                    AutomationId: $"Mcp_SubMenu_OpenConfig_{safeId}",
                    Glyph: FluentIcons.Folder,
                    IsEnabled: openConfigActions.Length > 0)
            };

            var primaryDef = item.PrimaryDefinition;
            bool hasSecrets = primaryDef.Env.Keys.Any(McpSafetyGuard.IsSensitiveKey)
                || primaryDef.Headers.Keys.Any(McpSafetyGuard.IsSensitiveKey);
            bool revealed = revealedSecretIds.Contains(item.CanonicalId);
            if (hasSecrets)
            {
                overflowEntries.Add(new OverflowMenuSeparator());
                overflowEntries.Add(new OverflowMenuAction(
                    Text: revealed ? L("Mcp.Overflow.HideSecrets") : L("Mcp.Overflow.RevealSecrets"),
                    OnClick: () => ToggleRevealSecrets(item.CanonicalId),
                    AutomationId: $"Mcp_RevealSecrets_{safeId}",
                    Glyph: FluentIcons.Shield,
                    IsEnabled: !isBusy));
            }

            overflowEntries.Add(new OverflowMenuSeparator());
            overflowEntries.Add(new OverflowMenuAction(
                Text: L("Mcp.Overflow.Delete"),
                OnClick: () => OpenRemoveDialog(item),
                AutomationId: $"Mcp_Remove_{safeId}",
                Glyph: FluentIcons.Delete,
                IsEnabled: !item.IsBuiltIn && hasAnyWritableInstall && !isBusy,
                IsDestructive: true));

            var writableInstalledTargets = installedEntries
                .Where(e => !e.Target.IsReadOnly
                    && e.State != McpTargetEntryState.ReadOnlyBuiltIn
                    && !McpSafetyGuard.IsReadOnlyBuiltInServer(e.Target, item.GetNativeKey(e.Target.TargetId), item.GetDefinition(e.Target.TargetId)))
                .Select(e => e.Target)
                .ToArray();

            Element? updatePackageButton = updateCheck is { Status: McpUpdateStatus.UpdateAvailable, LatestVersion: { Length: > 0 } latestVer }
                && !item.IsBuiltIn
                && writableInstalledTargets.Length > 0
                ? Button(
                        HStack(6, Icon(FontIcon(FluentIcons.Download, 12)), Caption(Lf("Mcp.Detail.UpdateTo", latestVer)).SemiBold()),
                        () => TriggerUpdateServer(item, updateCheck, writableInstalledTargets))
                    .AccentButton()
                    .IsEnabled(!isBusy)
                    .AutomationId($"Mcp_Update_{safeId}")
                    .AutomationName($"Update {item.DisplayName} to {latestVer}")
                : null;

            Element editButton = Button(
                    HStack(6, Icon(FontIcon(FluentIcons.Edit, 12)), Caption(L("Common.Edit"))),
                    () => OpenEditDialog(item))
                    .IsEnabled(!item.IsBuiltIn && hasAnyWritableInstall && !isBusy)
                    .AutomationId($"Mcp_Edit_{safeId}")
                    .AutomationName($"Edit {item.DisplayName}");

            Element testButton = Button(
                    HStack(6, Icon(FontIcon(FluentIcons.Play, 12)), Caption(L("Mcp.Detail.Test"))),
                    () => TriggerHealthCheck(item))
                    .IsEnabled(!isBusy)
                    .AutomationId($"Mcp_Test_{safeId}")
                    .AutomationName($"Test {item.DisplayName}");

            Element overflowButton = OverflowMenu.RenderHierarchical(
                $"Mcp_Overflow_{safeId}",
                $"More actions for {item.DisplayName}",
                overflowEntries);

            string nativeAliasHint = BuildNativeAliasHint(item, targetsById);
            string endpointText = BuildEndpointPreview(primaryDef, revealed);
            bool endpointCopied = string.Equals(copiedServerId, item.CanonicalId, StringComparison.OrdinalIgnoreCase);

            // Card 1: Overview & Actions
            Element overviewCard = Card(VStack(12,
                (Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                    Border(AgentBrandIcon.RenderMcpIcon(18)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center))
                        .Size(36, 36)
                        .CornerRadius(6)
                        .Background(Theme.ControlFillSecondary)
                        .BorderBrush(Theme.CardStroke)
                        .BorderThickness(1)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    VStack(4,
                        Subtitle(item.DisplayName)
                            .HeadingLevel(Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2)
                            .TextWrapping(TextWrapping.Wrap),
                        ifThen(!string.IsNullOrWhiteSpace(nativeAliasHint), () =>
                            Caption(nativeAliasHint)
                                .TextWrapping(TextWrapping.Wrap)
                                .Foreground(Theme.SecondaryText)))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1)) with { ColumnSpacing = 12 }),
                FlexRow(metaBadges.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 },
                FlexRow(updatePackageButton, editButton, testButton, overflowButton) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 8,
                    RowGap = 8,
                    AlignItems = FlexAlign.Center
                })
                .HAlign(HorizontalAlignment.Stretch))
                .Padding(16)
                .HAlign(HorizontalAlignment.Stretch);

            // Card 1b: Update & Status Diagnostics (when check results or health probe exist)
            Element? checkCard = null;
            if (updateCheck is not null || hc is not null)
            {
                bool isCheckIssue = updateCheck is { Status: McpUpdateStatus.RemoteUnreachable or McpUpdateStatus.LocalMissing or McpUpdateStatus.Error }
                    || (updateCheck is null && hc is { IsHealthy: false });
                BadgeTone checkTone = updateCheck is not null
                    ? updateCheck.Status switch
                    {
                        McpUpdateStatus.UpdateAvailable => BadgeTone.Caution,
                        McpUpdateStatus.UpToDate or McpUpdateStatus.RemoteOnline or McpUpdateStatus.LocalFound => BadgeTone.Success,
                        McpUpdateStatus.RemoteUnreachable or McpUpdateStatus.LocalMissing or McpUpdateStatus.Error => BadgeTone.Critical,
                        _ => BadgeTone.Neutral
                    }
                    : (hc!.IsHealthy ? BadgeTone.Success : BadgeTone.Critical);
                string checkHeadline = updateCheck?.Summary ?? hc!.Summary;
                string? checkDetailText = updateCheck?.Detail ?? hc?.Detail;

                var checkBody = new List<Element>
                {
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        HStack(8,
                            BodyStrong(L("Mcp.CheckCard.Title")).VAlign(VerticalAlignment.Center),
                            AurequoTokens.FluentBadge(checkHeadline, checkTone).VAlign(VerticalAlignment.Center))
                            .Grid(0, 0),
                        ifThen(updateCheck is not null, () =>
                            Caption(Lf("Mcp.CheckCard.CheckedAt", updateCheck!.CheckedAtUtc.ToLocalTime().ToString("HH:mm:ss")))
                                .Foreground(Theme.SecondaryText)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 1)))
                };

                if (updateCheck is { Ecosystem: not McpPackageEcosystem.None, PackageName: { Length: > 0 } pkgName })
                {
                    string ecoName = updateCheck.Ecosystem == McpPackageEcosystem.Npm ? "npm" : "PyPI";
                    string versionSummary = updateCheck.PinnedVersion is { Length: > 0 } pinned
                        ? (updateCheck.LatestVersion is { Length: > 0 } latest
                            ? Lf("Mcp.CheckCard.PkgPinnedWithLatest", ecoName, pkgName, pinned, latest)
                            : Lf("Mcp.CheckCard.PkgPinnedOnly", ecoName, pkgName, pinned))
                        : (updateCheck.LatestVersion is { Length: > 0 } floatingLatest
                            ? Lf("Mcp.CheckCard.PkgFloating", ecoName, pkgName, floatingLatest)
                            : Lf("Mcp.CheckCard.PkgNameOnly", ecoName, pkgName));
                    checkBody.Add(Caption(versionSummary)
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.PrimaryText));
                }

                if (!string.IsNullOrWhiteSpace(checkDetailText))
                {
                    checkBody.Add(Border(
                            Caption(checkDetailText)
                                .TextWrapping(TextWrapping.Wrap)
                                .IsTextSelectionEnabled(true)
                                .Set(tb => TextContextMenuHelper.Attach(tb, lang))
                                .Foreground(isCheckIssue ? Theme.SystemCritical : Theme.SecondaryText)
                                .AutomationId($"Mcp_CheckDetail_{safeId}"))
                        .Padding(10, 8)
                        .CornerRadius(4)
                        .Background(Theme.LayerFill)
                        .BorderBrush(Theme.CardStroke)
                        .BorderThickness(1)
                        .HAlign(HorizontalAlignment.Stretch));
                }

                Element? pinBtn = updateCheck is { Status: McpUpdateStatus.UpToDate, PinnedVersion: null, LatestVersion: { Length: > 0 } pinVer }
                    && !item.IsBuiltIn
                    && writableInstalledTargets.Length > 0
                    ? Button(
                            HStack(6, Icon(FontIcon(FluentIcons.Pin, 12)), Caption(Lf("Mcp.CheckCard.PinVersion", pinVer))),
                            () => TriggerPinServer(item, updateCheck, writableInstalledTargets))
                        .IsEnabled(!isBusy)
                        .AutomationId($"Mcp_Pin_{safeId}")
                        .AutomationName($"Pin {item.DisplayName} to {pinVer}")
                    : null;

                Element? fixEditBtn = isCheckIssue && !item.IsBuiltIn && hasAnyWritableInstall
                    ? Button(
                            HStack(6, Icon(FontIcon(FluentIcons.Edit, 12)), Caption(L("Mcp.CheckCard.EditConfig"))),
                            () => OpenEditDialog(item))
                        .IsEnabled(!isBusy)
                        .AutomationId($"Mcp_FixEdit_{safeId}")
                        .AutomationName($"Edit configuration for {item.DisplayName}")
                    : null;

                Element? recheckBtn = McpUpdateService.IsVersionManaged(item.PrimaryDefinition)
                    ? Button(
                            HStack(6, Icon(FontIcon(FluentIcons.Refresh, 12)), Caption(L("Mcp.CheckCard.Recheck"))),
                            () => TriggerRecheckSingle(item))
                        .IsEnabled(!isBusy)
                        .AutomationId($"Mcp_Recheck_{safeId}")
                        .AutomationName($"Recheck {item.DisplayName}")
                    : null;

                checkBody.Add(FlexRow(recheckBtn, pinBtn, fixEditBtn) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 8,
                    RowGap = 8,
                    AlignItems = FlexAlign.Center
                });

                checkCard = Card(VStack(8, checkBody.ToArray()).HAlign(HorizontalAlignment.Stretch))
                    .Padding(16)
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId($"Mcp_CheckCard_{safeId}");
            }

            // Card 2: Connection & Arguments
            var argsChips = primaryDef.Transport == McpTransportKind.Stdio && primaryDef.Args.Count > 0
                ? primaryDef.Args.Select((arg, idx) =>
                    AurequoTokens.FluentBadge(
                        revealed ? arg : (idx > 0 && McpSafetyGuard.IsSensitiveKey(primaryDef.Args[idx - 1]) ? "••••••" : arg),
                        BadgeTone.Neutral).WithKey($"arg:{idx}")).ToArray<Element>()
                : [];

            Element connectionCard = Card(VStack(10,
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    BodyStrong(L("Mcp.Detail.Connection"))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    ifThen(!string.IsNullOrWhiteSpace(endpointText), () =>
                        Button(
                                HStack(6,
                                    Icon(FontIcon(endpointCopied ? FluentIcons.CheckMark : FluentIcons.Copy, 12)),
                                    Caption(endpointCopied ? L("Common.Copied") : L("Common.Copy"))),
                                () =>
                                {
                                    TryCopyTextToClipboard(endpointText);
                                    setCopiedServerId(item.CanonicalId);
                                })
                            .SubtleButton()
                            .Padding(8, 4)
                            .AutomationId($"Mcp_CopyEndpoint_{safeId}")
                            .AutomationName($"Copy connection string for {item.DisplayName}")
                            .Grid(0, 1))),
                ifThen(!string.IsNullOrWhiteSpace(endpointText), () =>
                    Border(
                        Caption(endpointText)
                            .FontFamily("Cascadia Mono, Consolas")
                            .TextWrapping(TextWrapping.Wrap)
                            .IsTextSelectionEnabled(true)
                            .Foreground(Theme.PrimaryText)
                            .AutomationId($"Mcp_Endpoint_{safeId}"))
                    .Padding(10, 8)
                    .CornerRadius(4)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .HAlign(HorizontalAlignment.Stretch)),
                ifThen(argsChips.Length > 0, () =>
                    VStack(4,
                        Caption(L("Common.Arguments")).SemiBold().Foreground(Theme.SecondaryText),
                        FlexRow(argsChips) with { Wrap = FlexWrap.Wrap, ColumnGap = 6, RowGap = 4 })))
                .HAlign(HorizontalAlignment.Stretch))
                .Padding(16)
                .HAlign(HorizontalAlignment.Stretch);

            // Card 3: Agent Bindings
            Element bindingsCard = Card(VStack(10,
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    BodyStrong(L("Mcp.Detail.AgentBindings"))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    AurequoTokens.FluentBadge(
                        installedEntries.Count == 1 ? L("Mcp.Detail.InstalledOne") : Lf("Mcp.Detail.InstalledMany", installedEntries.Count),
                        installedEntries.Count > 0 ? BadgeTone.Success : BadgeTone.Neutral)
                        .Grid(0, 1)),
                agentBindingRows.Count > 0
                    ? VStack(6, agentBindingRows.ToArray()).HAlign(HorizontalAlignment.Stretch)
                    : Caption(L("Mcp.Detail.NoBindings")).Foreground(Theme.SecondaryText))
                .HAlign(HorizontalAlignment.Stretch))
                .Padding(16)
                .HAlign(HorizontalAlignment.Stretch);

            // Card 4: Environment & Headers (only when present)
            var envHeaderRows = new List<Element>();
            foreach (var (k, v) in primaryDef.Env)
            {
                string displayVal = revealed ? v : McpSafetyGuard.MaskIfSensitive(k, v);
                envHeaderRows.Add(Border(
                        Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                            Caption("ENV")
                                .SemiBold()
                                .Foreground(Theme.SecondaryText)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 0),
                            Caption($"{k}={displayVal}")
                                .FontFamily("Cascadia Mono, Consolas")
                                .TextWrapping(TextWrapping.Wrap)
                                .IsTextSelectionEnabled(true)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 1)) with { ColumnSpacing = 10 })
                    .Padding(8, 6)
                    .CornerRadius(4)
                    .Background(Theme.LayerFill)
                    .WithKey($"envrow:{k}"));
            }
            foreach (var (k, v) in primaryDef.Headers)
            {
                string displayVal = revealed ? v : McpSafetyGuard.MaskIfSensitive(k, v);
                envHeaderRows.Add(Border(
                        Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                            Caption("HDR")
                                .SemiBold()
                                .Foreground(Theme.SecondaryText)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 0),
                            Caption($"{k}={displayVal}")
                                .FontFamily("Cascadia Mono, Consolas")
                                .TextWrapping(TextWrapping.Wrap)
                                .IsTextSelectionEnabled(true)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 1)) with { ColumnSpacing = 10 })
                    .Padding(8, 6)
                    .CornerRadius(4)
                    .Background(Theme.LayerFill)
                    .WithKey($"hdrrow:{k}"));
            }

            Element? envCard = envHeaderRows.Count > 0
                ? Card(VStack(10,
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        BodyStrong("Environment & headers").VAlign(VerticalAlignment.Center).Grid(0, 0),
                        ifThen(hasSecrets, () =>
                            Button(revealed ? "Hide" : "Reveal", () => ToggleRevealSecrets(item.CanonicalId))
                                .SubtleButton()
                                .Padding(8, 4)
                                .AutomationId($"Mcp_InlineReveal_{safeId}")
                                .Grid(0, 1))),
                    VStack(4, envHeaderRows.ToArray()).HAlign(HorizontalAlignment.Stretch))
                    .HAlign(HorizontalAlignment.Stretch))
                    .Padding(16)
                    .HAlign(HorizontalAlignment.Stretch)
                : null;

            return Border(
                ScrollView(
                    VStack(12, overviewCard, checkCard, connectionCard, bindingsCard, envCard)
                        .HAlign(HorizontalAlignment.Stretch)
                        .Margin(0, 0, 8, 0))
                    .AutomationName($"Scrollable details for {item.DisplayName}")
                    .AutomationId($"Mcp_ServerDetailContent_{safeId}"))
                .AutomationId($"Mcp_Card_{safeId}")
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);
        }

        void TriggerCheckUpdates()
        {
            if (isBusy) return;
            _ = checkUpdatesMutation.RunAsync(settings);
        }
        checkUpdatesActionRef.Current = TriggerCheckUpdates;

        Element checkUpdatesButton = Button(
                HStack(6, Icon(FontIcon(FluentIcons.Refresh, 12)), Caption(L("Mcp.CheckUpdatesButton"))),
                TriggerCheckUpdates)
            .IsEnabled(!isBusy)
            .ToolTip(L("Common.CheckUpdatesTooltip"))
            .AutomationId("Mcp_CheckUpdates")
            .AutomationName(L("Mcp.CheckUpdatesButton"));

        Element addButton = Button(HStack(8, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Mcp.AddButton")).SemiBold()), () => OpenAddDialog())
            .AccentButton()
            .IsEnabled(!isBusy)
            .AutomationId("Mcp_AddButton")
            .AutomationName(L("Mcp.AddButton"));

        Element titleAndActionsRow = PageHeader.Render(new PageHeaderProps(
            L("Mcp.Title"),
            L("Mcp.Subtitle"),
            addButton,
            new[] { checkUpdatesButton },
            lang))
            .WithKey($"mcp-header:{lang}");

        int bindingCount = scanResult?.Items.Sum(item =>
            item.TargetStates.Values.Count(entryState => entryState != McpTargetEntryState.NotInstalled)) ?? 0;
        Element summaryBadgesRow = McpStats.Render(
            scanResult?.TotalServers ?? 0,
            bindingCount,
            scanResult?.DisabledCount ?? 0,
            settings.ShowBuiltInMcps || (scanResult?.BuiltInCount ?? 0) > 0
                ? scanResult?.BuiltInCount ?? 0
                : 0,
            language: lang)
            .WithKey($"mcp-stats:{lang}");

        Element searchBoxElement = (AutoSuggestBox(
            text: searchQuery,
            onTextChanged: setSearchQuery,
            onQuerySubmitted: setSearchQuery) with
        {
            Header = L("Shell.Command.Search"),
            PlaceholderText = L("Mcp.SearchPlaceholder"),
            QueryIcon = FontIcon(FluentIcons.Search),
            Suggestions = searchSuggestions,
            OnSuggestionChosen = setSearchQuery
        })
            .Ref(searchBoxRef)
            .OnMount(el =>
            {
                var box = (Microsoft.UI.Xaml.Controls.AutoSuggestBox)el;
                box.Loaded += (_, _) =>
                {
                    if (!string.Equals(box.Text, searchQueryRef.Current, StringComparison.Ordinal))
                    {
                        box.Text = searchQueryRef.Current;
                    }
                };
            })
            .HAlign(HorizontalAlignment.Stretch)
            .IsTabStop(true)
            .AutomationId("Mcp_SearchInput")
            .AutomationName("Search MCP servers");

        Element targetFilterCombo = ComboBox(
            targetFilterItems
                .Select(t => AgentBrandIcon.RenderComboOption(t.Label, t.Key, FluentIcons.Globe))
                .ToArray(),
            targetFilterIndex,
            idx =>
            {
                if (idx >= 0 && idx < targetFilterItems.Count)
                {
                    setSelectedTargetFilter(targetFilterItems[idx].Key);
                }
            })
            .Header(L("Filter.Target"))
            .MinWidth(172)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("Mcp_TargetFilter")
            .AutomationName(L("Filter.Target"));

        Element transportFilterCombo = ComboBox(
            transportFilterItems.Select(t => t.Label).ToArray(),
            transportFilterIndex,
            idx =>
            {
                if (idx >= 0 && idx < transportFilterItems.Length)
                {
                    setSelectedTransportFilter(transportFilterItems[idx].Key);
                }
            })
            .Header(L("Filter.Transport"))
            .MinWidth(184)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("Mcp_TransportFilter")
            .AutomationName(L("Filter.Transport"));

        Element statusFilterCombo = ComboBox(
            statusFilterItems.Select(s => s.Label).ToArray(),
            statusFilterIndex,
            idx =>
            {
                if (idx >= 0 && idx < statusFilterItems.Length)
                {
                    setSelectedStatusFilter(statusFilterItems[idx].Key);
                }
            })
            .Header(L("Filter.Status"))
            .MinWidth(152)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("Mcp_StatusFilter")
            .AutomationName(L("Filter.Status"));

        Element[] activeFilters = [targetFilterCombo, transportFilterCombo, statusFilterCombo];

        Element searchAndFiltersBar = FilterBar.Render(new FilterBarProps(
            searchQuery,
            setSearchQuery,
            L("Mcp.SearchPlaceholder"),
            activeFilters,
            filteredServers.Count == 1 ? L("Mcp.Stats.OneServer") : Lf("Mcp.Stats.ManyServers", filteredServers.Count),
            searchBoxElement,
            SearchStarWeight: 9,
            FiltersStarWeight: 11,
            Language: lang))
            .WithKey($"mcp-filter:{lang}");

        var headerChildren = new List<Element>
        {
            titleAndActionsRow,
            summaryBadgesRow
        };

        if (busyText is not null)
        {
            headerChildren.Add(
                HStack(10,
                    ProgressRing().IsActive(true).Size(18, 18).VAlign(VerticalAlignment.Center),
                    Caption(busyText).Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center)
                ));
        }
        else if (isScanning && scanResult is not null && showDelayedRefreshBar)
        {
            headerChildren.Add(
                ScanProgressViews.RenderCompactRefreshBar(
                    isSkills: false,
                    scanProgress,
                    customBusyText: null,
                    lang,
                    automationPrefix: "Mcp"));
        }

        if (feedback is { } fb)
        {
            string fbTitle = fb.ResolveTitle(lang);
            string fbMessage = fb.ResolveMessage(lang);
            var infoBar = fb.IsSuccess
                ? (fb.IsWarning ? InfoBar(fbTitle, fbMessage).Warning() : InfoBar(fbTitle, fbMessage).Success())
                : InfoBar(fbTitle, fbMessage).Error();
            headerChildren.Add((infoBar with
            {
                IsOpen = true,
                OnClosed = () => setFeedback(null)
            })
            .IsClosable(true)
            .AutomationId("Mcp_Feedback")
            .WithKey($"mcp-feedback:{lang}"));
        }

        if (scanResult is { Warnings.Count: > 0 })
        {
            headerChildren.Add((InfoBar(L("Mcp.WarningsTitle"), string.Join(" ", scanResult.Warnings)).Warning() with
            {
                IsOpen = true
            })
            .IsClosable(false)
            .AutomationId("Mcp_WarningsBar"));
        }

        if (updateResults.Count > 0)
        {
            var updatableRequests = allItems
                .Where(item => updateResults.TryGetValue(item.CanonicalId, out var u) && u.Status == McpUpdateStatus.UpdateAvailable && !item.IsBuiltIn)
                .Select(item =>
                {
                    var writable = allTargets
                        .Where(t => item.GetState(t.TargetId) != McpTargetEntryState.NotInstalled
                            && !t.IsReadOnly
                            && item.GetState(t.TargetId) != McpTargetEntryState.ReadOnlyBuiltIn
                            && !McpSafetyGuard.IsReadOnlyBuiltInServer(t, item.GetNativeKey(t.TargetId), item.GetDefinition(t.TargetId)))
                        .ToArray();
                    return new UpdateServerRequest(item, updateResults[item.CanonicalId], writable);
                })
                .Where(req => req.Targets.Count > 0)
                .ToArray();

            int updatesReady = updateResults.Values.Count(u => u.Status == McpUpdateStatus.UpdateAvailable);
            int pkgChecked = updateResults.Values.Count(u => u.Ecosystem != McpPackageEcosystem.None);
            int issueTotal = updateResults.Values.Count(u => u.Status == McpUpdateStatus.Error);
            int skippedTotal = Math.Max(0, allItems.Count - pkgChecked);
            McpInventoryItem? firstIssueItem = allItems.FirstOrDefault(item =>
                updateResults.TryGetValue(item.CanonicalId, out var u)
                && u.Status == McpUpdateStatus.Error);

            var summaryPieces = new List<string>();
            if (pkgChecked > 0) summaryPieces.Add(Lf("Mcp.CheckSummary.RegistryPart", pkgChecked, updatesReady));
            if (skippedTotal > 0) summaryPieces.Add(Lf("Mcp.CheckSummary.SkippedPart", skippedTotal));
            if (issueTotal > 0) summaryPieces.Add(Lf("Mcp.CheckSummary.IssuePart", issueTotal));

            Element summaryBar = Border(
                    FlexRow(
                        VStack(2,
                            BodyStrong(updatesReady > 0
                                ? Lf("Mcp.CheckSummary.UpdatesReadyTitle", updatesReady)
                                : (issueTotal > 0
                                    ? Lf("Mcp.CheckSummary.IssuesFoundTitle", issueTotal)
                                    : L("Mcp.CheckSummary.AllClearTitle"))),
                            Caption(string.Join(" · ", summaryPieces))
                                .TextWrapping(TextWrapping.Wrap)
                                .Foreground(Theme.SecondaryText))
                            .Flex(grow: 1, basis: 260),
                        FlexRow(
                            ifThen(updatableRequests.Length > 0, () =>
                                Button(
                                        HStack(6, Icon(FontIcon(FluentIcons.Download, 12)), Caption(Lf("Mcp.UpdateAll.Button", updatableRequests.Length)).SemiBold()),
                                        () => _ = updateAllMcpMutation.RunAsync(updatableRequests))
                                    .AccentButton()
                                    .IsEnabled(!isBusy)
                                    .AutomationName(Lf("Mcp.UpdateAll.Button", updatableRequests.Length))
                                    .AutomationId("Mcp_UpdateAll")),
                            ifThen(updatesReady > 0, () =>
                                Button(
                                        Caption(string.Equals(selectedStatusFilter, "UpdatesAvailable", StringComparison.OrdinalIgnoreCase)
                                            ? L("Mcp.CheckSummary.ShowAll")
                                            : L("Mcp.CheckSummary.ShowUpdates")),
                                        () =>
                                        {
                                            if (string.Equals(selectedStatusFilter, "UpdatesAvailable", StringComparison.OrdinalIgnoreCase))
                                            {
                                                setSelectedStatusFilter("All");
                                            }
                                            else
                                            {
                                                setSelectedTargetFilter("All");
                                                setSelectedTransportFilter("All");
                                                setSelectedStatusFilter("UpdatesAvailable");
                                            }
                                        })
                                    .AutomationName(L("Mcp.CheckSummary.ShowUpdates"))
                                    .AutomationId("Mcp_FilterUpdates")),
                            ifThen(issueTotal > 0, () =>
                                Button(
                                        Caption(string.Equals(selectedStatusFilter, "Issues", StringComparison.OrdinalIgnoreCase)
                                            ? L("Mcp.CheckSummary.ShowAll")
                                            : Lf("Mcp.CheckSummary.ViewIssues", issueTotal)),
                                        () =>
                                        {
                                            if (string.Equals(selectedStatusFilter, "Issues", StringComparison.OrdinalIgnoreCase))
                                            {
                                                setSelectedStatusFilter("All");
                                            }
                                            else
                                            {
                                                setSelectedTargetFilter("All");
                                                setSelectedTransportFilter("All");
                                                setSelectedStatusFilter("Issues");
                                                if (firstIssueItem is not null)
                                                {
                                                    setSelectedServerId(firstIssueItem.CanonicalId);
                                                }
                                            }
                                        })
                                    .AutomationName(Lf("Mcp.CheckSummary.ViewIssues", issueTotal))
                                    .AutomationId("Mcp_ViewIssues")),
                            Button(Caption(L("Mcp.CheckCard.RecheckAll")), TriggerCheckUpdates)
                                .SubtleButton()
                                .IsEnabled(!isBusy)
                                .AutomationName(L("Mcp.CheckCard.RecheckAll"))
                                .AutomationId("Mcp_RecheckAll"),
                            Button(Caption(L("Common.Clear")), () =>
                                {
                                    if (latest.Current is { } current) Publish(current with { Updates = EmptyUpdateMap });
                                    if (selectedStatusFilter is "UpdatesAvailable" or "Issues")
                                    {
                                        setSelectedStatusFilter("All");
                                    }
                                })
                                .SubtleButton()
                                .AutomationName(L("Common.Clear"))
                                .AutomationId("Mcp_ClearCheckResults")) with
                        {
                            Wrap = FlexWrap.Wrap,
                            ColumnGap = 6,
                            RowGap = 6,
                            AlignItems = FlexAlign.Center
                        }) with
                    {
                        Wrap = FlexWrap.Wrap,
                        ColumnGap = 12,
                        RowGap = 8,
                        AlignItems = FlexAlign.Center
                    })
                .Padding(12, 10)
                .CornerRadius(6)
                .Background(Theme.LayerFill)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch)
                .AutomationId("Mcp_UpdateSummaryBar");

            headerChildren.Add(summaryBar);
        }

        headerChildren.Add(searchAndFiltersBar);

        Element headerAndToolbar = VStack(12, headerChildren.ToArray())
            .Flex(shrink: 0)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("McpContent");

        Element bodyContent;
        if (scanResource is AsyncValue<McpScanResult>.Loading && scanResult is null)
        {
            bodyContent = ScanProgressViews.RenderInitialLoadingView(
                isSkills: false,
                scanProgress,
                lang,
                automationPrefix: "Mcp");
        }
        else if (scanResource is AsyncValue<McpScanResult>.Error scanErr && scanResult is null)
        {
            bodyContent = Border(
                FluentCard(
                    header: L("Mcp.ScanError"),
                    description: scanErr.Exception.Message,
                    headerIcon: Icon(FontIcon(FluentIcons.Warning)),
                    content: Button(L("Common.RetryScan"), () => bumpScanNonce(n => n + 1)).AccentButton(),
                    automationId: "Mcp_ErrorCard")
            ).VAlign(VerticalAlignment.Top).Flex(grow: 1, basis: 0);
        }
        else
        {
            McpInventoryItem? selectedServer = filteredServers.FirstOrDefault(item =>
                string.Equals(item.CanonicalId, selectedServerId, StringComparison.OrdinalIgnoreCase))
                ?? filteredServers.FirstOrDefault();
            List<McpInventoryItem> selectedVisibleServers = filteredServers
                .Where(item => selectedServerIds.Contains(item.CanonicalId))
                .ToList();
            bool allVisibleSelected = filteredServers.Count > 0 && selectedVisibleServers.Count == filteredServers.Count;

            void SetServerChecked(string canonicalId, bool isChecked)
            {
                var next = new HashSet<string>(selectedServerIdsRef.Current, StringComparer.OrdinalIgnoreCase);
                if (isChecked) next.Add(canonicalId);
                else next.Remove(canonicalId);
                setSelectedServerIds(next);
            }

            void OpenBulkDialog(BulkTargetOperation op)
            {
                if (selectedVisibleServers.Count == 0) return;

                List<McpInventoryItem> eligibleItems = selectedVisibleServers
                    .Where(item => op == BulkTargetOperation.Delete
                        ? allTargets.Any(t => !t.IsReadOnly
                            && item.GetState(t.TargetId) != McpTargetEntryState.NotInstalled
                            && item.GetState(t.TargetId) != McpTargetEntryState.ReadOnlyBuiltIn
                            && !McpSafetyGuard.IsReadOnlyBuiltInServer(t, item.GetNativeKey(t.TargetId), item.GetDefinition(t.TargetId)))
                        : !item.IsBuiltIn)
                    .ToList();

                int skippedReadOnly = selectedVisibleServers.Count - eligibleItems.Count;
                var targetOptions = new List<BulkTargetOption>();

                foreach (McpTargetInstance target in writableTargets)
                {
                    int eligibleForTarget = op switch
                    {
                        BulkTargetOperation.InstallTo => eligibleItems.Count(item =>
                            item.GetState(target.TargetId) == McpTargetEntryState.NotInstalled),
                        BulkTargetOperation.Sync => eligibleItems.Count(item =>
                        {
                            McpTargetEntryState st = item.GetState(target.TargetId);
                            if (st == McpTargetEntryState.NotInstalled) return true;
                            if (st == McpTargetEntryState.ReadOnlyBuiltIn) return false;
                            return !McpSafetyGuard.IsReadOnlyBuiltInServer(target, item.GetNativeKey(target.TargetId), item.GetDefinition(target.TargetId));
                        }),
                        _ => eligibleItems.Count(item =>
                        {
                            McpTargetEntryState st = item.GetState(target.TargetId);
                            return st != McpTargetEntryState.NotInstalled
                                && st != McpTargetEntryState.ReadOnlyBuiltIn
                                && !McpSafetyGuard.IsReadOnlyBuiltInServer(target, item.GetNativeKey(target.TargetId), item.GetDefinition(target.TargetId));
                        })
                    };

                    if (eligibleForTarget > 0)
                    {
                        targetOptions.Add(new BulkTargetOption(
                            target.TargetId,
                            target.DisplayName,
                            Path.GetFileName(target.ConfigPath),
                            eligibleForTarget,
                            eligibleItems.Count));
                    }
                }

                string[] previewNames = selectedVisibleServers.Take(5).Select(i => i.DisplayName).ToArray();
                setBulkDialogState(new BulkTargetActionDialogState(
                    op,
                    selectedVisibleServers.Count,
                    eligibleItems.Count,
                    skippedReadOnly,
                    previewNames,
                    targetOptions,
                    ++bulkSeqRef.Current));
            }

            Element emptyServers = FluentCard(
                header: L("Mcp.Empty.Title"),
                description: L("Mcp.Empty.Subtitle"),
                headerIcon: Icon(FontIcon(FluentIcons.Search)),
                content: Button($"+ {L("Mcp.AddButton")}", () => OpenAddDialog()).AccentButton(),
                automationId: "Mcp_EmptyCard");

            Element BuildSortHeader(string columnKey, string label)
            {
                bool isSorted = string.Equals(sortColumn, columnKey, StringComparison.Ordinal);
                Element content = isSorted
                    ? HStack(4,
                        Caption(label).SemiBold().Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center),
                        FluentGlyph(sortAscending ? FluentIcons.ChevronUp : FluentIcons.ChevronDown, 10, Theme.Accent)
                            .VAlign(VerticalAlignment.Center))
                    : Caption(label).SemiBold().Foreground(Theme.SecondaryText);

                return Button(content, () => ToggleSort(columnKey))
                    .SubtleButton()
                    .Padding(6, 4)
                    .Margin(-6, 0, 0, 0)
                    .BorderThickness(0)
                    .CornerRadius(4)
                    .HAlign(HorizontalAlignment.Left)
                    .HorizontalContentAlignment(HorizontalAlignment.Left)
                    .AutomationId($"Mcp_Sort_{columnKey}")
                    .AutomationName($"Sort by {label}");
            }

            void EnterSelectMode()
            {
                setSelectedServerIds(EmptyIdSet);
                setIsSelectMode(true);
            }

            Element agentsHeaderCell = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                BuildSortHeader("agents", L("Mcp.Column.Agents")).Grid(0, 0),
                !isSelectMode
                    ? BulkSelectionBar.RenderSelectButton("Mcp", filteredServers.Count, isBusy, EnterSelectMode, lang, compact: true)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1)
                    : null);

            Element serverTableColumnsHeader = Border(
                    (Grid(
                        [GridSize.Star(), GridSize.Px(McpServerRow.TransportColumnWidth), GridSize.Px(McpServerRow.AgentsColumnWidth)],
                        [GridSize.Auto],
                        BuildSortHeader("server", L("Mcp.Column.Server")).Grid(0, 0),
                        BuildSortHeader("transport", L("Mcp.Column.Transport")).Grid(0, 1),
                        agentsHeaderCell.Grid(0, 2)) with
                    {
                        ColumnSpacing = 12
                    }).Margin(isSelectMode ? 42 : 10, 0, 0, 0))
                .Padding(6, 6, 12, 6)
                .Background(Theme.Ref("CardBackgroundFillColorSecondaryBrush"))
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey($"mcp-table-header:{lang}");

            Element selectionBarHost = Border(BulkSelectionBar.Render(new BulkSelectionBarProps(
                    AutomationPrefix: "Mcp",
                    TotalVisibleCount: filteredServers.Count,
                    IsSelectMode: isSelectMode,
                    SelectedCount: selectedVisibleServers.Count,
                    AllSelected: allVisibleSelected,
                    IsBusy: isBusy,
                    OnEnterSelectMode: EnterSelectMode,
                    OnCancelSelectMode: () =>
                    {
                        setSelectedServerIds(EmptyIdSet);
                        setIsSelectMode(false);
                    },
                    OnToggleSelectAll: () =>
                    {
                        setSelectedServerIds(allVisibleSelected
                            ? EmptyIdSet
                            : filteredServers.Select(i => i.CanonicalId).ToHashSet(StringComparer.OrdinalIgnoreCase));
                    },
                    OnBulkInstall: () => OpenBulkDialog(BulkTargetOperation.InstallTo),
                    OnBulkSync: () => OpenBulkDialog(BulkTargetOperation.Sync),
                    OnBulkDelete: () => OpenBulkDialog(BulkTargetOperation.Delete),
                    Language: lang)))
                .IsVisible(!initialTabular || isSelectMode);

            Element dividerHost = Border()
                .Height(1)
                .Background(Theme.DividerStroke)
                .IsVisible(initialTabular && isSelectMode);

            Element columnsHeaderHost = serverTableColumnsHeader
                .IsVisible(initialTabular);

            bool selectMode = isSelectMode;
            Element serverTableHeader = VStack(0, selectionBarHost, dividerHost, columnsHeaderHost)
                .HAlign(HorizontalAlignment.Stretch)
                .Set(panel => WindowBreakpoints.BindResponsive(panel, window, (p, width) => ApplyTableHeaderLayout(p, width >= 1320, selectMode)));

            bodyContent = Component<ListDetailLayout<McpInventoryItem>, ListDetailLayoutProps<McpInventoryItem>>(
                    new ListDetailLayoutProps<McpInventoryItem>(
                        filteredServers,
                        item => item.CanonicalId,
                        item =>
                        {
                            string subtitle = BuildNativeAliasHint(item, targetsById);
                            var boundTargets = allTargets
                                .Where(t => item.GetState(t.TargetId) != McpTargetEntryState.NotInstalled
                                    && (!t.IsReadOnly || settings.ShowBuiltInMcps))
                                .ToArray();
                            string[] activeTargetIds = boundTargets.Select(t => t.TargetId).ToArray();
                            int disabledCount = boundTargets.Count(t => item.GetState(t.TargetId) is
                                McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed);
                            bool canModify = boundTargets.Any(t =>
                                !t.IsReadOnly
                                && item.GetState(t.TargetId) != McpTargetEntryState.ReadOnlyBuiltIn
                                && !McpSafetyGuard.IsReadOnlyBuiltInServer(t, item.GetNativeKey(t.TargetId), item.GetDefinition(t.TargetId)));
                            string endpointPreview = BuildEndpointPreview(item.PrimaryDefinition, revealedSecretIds.Contains(item.CanonicalId));
                            string? rowUpdateLabel = null;
                            BadgeTone rowUpdateTone = BadgeTone.Neutral;
                            string? rowUpdateToolTip = null;
                            if (updateResults.TryGetValue(item.CanonicalId, out var rowUpdate))
                            {
                                rowUpdateLabel = rowUpdate.Status switch
                                {
                                    McpUpdateStatus.UpdateAvailable => Lf("Mcp.Row.UpdateBadge", rowUpdate.LatestVersion),
                                    McpUpdateStatus.RemoteUnreachable => L("Mcp.Row.UnreachableBadge"),
                                    McpUpdateStatus.LocalMissing => L("Mcp.Row.MissingBadge"),
                                    McpUpdateStatus.Error => L("Mcp.Row.ErrorBadge"),
                                    McpUpdateStatus.UpToDate => !string.IsNullOrWhiteSpace(rowUpdate.LatestVersion)
                                        ? (rowUpdate.PinnedVersion is null
                                            ? Lf("Mcp.Row.LatestVersion", rowUpdate.LatestVersion)
                                            : $"v{rowUpdate.LatestVersion}")
                                        : L("Mcp.Row.UpToDateBadge"),
                                    McpUpdateStatus.RemoteOnline => L("Mcp.Row.OnlineBadge"),
                                    McpUpdateStatus.LocalFound => L("Mcp.Row.ReadyBadge"),
                                    _ => null
                                };
                                rowUpdateTone = rowUpdate.Status switch
                                {
                                    McpUpdateStatus.UpdateAvailable => BadgeTone.Caution,
                                    McpUpdateStatus.UpToDate or McpUpdateStatus.RemoteOnline or McpUpdateStatus.LocalFound => BadgeTone.Success,
                                    McpUpdateStatus.RemoteUnreachable or McpUpdateStatus.LocalMissing or McpUpdateStatus.Error => BadgeTone.Critical,
                                    _ => BadgeTone.Neutral
                                };
                                rowUpdateToolTip = string.IsNullOrWhiteSpace(rowUpdate.Detail) ? rowUpdate.Summary : rowUpdate.Detail;
                            }
                            if (versionCache.Display(item, rowUpdate) is { } known)
                            {
                                rowUpdateLabel = known.Version is null ? "v…" : $"v{known.Version}";
                                string? source = known.Source switch
                                {
                                    "pin" => L("Mcp.Row.PinHint"),
                                    "local" => L("Common.Installed") + " · " + rowUpdateLabel,
                                    "latest" => Lf("Mcp.Row.LatestVersion", known.Version),
                                    "cached" => L("Mcp.Row.LastLatestHint"),
                                    _ => null
                                };
                                if (source != null)
                                    rowUpdateToolTip = rowUpdateToolTip == null ? source : source + "\n" + rowUpdateToolTip;
                            }

                            return McpServerRow.Render(new McpServerRowProps(
                                $"Mcp_ServerRow_{SafeAutomationId(item.CanonicalId)}",
                                item.DisplayName,
                                string.IsNullOrWhiteSpace(subtitle) ? null : subtitle,
                                FormatTransport(item.Transport),
                                item.Transport,
                                activeTargetIds,
                                disabledCount,
                                string.Equals(item.CanonicalId, selectedServer?.CanonicalId, StringComparison.OrdinalIgnoreCase),
                                () => setSelectedServerId(item.CanonicalId),
                                TabularColumns: true,
                                OnEdit: () => OpenEditDialog(item),
                                OnTest: () => TriggerHealthCheck(item),
                                OnCopyEndpoint: () => TryCopyTextToClipboard(endpointPreview),
                                OnRemove: () => OpenRemoveDialog(item),
                                CanModify: canModify,
                                UpdateBadgeLabel: rowUpdateLabel,
                                UpdateBadgeTone: rowUpdateTone,
                                Language: lang,
                                UpdateBadgeToolTip: rowUpdateToolTip,
                                IsSelectMode: isSelectMode,
                                IsChecked: selectedServerIds.Contains(item.CanonicalId),
                                OnCheckedChanged: nextChecked => SetServerChecked(item.CanonicalId, nextChecked),
                                Window: window, CallbackItem: item));
                        },
                        selectedServer,
                        RenderServerCard,
                        emptyServers,
                        ListAutomationId: "Mcp_ServerList",
                        DetailAutomationId: "Mcp_ServerDetail",
                        AutomationId: "Mcp_ServerListDetail",
                        ListHeader: serverTableHeader,
                        WideListStarWeight: 9,
                        WideDetailStarWeight: 11,
                        UnifiedTableCard: true,
                        FitTableToContent: true))
                .Flex(grow: 1, basis: 0);
        }

        Element removeConfirmDialog = Component<RemoveMcpDialog, RemoveMcpDialogProps>(
            new RemoveMcpDialogProps(
                removingState,
                allTargets,
                isBusy,
                req => _ = removeMutation.RunAsync(req),
                () => setRemovingState(null),
                lang));

        Element addEditDialog = Component<AddEditMcpDialog, AddEditDialogProps>(
            new AddEditDialogProps(
                editorState,
                writableTargets,
                isBusy,
                req => saveEditorMutation.RunAsync(req),
                () => setEditorState(null),
                lang));

        Element bulkActionDialog = Component<BulkTargetActionDialog, BulkTargetActionDialogProps>(
            new BulkTargetActionDialogProps(
                "Mcp",
                "Mcp",
                bulkDialogState,
                isBusy,
                (op, chosenTargetIds) =>
                {
                    var selectedSet = chosenTargetIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    McpTargetInstance[] chosenTargets = writableTargets
                        .Where(t => selectedSet.Contains(t.TargetId))
                        .ToArray();
                    McpInventoryItem[] chosenItems = filteredServers
                        .Where(i => selectedServerIds.Contains(i.CanonicalId))
                        .ToArray();
                    if (chosenItems.Length > 0 && chosenTargets.Length > 0)
                    {
                        _ = bulkMcpMutation.RunAsync(new BulkMcpRequest(op, chosenItems, chosenTargets));
                    }
                },
                () => setBulkDialogState(null),
                lang));

        return (FlexColumn(
            headerAndToolbar,
            bodyContent,
            addEditDialog,
            removeConfirmDialog,
            bulkActionDialog
        ) with
        {
            RowGap = 16
        })
        .FlexPadding(
            AurequoTokens.PageHorizontalMargin,
            AurequoTokens.PageVerticalMargin,
            AurequoTokens.PageHorizontalMargin,
            AurequoTokens.PageVerticalMargin)
        .MaxWidth(AurequoTokens.WorkspaceMaxWidth)
        .HAlign(HorizontalAlignment.Stretch)
        .OnMount(el =>
        {
            el.Loaded += (_, _) =>
            {
                if (!string.Equals(renderedLangRef.Current, _store.GetSnapshot().Settings.Language, StringComparison.Ordinal))
                {
                    bumpLangSyncNonce(n => n + 1);
                }
            };
        })
        .AutomationId("McpPage");
    }

    private static void ApplyTableHeaderLayout(StackPanel panel, bool tabular, bool isSelectMode)
    {
        if (panel.Children.Count < 3)
        {
            return;
        }

        Visibility barVis = (!tabular || isSelectMode) ? Visibility.Visible : Visibility.Collapsed;
        Visibility divVis = (tabular && isSelectMode) ? Visibility.Visible : Visibility.Collapsed;
        Visibility hdrVis = tabular ? Visibility.Visible : Visibility.Collapsed;

        if (panel.Children[0].Visibility != barVis)
        {
            panel.Children[0].Visibility = barVis;
        }

        if (panel.Children[1].Visibility != divVis)
        {
            panel.Children[1].Visibility = divVis;
        }

        if (panel.Children[2].Visibility != hdrVis)
        {
            panel.Children[2].Visibility = hdrVis;
        }

        SyncSelectButtonAutomationId(panel.Children[0], !tabular && !isSelectMode, "Mcp_SelectMode", "Mcp_SelectMode_Hidden");
        SyncSelectButtonAutomationId(panel.Children[2], tabular && !isSelectMode, "Mcp_SelectMode", "Mcp_SelectMode_Hidden");
    }

    private static void SyncSelectButtonAutomationId(DependencyObject root, bool isActive, string activeId, string hiddenId)
    {
        if (root is Microsoft.UI.Xaml.Controls.Button btn)
        {
            string currentId = AutomationProperties.GetAutomationId(btn);
            if (string.Equals(currentId, activeId, StringComparison.Ordinal)
                || string.Equals(currentId, hiddenId, StringComparison.Ordinal))
            {
                string targetId = isActive ? activeId : hiddenId;
                if (!string.Equals(currentId, targetId, StringComparison.Ordinal))
                {
                    AutomationProperties.SetAutomationId(btn, targetId);
                }

                return;
            }
        }

        int childCount = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < childCount; i++)
        {
            SyncSelectButtonAutomationId(VisualTreeHelper.GetChild(root, i), isActive, activeId, hiddenId);
        }
    }

    private sealed class AddEditMcpDialog : Component<AddEditDialogProps>
    {
        public override Element Render()
        {
            var validation = this.UseValidationContext();
            var (modeIndex, setModeIndex) = UseState(0); // 0 = Form Mode, 1 = Paste JSON Mode
            var (serverId, setServerId) = UseState(string.Empty);
            var (transport, setTransport) = UseState(McpTransportKind.Stdio);
            var (command, setCommand) = UseState(string.Empty);
            var (argsText, setArgsText) = UseState(string.Empty);
            var (workingDir, setWorkingDir) = UseState(string.Empty);
            var (url, setUrl) = UseState(string.Empty);
            var (envRows, setEnvRows) = UseState<KvRow[]>(EmptyKvRows);
            var (headerRows, setHeaderRows) = UseState<KvRow[]>(EmptyKvRows);
            var (selectedTargetIds, setSelectedTargetIds) = UseState(EmptyIdSet);
            var (jsonInput, setJsonInput) = UseState(string.Empty);
            var (jsonDefaultId, setJsonDefaultId) = UseState(string.Empty);
            var (dialogError, setDialogError) = UseState<string?>(null);
            var nextRowIdRef = UseRef(1);

            string syncKey = Props.EditorState is { } st
                ? $"open:{st.Sequence}:{st.EditingItem?.CanonicalId ?? st.PreselectedTargetId ?? "new"}"
                : "closed";

            UseEffect(() =>
            {
                if (Props.EditorState is not { } openState)
                {
                    return;
                }

                setModeIndex(0);
                setDialogError(null);
                setJsonInput(string.Empty);
                setJsonDefaultId(string.Empty);

                if (openState.EditingItem is { } item)
                {
                    var def = item.PrimaryDefinition;
                    var effectiveTransport = def.Transport == McpTransportKind.Unknown
                        ? McpServerDefinition.InferTransport(def.Command, def.Url)
                        : def.Transport;
                    if (effectiveTransport == McpTransportKind.Unknown)
                    {
                        effectiveTransport = McpTransportKind.Stdio;
                    }

                    setServerId(def.Id);
                    setTransport(effectiveTransport);
                    setCommand(def.Command ?? string.Empty);
                    setArgsText(FormatCommandArgs(def.Args));
                    setWorkingDir(def.WorkingDirectory ?? string.Empty);
                    setUrl(def.Url ?? string.Empty);
                    setEnvRows(def.Env.Select(kv => new KvRow(nextRowIdRef.Current++, kv.Key, kv.Value)).ToArray());
                    setHeaderRows(def.Headers.Select(kv => new KvRow(nextRowIdRef.Current++, kv.Key, kv.Value)).ToArray());

                    var installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var target in Props.WritableTargets)
                    {
                        if (item.GetState(target.TargetId) is
                            McpTargetEntryState.Enabled or
                            McpTargetEntryState.DisabledNative or
                            McpTargetEntryState.DisabledStashed)
                        {
                            installedIds.Add(target.TargetId);
                        }
                    }
                    setSelectedTargetIds(installedIds);
                }
                else
                {
                    setServerId(string.Empty);
                    setTransport(McpTransportKind.Stdio);
                    setCommand(string.Empty);
                    setArgsText(string.Empty);
                    setWorkingDir(string.Empty);
                    setUrl(string.Empty);
                    setEnvRows([]);
                    setHeaderRows([]);

                    var preselected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrWhiteSpace(openState.PreselectedTargetId))
                    {
                        preselected.Add(openState.PreselectedTargetId);
                    }
                    setSelectedTargetIds(preselected);
                }

                validation.ResetAll();
                validation.ClearAll();
            }, syncKey);

            var (isSubmitting, setIsSubmitting) = UseState(false);

            bool isEdit = Props.EditorState?.EditingItem is not null;
            bool isRemoteTransport = transport is McpTransportKind.StreamableHttp or McpTransportKind.Sse;

            McpSnippetParseResult? jsonParseResult = modeIndex == 1 && !string.IsNullOrWhiteSpace(jsonInput)
                ? McpJsonSnippetParser.Parse(jsonInput, string.IsNullOrWhiteSpace(jsonDefaultId) ? null : jsonDefaultId)
                : null;

            void ToggleTarget(string targetId, bool checkedVal)
            {
                setDialogError(null);
                var next = new HashSet<string>(selectedTargetIds, StringComparer.OrdinalIgnoreCase);
                if (checkedVal)
                {
                    next.Add(targetId);
                }
                else
                {
                    next.Remove(targetId);
                }
                setSelectedTargetIds(next);
            }

            List<McpTargetInstance> ResolveSelectedTargets() =>
                Props.WritableTargets.Where(t => selectedTargetIds.Contains(t.TargetId)).ToList();

            async Task RunSubmitAsync(SaveEditorRequest req, ContentDialogButtonClickEventArgs args)
            {
                var deferral = args.GetDeferral();
                setIsSubmitting(true);
                try
                {
                    SaveEditorSummary summary = await Props.OnSubmitAsync(req);
                    if (summary.Errors.Count > 0 || summary.SucceededCount == 0)
                    {
                        args.Cancel = true;
                        setDialogError(summary.Errors.Count > 0
                            ? string.Join(" ", summary.Errors)
                            : "No servers were saved.");
                    }
                    else
                    {
                        Props.OnClose();
                    }
                }
                catch (Exception ex)
                {
                    args.Cancel = true;
                    setDialogError(ex.Message);
                }
                finally
                {
                    setIsSubmitting(false);
                    deferral.Complete();
                }
            }

            void HandlePrimaryClick(ContentDialogButtonClickEventArgs args)
            {
                setDialogError(null);
                var chosenTargets = ResolveSelectedTargets();
                if (chosenTargets.Count == 0)
                {
                    setDialogError("Select at least one target agent or workspace.");
                    args.Cancel = true;
                    return;
                }

                if (isEdit || modeIndex == 0)
                {
                    validation.MarkAllTouched();
                    if (!validation.IsValid())
                    {
                        args.Cancel = true;
                        return;
                    }

                    var envDict = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var row in envRows)
                    {
                        if (!string.IsNullOrWhiteSpace(row.Key))
                        {
                            envDict[row.Key.Trim()] = row.Value;
                        }
                    }

                    var headerDict = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var row in headerRows)
                    {
                        if (!string.IsNullOrWhiteSpace(row.Key))
                        {
                            headerDict[row.Key.Trim()] = row.Value;
                        }
                    }

                    var baseExtra = Props.EditorState?.EditingItem?.PrimaryDefinition.ExtraProperties
                        ?? new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal);

                    var definition = new McpServerDefinition
                    {
                        Id = serverId.Trim(),
                        Transport = transport,
                        Command = isRemoteTransport ? null : command.Trim(),
                        Args = isRemoteTransport ? [] : ParseCommandArgs(argsText),
                        Url = isRemoteTransport ? url.Trim() : null,
                        WorkingDirectory = isRemoteTransport || string.IsNullOrWhiteSpace(workingDir) ? null : workingDir.Trim(),
                        Env = envDict,
                        Headers = headerDict,
                        NativeEnabled = Props.EditorState?.EditingItem?.PrimaryDefinition.NativeEnabled,
                        ExtraProperties = baseExtra
                    };

                    _ = RunSubmitAsync(new SaveEditorRequest(chosenTargets, new[] { definition }, isEdit), args);
                }
                else
                {
                    var parsed = McpJsonSnippetParser.Parse(
                        jsonInput,
                        string.IsNullOrWhiteSpace(jsonDefaultId) ? null : jsonDefaultId);

                    if (!parsed.IsSuccess)
                    {
                        setDialogError(parsed.Errors.Count > 0
                            ? string.Join(" ", parsed.Errors)
                            : "Paste a valid MCP JSON configuration before installing.");
                        args.Cancel = true;
                        return;
                    }

                    _ = RunSubmitAsync(new SaveEditorRequest(chosenTargets, parsed.Servers, IsEdit: false), args);
                }
            }

            string? lang = Props.Language;
            string L(string key) => AppStrings.Get(lang, key);
            string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

            KvRow[] activeKvRows = isRemoteTransport ? headerRows : envRows;
            void UpdateActiveKvRows(Func<KvRow[], KvRow[]> transform)
            {
                if (isRemoteTransport)
                {
                    setHeaderRows(transform(headerRows));
                }
                else
                {
                    setEnvRows(transform(envRows));
                }
            }

            Element RenderKvSection()
            {
                string sectionTitle = isRemoteTransport ? L("Mcp.Dialog.HttpHeaders") : L("Mcp.Dialog.EnvVars");
                string keyPlaceholder = isRemoteTransport ? "Authorization" : "API_KEY";
                string valuePlaceholder = isRemoteTransport ? "Bearer …" : L("Mcp.Dialog.ValuePlaceholder");

                var rowElements = activeKvRows.Select((row, idx) =>
                {
                    var captured = row;
                    bool isSensitive = McpSafetyGuard.IsSensitiveKey(captured.Key);

                    Element valueInput = isSensitive
                        ? PasswordBox(
                                captured.Value,
                                v => UpdateActiveKvRows(list => list.Select(r => r.RowId == captured.RowId ? r with { Value = v } : r).ToArray()),
                                placeholderText: valuePlaceholder)
                            .PasswordRevealMode(PasswordRevealMode.Peek)
                            .Flex(grow: 1, basis: 140)
                            .AutomationId($"McpDialog_KvVal_{idx}")
                            .AutomationName($"Secret value for {captured.Key}")
                        : TextBox(
                                captured.Value,
                                v => UpdateActiveKvRows(list => list.Select(r => r.RowId == captured.RowId ? r with { Value = v } : r).ToArray()),
                                placeholderText: valuePlaceholder)
                            .Flex(grow: 1, basis: 140)
                            .AutomationId($"McpDialog_KvVal_{idx}")
                            .AutomationName($"Value for {captured.Key}");

                    return FlexRow(
                        TextBox(
                            captured.Key,
                            v => UpdateActiveKvRows(list => list.Select(r => r.RowId == captured.RowId ? r with { Key = v } : r).ToArray()),
                            placeholderText: keyPlaceholder)
                            .Flex(grow: 1, basis: 120)
                            .AutomationId($"McpDialog_KvKey_{idx}")
                            .AutomationName($"{sectionTitle} key"),
                        valueInput,
                        Button(Icon(FontIcon(FluentIcons.Delete, 12)), () =>
                            UpdateActiveKvRows(list => list.Where(r => r.RowId != captured.RowId).ToArray()))
                            .SubtleButton()
                            .AutomationId($"McpDialog_KvRemove_{idx}")
                            .AutomationName($"Remove {captured.Key}")
                    ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 6, AlignItems = FlexAlign.Center };
                }).ToArray<Element>();

                return VStack(8,
                    FlexRow(
                        BodyStrong(sectionTitle).Flex(grow: 1),
                        Button(L("Mcp.Dialog.AddRow"), () =>
                            UpdateActiveKvRows(list => [.. list, new KvRow(nextRowIdRef.Current++, string.Empty, string.Empty)]))
                            .SubtleButton()
                            .AutomationId("McpDialog_AddKvRow")
                            .AutomationName($"Add {sectionTitle} row")
                    ) with { AlignItems = FlexAlign.Center },
                    rowElements.Length == 0
                        ? Caption(isRemoteTransport ? L("Mcp.Dialog.NoHttpHeaders") : L("Mcp.Dialog.NoEnvVars")).Foreground(Theme.SecondaryText)
                        : VStack(6, rowElements).HAlign(HorizontalAlignment.Stretch)
                ).HAlign(HorizontalAlignment.Stretch);
            }

            Element targetGrid;
            if (Props.WritableTargets.Count == 0)
            {
                targetGrid = Caption(L("Mcp.Dialog.NoTargets")).Foreground(Theme.SecondaryText);
            }
            else
            {
                const int columnCount = 3;
                int rowCount = (Props.WritableTargets.Count + columnCount - 1) / columnCount;
                var gridCols = Enumerable.Repeat(GridSize.Star(), columnCount).ToArray();
                var gridRows = Enumerable.Repeat(GridSize.Auto, rowCount).ToArray();
                var targetCells = Props.WritableTargets.Select((t, idx) =>
                    CheckBox(
                        selectedTargetIds.Contains(t.TargetId),
                        checkedVal => ToggleTarget(t.TargetId, checkedVal),
                        HStack(6,
                            AgentBrandIcon.RenderMini(t.TargetId, 15).VAlign(VerticalAlignment.Center),
                            TextBlock(t.DisplayName).VAlign(VerticalAlignment.Center)))
                        .AutomationId($"McpDialog_Target_{SafeAutomationId(t.TargetId)}")
                        .AutomationName($"Install to {t.DisplayName}")
                        .WithKey($"dlg-target:{t.TargetId}")
                        .Grid(idx / columnCount, idx % columnCount)).ToArray<Element>();

                targetGrid = (Grid(gridCols, gridRows, targetCells) with
                {
                    ColumnSpacing = 12,
                    RowSpacing = 4
                }).HAlign(HorizontalAlignment.Stretch);
            }

            Element targetCheckboxes = VStack(8,
                BodyStrong(L("Mcp.Dialog.TargetsTitle")),
                targetGrid
            ).HAlign(HorizontalAlignment.Stretch);

            (McpTransportKind Kind, string Label)[] transportOptions =
            [
                (McpTransportKind.Stdio, L("Mcp.Dialog.TransportStdio")),
                (McpTransportKind.StreamableHttp, L("Mcp.Dialog.TransportHttp")),
                (McpTransportKind.Sse, L("Mcp.Dialog.TransportSse"))
            ];
            int transportIndex = Math.Max(0, Array.FindIndex(transportOptions, o => o.Kind == transport));

            Element formBody = VStack(8,
                FormField(
                    TextBox(serverId, v =>
                    {
                        setServerId(v);
                        setDialogError(null);
                        validation.MarkTouched("mcpId");
                    }, placeholderText: L("Mcp.Dialog.ServerIdPlaceholder"))
                        .IsEnabled(!isEdit)
                        .Validate("mcpId", serverId,
                            Validate.Required(L("Mcp.Dialog.ServerIdRequired")),
                            Validate.Must<string>(IsValidServerId, L("Mcp.Dialog.ServerIdInvalid")))
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationId("McpDialog_IdInput")
                        .AutomationName(L("Mcp.Dialog.ServerId")),
                    label: L("Mcp.Dialog.ServerId"),
                    required: !isEdit,
                    description: isEdit ? L("Mcp.Dialog.ServerIdLocked") : L("Mcp.Dialog.ServerIdDesc"),
                    fieldName: "mcpId",
                    showWhen: ShowWhen.WhenTouched),

                FormField(
                    ComboBox(
                        transportOptions.Select(o => o.Label).ToArray(),
                        transportIndex,
                        idx =>
                        {
                            if (idx >= 0 && idx < transportOptions.Length)
                            {
                                setTransport(transportOptions[idx].Kind);
                                setDialogError(null);
                                validation.ClearAll();
                            }
                        })
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationId("McpDialog_TransportInput")
                        .AutomationName(L("Mcp.Dialog.Transport")),
                    label: L("Mcp.Dialog.Transport")),

                ifNot(isRemoteTransport, () =>
                    VStack(8,
                        FormField(
                            TextBox(command, v =>
                            {
                                setCommand(v);
                                setDialogError(null);
                                validation.MarkTouched("mcpCommand");
                            }, placeholderText: "e.g. npx, uvx, node, C:\\Tools\\mcp.exe")
                                .Validate("mcpCommand", command,
                                    Validate.Required(L("Mcp.Dialog.CommandRequired")))
                                .HAlign(HorizontalAlignment.Stretch)
                                .AutomationId("McpDialog_CommandInput")
                                .AutomationName(L("Mcp.Dialog.Command")),
                            label: L("Mcp.Dialog.Command"),
                            required: true,
                            fieldName: "mcpCommand",
                            showWhen: ShowWhen.WhenTouched),

                        FormField(
                            TextBox(argsText, setArgsText, placeholderText: "e.g. -y @upstash/context7-mcp")
                                .TextWrapping(TextWrapping.Wrap)
                                .AcceptsReturn(false)
                                .HAlign(HorizontalAlignment.Stretch)
                                .AutomationId("McpDialog_ArgsInput")
                                .AutomationName(L("Mcp.Dialog.Arguments")),
                            label: L("Mcp.Dialog.Arguments")),

                        FormField(
                            TextBox(workingDir, setWorkingDir, placeholderText: L("Mcp.Dialog.WorkingDirPlaceholder"))
                                .HAlign(HorizontalAlignment.Stretch)
                                .AutomationId("McpDialog_WorkingDirInput")
                                .AutomationName(L("Mcp.Dialog.WorkingDir")),
                            label: L("Mcp.Dialog.WorkingDir"))
                    ).HAlign(HorizontalAlignment.Stretch)),

                ifThen(isRemoteTransport, () =>
                    FormField(
                        TextBox(url, v =>
                        {
                            setUrl(v);
                            setDialogError(null);
                            validation.MarkTouched("mcpUrl");
                        }, placeholderText: "https://example.com/mcp")
                            .Validate("mcpUrl", url,
                                Validate.Required(L("Mcp.Dialog.UrlRequired")),
                                Validate.Must<string>(IsValidMcpUrl, L("Mcp.Dialog.UrlInvalid")))
                            .HAlign(HorizontalAlignment.Stretch)
                            .AutomationId("McpDialog_UrlInput")
                            .AutomationName(L("Mcp.Dialog.EndpointUrl")),
                        label: L("Mcp.Dialog.EndpointUrl"),
                        required: true,
                        fieldName: "mcpUrl",
                        showWhen: ShowWhen.WhenTouched)),

                RenderKvSection()
            ).HAlign(HorizontalAlignment.Stretch);

            Element pasteJsonBody = VStack(12,
                TextBox(jsonInput, v =>
                {
                    setJsonInput(v);
                    setDialogError(null);
                },
                placeholderText: "{\n  \"mcpServers\": {\n    \"context7\": {\n      \"command\": \"npx\",\n      \"args\": [\"-y\", \"@upstash/context7-mcp\"]\n    }\n  }\n}",
                header: L("Mcp.Dialog.PasteJsonHeader"))
                    .AcceptsReturn(true)
                    .TextWrapping(TextWrapping.Wrap)
                    .MinHeight(140)
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId("McpDialog_JsonInput")
                    .AutomationName(L("Mcp.Dialog.PasteJsonHeader")),

                TextBox(jsonDefaultId, v =>
                {
                    setJsonDefaultId(v);
                    setDialogError(null);
                }, placeholderText: L("Mcp.Dialog.FallbackIdPlaceholder"), header: L("Mcp.Dialog.FallbackIdHeader"))
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId("McpDialog_JsonDefaultIdInput")
                    .AutomationName(L("Mcp.Dialog.FallbackIdHeader")),

                ifNotNull(jsonParseResult, parsed =>
                {
                    if (!parsed.IsSuccess)
                    {
                        return (InfoBar(L("Mcp.Dialog.InvalidSnippet"), string.Join(" ", parsed.Errors)).Error() with { IsOpen = true })
                            .IsClosable(false)
                            .AutomationId("McpDialog_JsonErrors");
                    }

                    var previewCards = parsed.Servers.Select(s =>
                    {
                        string endpoint = BuildEndpointPreview(s, revealSecrets: false);
                        return Border(
                            VStack(4,
                                FlexRow(
                                    BodyStrong(s.Id),
                                    AurequoTokens.FluentBadge(FormatTransport(s.Transport), isAccent: true),
                                    ifThen(s.Env.Count > 0, () => AurequoTokens.FluentBadge($"{s.Env.Count} env")),
                                    ifThen(s.Headers.Count > 0, () => AurequoTokens.FluentBadge($"{s.Headers.Count} header(s)"))
                                ) with { Wrap = FlexWrap.Wrap, ColumnGap = 6, RowGap = 4 },
                                ifThen(!string.IsNullOrWhiteSpace(endpoint), () =>
                                    Caption(endpoint)
                                        .FontFamily("Cascadia Mono, Consolas")
                                        .TextWrapping(TextWrapping.Wrap)
                                        .Foreground(Theme.SecondaryText))
                            )
                        )
                        .Padding(10, 8)
                        .CornerRadius(6)
                        .BorderBrush(Theme.CardStroke)
                        .BorderThickness(1)
                        .WithKey($"preview:{s.Id}");
                    }).ToArray<Element>();

                    return VStack(8,
                        ifThen(parsed.Warnings.Count > 0, () =>
                            (InfoBar(L("Mcp.Dialog.CompatNotice"), string.Join(" ", parsed.Warnings)).Warning() with { IsOpen = true })
                                .IsClosable(false)),
                        BodyStrong(Lf("Mcp.Dialog.ParsedPreview", parsed.Servers.Count)),
                        VStack(6, previewCards).HAlign(HorizontalAlignment.Stretch)
                    )
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId("McpDialog_JsonPreview");
                })
            ).HAlign(HorizontalAlignment.Stretch);

            bool canSubmit = !isSubmitting && !Props.IsBusy &&
                (isEdit || modeIndex == 0 || (selectedTargetIds.Count > 0 && (jsonParseResult?.IsSuccess ?? false)));

            Element dialogBody = VStack(10,
                ifNot(isEdit, () =>
                    SelectorBarHelper.SegmentedButtons(
                        [
                            (L("Mcp.Dialog.ModeForm"), FluentIcons.Tool),
                            (L("Mcp.Dialog.ModeJson"), FluentIcons.Code)
                        ],
                        selectedIndex: modeIndex,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx is 0 or 1)
                            {
                                setModeIndex(idx);
                                setDialogError(null);
                                validation.ClearAll();
                            }
                        },
                        automationId: "McpDialog_ModeSelector",
                        automationName: "Add MCP server mode")
                        .HAlign(HorizontalAlignment.Left)),

                ((isEdit || modeIndex == 0) ? formBody : pasteJsonBody)
                    .HAlign(HorizontalAlignment.Stretch),

                Border().Height(1).Background(Theme.DividerStroke),

                targetCheckboxes,

                ifNotNull(dialogError, err =>
                    (InfoBar(L("Mcp.Dialog.CannotSave"), err).Error() with { IsOpen = true })
                        .IsClosable(false)
                        .AutomationId("McpDialog_ErrorBar"))
            )
            .MinWidth(560)
            .HAlign(HorizontalAlignment.Stretch);

            string primaryLabel = (!isEdit && modeIndex == 1)
                ? L("Mcp.Dialog.SubmitInstallJson")
                : (isEdit ? L("Mcp.Dialog.SubmitSave") : L("Mcp.Dialog.SubmitAdd"));

            return (ContentDialog(
                isEdit ? Lf("Mcp.Dialog.EditTitle", Props.EditorState?.EditingItem?.DisplayName) : L("Mcp.Dialog.AddTitle"),
                dialogBody,
                primaryButtonText: primaryLabel) with
            {
                IsOpen = Props.EditorState is not null,
                CloseButtonText = L("Common.Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                OnClosed = _ => Props.OnClose()
            })
            .IsPrimaryButtonEnabled(canSubmit)
            .ConfigureNativeFooter(
                HandlePrimaryClick,
                primaryButtonAutomationId: "McpDialog_ConfirmButton",
                maxWidth: 660,
                maxHeight: 860,
                minWidth: 620)
            .AutomationId("McpDialog");
        }
    }

    private sealed class RemoveMcpDialog : Component<RemoveMcpDialogProps>
    {
        public override Element Render()
        {
            var (selectionState, setSelectionState) = UseState<(string SyncKey, IReadOnlySet<string> Ids)>(("closed", EmptyIdSet));

            McpInventoryItem? item = Props.State?.Item;
            List<McpTargetInstance> removableTargets = item is null
                ? []
                : Props.AllTargets
                    .Where(t => !t.IsReadOnly
                        && item.GetState(t.TargetId) is McpTargetEntryState.Enabled or McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed
                        && !McpSafetyGuard.IsReadOnlyBuiltInServer(t, item.GetNativeKey(t.TargetId), item.GetDefinition(t.TargetId)))
                    .ToList();

            string syncKey = Props.State is { } st
                ? $"open:{st.Sequence}:{st.Item.CanonicalId}:{st.PreselectedTargetId ?? "all"}"
                : "closed";

            IReadOnlySet<string> ComputeInitialSelection()
            {
                if (Props.State is not { } openState)
                {
                    return EmptyIdSet;
                }

                var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(openState.PreselectedTargetId)
                    && removableTargets.Any(t => string.Equals(t.TargetId, openState.PreselectedTargetId, StringComparison.OrdinalIgnoreCase)))
                {
                    next.Add(openState.PreselectedTargetId);
                }
                else
                {
                    foreach (var target in removableTargets)
                    {
                        next.Add(target.TargetId);
                    }
                }
                return next;
            }

            IReadOnlySet<string> selectedTargetIds = string.Equals(selectionState.SyncKey, syncKey, StringComparison.Ordinal)
                ? selectionState.Ids
                : ComputeInitialSelection();

            void ToggleTarget(string targetId, bool isChecked)
            {
                var next = new HashSet<string>(selectedTargetIds, StringComparer.OrdinalIgnoreCase);
                if (isChecked)
                {
                    next.Add(targetId);
                }
                else
                {
                    next.Remove(targetId);
                }
                setSelectionState((syncKey, next));
            }

            void SelectAll() => setSelectionState((syncKey, removableTargets.Select(t => t.TargetId).ToHashSet(StringComparer.OrdinalIgnoreCase)));
            void ClearAll() => setSelectionState((syncKey, EmptyIdSet));

            List<McpTargetInstance> chosenTargets = removableTargets
                .Where(t => selectedTargetIds.Contains(t.TargetId))
                .ToList();

            void HandlePrimaryClick(ContentDialogButtonClickEventArgs args)
            {
                if (item is null || chosenTargets.Count == 0)
                {
                    args.Cancel = true;
                    return;
                }

                Props.OnConfirm(new RemoveRequest(item, chosenTargets));
            }

            string? lang = Props.Language;
            Element targetRows = removableTargets.Count == 0
                ? Caption(AppStrings.Get(lang, "Mcp.Remove.NoTargets"))
                    .Foreground(Theme.SecondaryText)
                : VStack(6, removableTargets.Select(t =>
                    CheckBox(
                        selectedTargetIds.Contains(t.TargetId),
                        checkedVal => ToggleTarget(t.TargetId, checkedVal),
                        HStack(8,
                            AgentBrandIcon.RenderMini(t.TargetId, 16).VAlign(VerticalAlignment.Center),
                            VStack(1,
                                BodyStrong(t.DisplayName),
                                Caption(Path.GetFileName(t.ConfigPath)).Foreground(Theme.SecondaryText))))
                        .AutomationId($"McpRemove_Target_{SafeAutomationId(t.TargetId)}")
                        .AutomationName($"Remove from {t.DisplayName}")
                        .WithKey($"rm-mcp:{t.TargetId}")).ToArray())
                    .HAlign(HorizontalAlignment.Stretch);

            Element body = VStack(10,
                TextBlock(AppStrings.Format(lang, "Mcp.Remove.Message", item?.DisplayName))
                    .TextWrapping(TextWrapping.Wrap)
                    .AutomationId("McpRemove_Message"),
                ifThen(removableTargets.Count > 1, () =>
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        Caption(AppStrings.Format(lang, "Mcp.Remove.SelectedCount", chosenTargets.Count, removableTargets.Count))
                            .Foreground(Theme.SecondaryText)
                            .VAlign(VerticalAlignment.Center)
                            .Grid(0, 0),
                        HStack(4,
                            Button(Caption(AppStrings.Get(lang, "Common.SelectAll")), SelectAll).SubtleButton().Padding(8, 2).AutomationName(AppStrings.Get(lang, "Common.SelectAll")),
                            Button(Caption(AppStrings.Get(lang, "Common.Clear")), ClearAll).SubtleButton().Padding(8, 2).AutomationName(AppStrings.Get(lang, "Common.Clear")))
                            .VAlign(VerticalAlignment.Center)
                            .Grid(0, 1))
                        .HAlign(HorizontalAlignment.Stretch)),
                targetRows
            ).HAlign(HorizontalAlignment.Stretch);

            return (ContentDialog(
                AppStrings.Get(lang, "Mcp.Remove.Title"),
                body,
                primaryButtonText: AppStrings.Get(lang, "Common.Remove")) with
            {
                IsOpen = Props.State is not null,
                CloseButtonText = AppStrings.Get(lang, "Common.Cancel"),
                DefaultButton = ContentDialogButton.None,
                OnClosed = _ => Props.OnClose()
            })
            .IsPrimaryButtonEnabled(chosenTargets.Count > 0 && !Props.IsBusy)
            .ConfigureNativeFooter(
                HandlePrimaryClick,
                primaryButtonAutomationId: "McpRemove_ConfirmButton",
                maxWidth: 540,
                maxHeight: 760)
            .AutomationId("McpRemove_Dialog");
        }
    }

    private static string BuildEndpointPreview(McpServerDefinition def, bool revealSecrets)
    {
        if (!string.IsNullOrWhiteSpace(def.Url))
        {
            return revealSecrets ? def.Url : MaskUrlQuerySecrets(def.Url);
        }

        if (!string.IsNullOrWhiteSpace(def.Command))
        {
            return def.Args.Count > 0
                ? $"{def.Command} {string.Join(' ', def.Args)}"
                : def.Command;
        }

        return string.Empty;
    }

    private static string MaskUrlQuerySecrets(string url)
    {
        int queryIdx = url.IndexOf('?', StringComparison.Ordinal);
        if (queryIdx < 0 || queryIdx >= url.Length - 1)
        {
            return url;
        }

        string prefix = url[..(queryIdx + 1)];
        string query = url[(queryIdx + 1)..];
        string[] pairs = query.Split('&');
        for (int i = 0; i < pairs.Length; i++)
        {
            int eq = pairs[i].IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                string key = pairs[i][..eq];
                string val = pairs[i][(eq + 1)..];
                if (McpSafetyGuard.IsSensitiveKey(key))
                {
                    pairs[i] = $"{key}={McpSafetyGuard.MaskSecretValue(val)}";
                }
            }
        }

        return prefix + string.Join('&', pairs);
    }

    private static string BuildNativeAliasHint(
        McpInventoryItem item,
        IReadOnlyDictionary<string, McpTargetInstance> targetsById)
    {
        var distinctAliases = item.NativeKeyByTarget
            .Where(kv => !string.Equals(kv.Value, item.DisplayName, StringComparison.OrdinalIgnoreCase))
            .Select(kv =>
            {
                string targetName = targetsById.TryGetValue(kv.Key, out var t) ? t.DisplayName : kv.Key;
                return $"{targetName}: {kv.Value}";
            })
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return distinctAliases.Length > 0 ? string.Join(" · ", distinctAliases) : string.Empty;
    }

    private static string BuildResultMessage(string primary, IReadOnlyList<string> warnings) =>
        warnings.Count == 0
            ? primary
            : $"{primary} Warning: {string.Join(" ", warnings)}";

    private static string BuildSettingsDependencyKey(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.Append(settings.ShowBuiltInMcps ? '1' : '0');
        foreach (var kv in (settings.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>()).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("|ag:").Append(kv.Key).Append('=').Append((int)kv.Value);
        }
        foreach (WorkspaceFolderEntry ws in settings.WorkspaceFolders.Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path)))
        {
            sb.Append("|ws:").Append(ws.Path).Append(':').Append(ws.DisplayName);
        }
        return sb.ToString();
    }

    private static string FormatTransport(McpTransportKind kind) => kind switch
    {
        McpTransportKind.Stdio => "Stdio",
        McpTransportKind.StreamableHttp => "Streamable HTTP",
        McpTransportKind.Sse => "SSE",
        _ => "Unknown"
    };

    private static string TransportIcon(McpTransportKind kind) => kind switch
    {
        McpTransportKind.Stdio => FluentIcons.Terminal,
        McpTransportKind.StreamableHttp or McpTransportKind.Sse => FluentIcons.OpenWindow,
        _ => FluentIcons.Tool
    };

    private static bool IsValidServerId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        return !trimmed.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'');
    }

    private static bool IsValidMcpUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (trimmed.Contains("${", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static IReadOnlyList<string> ParseCommandArgs(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        var args = new List<string>();
        var current = new StringBuilder();
        char? quote = null;

        foreach (char c in input.Trim())
        {
            if (quote.HasValue)
            {
                if (c == quote.Value)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    args.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            args.Add(current.ToString());
        }

        return args;
    }

    private static string FormatCommandArgs(IReadOnlyList<string> args) =>
        string.Join(' ', args.Select(a =>
            a.Any(char.IsWhiteSpace) ? $"\"{a.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : a));

    private static string SafeAutomationId(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    private static void MarshalToUi(Action action)
    {
        try
        {
            if (ReactorApp.UIDispatcher is not null)
            {
                if (ReactorApp.UIDispatcher.HasThreadAccess)
                {
                    action();
                }
                else
                {
                    ReactorApp.UIDispatcher.TryEnqueue(() => action());
                }
                return;
            }
        }
        catch
        {
        }

        action();
    }

    private static void TryCopyTextToClipboard(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch
        {
        }
    }

    private static void DefaultOpenConfigFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string resolved = McpSafetyGuard.ResolveFinalTargetPath(path);
        try
        {
            if (File.Exists(resolved))
            {
                ShellFileOpener.OpenWithDialog(resolved);
                return;
            }

            string? dir = Path.GetDirectoryName(resolved);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
            }
        }
        catch
        {
        }
    }
}

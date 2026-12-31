using System.Diagnostics;
using System.IO;
using System.Text;
using Aurequo.App;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Components.Common;
using Aurequo.App.Components.Pages.Skills;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Aurequo.App.Components.Common.FluentSettingsControls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages;

/// <summary>
/// Installed Agent Skills management page with link/folder import, By Skill &amp; By Agent views,
/// metadata-backed updates, and responsive details.
/// </summary>
public class SkillsPage : Component
{
    private static readonly IReadOnlySet<string> EmptyIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly record struct SkillsPageSlice(AppSettings Settings, SkillsScanResult? SkillsInventory);
    private sealed record SkillFeedback(bool IsSuccess, Func<string, string> ResolveTitle, Func<string, string> ResolveMessage);
    private sealed record TargetActionRequest(SkillItem Skill, SkillTargetInstance Target);
    private sealed record UninstallTargetsRequest(SkillItem Skill, SkillTargetInstance[] Targets);
    private sealed record RemoveSkillState(SkillItem Skill, string? PreselectedTargetId, int Sequence);
    private sealed record RemoveSkillDialogProps(
        RemoveSkillState? State,
        bool IsBusy,
        Action<UninstallTargetsRequest> OnConfirm,
        Action OnClose,
        string? Language = null);
    private sealed record SyncAllTargetsRequest(SkillItem Skill, SkillTargetInstance[] Targets);
    private sealed record BulkSkillsRequest(
        BulkTargetOperation Operation,
        IReadOnlyList<SkillItem> Items,
        IReadOnlyList<SkillTargetInstance> Targets);
    private sealed record BulkSkillsSummary(
        BulkTargetOperation Operation,
        int SucceededTargets,
        int TargetCount,
        int SkippedCount,
        IReadOnlyList<string> Errors);

    private readonly AppStore _store;
    private readonly IGitHubSkillsRegistryService _registry;
    private readonly ISkillsScannerService _scanner;
    private readonly ISkillsSyncService _sync;
    private readonly ISkillSourceProviderResolver _providers;
    private readonly SkillImportService _importer;
    private readonly Action<string> _openFolder;
    private readonly Action<string> _openFile;
    private readonly Func<Task<string?>> _pickLocalFolderAsync;

    public SkillsPage() : this(null, null, null, null, null, null, null, null, null) { }

    public SkillsPage(
        AppStore? store,
        ISkillsScannerService? scanner = null,
        ISkillsSyncService? sync = null,
        IGitHubSkillsRegistryService? registry = null,
        Action<string>? openFolder = null,
        ISkillSourceProviderResolver? providers = null,
        SkillImportService? importService = null,
        Action<string>? openFile = null,
        Func<Task<string?>>? pickLocalFolder = null)
    {
        _store = store ?? AppStore.Current;
        _registry = registry ?? new GitHubSkillsRegistryService();
        _providers = providers ?? new SkillSourceProviderResolver(new ISkillSourceProvider[]
        {
            new GitHubSkillSourceProvider(_registry),
            new GitLabSkillSourceProvider()
        });
        _scanner = scanner ?? new SkillsScannerService(_registry, providers: _providers);
        _sync = sync ?? new SkillsSyncService(_scanner, _registry, providers: _providers);
        _importer = importService ?? new SkillImportService(
            _providers,
            _scanner,
            _sync,
            () => _store.GetSnapshot().Settings);
        _openFolder = openFolder ?? DefaultOpenFolder;
        _openFile = openFile ?? DefaultOpenFile;
        _pickLocalFolderAsync = pickLocalFolder ?? (async () =>
            (await PickFolderAsync(new FolderPickerOptions
            {
                Title = AppStrings.Get(_store.GetSnapshot().Settings.Language, "Skills.AddLocalFolder"),
                SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.ComputerFolder
            }))?.Path);
    }

    private SkillsPageSlice ReadSkillsSlice()
    {
        var s = _store.GetSnapshot();
        return new SkillsPageSlice(s.Settings, s.SkillsInventory);
    }

    public override Element Render()
    {
        var state = UseExternalStore(_store.Subscribe, ReadSkillsSlice);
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
            if (route == AppRoute.Skills
                && !string.Equals(renderedLangRef.Current, _store.GetSnapshot().Settings.Language, StringComparison.Ordinal))
            {
                bumpLangSyncNonce(n => n + 1);
            }
        }), Array.Empty<object>());

        // Persisted filters (explicit PersistedScope.Application per REACTOR_PERSIST_001)
        var (sortMode, setSortMode) = UsePersisted("skills.sortMode", "name", PersistedScope.Application);
        var (sortAscending, setSortAscending) = UseState(true);
        var window = UseWindow();
        bool initialTabular = WindowBreakpoints.Matches(window, 1320);
        var (persistedSearch, setPersistedSearch) = UsePersisted("skills.searchQuery", string.Empty, PersistedScope.Application);
        var (persistedTarget, setPersistedTarget) = UsePersisted("skills.targetFilter", "All", PersistedScope.Application);
        var (persistedCategory, setPersistedCategory) = UsePersisted("skills.categoryFilter", "All", PersistedScope.Application);
        var (persistedStatus, setPersistedStatus) = UsePersisted("skills.statusFilter", "All", PersistedScope.Application);

        string searchQuery = !string.IsNullOrEmpty(_store.SessionSkillsSearchQuery) ? _store.SessionSkillsSearchQuery : persistedSearch;
        string selectedTargetFilter = _store.SessionSkillsTargetFilter != "All" ? _store.SessionSkillsTargetFilter : persistedTarget;
        string selectedCategoryFilter = _store.SessionSkillsCategoryFilter != "All" ? _store.SessionSkillsCategoryFilter : persistedCategory;
        string selectedStatusFilter = _store.SessionSkillsStatusFilter != "All" ? _store.SessionSkillsStatusFilter : persistedStatus;

        void setSearchQuery(string val) { _store.SessionSkillsSearchQuery = val; setPersistedSearch(val); }
        void setSelectedTargetFilter(string val) { _store.SessionSkillsTargetFilter = val; setPersistedTarget(val); }
        void setSelectedCategoryFilter(string val) { _store.SessionSkillsCategoryFilter = val; setPersistedCategory(val); }
        void setSelectedStatusFilter(string val) { _store.SessionSkillsStatusFilter = val; setPersistedStatus(val); }

        var searchQueryRef = UseRef(string.Empty);
        searchQueryRef.Current = searchQuery;
        var searchBoxRef = this.UseElementRef<Microsoft.UI.Xaml.Controls.AutoSuggestBox>();
        UseEffect(() =>
        {
            void FocusSearch() => searchBoxRef.Current?.Focus(FocusState.Programmatic);
            if (_store.ConsumePendingSearchFocus())
                FocusSearch();
            _store.SearchFocusRequested += FocusSearch;
            return () => _store.SearchFocusRequested -= FocusSearch;
        }, Array.Empty<object>());

        // Concurrency gate and revision tracking to serialize all scans & mutations safely
        var operationGate = UseMemo(() => new SemaphoreSlim(1, 1), []);
        var (scanNonce, bumpScanNonce) = UseReducer(0);
        var (freshScanEntry, setFreshScanEntry) = UseState<(string DepsKey, int Nonce, SkillsScanResult Result)?>(null, threadSafe: true);
        var (localPreviewScan, setLocalPreviewScan) = UseState<SkillsScanResult?>(null, threadSafe: true);
        var (scanProgress, setScanProgress) = UseState<ScanProgress?>(null, threadSafe: true);
        var (showDelayedRefreshBar, setShowDelayedRefreshBar) = UseState(false, threadSafe: true);
        var (busyText, setBusyText) = UseState<string?>(null, threadSafe: true);
        var (feedback, setInlineFeedback) = UseState<SkillFeedback?>(null, threadSafe: true);
        void setFeedback(SkillFeedback? next)
        {
            if (next is { IsSuccess: true })
            {
                setInlineFeedback(null);
                _store.ShowToast(
                    AppToastTone.Success,
                    next.ResolveTitle,
                    next.ResolveMessage,
                    automationId: "Skills_FeedbackToast");
                return;
            }

            setInlineFeedback(next);
        }
        var (selectedSkillKey, setSelectedSkillKey) = UseState<string?>(null);

        UseEffect(() =>
        {
            void OpenSkill(string catalogKey)
            {
                if (string.IsNullOrWhiteSpace(catalogKey)) return;
                setSearchQuery(string.Empty);
                setSelectedTargetFilter("All");
                setSelectedCategoryFilter("All");
                setSelectedStatusFilter("All");
                setSelectedSkillKey(catalogKey);
            }

            if (_store.ConsumePendingSkillCatalogKey() is { } pendingSkill)
            {
                OpenSkill(pendingSkill);
            }

            return _store.SubscribeOpenSkill(OpenSkill);
        }, Array.Empty<object>());
        var (isLocalImporting, setLocalImporting) = UseState(false, threadSafe: true);
        var (removingSkillState, setRemovingSkillState) = UseState<RemoveSkillState?>(null);
        var removeSeqRef = UseRef(0);
        var (isSelectMode, setIsSelectMode) = UseState(false);
        var (selectedSkillKeys, setSelectedSkillKeys) = UseState(EmptyIdSet);
        var selectedSkillKeysRef = UseRef(selectedSkillKeys);
        selectedSkillKeysRef.Current = selectedSkillKeys;
        var (bulkDialogState, setBulkDialogState) = UseState<BulkTargetActionDialogState?>(null, threadSafe: true);
        var bulkSeqRef = UseRef(0);
        var (isImportDialogOpen, setImportDialogOpen) = UseState(false);
        var (importLink, setImportLink) = UseState(string.Empty);
        var (importCandidates, setImportCandidates) = UseState<IReadOnlyList<SkillImportCandidate>>(Array.Empty<SkillImportCandidate>());
        var (selectedImportIds, setSelectedImportIds) = UseState<string[]>(Array.Empty<string>());
        var (isImportScanning, setImportScanning) = UseState(false);
        var (isImportInstalling, setImportInstalling) = UseState(false);
        var (importError, setImportError) = UseState<string?>(null);
        var (selectedInstallTargetId, setSelectedInstallTargetId) = UseState<string?>(null);
        var importScanCancellation = UseRef<CancellationTokenSource?>(null);

        string settingsDepsKey = BuildSettingsDependencyKey(settings);

        // Read-only scan resource (serialized with operationGate so mutations never race with scans)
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
                            _store.SetSkillsScanProgress(p);
                        }
                    });

                    SkillsScanResult result = await Task.Run(
                        () => _scanner.ScanAsync(
                            settings,
                            forceRefresh: false,
                            progress,
                            onLocalReady: localPreview =>
                            {
                                setLocalPreviewScan(localPreview);
                                _store.SetSkillsInventory(localPreview, persistSnapshot: false);
                            },
                            cancellationToken: ct),
                        ct).ConfigureAwait(false);

                    setLocalPreviewScan(null);
                    setFreshScanEntry(null);
                    _store.SetSkillsInventory(result, persistSnapshot: true);
                    return result;
                }
                finally
                {
                    setScanProgress(null);
                    _store.SetSkillsScanProgress(null);
                    operationGate.Release();
                }
            },
            deps: [settingsDepsKey, scanNonce],
            options: new ResourceOptions(RefetchOnMount: true));

        var updateMutation = UseMutation<TargetActionRequest, bool>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await _sync.UpdateSkillAsync(req.Skill, req.Target, ct).ConfigureAwait(false);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<TargetActionRequest, bool>(
                OnOptimistic: req => setBusyText(LiveLf("Skills.UpdatingBusy", req.Skill.Name, req.Target.DisplayName)),
                OnSuccess: (ok, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(ok
                        ? new SkillFeedback(
                            true,
                            l => AppStrings.Get(l, "Skills.UpdatedTitle"),
                            l => AppStrings.Format(l, "Skills.UpdatedBody", req.Skill.Name, req.Target.DisplayName))
                        : new SkillFeedback(
                            false,
                            l => AppStrings.Get(l, "Skills.UpdateFailedTitle"),
                            l => AppStrings.Format(l, "Skills.UpdateFailedBody", req.Skill.Name, req.Target.DisplayName)));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.UpdateFailedTitle"), _ => $"'{req.Skill.Name}': {ex.Message}"));
                }));

        var uninstallMutation = UseMutation<UninstallTargetsRequest, (int RemovedCount, int RequestedCount)>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int removed = 0;
                    foreach (SkillTargetInstance target in req.Targets)
                    {
                        if (await _sync.UninstallSkillAsync(req.Skill.Id, target, ct).ConfigureAwait(false))
                        {
                            removed++;
                        }
                    }
                    return (removed, req.Targets.Length);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<UninstallTargetsRequest, (int RemovedCount, int RequestedCount)>(
                OnOptimistic: req => setBusyText(req.Targets.Length == 1
                    ? LiveLf("Skills.RemovingOneBusy", req.Skill.Name, req.Targets[0].DisplayName)
                    : LiveLf("Skills.RemovingManyBusy", req.Skill.Name, req.Targets.Length)),
                OnSuccess: (res, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(res.RemovedCount > 0
                        ? new SkillFeedback(
                            true,
                            l => AppStrings.Get(l, "Skills.RemovedTitle"),
                            l =>
                            {
                                string scopeLabel = req.Targets.Length == 1
                                    ? req.Targets[0].DisplayName
                                    : AppStrings.Format(l, "Skills.TargetCountScope", res.RemovedCount);
                                return AppStrings.Format(l, "Skills.RemovedBody", req.Skill.Name, scopeLabel);
                            })
                        : new SkillFeedback(
                            false,
                            l => AppStrings.Get(l, "Skills.RemoveSkippedTitle"),
                            l => AppStrings.Format(l, "Skills.RemoveSkippedBody", req.Skill.Name)));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.RemoveFailedTitle"), _ => $"'{req.Skill.Name}': {ex.Message}"));
                }));

        var updateAllMutation = UseMutation<AppSettings, int>(
            mutator: async (currentSettings, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await _sync.UpdateAllAsync(currentSettings, ct).ConfigureAwait(false);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<AppSettings, int>(
                OnOptimistic: _ => setBusyText(LiveL("Skills.UpdateAllBusy")),
                OnSuccess: (count, _) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(new SkillFeedback(
                        true,
                        l => AppStrings.Get(l, "Skills.UpdateAllDoneTitle"),
                        l => AppStrings.Format(l, "Skills.UpdateAllDoneBody", count)));
                },
                OnError: (ex, _) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.UpdateAllFailedTitle"), _ => ex.Message));
                }));

        var refreshMutation = UseMutation<AppSettings, SkillsScanResult>(
            mutator: async (currentSettings, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    _store.SetIsScanning(true);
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
                            _store.SetSkillsScanProgress(p);
                        }
                    });

                    return await Task.Run(
                        () => _scanner.ScanAsync(
                            currentSettings,
                            forceRefresh: true,
                            progress,
                            onLocalReady: localPreview =>
                            {
                                setLocalPreviewScan(localPreview);
                                _store.SetSkillsInventory(localPreview, persistSnapshot: false);
                            },
                            cancellationToken: ct),
                        ct).ConfigureAwait(false);
                }
                finally
                {
                    setLocalPreviewScan(null);
                    setScanProgress(null);
                    _store.SetSkillsScanProgress(null);
                    _store.SetIsScanning(false);
                    operationGate.Release();
                }
            },
            options: new MutationOptions<AppSettings, SkillsScanResult>(
                OnOptimistic: _ => setBusyText(LiveL("Skills.CheckingUpdatesBusy")),
                OnSuccess: (result, _) =>
                {
                    setBusyText(null);
                    setFreshScanEntry((settingsDepsKey, scanNonce, result));
                    _store.SetSkillsInventory(result);
                    int sourceBacked = result.Skills.Count(skill =>
                        !skill.IsBuiltIn
                        && !skill.IsProjectCustom
                        && !string.IsNullOrWhiteSpace(skill.SourceRepo)
                        && !skill.SourceRepo.Equals("Local Agent", StringComparison.OrdinalIgnoreCase));
                    int trackedRepos = result.Skills
                        .Where(skill => !skill.IsBuiltIn && !skill.IsProjectCustom && !string.IsNullOrWhiteSpace(skill.SourceRepo))
                        .Select(skill => skill.SourceRepo)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Count();
                    int localOnly = Math.Max(0, result.InstalledSkillsCount - sourceBacked);
                    setFeedback(new SkillFeedback(
                        result.Warnings.Count == 0,
                        l => AppStrings.Get(l, "Skills.CheckUpdates.Title"),
                        l =>
                        {
                            string summary = sourceBacked > 0
                                ? AppStrings.Format(l, "Skills.CheckUpdates.SummaryTracked", sourceBacked, trackedRepos, result.UpdateAvailableCount, result.MissingSourceCount)
                                  + (localOnly > 0 ? " " + AppStrings.Format(l, "Skills.CheckUpdates.LocalExtra", localOnly) : string.Empty)
                                : AppStrings.Format(l, "Skills.CheckUpdates.SummaryLocalOnly", result.InstalledSkillsCount);
                            if (result.Warnings.Count > 0)
                            {
                                summary += " " + AppStrings.Format(l, "Skills.CheckUpdates.WarningsSuffix", string.Join(" ", result.Warnings.Distinct(StringComparer.Ordinal)));
                            }
                            return summary;
                        }));
                },
                OnError: (ex, _) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.RefreshFailedTitle"), _ => ex.Message));
                }));

        var syncTargetMutation = UseMutation<TargetActionRequest, bool>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await _sync.InstallSkillAsync(req.Skill, req.Target, ct).ConfigureAwait(false);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<TargetActionRequest, bool>(
                OnOptimistic: req => setBusyText(LiveLf("Skills.SyncingBusy", req.Skill.Name, req.Target.DisplayName)),
                OnSuccess: (ok, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(ok
                        ? new SkillFeedback(true, l => AppStrings.Get(l, "Skills.SyncedTitle"), l => AppStrings.Format(l, "Skills.SyncedBody", req.Skill.Name, req.Target.DisplayName))
                        : new SkillFeedback(false, l => AppStrings.Get(l, "Skills.SyncFailedTitle"), l => AppStrings.Format(l, "Skills.SyncFailedBody", req.Skill.Name, req.Target.DisplayName)));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.SyncFailedTitle"), _ => $"'{req.Skill.Name}': {ex.Message}"));
                }));

        var syncAllTargetsMutation = UseMutation<SyncAllTargetsRequest, int>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int synced = 0;
                    foreach (SkillTargetInstance target in req.Targets)
                    {
                        if (await _sync.InstallSkillAsync(req.Skill, target, ct).ConfigureAwait(false))
                        {
                            synced++;
                        }
                    }
                    return synced;
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<SyncAllTargetsRequest, int>(
                OnOptimistic: req => setBusyText(LiveLf("Skills.SyncAllBusy", req.Skill.Name, req.Targets.Length)),
                OnSuccess: (count, req) =>
                {
                    setBusyText(null);
                    bumpScanNonce(n => n + 1);
                    setFeedback(count > 0
                        ? new SkillFeedback(true, l => AppStrings.Get(l, "Skills.SyncAllDoneTitle"), l => AppStrings.Format(l, "Skills.SyncAllDoneBody", req.Skill.Name, count, req.Targets.Length))
                        : new SkillFeedback(false, l => AppStrings.Get(l, "Skills.SyncSkippedTitle"), l => AppStrings.Format(l, "Skills.SyncSkippedBody", req.Skill.Name)));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.SyncFailedTitle"), _ => $"'{req.Skill.Name}': {ex.Message}"));
                }));

        var bulkSkillsMutation = UseMutation<BulkSkillsRequest, BulkSkillsSummary>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int succeeded = 0;
                    int skipped = 0;
                    var errors = new List<string>();

                    foreach (SkillItem skill in req.Items)
                    {
                        if (skill.IsBuiltIn)
                        {
                            skipped++;
                            continue;
                        }

                        string? primaryLocalSource = skill.UpstreamFiles.Count == 0
                            ? skill.InstalledPaths.Values.FirstOrDefault(Directory.Exists)
                            : null;

                        foreach (SkillTargetInstance target in req.Targets)
                        {
                            if (target.IsReadOnly)
                            {
                                skipped++;
                                continue;
                            }

                            bool isInstalled = skill.InstalledPaths.TryGetValue(target.TargetId, out string? existingPath);

                            if (req.Operation == BulkTargetOperation.InstallTo)
                            {
                                if (isInstalled)
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    if (await _sync.InstallSkillAsync(skill, target, ct).ConfigureAwait(false))
                                    {
                                        succeeded++;
                                    }
                                    else
                                    {
                                        skipped++;
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{skill.Name}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                            else if (req.Operation == BulkTargetOperation.Sync)
                            {
                                if (isInstalled
                                    && skill.UpstreamFiles.Count == 0
                                    && !string.IsNullOrWhiteSpace(primaryLocalSource)
                                    && !string.IsNullOrWhiteSpace(existingPath)
                                    && string.Equals(
                                        SkillSafetyGuard.NormalizePath(existingPath),
                                        SkillSafetyGuard.NormalizePath(primaryLocalSource),
                                        StringComparison.OrdinalIgnoreCase))
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    if (await _sync.InstallSkillAsync(skill, target, ct).ConfigureAwait(false))
                                    {
                                        succeeded++;
                                    }
                                    else
                                    {
                                        skipped++;
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{skill.Name}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                            else
                            {
                                if (!isInstalled)
                                {
                                    skipped++;
                                    continue;
                                }

                                try
                                {
                                    if (await _sync.UninstallSkillAsync(skill.Id, target, ct).ConfigureAwait(false))
                                    {
                                        succeeded++;
                                    }
                                    else
                                    {
                                        skipped++;
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    errors.Add($"{skill.Name}/{target.DisplayName}: {ex.Message}");
                                }
                            }
                        }
                    }

                    return new BulkSkillsSummary(req.Operation, succeeded, req.Targets.Count, skipped, errors);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<BulkSkillsRequest, BulkSkillsSummary>(
                OnOptimistic: req =>
                {
                    string key = req.Operation switch
                    {
                        BulkTargetOperation.InstallTo => "Bulk.Skills.Install.Busy",
                        BulkTargetOperation.Sync => "Bulk.Skills.Sync.Busy",
                        _ => "Bulk.Skills.Delete.Busy"
                    };
                    setBusyText(LiveLf(key, req.Items.Count, req.Targets.Count));
                },
                OnSuccess: (summary, _) =>
                {
                    setBusyText(null);
                    setBulkDialogState(null);
                    bumpScanNonce(n => n + 1);
                    if (summary.SucceededTargets > 0)
                    {
                        setIsSelectMode(false);
                        setSelectedSkillKeys(EmptyIdSet);
                    }

                    string opPrefix = summary.Operation switch
                    {
                        BulkTargetOperation.InstallTo => "Bulk.Skills.Install",
                        BulkTargetOperation.Sync => "Bulk.Skills.Sync",
                        _ => "Bulk.Skills.Delete"
                    };

                    if (summary.SucceededTargets == 0 && summary.Errors.Count == 0)
                    {
                        setFeedback(new SkillFeedback(
                            false,
                            l => AppStrings.Get(l, "Bulk.NoChangesTitle"),
                            l => AppStrings.Get(l, "Bulk.NoChangesBody")));
                        return;
                    }

                    bool isSuccess = summary.Errors.Count == 0;
                    setFeedback(new SkillFeedback(
                        isSuccess,
                        l => AppStrings.Get(l, $"{opPrefix}.DoneTitle"),
                        l =>
                        {
                            string baseMsg = summary.Operation == BulkTargetOperation.InstallTo
                                ? AppStrings.Format(l, $"{opPrefix}.DoneBody", summary.SucceededTargets, summary.TargetCount, summary.SkippedCount)
                                : AppStrings.Format(l, $"{opPrefix}.DoneBody", summary.SucceededTargets, summary.TargetCount);
                            if (summary.Errors.Count > 0)
                            {
                                baseMsg += AppStrings.Format(l, "Bulk.PartialErrorSuffix", summary.Errors.Count, string.Join(" ", summary.Errors.Take(2)));
                            }
                            return baseMsg;
                        }));
                },
                OnError: (ex, req) =>
                {
                    setBusyText(null);
                    setBulkDialogState(null);
                    setFeedback(new SkillFeedback(
                        false,
                        l => AppStrings.Get(l, req.Operation == BulkTargetOperation.Delete ? "Skills.RemoveFailedTitle" : "Skills.SyncFailedTitle"),
                        _ => ex.Message));
                }));

        bool isMutating = updateMutation.IsPending
            || uninstallMutation.IsPending
            || updateAllMutation.IsPending
            || refreshMutation.IsPending
            || syncTargetMutation.IsPending
            || syncAllTargetsMutation.IsPending
            || bulkSkillsMutation.IsPending
            || isLocalImporting
            || isImportScanning
            || isImportInstalling;

        SkillsScanResult? resourceScanResult = scanResource switch
        {
            AsyncValue<SkillsScanResult>.Data d => d.Value,
            AsyncValue<SkillsScanResult>.Reloading r => r.Previous,
            _ => null
        };
        SkillsScanResult? freshScanResult = freshScanEntry is { } entry
            && string.Equals(entry.DepsKey, settingsDepsKey, StringComparison.Ordinal)
            && entry.Nonce == scanNonce
            ? entry.Result
            : null;
        SkillsScanResult? scanResult = freshScanResult ?? resourceScanResult ?? localPreviewScan ?? state.SkillsInventory;

        bool isScanning = scanResource is AsyncValue<SkillsScanResult>.Loading
            or AsyncValue<SkillsScanResult>.Reloading;
        bool hasScanResult = scanResult is not null;
        bool isCheckingUpstream = scanProgress?.Stage == ScanStage.CheckingUpstream;

        // Show SWR compact progress bar immediately during upstream network checks, or after 250ms for local refreshes.
        UseEffect(() =>
        {
            if (!isScanning || !hasScanResult)
            {
                setShowDelayedRefreshBar(false);
                return static () => { };
            }

            if (isCheckingUpstream)
            {
                setShowDelayedRefreshBar(true);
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
        }, isScanning, hasScanResult, isCheckingUpstream);

        int syncedUpdateCount = scanResult?.UpdateAvailableCount ?? -1;
        SkillItem[] missingSourceSkills = scanResult?.Skills
            .Where(skill => skill.InstanceStatuses.Values.Any(status => status == SkillUpdateStatus.MissingSource))
            .ToArray() ?? [];
        string missingSourceKey = string.Join('\n', missingSourceSkills.Select(skill => skill.CatalogKey).Order(StringComparer.OrdinalIgnoreCase));
        UseEffect(() =>
        {
            if (syncedUpdateCount >= 0)
            {
                _store.SetSkillUpdatesAvailableCount(syncedUpdateCount);
            }
            if (scanResult is not null)
            {
                _store.SetMissingSourceSkills(missingSourceSkills);
            }
        }, syncedUpdateCount, missingSourceKey);

        void TriggerUpdate(SkillItem skill, SkillTargetInstance target)
        {
            if (isMutating || isScanning) return;
            _ = updateMutation.RunAsync(new TargetActionRequest(skill, target));
        }

        void TriggerUninstallTargets(SkillItem skill, SkillTargetInstance[] selectedTargets)
        {
            if (isMutating || isScanning || selectedTargets.Length == 0) return;
            _ = uninstallMutation.RunAsync(new UninstallTargetsRequest(skill, selectedTargets));
        }

        void OpenRemoveSkillDialog(SkillItem skill, string? preselectedTargetId = null)
        {
            setRemovingSkillState(new RemoveSkillState(skill, preselectedTargetId, ++removeSeqRef.Current));
        }

        void TriggerSyncToTarget(SkillItem skill, SkillTargetInstance target)
        {
            if (isMutating || isScanning) return;
            _ = syncTargetMutation.RunAsync(new TargetActionRequest(skill, target));
        }

        void TriggerSyncAllTargets(SkillItem skill, SkillTargetInstance[] missingTargets)
        {
            if (isMutating || isScanning || missingTargets.Length == 0) return;
            _ = syncAllTargetsMutation.RunAsync(new SyncAllTargetsRequest(skill, missingTargets));
        }

        void TriggerUpdateAll()
        {
            if (isMutating || isScanning) return;
            _ = updateAllMutation.RunAsync(settings);
        }

        void TriggerRefresh()
        {
            if (isMutating || isScanning) return;
            _ = refreshMutation.RunAsync(settings);
        }

        var refreshActionRef = UseRef<Action>(() => { });
        refreshActionRef.Current = TriggerRefresh;

        // Subscribe to global TitleBar Rescan (Ctrl+R) / Tray Rescan — scans installed skills and checks updates
        UseEffect(() => _store.SubscribeRescan(() => refreshActionRef.Current()), Array.Empty<object>());

        // Close open modal dialogs when navigating away from Agent Skills (page stays cached by NavigationHost)
        UseEffect(() => _store.SubscribeNavigation(route =>
        {
            if (route != AppRoute.Skills)
            {
                setImportDialogOpen(false);
                setRemovingSkillState(null);
                setBulkDialogState(null);
            }
        }), Array.Empty<object>());


        var allSkills = scanResult?.Skills ?? (IReadOnlyList<SkillItem>)[];
        var targets = scanResult?.Targets ?? (IReadOnlyList<SkillTargetInstance>)[];

        // Dynamic target filter options
        var targetFilterItems = new List<(string Key, string Label)> { ("All", L("Skills.Filter.AllAgents")) };
        foreach (SkillTargetInstance target in targets)
        {
            if (target.IsReadOnly && !settings.ShowBuiltInAgentSkills)
            {
                continue;
            }
            targetFilterItems.Add((target.TargetId, target.DisplayName));
        }
        int targetFilterIndex = Math.Max(0, targetFilterItems.FindIndex(t =>
            string.Equals(t.Key, selectedTargetFilter, StringComparison.OrdinalIgnoreCase)));

        // Dynamic source and plugin filters for the installed list.
        var categoryFilterItems = new List<(string Key, string Label)> { ("All", L("Skills.Filter.AllSources")) };
        foreach (string plugin in allSkills.Select(skill => skill.PluginName)
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)!)
        {
            categoryFilterItems.Add(($"plugin:{plugin}", $"Plugin: {plugin}"));
        }
        foreach (string repo in allSkills.Select(skill => skill.SourceRepo)
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            categoryFilterItems.Add(($"repo:{repo}", repo));
        }
        int categoryFilterIndex = Math.Max(0, categoryFilterItems.FindIndex(c =>
            string.Equals(c.Key, selectedCategoryFilter, StringComparison.OrdinalIgnoreCase)));

        // Dynamic status filter options
        (string Key, string Label)[] statusFilterItems =
        [
            ("All", L("Skills.Filter.AllStatuses")),
            (nameof(SkillUpdateStatus.UpdateAvailable), L("Skills.Status.UpdateAvailable")),
            (nameof(SkillUpdateStatus.UpToDate), L("Skills.Status.UpToDate")),
            (nameof(SkillUpdateStatus.ModifiedLocally), L("Skills.Status.ModifiedLocally")),
            (nameof(SkillUpdateStatus.ProjectCustomProtected), L("Skills.Filter.ProtectedCustom")),
            (nameof(SkillUpdateStatus.BuiltInReadOnly), L("Skills.Status.BuiltIn")),
            (nameof(SkillUpdateStatus.MissingSource), L("Skills.Status.MissingSource"))
        ];
        int statusFilterIndex = Math.Max(0, Array.FindIndex(statusFilterItems, s =>
            string.Equals(s.Key, selectedStatusFilter, StringComparison.OrdinalIgnoreCase)));

        string activeTargetKey = targetFilterItems[targetFilterIndex].Key;
        string activeCategoryKey = categoryFilterItems[categoryFilterIndex].Key;
        string activeStatusKey = statusFilterItems[statusFilterIndex].Key;

        // Suggestions for AutoSuggestBox
        string[] searchSuggestions = string.IsNullOrWhiteSpace(searchQuery)
            ? []
            : allSkills
                .SelectMany(s => new[] { s.Name, s.Id, s.SourceRepo, s.Group })
                .Where(val => !string.IsNullOrWhiteSpace(val) && val.Contains(searchQuery.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToArray();

        bool MatchesFilters(SkillItem s)
        {
            if (activeCategoryKey.StartsWith("plugin:", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s.PluginName, activeCategoryKey["plugin:".Length..], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (activeCategoryKey.StartsWith("repo:", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s.SourceRepo, activeCategoryKey["repo:".Length..], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.Equals(activeTargetKey, "All", StringComparison.OrdinalIgnoreCase))
            {
                if (!s.TargetInstances.Any(t => string.Equals(t.TargetId, activeTargetKey, StringComparison.OrdinalIgnoreCase))
                    || s.GetStatus(activeTargetKey) == SkillUpdateStatus.NotInstalled)
                {
                    return false;
                }
            }

            if (!string.Equals(activeStatusKey, "All", StringComparison.OrdinalIgnoreCase)
                && Enum.TryParse<SkillUpdateStatus>(activeStatusKey, out var expectedStatus))
            {
                if (!string.Equals(activeTargetKey, "All", StringComparison.OrdinalIgnoreCase))
                {
                    if (s.GetStatus(activeTargetKey) != expectedStatus)
                    {
                        return false;
                    }
                }
                else
                {
                    bool anyMatchingStatus = s.InstanceStatuses.Values.Any(st => st == expectedStatus);
                    if (!anyMatchingStatus)
                    {
                        return false;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string q = searchQuery.Trim();
                bool matches = s.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (s.PluginName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                    || s.Group.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.SourceRepo.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    return false;
                }
            }

            return true;
        }

        static string GetSkillSourceGroup(SkillItem skill) =>
            !string.IsNullOrWhiteSpace(skill.PluginName)
                ? skill.PluginName!
                : !string.IsNullOrWhiteSpace(skill.SourceRepo)
                    ? skill.SourceRepo
                    : skill.IsBuiltIn ? "Built-in" : "Local custom";

        string installedSkillsFilterKey = $"{searchQuery}\n{activeTargetKey}\n{activeCategoryKey}\n{activeStatusKey}\n{sortMode}\n{sortAscending}";
        var installedSkills = UseMemo(() =>
        {
            var filteredSkills = allSkills
                .Where(s => s.IsInstalledAnywhere && MatchesFilters(s));

            return ((sortMode, sortAscending) switch
            {
                ("source", true) => filteredSkills
                    .OrderBy(GetSkillSourceGroup, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
                ("source", false) => filteredSkills
                    .OrderByDescending(GetSkillSourceGroup, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
                ("targets", true) => filteredSkills
                    .OrderBy(s => s.InstalledPaths.Count)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
                ("targets", false) => filteredSkills
                    .OrderByDescending(s => s.InstalledPaths.Count)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
                ("name", false) => filteredSkills
                    .OrderByDescending(s => s.Name, StringComparer.OrdinalIgnoreCase),
                _ => filteredSkills.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            }).ToList();
        }, scanResult, installedSkillsFilterKey);

        if (isScanning && scanResult is null)
        {
            return SkillsEntryPage.Loading(lang);
        }

        var selectedSkill = installedSkills.FirstOrDefault(skill =>
            string.Equals(skill.CatalogKey, selectedSkillKey, StringComparison.OrdinalIgnoreCase))
            ?? installedSkills.FirstOrDefault();

        async Task ImportLocalFolderAsync()
        {
            if (isMutating || isScanning) return;

            string? pickedPath = await _pickLocalFolderAsync();
            if (string.IsNullOrWhiteSpace(pickedPath))
            {
                return;
            }

            SkillTargetInstance? target = targets.FirstOrDefault(candidate =>
                !candidate.IsReadOnly && candidate.AgentTarget == settings.DefaultSkillInstallTarget)
                ?? targets.FirstOrDefault(candidate => !candidate.IsReadOnly);
            if (target is null)
            {
                setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.LocalImportFolderFailedTitle"), l => AppStrings.Get(l, "Skills.LocalImportNoWritable")));
                return;
            }

            string[] skillDirs = DiscoverLocalSkillDirectories(pickedPath);
            if (skillDirs.Length == 0)
            {
                setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.LocalImportNoneFoundTitle"), l => AppStrings.Format(l, "Skills.LocalImportNoneFoundBody", pickedPath)));
                return;
            }

            setLocalImporting(true);
            setBusyText(LiveLf("Skills.LocalImportBusy", skillDirs.Length, target.DisplayName));
            bool acquired = false;
            try
            {
                await operationGate.WaitAsync();
                acquired = true;
                int importedCount = 0;

                foreach (string skillDir in skillDirs)
                {
                    string folderId = Path.GetFileName(skillDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrWhiteSpace(folderId))
                    {
                        continue;
                    }

                    SkillManifest manifest = SkillManifestParser.ParseDirectory(skillDir, folderId);
                    var localSkill = new SkillItem
                    {
                        Id = folderId,
                        Name = manifest.Name,
                        Description = manifest.Description,
                        Group = "Custom",
                        SourceRepo = string.Empty,
                        RelativeSourcePath = string.Empty,
                        License = manifest.License,
                        Compatibility = manifest.Compatibility,
                        Metadata = manifest.Metadata,
                        AllowedTools = manifest.AllowedTools,
                        MarkdownBody = manifest.MarkdownBody,
                        InstalledPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["__local_import__"] = skillDir
                        }
                    };

                    if (await _sync.InstallSkillAsync(localSkill, target))
                    {
                        importedCount++;
                    }
                }

                setFeedback(new SkillFeedback(
                    importedCount > 0,
                    l => importedCount > 0 ? AppStrings.Get(l, "Skills.LocalImportDoneTitle") : AppStrings.Get(l, "Skills.LocalImportFailedTitle"),
                    l => importedCount > 0
                        ? AppStrings.Format(l, "Skills.LocalImportDoneBody", importedCount, target.DisplayName)
                        : AppStrings.Format(l, "Skills.LocalImportFailedBody", pickedPath)));
                if (importedCount > 0)
                {
                    bumpScanNonce(n => n + 1);
                }
            }
            catch (Exception exception)
            {
                setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.LocalImportFolderFailedTitle"), _ => exception.Message));
            }
            finally
            {
                if (acquired) operationGate.Release();
                setBusyText(null);
                setLocalImporting(false);
            }
        }

        void OpenImportDialog()
        {
            var defaultTarget = targets.FirstOrDefault(target =>
                !target.IsReadOnly && target.AgentTarget == settings.DefaultSkillInstallTarget)
                ?? targets.FirstOrDefault(target => !target.IsReadOnly);
            setSelectedInstallTargetId(defaultTarget?.TargetId);
            setImportCandidates(Array.Empty<SkillImportCandidate>());
            setSelectedImportIds(Array.Empty<string>());
            setImportError(null);
            setImportDialogOpen(true);
        }

        void CloseImportDialog()
        {
            importScanCancellation.Current?.Cancel();
            setImportDialogOpen(false);
        }

        async Task ScanImportAsync()
        {
            if (isImportScanning || isImportInstalling || string.IsNullOrWhiteSpace(importLink)) return;

            var cancellation = new CancellationTokenSource();
            importScanCancellation.Current?.Cancel();
            importScanCancellation.Current = cancellation;
            setImportScanning(true);
            setImportError(null);
            setImportCandidates(Array.Empty<SkillImportCandidate>());
            setSelectedImportIds(Array.Empty<string>());
            bool acquired = false;
            try
            {
                await operationGate.WaitAsync(cancellation.Token);
                acquired = true;
                IReadOnlyList<SkillImportCandidate> candidates = await _importer.ScanAsync(importLink, cancellation.Token);
                setImportCandidates(candidates);
                if (candidates.Count == 0)
                {
                    setImportError("No SKILL.md files were found in this repository or selected subfolder.");
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                setImportError("Scan cancelled.");
            }
            catch (Exception exception)
            {
                setImportError(exception.Message);
            }
            finally
            {
                if (acquired) operationGate.Release();
                setImportScanning(false);
                if (ReferenceEquals(importScanCancellation.Current, cancellation))
                {
                    importScanCancellation.Current = null;
                }
                cancellation.Dispose();
            }
        }

        void ToggleImportCandidate(string candidateKey, bool selected)
        {
            var updated = selectedImportIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (selected) updated.Add(candidateKey);
            else updated.Remove(candidateKey);
            setSelectedImportIds(updated.ToArray());
        }

        static bool IsCandidateInstalledOnTarget(SkillImportCandidate candidate, string? targetId) =>
            candidate.EffectiveInstalledTargets.Count > 0
                ? candidate.IsInstalledOnTarget(targetId)
                : candidate.AlreadyInstalled;

        void ToggleImportGroup(string? pluginName, bool selected)
        {
            var updated = selectedImportIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (SkillImportCandidate candidate in importCandidates.Where(candidate =>
                         string.Equals(candidate.PluginName, pluginName, StringComparison.OrdinalIgnoreCase)
                         && !IsCandidateInstalledOnTarget(candidate, selectedInstallTargetId)))
            {
                if (selected) updated.Add(candidate.Key);
                else updated.Remove(candidate.Key);
            }
            setSelectedImportIds(updated.ToArray());
        }

        void HandleImportTargetChanged(string targetId)
        {
            setSelectedInstallTargetId(targetId);
            var candidateByKey = importCandidates.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);
            setSelectedImportIds(selectedImportIds
                .Where(id => !candidateByKey.TryGetValue(id, out var cand) || !IsCandidateInstalledOnTarget(cand, targetId))
                .ToArray());
        }

        async Task InstallSelectedAsync()
        {
            if (isImportInstalling || isImportScanning) return;
            SkillTargetInstance? target = targets.FirstOrDefault(candidate =>
                !candidate.IsReadOnly && string.Equals(candidate.TargetId, selectedInstallTargetId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                setImportError(L("Skills.Import.ChooseWritableTarget"));
                return;
            }

            var selected = importCandidates
                .Where(candidate => !IsCandidateInstalledOnTarget(candidate, target.TargetId)
                    && selectedImportIds.Contains(candidate.Key, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            if (selected.Length == 0)
            {
                setImportError(L("Skills.Import.SelectAtLeastOne"));
                return;
            }

            setImportInstalling(true);
            setImportError(null);
            bool acquired = false;
            try
            {
                await operationGate.WaitAsync();
                acquired = true;
                SkillImportResult result = await _importer.InstallAsync(selected, target);
                var succeededIds = result.Items
                    .Where(item => item.Installed)
                    .Select(item => item.SkillId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (result.InstalledCount > 0)
                {
                    var installedEntry = new SkillImportInstalledTarget(target.TargetId, target.AgentTarget, target.DisplayName, target.IsReadOnly);
                    var updatedCandidates = importCandidates.Select(candidate =>
                    {
                        if (!succeededIds.Contains(candidate.Entry.SkillId)
                            || !selected.Any(sel => string.Equals(sel.Key, candidate.Key, StringComparison.OrdinalIgnoreCase)))
                        {
                            return candidate;
                        }

                        var nextTargets = candidate.EffectiveInstalledTargets
                            .Concat((SkillImportInstalledTarget[])[installedEntry])
                            .DistinctBy(t => t.TargetId, StringComparer.OrdinalIgnoreCase)
                            .OrderBy(t => t.IsReadOnly ? 1 : 0)
                            .ThenBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        return candidate with
                        {
                            AlreadyInstalled = true,
                            InstalledTargets = nextTargets
                        };
                    }).ToArray();
                    setImportCandidates(updatedCandidates);
                    setSelectedImportIds(selectedImportIds
                        .Where(id => !selected.Any(sel => string.Equals(sel.Key, id, StringComparison.OrdinalIgnoreCase) && succeededIds.Contains(sel.Entry.SkillId)))
                        .ToArray());
                    bumpScanNonce(n => n + 1);
                }

                if (result.FailedCount > 0)
                {
                    string[] errorDetails = result.Items
                        .Where(item => !item.Installed && !item.Skipped && !string.IsNullOrWhiteSpace(item.Error))
                        .Select(item => item.Error!)
                        .Distinct(StringComparer.Ordinal)
                        .Take(2)
                        .ToArray();
                    string detailSuffix = errorDetails.Length > 0
                        ? " " + string.Join(" · ", errorDetails)
                        : string.Empty;
                    setImportError(Lf("Skills.Import.PartialFailed", result.InstalledCount, result.FailedCount, detailSuffix));
                    setImportDialogOpen(true);
                }
                else
                {
                    setFeedback(new SkillFeedback(
                        true,
                        l => AppStrings.Get(l, "Skills.Import.SuccessTitle"),
                        l => AppStrings.Format(l, "Skills.Import.SuccessSummary", result.InstalledCount, target.DisplayName, result.SkippedCount)));
                    setImportDialogOpen(false);
                }
            }
            catch (Exception exception)
            {
                setImportError(exception.Message);
                setImportDialogOpen(true);
            }
            finally
            {
                if (acquired) operationGate.Release();
                setImportInstalling(false);
            }
        }

        async Task KeepAsLocalAsync(SkillItem skill, IReadOnlyList<SkillTargetInstance> missingTargets)
        {
            if (isMutating || isScanning) return;
            setBusyText(LiveLf("Skills.KeepLocalBusy", skill.Name));
            bool acquired = false;
            try
            {
                await operationGate.WaitAsync();
                acquired = true;
                int changed = 0;
                foreach (SkillTargetInstance target in missingTargets)
                {
                    if (await _sync.KeepSkillAsLocalAsync(skill, target)) changed++;
                }
                setFeedback(new SkillFeedback(
                    changed > 0,
                    l => changed > 0 ? AppStrings.Get(l, "Skills.KeepLocalDoneTitle") : AppStrings.Get(l, "Skills.KeepLocalNoChangeTitle"),
                    l => changed > 0
                        ? AppStrings.Format(l, "Skills.KeepLocalDoneBody", skill.Name, changed)
                        : AppStrings.Format(l, "Skills.KeepLocalNoChangeBody", skill.Name)));
                bumpScanNonce(n => n + 1);
            }
            catch (Exception exception)
            {
                setFeedback(new SkillFeedback(false, l => AppStrings.Get(l, "Skills.KeepLocalFailedTitle"), _ => exception.Message));
            }
            finally
            {
                if (acquired) operationGate.Release();
                setBusyText(null);
            }
        }

        static SkillUpdateStatus SelectPrimaryStatus(SkillItem skill)
        {
            SkillUpdateStatus[] statuses = skill.InstanceStatuses.Values.ToArray();
            if (statuses.Contains(SkillUpdateStatus.MissingSource)) return SkillUpdateStatus.MissingSource;
            if (statuses.Contains(SkillUpdateStatus.UpdateAvailable)) return SkillUpdateStatus.UpdateAvailable;
            if (statuses.Contains(SkillUpdateStatus.ModifiedLocally)) return SkillUpdateStatus.ModifiedLocally;
            if (statuses.Contains(SkillUpdateStatus.BuiltInReadOnly)) return SkillUpdateStatus.BuiltInReadOnly;
            if (statuses.Contains(SkillUpdateStatus.ProjectCustomProtected)) return SkillUpdateStatus.ProjectCustomProtected;
            return SkillUpdateStatus.UpToDate;
        }

        Element RenderSkillRow(SkillItem skill)
        {
            var writableInstalled = skill.TargetInstances
                .Where(target => !target.IsReadOnly && skill.InstalledPaths.ContainsKey(target.TargetId))
                .ToArray();
            var updatableTargets = writableInstalled
                .Where(target => skill.GetStatus(target.TargetId) == SkillUpdateStatus.UpdateAvailable)
                .ToArray();
            var syncMissingTargets = skill.IsBuiltIn
                ? Array.Empty<SkillTargetInstance>()
                : targets.Where(target => !target.IsReadOnly && !skill.InstalledPaths.ContainsKey(target.TargetId)).ToArray();
            string? primaryDir = ResolveSkillPrimaryDirectory(skill);
            string? primarySkillFile = !string.IsNullOrWhiteSpace(primaryDir)
                ? Path.Combine(primaryDir, "SKILL.md")
                : null;

            return SkillRow.Render(new SkillRowProps(
                $"Skill_Row_{SafeAutomationId(skill.CatalogKey)}",
                skill,
                string.Equals(skill.CatalogKey, selectedSkill?.CatalogKey, StringComparison.OrdinalIgnoreCase),
                () => setSelectedSkillKey(skill.CatalogKey),
                TabularColumns: true,
                OnUpdate: updatableTargets.Length > 0 ? () => TriggerUpdate(skill, updatableTargets[0]) : null,
                OnOpenFolder: !string.IsNullOrWhiteSpace(primaryDir) ? () => _openFolder(primaryDir) : null,
                OnOpenSkillFile: !string.IsNullOrWhiteSpace(primarySkillFile) ? () => _openFile(primarySkillFile) : null,
                OnSyncAll: syncMissingTargets.Length > 0 ? () => TriggerSyncAllTargets(skill, syncMissingTargets) : null,
                OnRemove: writableInstalled.Length > 0 ? () => OpenRemoveSkillDialog(skill, preselectedTargetId: null) : null,
                CanRemove: !skill.IsBuiltIn && writableInstalled.Length > 0,
                IsBusy: isMutating || isScanning,
                Language: lang,
                IsSelectMode: isSelectMode,
                IsChecked: selectedSkillKeys.Contains(skill.CatalogKey),
                OnCheckedChanged: nextChecked =>
                {
                    var next = new HashSet<string>(selectedSkillKeysRef.Current, StringComparer.OrdinalIgnoreCase);
                    if (nextChecked) next.Add(skill.CatalogKey);
                    else next.Remove(skill.CatalogKey);
                    setSelectedSkillKeys(next);
                },
                Window: window));
        }

        Element RenderSkillDetail(SkillItem skill)
        {
            string safeKey = SafeAutomationId(skill.CatalogKey);
            var installedTargets = skill.TargetInstances
                .Where(target => !target.IsReadOnly && skill.InstalledPaths.ContainsKey(target.TargetId))
                .ToArray();
            var updateTargets = installedTargets
                .Where(target => skill.GetStatus(target.TargetId) == SkillUpdateStatus.UpdateAvailable)
                .ToArray();
            var missingTargets = installedTargets
                .Where(target => skill.GetStatus(target.TargetId) == SkillUpdateStatus.MissingSource)
                .ToArray();
            var actions = new List<Element>();

            if (updateTargets.Length == 1)
            {
                actions.Add(Button(HStack(6, Icon(FontIcon(FluentIcons.Download, 12)), Caption(L("Common.Update")).SemiBold()), () => TriggerUpdate(skill, updateTargets[0]))
                    .AccentButton()
                    .IsEnabled(!isMutating && !isScanning)
                    .AutomationId($"Skill_Update_{safeKey}")
                    .AutomationName($"Update {skill.Name}"));
            }
            else if (updateTargets.Length > 1)
            {
                var updateItems = updateTargets.Select(target =>
                    MenuItem(target.DisplayName, () => TriggerUpdate(skill, target), FluentIcons.Download)
                        with { IsEnabled = !isMutating && !isScanning }).ToArray();
                actions.Add(DropDownButton(HStack(6, Icon(FontIcon(FluentIcons.Download, 12)), Caption(L("Common.Update")).SemiBold()), MenuItems(updateItems))
                    .AccentButton()
                    .IsEnabled(!isMutating && !isScanning)
                    .AutomationId($"Skill_Update_{safeKey}")
                    .AutomationName($"Update {skill.Name} on an agent"));
            }

            if (missingTargets.Length > 0)
            {
                actions.Add(Button(L("Skills.KeepAsLocal"), () => _ = KeepAsLocalAsync(skill, missingTargets))
                    .IsEnabled(!isMutating && !isScanning)
                    .AutomationId($"Skill_KeepLocal_{safeKey}"));
            }

            if (installedTargets.Length == 1)
            {
                string path = skill.InstalledPaths[installedTargets[0].TargetId];
                actions.Add(Button(HStack(6, Icon(FontIcon(FluentIcons.Folder, 12)), Caption(L("Skills.Context.OpenFolder"))), () => _openFolder(path))
                    .AutomationId($"Skill_OpenFolder_{safeKey}")
                    .AutomationName($"Open folder for {skill.Name}"));
            }
            else if (installedTargets.Length > 1)
            {
                var openItems = installedTargets.Select(target =>
                    MenuItem(target.DisplayName, () => _openFolder(skill.InstalledPaths[target.TargetId]), FluentIcons.Folder))
                    .ToArray();
                actions.Add(DropDownButton(HStack(6, Icon(FontIcon(FluentIcons.Folder, 12)), Caption(L("Skills.Context.OpenFolder"))), MenuItems(openItems))
                    .AutomationId($"Skill_OpenFolder_{safeKey}")
                    .AutomationName($"Open folder for {skill.Name}"));
            }

            if (installedTargets.Length > 0)
            {
                actions.Add(Button(HStack(6, Icon(FontIcon(FluentIcons.Delete, 12)), Caption(L("Common.Remove"))), () => OpenRemoveSkillDialog(skill, preselectedTargetId: null))
                    .IsEnabled(!isMutating && !isScanning)
                    .AutomationId($"Skill_Remove_{safeKey}")
                    .AutomationName($"Remove {skill.Name} from selected agents"));
            }

            string[] targetNames = installedTargets.Select(target => target.DisplayName).ToArray();
            SkillUpdateStatus status = SelectPrimaryStatus(skill);

            var targetMatrix = new List<SkillTargetSyncItem>();
            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<SkillTargetInstance> matrixCandidates = skill.IsBuiltIn
                ? skill.TargetInstances.Where(t => skill.InstalledPaths.ContainsKey(t.TargetId))
                : skill.TargetInstances
                    .Where(t => skill.InstalledPaths.ContainsKey(t.TargetId))
                    .Concat(targets.Where(t => !t.IsReadOnly));

            foreach (SkillTargetInstance target in matrixCandidates)
            {
                if (!seenTargets.Add(target.TargetId))
                {
                    continue;
                }

                bool isInstalledOnTarget = skill.InstalledPaths.TryGetValue(target.TargetId, out string? installedPath);
                SkillUpdateStatus targetStatus = isInstalledOnTarget
                    ? skill.GetStatus(target.TargetId)
                    : SkillUpdateStatus.NotInstalled;

                targetMatrix.Add(new SkillTargetSyncItem(
                    Target: target,
                    IsInstalled: isInstalledOnTarget,
                    Status: targetStatus,
                    InstalledPath: installedPath,
                    OnOpenFolder: isInstalledOnTarget && !string.IsNullOrWhiteSpace(installedPath)
                        ? () => _openFolder(installedPath)
                        : null,
                    OnSyncInstall: !isInstalledOnTarget && !target.IsReadOnly && !skill.IsBuiltIn
                        ? () => TriggerSyncToTarget(skill, target)
                        : null,
                    OnUpdate: isInstalledOnTarget && targetStatus == SkillUpdateStatus.UpdateAvailable && !target.IsReadOnly
                        ? () => TriggerUpdate(skill, target)
                        : null,
                    OnRemove: isInstalledOnTarget && !target.IsReadOnly && !skill.IsBuiltIn
                        ? () => OpenRemoveSkillDialog(skill, preselectedTargetId: target.TargetId)
                        : null));
            }

            SkillTargetInstance[] missingWritableTargets = targetMatrix
                .Where(item => !item.IsInstalled && item.OnSyncInstall is not null)
                .Select(item => item.Target)
                .ToArray();

            string? primaryDir = ResolveSkillPrimaryDirectory(skill);
            string? primarySkillFile = !string.IsNullOrWhiteSpace(primaryDir)
                ? Path.Combine(primaryDir, "SKILL.md")
                : null;

            return SkillDetail.Render(new SkillDetailProps(
                skill,
                status,
                targetNames,
                actions,
                $"Skill_Detail_{safeKey}",
                targetMatrix,
                PrimaryDirectory: primaryDir,
                OnSyncAll: missingWritableTargets.Length > 0
                    ? () => TriggerSyncAllTargets(skill, missingWritableTargets)
                    : null,
                OnOpenSkillFile: !string.IsNullOrWhiteSpace(primarySkillFile)
                    ? () => _openFile(primarySkillFile)
                    : null,
                IsMutating: isMutating || isScanning,
                Language: lang));
        }

        int updateCount = scanResult?.UpdateAvailableCount ?? 0;
        int missingSourceCount = scanResult?.MissingSourceCount ?? 0;

        Element addFromLinkButton = Button(HStack(8, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Skills.AddFromLink")).SemiBold()), OpenImportDialog)
            .AccentButton()
            .IsEnabled(!isMutating && !isScanning)
            .AutomationId("Skills_AddFromLink")
            .AutomationName("Add skills from a GitHub or GitLab link");

        var secondaryActions = new List<Element>
        {
            Button(HStack(6, Icon(FontIcon(FluentIcons.Refresh, 12)), Caption(L("Skills.CheckUpdates"))), TriggerRefresh)
                .IsEnabled(!isMutating && !isScanning)
                .ToolTip(L("Common.CheckUpdatesTooltip"))
                .AutomationId("Skills_CheckUpdates")
                .AutomationName(L("Skills.CheckUpdates")),
            Button(HStack(6, Icon(FontIcon(FluentIcons.Folder, 12)), Caption(L("Skills.AddLocalFolder"))), () => _ = ImportLocalFolderAsync())
                .IsEnabled(!isMutating && !isScanning)
                .AutomationId("Skills_ImportLocalFolder")
                .AutomationName(L("Skills.AddLocalFolder"))
        };

        if (updateCount > 0)
        {
            secondaryActions.Add(
                Button(HStack(8, Icon(FontIcon(FluentIcons.Download, 12)), Caption(Lf("Skills.UpdateAll", updateCount)).SemiBold()), TriggerUpdateAll)
                    .IsEnabled(!isMutating && !isScanning)
                    .AutomationId("Skills_UpdateAll")
                    .AutomationName(Lf("Skills.UpdateAll", updateCount)));
        }

        var skillsHeaderChildren = new List<Element>
        {
            PageHeader.Render(new PageHeaderProps(
                L("Skills.Title"),
                L("Skills.Subtitle"),
                addFromLinkButton,
                secondaryActions,
                lang))
                .WithKey($"skills-header:{lang}"),

            (FlexRow(
                AurequoTokens.FluentBadge(Lf("Skills.Stats.Installed", scanResult?.InstalledSkillsCount ?? 0), (scanResult?.InstalledSkillsCount ?? 0) > 0 ? BadgeTone.Success : BadgeTone.Neutral),
                ifThen(updateCount > 0, () => AurequoTokens.FluentBadge(updateCount == 1 ? L("Skills.Stats.OneUpdate") : Lf("Skills.Stats.ManyUpdates", updateCount), BadgeTone.Caution)),
                ifThen(missingSourceCount > 0, () => AurequoTokens.FluentBadge(missingSourceCount == 1 ? L("Skills.Stats.OneMissing") : Lf("Skills.Stats.ManyMissing", missingSourceCount), BadgeTone.Critical)),
                AurequoTokens.FluentBadge(Lf("Skills.Stats.CustomLocal", scanResult?.CustomSkillsCount ?? 0), BadgeTone.Neutral),
                ifThen(settings.ShowBuiltInAgentSkills || (scanResult?.BuiltInSkillsCount ?? 0) > 0, () =>
                    AurequoTokens.FluentBadge(Lf("Skills.Stats.BuiltIn", scanResult?.BuiltInSkillsCount ?? 0), BadgeTone.Neutral))
            ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 })
            .WithKey($"skills-stats:{lang}")
        };

        if (isMutating && !refreshMutation.IsPending)
        {
            skillsHeaderChildren.Add(
                HStack(8,
                    ProgressRing().IsActive(true).Size(18, 18).VAlign(VerticalAlignment.Center),
                    Caption(busyText ?? L("Skills.Scanning")).Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center)
                ));
        }
        else if ((isScanning || refreshMutation.IsPending) && scanResult is not null && (showDelayedRefreshBar || refreshMutation.IsPending))
        {
            skillsHeaderChildren.Add(
                ScanProgressViews.RenderCompactRefreshBar(
                    isSkills: true,
                    scanProgress,
                    refreshMutation.IsPending && scanProgress is null ? busyText : null,
                    lang,
                    automationPrefix: "Skills"));
        }

        if (feedback is { } fb)
        {
            string fbTitle = fb.ResolveTitle(lang);
            string fbMessage = fb.ResolveMessage(lang);
            skillsHeaderChildren.Add(
                ((fb.IsSuccess
                    ? InfoBar(fbTitle, fbMessage).Success()
                    : InfoBar(fbTitle, fbMessage).Error())
                with
                {
                    IsOpen = true,
                    OnClosed = () => setFeedback(null)
                })
                .IsClosable(true)
                .AutomationId("Skills_Feedback")
                .WithKey($"skills-feedback:{lang}"));
        }

        if (missingSourceCount > 0)
        {
            skillsHeaderChildren.Add(MissingSourceInfoBar.Render(missingSourceCount, lang));
        }

        if (scanResult is { Warnings.Count: > 0 })
        {
            skillsHeaderChildren.Add(
                (InfoBar(L("Skills.WarningsTitle"), string.Join(" ", scanResult!.Warnings)).Warning() with
                {
                    IsOpen = true
                })
                .IsClosable(false)
                .AutomationId("Skills_WarningsBar"));
        }

        skillsHeaderChildren.Add(
            FilterBar.Render(new FilterBarProps(
                searchQuery,
                setSearchQuery,
                L("Skills.SearchPlaceholder"),
                new[]
                {
                    ComboBox(
                        targetFilterItems
                            .Select(t => AgentBrandIcon.RenderComboOption(t.Label, t.Key, FluentIcons.Globe))
                            .ToArray(),
                        targetFilterIndex,
                        idx => { if (idx >= 0 && idx < targetFilterItems.Count) setSelectedTargetFilter(targetFilterItems[idx].Key); })
                        .Header(L("Filter.Target"))
                        .MinWidth(172)
                        .AutomationId("Skills_TargetFilter")
                        .AutomationName(L("Filter.Target")),
                    ComboBox(
                        categoryFilterItems.Select(c => c.Label).ToArray(),
                        categoryFilterIndex,
                        idx => { if (idx >= 0 && idx < categoryFilterItems.Count) setSelectedCategoryFilter(categoryFilterItems[idx].Key); })
                        .Header(L("Filter.SourcePlugin"))
                        .MinWidth(188)
                        .AutomationId("Skills_CategoryFilter")
                        .AutomationName(L("Filter.SourcePlugin")),
                    ComboBox(
                        statusFilterItems.Select(s => s.Label).ToArray(),
                        statusFilterIndex,
                        idx => { if (idx >= 0 && idx < statusFilterItems.Length) setSelectedStatusFilter(statusFilterItems[idx].Key); })
                        .Header(L("Filter.Status"))
                        .MinWidth(152)
                        .AutomationId("Skills_StatusFilter")
                        .AutomationName(L("Filter.Status"))
                },
                installedSkills.Count == 1 ? L("Skills.Stats.SummaryOne") : Lf("Skills.Stats.SummaryMany", installedSkills.Count),
                (AutoSuggestBox(
                    text: searchQuery,
                    onTextChanged: setSearchQuery,
                    onQuerySubmitted: setSearchQuery) with
                {
                    Header = L("Shell.Command.Search"),
                    PlaceholderText = L("Skills.SearchPlaceholder"),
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
                    .IsTabStop(true)
                    .AutomationId("Skills_SearchInput")
                    .AutomationName(L("Shell.Command.Search")),
                SearchStarWeight: 10,
                FiltersStarWeight: 10,
                Language: lang))
                .WithKey($"skills-filter:{lang}"));

        Element headerAndToolbar = VStack(12, skillsHeaderChildren.ToArray())
            .Flex(shrink: 0)
            .AutomationId("SkillsContent");

        Element bodyContent;
        if (isScanning && scanResult is null)
        {
            bodyContent = ScanProgressViews.RenderInitialLoadingView(
                isSkills: true,
                scanProgress,
                lang,
                automationPrefix: "Skills");
        }
        else if (scanResource is AsyncValue<SkillsScanResult>.Error scanErr && scanResult is null)
        {
            bodyContent = Border(
                FluentCard(
                    header: L("Skills.ScanError"),
                    description: scanErr.Exception.Message,
                    headerIcon: Icon(FontIcon(FluentIcons.Warning)),
                    content: Button(L("Common.RetryScan"), () => bumpScanNonce(n => n + 1)).AccentButton(),
                    automationId: "Skills_ErrorCard")
            ).VAlign(VerticalAlignment.Top).Flex(grow: 1, basis: 0);
        }
        else
        {
            void ToggleTableSort(string columnKey)
            {
                if (string.Equals(sortMode, columnKey, StringComparison.OrdinalIgnoreCase))
                {
                    setSortAscending(!sortAscending);
                }
                else
                {
                    setSortMode(columnKey);
                    setSortAscending(columnKey != "targets");
                }
            }

            Element BuildSkillsSortHeader(string columnKey, string label)
            {
                bool isSorted = string.Equals(sortMode, columnKey, StringComparison.OrdinalIgnoreCase);
                Element content = isSorted
                    ? HStack(4,
                        Caption(label).SemiBold().Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center),
                        FluentGlyph(sortAscending ? FluentIcons.ChevronUp : FluentIcons.ChevronDown, 10, Theme.Accent)
                            .VAlign(VerticalAlignment.Center))
                    : Caption(label).SemiBold().Foreground(Theme.SecondaryText);

                return Button(content, () => ToggleTableSort(columnKey))
                    .SubtleButton()
                    .Padding(6, 4)
                    .Margin(-6, 0, 0, 0)
                    .BorderThickness(0)
                    .CornerRadius(4)
                    .HAlign(HorizontalAlignment.Left)
                    .HorizontalContentAlignment(HorizontalAlignment.Left)
                    .AutomationId($"Skills_Sort_{columnKey}")
                    .AutomationName($"Sort by {label}");
            }

            var writableTargets = targets.Where(t => !t.IsReadOnly).ToArray();
            List<SkillItem> selectedVisibleSkills = installedSkills
                .Where(skill => selectedSkillKeys.Contains(skill.CatalogKey))
                .ToList();
            bool allVisibleSelected = installedSkills.Count > 0 && selectedVisibleSkills.Count == installedSkills.Count;

            void OpenBulkSkillsDialog(BulkTargetOperation op)
            {
                if (selectedVisibleSkills.Count == 0) return;

                List<SkillItem> eligibleItems = selectedVisibleSkills
                    .Where(skill => op == BulkTargetOperation.Delete
                        ? !skill.IsBuiltIn && skill.TargetInstances.Any(t => !t.IsReadOnly && skill.InstalledPaths.ContainsKey(t.TargetId))
                        : !skill.IsBuiltIn)
                    .ToList();

                int skippedReadOnly = selectedVisibleSkills.Count - eligibleItems.Count;
                var targetOptions = new List<BulkTargetOption>();

                foreach (SkillTargetInstance target in writableTargets)
                {
                    int eligibleForTarget = op switch
                    {
                        BulkTargetOperation.InstallTo => eligibleItems.Count(s => !s.InstalledPaths.ContainsKey(target.TargetId)),
                        BulkTargetOperation.Sync => eligibleItems.Count(s =>
                        {
                            if (s.UpstreamFiles.Count > 0 || !s.InstalledPaths.TryGetValue(target.TargetId, out string? existingPath))
                            {
                                return true;
                            }

                            string? primaryLocalSource = s.InstalledPaths.Values.FirstOrDefault(Directory.Exists);
                            return string.IsNullOrWhiteSpace(primaryLocalSource)
                                || !string.Equals(
                                    SkillSafetyGuard.NormalizePath(existingPath),
                                    SkillSafetyGuard.NormalizePath(primaryLocalSource),
                                    StringComparison.OrdinalIgnoreCase);
                        }),
                        _ => eligibleItems.Count(s => s.InstalledPaths.ContainsKey(target.TargetId))
                    };

                    if (eligibleForTarget > 0)
                    {
                        targetOptions.Add(new BulkTargetOption(
                            target.TargetId,
                            target.DisplayName,
                            target.RootPath,
                            eligibleForTarget,
                            eligibleItems.Count));
                    }
                }

                string[] previewNames = selectedVisibleSkills.Take(5).Select(s => s.Name).ToArray();
                setBulkDialogState(new BulkTargetActionDialogState(
                    op,
                    selectedVisibleSkills.Count,
                    eligibleItems.Count,
                    skippedReadOnly,
                    previewNames,
                    targetOptions,
                    ++bulkSeqRef.Current));
            }

            void EnterSelectMode()
            {
                setSelectedSkillKeys(EmptyIdSet);
                setIsSelectMode(true);
            }

            Element agentsHeaderCell = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                BuildSkillsSortHeader("targets", L("Skills.Column.Agents")).Grid(0, 0),
                !isSelectMode
                    ? BulkSelectionBar.RenderSelectButton("Skills", installedSkills.Count, isMutating || isScanning, EnterSelectMode, lang, compact: true)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1)
                    : null);

            Element skillsTableColumnsHeader = Border(
                    (Grid(
                        [GridSize.Star(), GridSize.Px(SkillRow.SourceColumnWidth), GridSize.Px(SkillRow.AgentsColumnWidth)],
                        [GridSize.Auto],
                        BuildSkillsSortHeader("name", L("Skills.Column.Skills")).Grid(0, 0),
                        BuildSkillsSortHeader("source", L("Skills.Column.Source")).Grid(0, 1),
                        agentsHeaderCell.Grid(0, 2)) with
                    {
                        ColumnSpacing = 12
                    }).Margin(isSelectMode ? 42 : 10, 0, 0, 0))
                .Padding(6, 6, 12, 6)
                .Background(Theme.Ref("CardBackgroundFillColorSecondaryBrush"))
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey($"skills-table-header:{lang}");

            Element selectionBarHost = Border(BulkSelectionBar.Render(new BulkSelectionBarProps(
                    AutomationPrefix: "Skills",
                    TotalVisibleCount: installedSkills.Count,
                    IsSelectMode: isSelectMode,
                    SelectedCount: selectedVisibleSkills.Count,
                    AllSelected: allVisibleSelected,
                    IsBusy: isMutating || isScanning,
                    OnEnterSelectMode: EnterSelectMode,
                    OnCancelSelectMode: () =>
                    {
                        setSelectedSkillKeys(EmptyIdSet);
                        setIsSelectMode(false);
                    },
                    OnToggleSelectAll: () =>
                    {
                        setSelectedSkillKeys(allVisibleSelected
                            ? EmptyIdSet
                            : installedSkills.Select(s => s.CatalogKey).ToHashSet(StringComparer.OrdinalIgnoreCase));
                    },
                    OnBulkInstall: () => OpenBulkSkillsDialog(BulkTargetOperation.InstallTo),
                    OnBulkSync: () => OpenBulkSkillsDialog(BulkTargetOperation.Sync),
                    OnBulkDelete: () => OpenBulkSkillsDialog(BulkTargetOperation.Delete),
                    Language: lang)))
                .IsVisible(!initialTabular || isSelectMode);

            Element dividerHost = Border()
                .Height(1)
                .Background(Theme.DividerStroke)
                .IsVisible(initialTabular && isSelectMode);

            Element columnsHeaderHost = skillsTableColumnsHeader
                .IsVisible(initialTabular);

            bool selectMode = isSelectMode;
            Element skillsTableHeader = VStack(0, selectionBarHost, dividerHost, columnsHeaderHost)
                .HAlign(HorizontalAlignment.Stretch)
                .Set(panel => WindowBreakpoints.BindResponsive(panel, window, (p, width) => ApplyTableHeaderLayout(p, width >= 1320, selectMode)));

            Element emptyState = FluentCard(
                header: L("Skills.Empty.Title"),
                description: L("Skills.Empty.Subtitle"),
                headerIcon: Icon(FontIcon(FluentIcons.Search)),
                content: HStack(8,
                    Button(L("Skills.AddFromLink"), OpenImportDialog).AccentButton()
                        .AutomationId("Skills_Empty_AddFromLink"),
                    Button(L("Skills.ImportFolder"), () => _ = ImportLocalFolderAsync())),
                automationId: "Skills_EmptyCard");

            bodyContent = Component<ListDetailLayout<SkillItem>, ListDetailLayoutProps<SkillItem>>(
                    new ListDetailLayoutProps<SkillItem>(
                        installedSkills,
                        skill => skill.CatalogKey,
                        RenderSkillRow,
                        selectedSkill,
                        RenderSkillDetail,
                        emptyState,
                        ListAutomationId: "Skills_InstalledList",
                        DetailAutomationId: "Skills_DetailPane",
                        AutomationId: "Skills_ListDetail",
                        ListHeader: skillsTableHeader,
                        WideListStarWeight: 10,
                        WideDetailStarWeight: 10,
                        UnifiedTableCard: true,
                        StackedListGrow: 1,
                        StackedDetailGrow: 3))
                .Flex(grow: 1, basis: 0);
        }

        Element importDialog = ImportSkillsDialog.Render(new ImportSkillsDialogProps(
            isImportDialogOpen,
            importLink,
            importCandidates,
            selectedImportIds,
            targets.Where(target => !target.IsReadOnly).ToArray(),
            selectedInstallTargetId,
            isImportScanning,
            isImportInstalling,
            importError,
            setImportLink,
            () => _ = ScanImportAsync(),
            () => importScanCancellation.Current?.Cancel(),
            ToggleImportCandidate,
            ToggleImportGroup,
            HandleImportTargetChanged,
            () => _ = InstallSelectedAsync(),
            CloseImportDialog,
            lang));

        Element removeConfirmDialog = Component<RemoveSkillDialog, RemoveSkillDialogProps>(
            new RemoveSkillDialogProps(
                removingSkillState,
                isMutating || isScanning,
                req => TriggerUninstallTargets(req.Skill, req.Targets),
                () => setRemovingSkillState(null),
                lang));

        var writableSkillTargets = targets.Where(target => !target.IsReadOnly).ToArray();
        Element bulkActionDialog = Component<BulkTargetActionDialog, BulkTargetActionDialogProps>(
            new BulkTargetActionDialogProps(
                "Skills",
                "Skills",
                bulkDialogState,
                isMutating || isScanning,
                (op, chosenTargetIds) =>
                {
                    var selectedSet = chosenTargetIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    SkillTargetInstance[] chosenTargets = writableSkillTargets
                        .Where(t => selectedSet.Contains(t.TargetId))
                        .ToArray();
                    SkillItem[] chosenSkills = installedSkills
                        .Where(s => selectedSkillKeys.Contains(s.CatalogKey))
                        .ToArray();
                    if (chosenSkills.Length > 0 && chosenTargets.Length > 0)
                    {
                        _ = bulkSkillsMutation.RunAsync(new BulkSkillsRequest(op, chosenSkills, chosenTargets));
                    }
                },
                () => setBulkDialogState(null),
                lang));

        return (FlexColumn(
            headerAndToolbar,
            bodyContent,
            importDialog,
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
        .AutomationId("SkillsPage");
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

        SyncSelectButtonAutomationId(panel.Children[0], !tabular && !isSelectMode, "Skills_SelectMode", "Skills_SelectMode_Hidden");
        SyncSelectButtonAutomationId(panel.Children[2], tabular && !isSelectMode, "Skills_SelectMode", "Skills_SelectMode_Hidden");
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

    private static string BuildSettingsDependencyKey(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.Append(settings.ShowBuiltInAgentSkills ? '1' : '0');
        sb.Append("|install:").Append(settings.DefaultSkillInstallTarget);
        foreach (var kv in (settings.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>()).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("|ag:").Append(kv.Key).Append('=').Append((int)kv.Value);
        }
        foreach (WorkspaceFolderEntry ws in settings.WorkspaceFolders.Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path)))
        {
            sb.Append("|ws:").Append(ws.Path).Append(':').Append(ws.PreferredSkillFolder);
        }
        return sb.ToString();
    }

    private static string SafeAutomationId(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    private static string? ResolveSkillPrimaryDirectory(SkillItem skill)
    {
        foreach (SkillTargetInstance target in skill.TargetInstances)
        {
            if (skill.InstalledPaths.TryGetValue(target.TargetId, out string? path) && Directory.Exists(path))
            {
                return path;
            }
        }
        return skill.InstalledPaths.Values.FirstOrDefault(Directory.Exists);
    }

    private static string[] DiscoverLocalSkillDirectories(string rootPath)
    {
        if (!Directory.Exists(rootPath))
        {
            return [];
        }

        if (File.Exists(Path.Combine(rootPath, "SKILL.md")))
        {
            return [rootPath];
        }

        const int maxDiscovered = 50;
        var found = new List<string>();
        try
        {
            foreach (string level1 in Directory.EnumerateDirectories(rootPath))
            {
                if (found.Count >= maxDiscovered) break;
                string name1 = Path.GetFileName(level1);
                if (name1.StartsWith('.')) continue;

                if (File.Exists(Path.Combine(level1, "SKILL.md")))
                {
                    found.Add(level1);
                    continue;
                }

                try
                {
                    foreach (string level2 in Directory.EnumerateDirectories(level1))
                    {
                        if (found.Count >= maxDiscovered) break;
                        string name2 = Path.GetFileName(level2);
                        if (name2.StartsWith('.')) continue;
                        if (File.Exists(Path.Combine(level2, "SKILL.md")))
                        {
                            found.Add(level2);
                        }
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return found.ToArray();
    }

    private static void DefaultOpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static void DefaultOpenFile(string path)
    {
        ShellFileOpener.OpenWithDialog(path);
    }

    private sealed class RemoveSkillDialog : Component<RemoveSkillDialogProps>
    {
        private static readonly HashSet<string> EmptySelection = new(StringComparer.OrdinalIgnoreCase);

        public override Element Render()
        {
            var (selectionState, setSelectionState) = UseState<(string SyncKey, IReadOnlySet<string> Ids)>(("closed", EmptySelection));

            SkillItem? skill = Props.State?.Skill;
            SkillTargetInstance[] installedTargets = skill is null
                ? []
                : skill.TargetInstances
                    .Where(t => !t.IsReadOnly && skill.InstalledPaths.ContainsKey(t.TargetId))
                    .ToArray();

            string syncKey = Props.State is { } st
                ? $"open:{st.Sequence}:{st.Skill.CatalogKey}:{st.PreselectedTargetId ?? "all"}"
                : "closed";

            IReadOnlySet<string> ComputeInitialSelection()
            {
                if (Props.State is not { } openState)
                {
                    return EmptySelection;
                }

                var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(openState.PreselectedTargetId)
                    && installedTargets.Any(t => string.Equals(t.TargetId, openState.PreselectedTargetId, StringComparison.OrdinalIgnoreCase)))
                {
                    next.Add(openState.PreselectedTargetId);
                }
                else
                {
                    foreach (SkillTargetInstance target in installedTargets)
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

            void SelectAll() => setSelectionState((syncKey, installedTargets.Select(t => t.TargetId).ToHashSet(StringComparer.OrdinalIgnoreCase)));
            void ClearAll() => setSelectionState((syncKey, EmptySelection));

            SkillTargetInstance[] chosenTargets = installedTargets
                .Where(t => selectedTargetIds.Contains(t.TargetId))
                .ToArray();

            void HandlePrimaryClick(ContentDialogButtonClickEventArgs args)
            {
                if (skill is null || chosenTargets.Length == 0)
                {
                    args.Cancel = true;
                    return;
                }

                Props.OnConfirm(new UninstallTargetsRequest(skill, chosenTargets));
            }

            string? lang = Props.Language;
            Element targetRows = installedTargets.Length == 0
                ? Caption(AppStrings.Get(lang, "Skills.Remove.NoTargets"))
                    .Foreground(Theme.SecondaryText)
                : VStack(6, installedTargets.Select(t =>
                    {
                        string pathHint = skill is not null && skill.InstalledPaths.TryGetValue(t.TargetId, out string? p) ? p : t.RootPath;
                        return CheckBox(
                                selectedTargetIds.Contains(t.TargetId),
                                checkedVal => ToggleTarget(t.TargetId, checkedVal),
                                HStack(8,
                                    AgentBrandIcon.RenderMini(t.TargetId, 16).VAlign(VerticalAlignment.Center),
                                    VStack(1,
                                        BodyStrong(t.DisplayName),
                                        Caption(pathHint)
                                            .MaxLines(1)
                                            .TextTrimming(TextTrimming.CharacterEllipsis)
                                            .Foreground(Theme.SecondaryText))))
                            .AutomationId($"SkillRemove_Target_{SafeAutomationId(t.TargetId)}")
                            .AutomationName($"Remove from {t.DisplayName}")
                            .WithKey($"rm-skill:{t.TargetId}");
                    }).ToArray())
                    .HAlign(HorizontalAlignment.Stretch);

            Element body = VStack(10,
                TextBlock(AppStrings.Format(lang, "Skills.Remove.Message", skill?.Name))
                    .TextWrapping(TextWrapping.Wrap)
                    .AutomationId("SkillRemove_Message"),
                ifThen(installedTargets.Length > 1, () =>
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        Caption(AppStrings.Format(lang, "Skills.Remove.SelectedCount", chosenTargets.Length, installedTargets.Length))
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
                AppStrings.Get(lang, "Skills.Remove.Title"),
                body,
                primaryButtonText: AppStrings.Get(lang, "Common.Remove")) with
            {
                IsOpen = Props.State is not null,
                CloseButtonText = AppStrings.Get(lang, "Common.Cancel"),
                DefaultButton = ContentDialogButton.None,
                OnClosed = _ => Props.OnClose()
            })
            .IsPrimaryButtonEnabled(chosenTargets.Length > 0 && !Props.IsBusy)
            .ConfigureNativeFooter(
                HandlePrimaryClick,
                primaryButtonAutomationId: "SkillRemove_ConfirmButton",
                maxWidth: 540,
                maxHeight: 760)
            .AutomationId("SkillRemove_Dialog");
        }
    }
}

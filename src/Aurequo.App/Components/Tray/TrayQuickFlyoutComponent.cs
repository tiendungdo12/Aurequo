using System.IO;
using System.Threading;
using Aurequo.App;
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Tray;

/// <summary>
/// Pure-Reactor System Tray Agent Quick Switcher flyout widget.
/// Provides MCP Servers and Skill Updates tabs, search bar, agent filter dropdowns,
/// instant serialized MCP enable/disable toggles, 1-click skill update checks/updates,
/// conditional skill update banner, custom accent support, and live localization.
/// </summary>
public class TrayQuickFlyoutComponent : AurequoThemedComponent
{
    private readonly record struct TrayFlyoutSlice(
        AppSettings Settings,
        bool IsScanning,
        McpScanResult? McpInventory,
        int SkillUpdatesAvailableCount,
        int McpUpdatesAvailableCount);

    private static readonly object[] EmptyDeps = [];
    private static readonly IReadOnlyDictionary<string, McpUpdateCheckResult> EmptyMcpUpdateMap = new Dictionary<string, McpUpdateCheckResult>(StringComparer.OrdinalIgnoreCase);

    private sealed record ToggleMcpRequest(
        McpTargetInstance Target,
        string NativeKey,
        string DisplayName,
        bool Enabled);

    private sealed record UpdateSkillTargetsRequest(
        SkillItem Skill,
        SkillTargetInstance[] Targets);

    private sealed record QuickMcpRow(
        McpInventoryItem Item,
        McpTargetInstance Target,
        McpTargetEntryState State);

    private sealed record TrayFeedback(bool IsError, Func<string, string> ResolveMessage);

    private readonly AppStore _store;
    private readonly Action _onOpenMain;
    private readonly Action _onOpenSettings;
    private readonly Action _onExit;
    private readonly Action _onOpenSkills;
    private readonly IMcpScannerService _scanner;
    private readonly IMcpSyncService _sync;
    private readonly IMcpUpdateService _mcpUpdateService;
    private readonly ISkillsScannerService _skillsScanner;
    private readonly ISkillsSyncService _skillsSync;

    public TrayQuickFlyoutComponent(
        AppStore store,
        Action onOpenMain,
        Action onOpenSettings,
        Action onExit)
        : this(store, onOpenMain, onOpenSettings, onExit, scanner: null, sync: null, onOpenSkills: null, skillsScanner: null, skillsSync: null, mcpUpdateService: null)
    {
    }

    public TrayQuickFlyoutComponent(
        AppStore store,
        Action onOpenMain,
        Action onOpenSettings,
        Action onExit,
        IMcpScannerService? scanner = null,
        IMcpSyncService? sync = null,
        Action? onOpenSkills = null,
        ISkillsScannerService? skillsScanner = null,
        ISkillsSyncService? skillsSync = null,
        IMcpUpdateService? mcpUpdateService = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _onOpenMain = onOpenMain ?? throw new ArgumentNullException(nameof(onOpenMain));
        _onOpenSettings = onOpenSettings ?? throw new ArgumentNullException(nameof(onOpenSettings));
        _onExit = onExit ?? throw new ArgumentNullException(nameof(onExit));
        _scanner = scanner ?? new McpScannerService();
        _sync = sync ?? new McpSyncService();
        _mcpUpdateService = mcpUpdateService ?? new McpUpdateService(_sync, enableNetwork: scanner is null);
        _skillsScanner = skillsScanner ?? new SkillsScannerService();
        _skillsSync = skillsSync ?? new SkillsSyncService(_skillsScanner);
        _onOpenSkills = onOpenSkills ?? (() =>
        {
            _onOpenMain();
            _store.RequestNavigate(AppRoute.Skills);
        });
    }

    private TrayFlyoutSlice ReadFlyoutSlice()
    {
        var s = _store.GetSnapshot();
        return new TrayFlyoutSlice(s.Settings, s.IsScanning, s.McpInventory, s.SkillUpdatesAvailableCount, s.McpUpdatesAvailableCount);
    }

    public override Element Render()
    {
        var state = UseExternalStore(_store.Subscribe, ReadFlyoutSlice);
        var settings = state.Settings;
        string lang = settings.Language;
        var (selectedTargetId, setSelectedTargetId) = UseState("All");
        var (selectedSkillTargetId, setSelectedSkillTargetId) = UseState("All");
        var (activeTab, setActiveTab) = UseState(0);
        var (searchQuery, setSearchQuery) = UseState(string.Empty);
        var operationGate = UseMemo(() => new SemaphoreSlim(1, 1), EmptyDeps);
        var (scanNonce, bumpScanNonce) = UseReducer(0);
        var (skillsNonce, bumpSkillsNonce) = UseReducer(0);
        var forceSkillsRefreshRef = UseRef(false);
        var skillsCheckFeedbackRef = UseRef(false);
        var (mcpUpdates, setMcpUpdates) = UseState(EmptyMcpUpdateMap, threadSafe: true);
        var (feedback, setFeedback) = UseState<TrayFeedback?>(null, threadSafe: true);
        var backdropVeilRef = this.UseElementRef<Border>();

        var resolvedTheme = UseAurequoTheme(settings.Theme);
        UseAurequoAccent(settings, resolvedTheme);
        bool highContrast = UseHighContrast();
        SeasonalThemeKind activeSeasonal = highContrast
            ? SeasonalThemeKind.None
            : SeasonalThemeResolver.Resolve(settings.SeasonalTheme);
        BackdropPreset widgetPreset = highContrast
            ? BackdropPreset.None
            : AurequoTokens.ParseBackdropPreset(settings.WidgetBackdrop, BackdropPreset.AcrylicBase);

        var backdropFactory = UseAurequoBackdrop(
            widgetPreset,
            settings.KeepBackdropLitWhenInactive,
            resolvedTheme,
            activeSeasonal,
            () => backdropVeilRef.Current);

        UseEffect(() => _store.SubscribeRescan(() =>
        {
            bumpScanNonce(n => n + 1);
            if (activeTab == 1 || skillsNonce > 0)
            {
                forceSkillsRefreshRef.Current = true;
                bumpSkillsNonce(n => n + 1);
            }
        }), EmptyDeps);

        string settingsDepsKey = BuildSettingsDependencyKey(settings);
        string skillsDepsKey = BuildSkillsSettingsDependencyKey(settings);

        var scanResource = UseResource(
            fetcher: async ct =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    _store.SetIsScanning(true);
                    McpScanResult scanned = await Task.Run(() => _scanner.ScanAsync(settings, ct), ct).ConfigureAwait(false);
                    _store.SetMcpInventory(scanned);
                    return scanned;
                }
                finally
                {
                    _store.SetIsScanning(false);
                    operationGate.Release();
                }
            },
            deps: [settingsDepsKey, scanNonce],
            options: new ResourceOptions(RefetchOnMount: true));

        var toggleMutation = UseMutation<ToggleMcpRequest, McpMutationResult>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    McpMutationResult mutation = await _sync
                        .SetEnabledAsync(req.Target, req.NativeKey, req.Enabled, ct)
                        .ConfigureAwait(false);
                    McpScanResult refreshed = await Task.Run(() => _scanner.ScanAsync(settings, ct), ct).ConfigureAwait(false);
                    _store.SetMcpInventory(refreshed);
                    return mutation;
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<ToggleMcpRequest, McpMutationResult>(
                OnSuccess: (res, req) =>
                {
                    setFeedback(res.Success
                        ? null
                        : new TrayFeedback(true, l => res.Message ?? AppStrings.Format(l, "Tray.Feedback.ToggleCouldNot", req.DisplayName)));
                },
                OnError: (ex, req) =>
                {
                    setFeedback(new TrayFeedback(true, l => AppStrings.Format(l, "Tray.Feedback.ToggleFailed", req.DisplayName, ex.Message)));
                }));

        var skillsScanResource = UseResource<SkillsScanResult?>(
            fetcher: async ct =>
            {
                if (activeTab == 0 && skillsNonce == 0)
                {
                    return null;
                }

                bool force = forceSkillsRefreshRef.Current;
                forceSkillsRefreshRef.Current = false;
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    SkillsScanResult scanned = await Task.Run(() => _skillsScanner.ScanAsync(settings, forceRefresh: force, ct), ct)
                        .ConfigureAwait(false);
                    _store.SetSkillUpdatesAvailableCount(scanned.UpdateAvailableCount);
                    return scanned;
                }
                finally
                {
                    operationGate.Release();
                }
            },
            deps: [skillsDepsKey, activeTab == 1 ? 1 : 0, skillsNonce],
            options: new ResourceOptions(RefetchOnMount: true));

        var skillUpdateMutation = UseMutation<UpdateSkillTargetsRequest, int>(
            mutator: async (req, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    int updated = 0;
                    foreach (SkillTargetInstance target in req.Targets)
                    {
                        if (await _skillsSync.UpdateSkillAsync(req.Skill, target, ct).ConfigureAwait(false))
                        {
                            updated++;
                        }
                    }

                    return updated;
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<UpdateSkillTargetsRequest, int>(
                OnSuccess: (count, req) =>
                {
                    bumpSkillsNonce(n => n + 1);
                    setFeedback(count > 0
                        ? new TrayFeedback(false, l => AppStrings.Format(l, "Tray.Feedback.SkillUpdated", req.Skill.Name, count))
                        : new TrayFeedback(true, l => AppStrings.Format(l, "Tray.Feedback.SkillUpdateCouldNot", req.Skill.Name)));
                },
                OnError: (ex, req) =>
                {
                    setFeedback(new TrayFeedback(true, l => AppStrings.Format(l, "Tray.Feedback.SkillUpdateFailed", req.Skill.Name, ex.Message)));
                }));

        var skillUpdateAllMutation = UseMutation<AppSettings, int>(
            mutator: async (currentSettings, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await _skillsSync.UpdateAllAsync(currentSettings, ct).ConfigureAwait(false);
                }
                finally
                {
                    operationGate.Release();
                }
            },
            options: new MutationOptions<AppSettings, int>(
                OnSuccess: (count, _) =>
                {
                    bumpSkillsNonce(n => n + 1);
                    setFeedback(new TrayFeedback(false, l => AppStrings.Format(l, "Tray.Feedback.SkillsUpdatedAll", count)));
                },
                OnError: (ex, _) =>
                {
                    setFeedback(new TrayFeedback(true, l => AppStrings.Format(l, "Tray.Feedback.BatchUpdateFailed", ex.Message)));
                }));

        var mcpCheckUpdatesMutation = UseMutation<AppSettings, (McpScanResult Scan, IReadOnlyDictionary<string, McpUpdateCheckResult> Updates)>(
            mutator: async (currentSettings, ct) =>
            {
                await operationGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    _store.SetIsScanning(true);
                    McpScanResult scanned = await Task.Run(() => _scanner.ScanAsync(currentSettings, ct), ct).ConfigureAwait(false);
                    IReadOnlyDictionary<string, McpUpdateCheckResult> updates = await _mcpUpdateService
                        .CheckUpdatesAsync(scanned.Items, ct)
                        .ConfigureAwait(false);
                    _store.SetMcpInventory(scanned);
                    return (scanned, updates);
                }
                finally
                {
                    _store.SetIsScanning(false);
                    operationGate.Release();
                }
            },
            options: new MutationOptions<AppSettings, (McpScanResult Scan, IReadOnlyDictionary<string, McpUpdateCheckResult> Updates)>(
                OnSuccess: (outcome, _) =>
                {
                    setMcpUpdates(outcome.Updates);
                    _store.SetMcpUpdateResults(outcome.Updates);
                    int pkgCount = outcome.Updates.Values.Count(u => u.Ecosystem != McpPackageEcosystem.None);
                    int updatesReady = outcome.Updates.Values.Count(u => u.Status == McpUpdateStatus.UpdateAvailable);
                    int issueCount = outcome.Updates.Values.Count(u => u.Status is McpUpdateStatus.RemoteUnreachable or McpUpdateStatus.LocalMissing or McpUpdateStatus.Error);
                    int totalServers = outcome.Scan.TotalServers;
                    setFeedback(new TrayFeedback(false, l => pkgCount > 0
                        ? AppStrings.Format(l, "Tray.Feedback.McpCheckedPkg", pkgCount, updatesReady)
                        : issueCount > 0
                            ? AppStrings.Format(l, "Tray.Feedback.McpCheckedIssues", totalServers, issueCount)
                            : AppStrings.Format(l, "Tray.Feedback.McpRefreshed", totalServers)));
                },
                OnError: (ex, _) =>
                {
                    setFeedback(new TrayFeedback(true, l => AppStrings.Format(l, "Tray.Feedback.McpCheckFailed", ex.Message)));
                }));

        McpScanResult? scannedData = scanResource is AsyncValue<McpScanResult>.Data d ? d.Value : null;
        bool isLoading = scanResource is AsyncValue<McpScanResult>.Loading;
        McpScanResult? inventory = state.McpInventory ?? scannedData;

        SkillsScanResult? skillsData = skillsScanResource is AsyncValue<SkillsScanResult?>.Data sd ? sd.Value : null;
        bool isSkillsLoading = activeTab == 1 && skillsScanResource is AsyncValue<SkillsScanResult?>.Loading;
        bool isMcpBusy = state.IsScanning || isLoading || toggleMutation.IsPending || mcpCheckUpdatesMutation.IsPending;
        bool isSkillsBusy = isSkillsLoading || skillUpdateMutation.IsPending || skillUpdateAllMutation.IsPending;
        bool isBusy = activeTab == 1 ? isSkillsBusy : isMcpBusy;

        void TriggerCheckMcpUpdates()
        {
            if (isMcpBusy) return;
            setFeedback(null);
            _ = mcpCheckUpdatesMutation.RunAsync(settings);
        }

        void TriggerCheckSkillUpdates()
        {
            if (isSkillsBusy) return;
            setFeedback(null);
            skillsCheckFeedbackRef.Current = true;
            forceSkillsRefreshRef.Current = true;
            bumpSkillsNonce(n => n + 1);
        }

        UseEffect(() =>
        {
            if (!isSkillsLoading && skillsData is not null && skillsCheckFeedbackRef.Current)
            {
                skillsCheckFeedbackRef.Current = false;
                int tracked = skillsData.Skills.Count(s => s.SourceUrl is not null);
                int updatesCount = skillsData.UpdateAvailableCount;
                int installedCount = skillsData.InstalledSkillsCount;
                setFeedback(new TrayFeedback(false, l => tracked > 0
                    ? AppStrings.Format(l, "Tray.Feedback.SkillsCheckedTracked", tracked, updatesCount)
                    : AppStrings.Format(l, "Tray.Feedback.SkillsCheckedLocal", installedCount)));
            }
        }, isSkillsLoading, skillsData);

        var visibleTargets = GetDetectedTargets(inventory, settings.ShowBuiltInMcps);
        string effectiveTargetId = selectedTargetId == "All" ||
            visibleTargets.Any(t => string.Equals(t.TargetId, selectedTargetId, StringComparison.OrdinalIgnoreCase))
            ? selectedTargetId
            : "All";

        var visibleSkillTargets = GetDetectedSkillTargets(skillsData, settings.ShowBuiltInAgentSkills);
        string effectiveSkillTargetId = selectedSkillTargetId == "All" ||
            visibleSkillTargets.Any(t => string.Equals(t.TargetId, selectedSkillTargetId, StringComparison.OrdinalIgnoreCase))
            ? selectedSkillTargetId
            : "All";

        var rows = BuildQuickRows(inventory, visibleTargets, effectiveTargetId, settings.ShowBuiltInMcps, searchQuery);

        var mcpAgentFilterItems = new List<(string Key, string Label)>(visibleTargets.Count + 1)
        {
            ("All", AppStrings.Get(lang, "Common.AllAgents"))
        };
        foreach (McpTargetInstance target in visibleTargets)
        {
            mcpAgentFilterItems.Add((target.TargetId, ShortTargetLabel(target)));
        }
        int mcpFilterIndex = Math.Max(0, mcpAgentFilterItems.FindIndex(item =>
            string.Equals(item.Key, effectiveTargetId, StringComparison.OrdinalIgnoreCase)));

        var skillAgentFilterItems = new List<(string Key, string Label)>(visibleSkillTargets.Count + 1)
        {
            ("All", AppStrings.Get(lang, "Common.AllAgents"))
        };
        foreach (SkillTargetInstance target in visibleSkillTargets)
        {
            skillAgentFilterItems.Add((target.TargetId, ShortSkillTargetLabel(target)));
        }
        int skillFilterIndex = Math.Max(0, skillAgentFilterItems.FindIndex(item =>
            string.Equals(item.Key, effectiveSkillTargetId, StringComparison.OrdinalIgnoreCase)));

        var listChildren = new List<Element>();
        if (feedback is { } fb)
        {
            string feedbackMsg = fb.ResolveMessage(lang);
            if (!string.IsNullOrWhiteSpace(feedbackMsg))
            {
                bool isError = fb.IsError;
                listChildren.Add(
                    Border(
                        Caption(feedbackMsg)
                            .Foreground(isError ? Theme.SystemCritical : Theme.SystemSuccess)
                    )
                    .Padding(10, 6)
                    .CornerRadius(6)
                    .Background(isError ? Theme.SystemCriticalBackground : Theme.SystemSuccessBackground)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .AutomationId("Tray_Feedback")
                    .WithKey($"tray-feedback:{lang}"));
            }
        }

        if (activeTab == 0)
        {
            if (inventory is null && isLoading)
            {
                listChildren.Add(
                    VStack(6,
                        Caption(AppStrings.Get(lang, "Tray.ScanningMcp"))
                            .Foreground(AurequoTokens.SecondaryText)
                    )
                    .Padding(8, 24)
                    .HAlign(HorizontalAlignment.Center));
            }
            else if (rows.Count == 0)
            {
                listChildren.Add(
                    VStack(4,
                        BodyStrong(AppStrings.Get(lang, "Tray.EmptyMcpTitle"))
                            .HAlign(HorizontalAlignment.Center),
                        Caption(!string.IsNullOrWhiteSpace(searchQuery)
                                ? AppStrings.Get(lang, "Tray.EmptyMcpFilter")
                                : effectiveTargetId == "All"
                                    ? AppStrings.Get(lang, "Tray.EmptyMcpNone")
                                    : AppStrings.Get(lang, "Tray.EmptyMcpAgent"))
                            .Foreground(AurequoTokens.SecondaryText)
                            .HAlign(HorizontalAlignment.Center)
                    )
                    .Padding(12, 24)
                    .HAlign(HorizontalAlignment.Center)
                    .AutomationId("Tray_EmptyState"));
            }
            else
            {
                foreach (QuickMcpRow row in rows)
                {
                    QuickMcpRow capturedRow = row;
                    mcpUpdates.TryGetValue(capturedRow.Item.CanonicalId, out McpUpdateCheckResult? rowUpdate);
                    listChildren.Add(BuildMcpRow(
                        capturedRow,
                        lang,
                        showTargetBadge: effectiveTargetId == "All",
                        isBusy: isMcpBusy,
                        updateCheck: rowUpdate,
                        onToggle: nextOn => _ = toggleMutation.RunAsync(new ToggleMcpRequest(
                            capturedRow.Target,
                            capturedRow.Item.GetNativeKey(capturedRow.Target.TargetId),
                            capturedRow.Item.DisplayName,
                            nextOn)),
                        onOpenInApp: () =>
                        {
                            _store.RequestOpenMcpServer(capturedRow.Item.CanonicalId);
                            _onOpenMain();
                        }));
                }
            }
        }
        else
        {
            if (skillsData is null && isSkillsLoading)
            {
                listChildren.Add(
                    VStack(6,
                        Caption(AppStrings.Get(lang, "Tray.CheckingSkills"))
                            .Foreground(AurequoTokens.SecondaryText)
                    )
                    .Padding(8, 24)
                    .HAlign(HorizontalAlignment.Center));
            }
            else if (skillsData is not null)
            {
                List<SkillItem> filteredSkills = BuildQuickSkills(
                    skillsData,
                    settings.ShowBuiltInAgentSkills,
                    effectiveSkillTargetId,
                    searchQuery);
                if (filteredSkills.Count == 0)
                {
                    listChildren.Add(
                        VStack(4,
                            BodyStrong(AppStrings.Get(lang, "Tray.EmptySkillsTitle"))
                                .HAlign(HorizontalAlignment.Center),
                            Caption(AppStrings.Get(lang, "Tray.EmptySkillsHint"))
                                .Foreground(AurequoTokens.SecondaryText)
                                .HAlign(HorizontalAlignment.Center)
                        )
                        .Padding(12, 24)
                        .HAlign(HorizontalAlignment.Center)
                        .AutomationId("Tray_SkillsEmptyState"));
                }
                else
                {
                    foreach (SkillItem skill in filteredSkills)
                    {
                        SkillItem capturedSkill = skill;
                        SkillTargetInstance[] updateTargets = capturedSkill.TargetInstances
                            .Where(t => !t.IsReadOnly
                                && capturedSkill.InstalledPaths.ContainsKey(t.TargetId)
                                && capturedSkill.GetStatus(t.TargetId) == SkillUpdateStatus.UpdateAvailable)
                            .ToArray();

                        listChildren.Add(BuildSkillUpdateRow(
                            capturedSkill,
                            lang,
                            updateTargets,
                            isSkillsBusy,
                            onUpdate: () => _ = skillUpdateMutation.RunAsync(new UpdateSkillTargetsRequest(capturedSkill, updateTargets)),
                            onOpenInApp: () =>
                            {
                                _store.RequestOpenSkill(capturedSkill.CatalogKey);
                                _onOpenSkills();
                            }));
                    }
                }
            }
        }

        string skillUpdatesBannerLabel = state.SkillUpdatesAvailableCount == 1
            ? AppStrings.Get(lang, "Tray.SkillUpdatesReadyOne")
            : AppStrings.Format(lang, "Tray.SkillUpdatesReadyMany", state.SkillUpdatesAvailableCount);

        Element skillUpdatesBanner = state.SkillUpdatesAvailableCount > 0
            ? Button(
                Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    FluentGlyph(FluentIcons.Download, 14, Theme.Accent)
                        .Margin(0, 0, 8, 0)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    Caption(skillUpdatesBannerLabel)
                        .Bold()
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1),
                    FluentGlyph(FluentIcons.ChevronRight, 12, AurequoTokens.SecondaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 2)
                ),
                _onOpenSkills)
                .SubtleButton()
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .Padding(10, 6)
                .CornerRadius(6)
                .Margin(0, 8, 0, 0)
                .ToolTip(AppStrings.Get(lang, "Toast.SkillUpdates.Body"))
                .AutomationName(skillUpdatesBannerLabel)
                .AutomationId("Tray_SkillUpdatesBanner")
                .Flex(shrink: 0)
            : Empty();

        ThemeRef rootBackground = AurequoTokens.RootSolidBackground(
            settings.WidgetBackdrop,
            fallback: BackdropPreset.AcrylicBase) ?? Theme.Ref("SystemControlTransparentBrush");

        Element searchBox = (AutoSuggestBox(
                text: searchQuery,
                onTextChanged: setSearchQuery,
                onQuerySubmitted: setSearchQuery) with
            {
                PlaceholderText = activeTab == 0 ? AppStrings.Get(lang, "Tray.SearchMcp") : AppStrings.Get(lang, "Tray.SearchSkills"),
                QueryIcon = FontIcon(FluentIcons.Search)
            })
            .HAlign(HorizontalAlignment.Stretch)
            .Margin(0, 8, 0, 0)
            .AutomationName(activeTab == 0 ? AppStrings.Get(lang, "Tray.SearchMcp") : AppStrings.Get(lang, "Tray.SearchSkills"))
            .AutomationId("Tray_SearchInput")
            .Flex(shrink: 0);

        Element tabToolbar = activeTab == 0
            ? BuildMcpToolbar(
                lang,
                mcpAgentFilterItems,
                mcpFilterIndex,
                effectiveTargetId,
                idx => { if (idx >= 0 && idx < mcpAgentFilterItems.Count) setSelectedTargetId(mcpAgentFilterItems[idx].Key); },
                isMcpBusy,
                TriggerCheckMcpUpdates)
            : BuildSkillsToolbar(
                lang,
                skillsData,
                state.SkillUpdatesAvailableCount,
                skillAgentFilterItems,
                skillFilterIndex,
                effectiveSkillTargetId,
                idx => { if (idx >= 0 && idx < skillAgentFilterItems.Count) setSelectedSkillTargetId(skillAgentFilterItems[idx].Key); },
                isSkillsBusy,
                TriggerCheckSkillUpdates,
                () =>
                {
                    if (!isSkillsBusy)
                    {
                        _ = skillUpdateAllMutation.RunAsync(settings);
                    }
                });

        bool animationsEnabled = AreAnimationsEnabled();

        Element seasonalWidgetBackground = SeasonalAmbientOverlay.RenderWidgetBackground(
            activeSeasonal,
            resolvedTheme,
            settings.EnableSeasonalEffects,
            highContrast,
            animationsEnabled);

        Element mainContent = Border(
            Grid([GridSize.Star()], [GridSize.Star()],
                seasonalWidgetBackground.Grid(0, 0),
                Border(FlexColumn(
                    // 1. Header
                    Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        AgentBrandIcon.RenderAppLogo(22)
                            .Grid(0, 0)
                            .Margin(0, 0, 10, 0)
                            .VAlign(VerticalAlignment.Center),
                        VStack(2,
                            BodyStrong("Aurequo"),
                            Caption(AppStrings.Get(lang, "Tray.Subtitle")).Foreground(AurequoTokens.SecondaryText)
                        ).Grid(0, 1),
                        AurequoTokens.FluentBadge(AppBuildInfo.AppVersion, BadgeTone.Neutral)
                            .VAlign(VerticalAlignment.Center)
                            .ToolTip($"Aurequo {AppBuildInfo.AppVersion}")
                            .AutomationName($"Aurequo {AppBuildInfo.AppVersion}")
                            .AutomationId("Tray_AppVersion")
                            .Grid(0, 2)
                    ).Flex(shrink: 0),

                // 2. Mode Tabs (MCP Servers | Skill Updates) - WinUI native segmented buttons matching platform standard
                SelectorBarHelper.SegmentedButtons(
                    [
                        (AppStrings.Get(lang, "Tray.Tab.Mcp"), FluentIcons.Code),
                        (AppStrings.Get(lang, "Tray.Tab.SkillUpdates"), FluentIcons.Download)
                    ],
                    selectedIndex: activeTab,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx is 0 or 1)
                        {
                            setFeedback(null);
                            setActiveTab(idx);
                        }
                    },
                    automationId: "Tray_TabSelector")
                    .HAlign(HorizontalAlignment.Left)
                    .Margin(0, 8, 0, 0)
                    .Flex(shrink: 0),

                // 3. Shared Search Bar
                searchBox,

                // 4. Contextual Agent Filter Dropdown & Check Updates
                tabToolbar,

                Border().Height(1).Background(Theme.DividerStroke).Margin(0, 10, 0, 10).Flex(shrink: 0),

                // 5. Scrollable Active List (flush width-aligned with searchBox and toolbar on both tabs)
                (ScrollView(
                    FlexColumn(listChildren.ToArray()) with { RowGap = 8 }
                ) with
                {
                    VerticalScrollBarVisibility = ScrollingScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollingScrollBarVisibility.Hidden,
                    HorizontalScrollMode = ScrollingScrollMode.Disabled
                })
                .AutomationId(activeTab == 0 ? "Tray_McpList" : "Tray_SkillsList")
                .Flex(grow: 1, basis: 0),

                // 6. Conditional Skill Updates Banner (MCP tab only)
                activeTab == 0 ? skillUpdatesBanner : Empty(),

                Border().Height(1).Background(Theme.DividerStroke).Margin(0, 12, 0, 12).Flex(shrink: 0),

                // 7. Footer Actions
                Grid([GridSize.Star(), GridSize.Auto, GridSize.Auto], [GridSize.Auto],
                    Button(
                        HStack(8,
                            AgentBrandIcon.RenderAppLogoOnAccent(16),
                            BodyStrong(AppStrings.Get(lang, "Tray.OpenMain"))
                        ).HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center),
                        _onOpenMain
                    )
                    .AccentButton()
                    .Height(36)
                    .CornerRadius(8)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Margin(0, 0, 8, 0)
                    .ToolTip(AppStrings.Get(lang, "Tray.OpenMain"))
                    .AutomationName(AppStrings.Get(lang, "Tray.OpenMain"))
                    .AutomationId("TrayOpenMain")
                    .Grid(0, 0),

                    Button(
                        FluentGlyph(FluentIcons.Settings, 16)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center),
                        _onOpenSettings
                    )
                    .SubtleButton()
                    .Width(36)
                    .Height(36)
                    .CornerRadius(8)
                    .Padding(0)
                    .Margin(0, 0, 4, 0)
                    .ToolTip(AppStrings.Get(lang, "Tray.Menu.Settings"))
                    .AutomationName(AppStrings.Get(lang, "Tray.Menu.Settings"))
                    .AutomationId("TraySettings")
                    .Grid(0, 1),

                    Button(
                        FluentGlyph(FluentIcons.Power, 16, Theme.SystemCritical)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center),
                        _onExit
                    )
                    .SubtleButton()
                    .Width(36)
                    .Height(36)
                    .CornerRadius(8)
                    .Padding(0)
                    .ToolTip(AppStrings.Get(lang, "Tray.Exit"))
                    .AutomationName(AppStrings.Get(lang, "Tray.Exit"))
                    .AutomationId("TrayExit")
                    .Grid(0, 2)
                ).Flex(shrink: 0)
            ))
            .Padding(16, 16)
            .Grid(0, 0))
        )
        .CornerRadius(8)
        .Background(rootBackground)
        .BorderBrush(Theme.Ref("SurfaceStrokeColorFlyoutBrush"))
        .BorderThickness(1);

        Element backdropVeil = Border(Empty())
            .Ref(backdropVeilRef)
            .CornerRadius(8)
            .IsHitTestVisible(false)
            .OnMount(static el => el.Visibility = Visibility.Collapsed)
            .AutomationId("Tray_BackdropTransitionVeil");

        Element seasonalOverlay = SeasonalAmbientOverlay.Render(
            activeSeasonal,
            resolvedTheme,
            settings.EnableSeasonalEffects,
            highContrast,
            animationsEnabled);

        return Grid([GridSize.Star()], [GridSize.Star()],
            backdropVeil.Grid(0, 0),
            mainContent.Grid(0, 0),
            seasonalOverlay.Grid(0, 0))
            .Backdrop(backdropFactory)
            .RequestedTheme(resolvedTheme)
            .AutomationId("TrayQuickView");
    }

    private static Element BuildAgentFilterSlot(string selectedTargetKey, Element filterCombo)
    {
        bool showFilterIcon = !string.Equals(selectedTargetKey, "All", StringComparison.OrdinalIgnoreCase);

        Element iconSlot = showFilterIcon
            ? AgentBrandIcon.RenderMini(selectedTargetKey, 16)
                .VAlign(VerticalAlignment.Center)
                .Margin(0, 0, 8, 0)
            : Border().Size(0, 0);

        return Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
            iconSlot.Grid(0, 0),
            filterCombo.Grid(0, 1));
    }

    private static Element BuildMcpToolbar(
        string lang,
        IReadOnlyList<(string Key, string Label)> agentFilterItems,
        int selectedIndex,
        string selectedTargetKey,
        Action<int> onSelectionChanged,
        bool isBusy,
        Action onCheckUpdates)
    {
        string checkUpdatesText = AppStrings.Get(lang, "Common.CheckUpdates");

        Element filterCombo = ComboBox(
                agentFilterItems.Select(a => a.Label).ToArray(),
                selectedIndex,
                onSelectionChanged)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationName(AppStrings.Get(lang, "Common.AllAgents"))
            .AutomationId("Tray_McpAgentFilter");

        Element filterSlot = BuildAgentFilterSlot(selectedTargetKey, filterCombo);

        return (Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            filterSlot.Grid(0, 0),
            Button(
                    HStack(6,
                        Icon(FontIcon(FluentIcons.Refresh, 12)),
                        Caption(checkUpdatesText).SemiBold()),
                    onCheckUpdates)
                .IsEnabled(!isBusy)
                .MinHeight(32)
                .Padding(10, 4)
                .ToolTip(AppStrings.Get(lang, "Common.CheckUpdatesTooltip"))
                .AutomationName(checkUpdatesText)
                .AutomationId("Tray_McpCheckUpdates")
                .Grid(0, 1)) with
        {
            ColumnSpacing = 8
        })
        .Margin(0, 8, 0, 0)
        .Flex(shrink: 0);
    }

    private static Element BuildSkillsToolbar(
        string lang,
        SkillsScanResult? skillsData,
        int storeUpdateCount,
        IReadOnlyList<(string Key, string Label)> agentFilterItems,
        int selectedIndex,
        string selectedTargetKey,
        Action<int> onSelectionChanged,
        bool isBusy,
        Action onCheckUpdates,
        Action onUpdateAll)
    {
        int updateCount = skillsData?.UpdateAvailableCount ?? storeUpdateCount;
        string checkUpdatesText = AppStrings.Get(lang, "Common.CheckUpdates");
        string updateAllText = AppStrings.Format(lang, "Tray.UpdateAll", updateCount);
        string updatesShort = updateCount == 1
            ? AppStrings.Get(lang, "Tray.SkillUpdateOneShort")
            : AppStrings.Format(lang, "Tray.SkillUpdateManyShort", updateCount);

        Element filterCombo = ComboBox(
                agentFilterItems.Select(a => a.Label).ToArray(),
                selectedIndex,
                onSelectionChanged)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationName(AppStrings.Get(lang, "Common.AllAgents"))
            .AutomationId("Tray_SkillAgentFilter");

        Element filterSlot = BuildAgentFilterSlot(selectedTargetKey, filterCombo);

        var rows = new List<Element>
        {
            Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                filterSlot.Grid(0, 0),
                Button(
                        HStack(6,
                            Icon(FontIcon(FluentIcons.Refresh, 12)),
                            Caption(checkUpdatesText).SemiBold()),
                        onCheckUpdates)
                    .IsEnabled(!isBusy)
                    .MinHeight(32)
                    .Padding(10, 4)
                    .ToolTip(AppStrings.Get(lang, "Common.CheckUpdatesTooltip"))
                    .AutomationName(checkUpdatesText)
                    .AutomationId("Tray_SkillsCheckUpdates")
                    .Grid(0, 1)) with
            {
                ColumnSpacing = 8
            }
        };

        if (updateCount > 0)
        {
            rows.Add(Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Caption(updatesShort)
                    .Foreground(Theme.Accent)
                    .SemiBold()
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 0),
                Button(
                        HStack(6,
                            Icon(FontIcon(FluentIcons.Download, 12)),
                            Caption(updateAllText).SemiBold()),
                        onUpdateAll)
                    .AccentButton()
                    .IsEnabled(!isBusy)
                    .MinHeight(28)
                    .Padding(10, 4)
                    .AutomationName(updateAllText)
                    .AutomationId("Tray_SkillsUpdateAll")
                    .Grid(0, 1)));
        }

        return VStack(6, rows.ToArray())
            .Margin(0, 8, 0, 0)
            .Flex(shrink: 0);
    }

    private static Element BuildSkillUpdateRow(
        SkillItem skill,
        string lang,
        SkillTargetInstance[] updateTargets,
        bool isBusy,
        Action onUpdate,
        Action onOpenInApp)
    {
        string safeKey = string.Concat(skill.CatalogKey.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
        SkillUpdateStatus primaryStatus = skill.InstanceStatuses.Values.Contains(SkillUpdateStatus.UpdateAvailable)
            ? SkillUpdateStatus.UpdateAvailable
            : skill.InstanceStatuses.Values.Contains(SkillUpdateStatus.MissingSource)
                ? SkillUpdateStatus.MissingSource
                : skill.InstanceStatuses.Values.Contains(SkillUpdateStatus.ModifiedLocally)
                    ? SkillUpdateStatus.ModifiedLocally
                    : skill.InstanceStatuses.Values.FirstOrDefault(SkillUpdateStatus.ProjectCustomProtected);

        (string statusLabel, bool isAccent) = primaryStatus switch
        {
            SkillUpdateStatus.UpdateAvailable => (AppStrings.Get(lang, "Tray.SkillStatus.UpdateReady"), true),
            SkillUpdateStatus.MissingSource   => (AppStrings.Get(lang, "Tray.SkillStatus.MissingSource"), false),
            SkillUpdateStatus.ModifiedLocally => (AppStrings.Get(lang, "Tray.SkillStatus.Modified"), false),
            SkillUpdateStatus.UpToDate        => (AppStrings.Get(lang, "Tray.SkillStatus.UpToDate"), false),
            _                                 => (skill.IsBuiltIn ? AppStrings.Get(lang, "Common.BuiltIn") : AppStrings.Get(lang, "Common.Local"), false)
        };

        string targetCountText = AppStrings.Format(lang, "Tray.TargetCount", skill.InstalledPaths.Count);
        string subtitle = !string.IsNullOrWhiteSpace(skill.SourceRepo)
            ? $"{skill.SourceRepo} · {targetCountText}"
            : targetCountText;

        string[] installedTargetIds = skill.TargetInstances
            .Where(t => skill.InstalledPaths.ContainsKey(t.TargetId))
            .Select(t => t.TargetId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Element subtitleCaption = Caption(subtitle)
            .MaxLines(1)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .ToolTip(subtitle)
            .Foreground(AurequoTokens.SecondaryText)
            .VAlign(VerticalAlignment.Center);

        Element subtitleLine = installedTargetIds.Length > 0
            ? HStack(6,
                BuildSkillAgentIconStrip(installedTargetIds, $"Tray_SkillAgents_{safeKey}"),
                subtitleCaption)
            : subtitleCaption;

        Element openButton = Button(
                RenderConditionals.FluentGlyph(FluentIcons.OpenWindow, 12)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center),
                onOpenInApp)
            .SubtleButton()
            .AutomationName($"{AppStrings.Get(lang, "Common.OpenInApp")}: {skill.Name}")
            .BorderThickness(0)
            .Padding(0)
            .Size(28, 28)
            .ToolTip(AppStrings.Get(lang, "Common.OpenInApp"))
            .AutomationId($"Tray_SkillOpen_{safeKey}")
            .VAlign(VerticalAlignment.Center);

        Element statusOrUpdateControl = updateTargets.Length > 0
            ? Button(
                HStack(6,
                    Icon(FontIcon(FluentIcons.Download, 12)),
                    Caption(AppStrings.Get(lang, "Common.Update")).SemiBold()
                ),
                onUpdate)
                .AccentButton()
                .IsEnabled(!isBusy)
                .MinHeight(28)
                .Padding(10, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName($"{AppStrings.Get(lang, "Common.Update")} {skill.Name}")
                .AutomationId($"Tray_SkillUpdate_{safeKey}")
            : AurequoTokens.FluentBadge(statusLabel, isAccent: isAccent)
                .VAlign(VerticalAlignment.Center);

        Element trailingControl = HStack(4, openButton, statusOrUpdateControl)
            .VAlign(VerticalAlignment.Center);

        return Border(
            Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                VStack(4,
                    updateTargets.Length > 0
                        ? FlexRow([BodyStrong(skill.Name), AurequoTokens.FluentBadge(statusLabel, isAccent: isAccent)]) with
                        {
                            Wrap = FlexWrap.Wrap,
                            ColumnGap = 8,
                            RowGap = 4,
                            AlignItems = FlexAlign.Center
                        }
                        : BodyStrong(skill.Name)
                            .MaxLines(1)
                            .TextTrimming(TextTrimming.CharacterEllipsis),
                    subtitleLine
                )
                .Margin(0, 0, 8, 0)
                .VAlign(VerticalAlignment.Center)
                .Grid(0, 0),
                trailingControl.Grid(0, 1)
            )
        )
        .Padding(12, 8)
        .CornerRadius(4)
        .Background(AurequoTokens.CardBackground)
        .BorderBrush(Theme.CardStroke)
        .BorderThickness(1)
        .AutomationId($"Tray_SkillRow_{safeKey}");
    }

    private static Element BuildMcpRow(
        QuickMcpRow row,
        string lang,
        bool showTargetBadge,
        bool isBusy,
        Action<bool> onToggle,
        Action onOpenInApp,
        McpUpdateCheckResult? updateCheck = null)
    {
        bool isReadOnly = row.State == McpTargetEntryState.ReadOnlyBuiltIn || row.Target.IsReadOnly;
        bool isEnabled = row.State == McpTargetEntryState.Enabled;

        var badges = new List<Element>(3)
        {
            AurequoTokens.FluentBadge(FormatTransportLabel(row.Item.Transport), isAccent: row.Item.Transport != McpTransportKind.Stdio)
        };

        if (showTargetBadge)
        {
            badges.Add(AurequoTokens.FluentBadge(ShortTargetLabel(row.Target)));
        }

        if (updateCheck?.Status == McpUpdateStatus.UpdateAvailable)
        {
            badges.Add(AurequoTokens.FluentBadge(updateCheck.Summary, BadgeTone.Caution));
        }

        string subtitle = row.State switch
        {
            McpTargetEntryState.DisabledStashed => AppStrings.Get(lang, "Tray.DisabledStashed"),
            McpTargetEntryState.DisabledNative  => AppStrings.Get(lang, "Tray.Disabled"),
            McpTargetEntryState.ReadOnlyBuiltIn => AppStrings.Get(lang, "Tray.BuiltInReadOnly"),
            _ => FormatSafeEndpointPreview(row.Item.GetDefinition(row.Target.TargetId))
        };

        string rowKey = $"{row.Target.TargetId}_{row.Item.CanonicalId}";

        Element openButton = Button(
                RenderConditionals.FluentGlyph(FluentIcons.OpenWindow, 12)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center),
                onOpenInApp)
            .SubtleButton()
            .AutomationName($"{AppStrings.Get(lang, "Common.OpenInApp")}: {row.Item.DisplayName}")
            .BorderThickness(0)
            .Padding(0)
            .Size(28, 28)
            .ToolTip(AppStrings.Get(lang, "Common.OpenInApp"))
            .AutomationId($"Tray_McpOpen_{rowKey}")
            .VAlign(VerticalAlignment.Center);

        Element statusOrToggleControl = isReadOnly
            ? AurequoTokens.FluentBadge(AppStrings.Get(lang, "Common.ReadOnly"))
                .VAlign(VerticalAlignment.Center)
                .AutomationId($"Tray_McpReadOnly_{rowKey}")
            : ToggleSwitch(
                isEnabled,
                nextOn =>
                {
                    if (nextOn != isEnabled)
                    {
                        onToggle(nextOn);
                    }
                },
                onContent: "",
                offContent: "")
                .MinWidth(0)
                .IsEnabled(!isBusy)
                .VAlign(VerticalAlignment.Center)
                .AutomationName($"Toggle {row.Item.DisplayName} on {row.Target.DisplayName}")
                .AutomationId($"Tray_McpToggle_{rowKey}");

        Element trailingControl = HStack(4, openButton, statusOrToggleControl)
            .VAlign(VerticalAlignment.Center);

        return Border(
            (Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                AgentBrandIcon.Render(row.Target.TargetId, boxSize: 28, iconSize: 15)
                    .ToolTip(row.Target.DisplayName)
                    .AutomationId($"Tray_McpAgentIcon_{rowKey}")
                    .Grid(0, 0),
                VStack(4,
                    FlexRow([BodyStrong(row.Item.DisplayName), .. badges]) with
                    {
                        Wrap = FlexWrap.Wrap,
                        ColumnGap = 8,
                        RowGap = 4,
                        AlignItems = FlexAlign.Center
                    },
                    Caption(subtitle)
                        .MaxLines(1)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .ToolTip(subtitle)
                        .Foreground(AurequoTokens.SecondaryText)
                )
                .VAlign(VerticalAlignment.Center)
                .Grid(0, 1),

                trailingControl.Grid(0, 2)
            ) with
            {
                ColumnSpacing = 10
            })
        )
        .Padding(12, 8)
        .CornerRadius(4)
        .Background(AurequoTokens.CardBackground)
        .BorderBrush(Theme.CardStroke)
        .BorderThickness(1)
        .AutomationId($"Tray_McpRow_{rowKey}");
    }

    private static Element BuildSkillAgentIconStrip(IReadOnlyList<string> targetIds, string automationId)
    {
        const int maxIcons = 4;
        var items = new List<Element>();
        int shown = Math.Min(maxIcons, targetIds.Count);
        for (int i = 0; i < shown; i++)
        {
            string targetId = targetIds[i];
            if (AgentBrandIcon.HasBrandSvg(targetId))
            {
                items.Add(AgentBrandIcon.RenderMini(targetId, 14)
                    .ToolTip(AgentBrandIcon.FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
            else
            {
                items.Add(AurequoTokens.FluentBadge("WS", BadgeTone.Neutral)
                    .ToolTip(AgentBrandIcon.FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
        }

        if (targetIds.Count > maxIcons)
        {
            items.Add(Caption($"+{targetIds.Count - maxIcons}")
                .SemiBold()
                .Foreground(AurequoTokens.SecondaryText)
                .VAlign(VerticalAlignment.Center));
        }

        return HStack(4, items.ToArray())
            .VAlign(VerticalAlignment.Center)
            .AutomationId(automationId);
    }

    private static List<McpTargetInstance> GetDetectedTargets(McpScanResult? inventory, bool showBuiltInMcps)
    {
        if (inventory is null)
        {
            return [];
        }

        var result = new List<McpTargetInstance>();
        foreach (McpTargetInstance target in inventory.Targets)
        {
            if (target.IsReadOnly && !showBuiltInMcps)
            {
                continue;
            }

            bool hasAnyEntry = inventory.Items.Any(item =>
            {
                McpTargetEntryState state = item.GetState(target.TargetId);
                if (state == McpTargetEntryState.NotInstalled) return false;
                if (state == McpTargetEntryState.ReadOnlyBuiltIn && !showBuiltInMcps) return false;
                return true;
            });

            if (target.ExistsOnDisk || hasAnyEntry)
            {
                result.Add(target);
            }
        }

        return result;
    }

    private static List<QuickMcpRow> BuildQuickRows(
        McpScanResult? inventory,
        IReadOnlyList<McpTargetInstance> visibleTargets,
        string effectiveTargetId,
        bool showBuiltInMcps,
        string searchQuery)
    {
        if (inventory is null)
        {
            return [];
        }

        string normalizedQuery = searchQuery?.Trim() ?? string.Empty;
        var targetsToShow = effectiveTargetId == "All"
            ? visibleTargets
            : visibleTargets.Where(t => string.Equals(t.TargetId, effectiveTargetId, StringComparison.OrdinalIgnoreCase)).ToList();

        var rows = new List<QuickMcpRow>();
        foreach (McpInventoryItem item in inventory.Items)
        {
            if (item.IsBuiltIn && !showBuiltInMcps)
            {
                continue;
            }

            foreach (McpTargetInstance target in targetsToShow)
            {
                McpTargetEntryState entryState = item.GetState(target.TargetId);
                if (entryState == McpTargetEntryState.NotInstalled)
                {
                    continue;
                }

                if (entryState == McpTargetEntryState.ReadOnlyBuiltIn && !showBuiltInMcps)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(normalizedQuery))
                {
                    McpServerDefinition def = item.GetDefinition(target.TargetId);
                    bool matches = item.DisplayName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                        || item.CanonicalId.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                        || target.DisplayName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(def.DisplayEndpoint) && def.DisplayEndpoint.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase));
                    if (!matches)
                    {
                        continue;
                    }
                }

                rows.Add(new QuickMcpRow(item, target, entryState));
            }
        }

        return rows
            .OrderBy(r => r.State == McpTargetEntryState.ReadOnlyBuiltIn ? 1 : 0)
            .ThenBy(r => r.Item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Target.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<SkillTargetInstance> GetDetectedSkillTargets(SkillsScanResult? scan, bool showBuiltInAgentSkills)
    {
        if (scan is null)
        {
            return [];
        }

        var result = new List<SkillTargetInstance>();
        foreach (SkillTargetInstance target in scan.Targets)
        {
            if (target.IsReadOnly && !showBuiltInAgentSkills)
            {
                continue;
            }

            bool hasAnySkill = scan.Skills.Any(s =>
                s.InstalledPaths.ContainsKey(target.TargetId)
                && (showBuiltInAgentSkills || !s.IsBuiltIn));
            if (hasAnySkill || Directory.Exists(target.RootPath))
            {
                result.Add(target);
            }
        }

        return result;
    }

    private static List<SkillItem> BuildQuickSkills(
        SkillsScanResult scan,
        bool showBuiltInAgentSkills,
        string effectiveSkillTargetId,
        string searchQuery)
    {
        string normalizedQuery = searchQuery?.Trim() ?? string.Empty;
        return scan.Skills
            .Where(s => showBuiltInAgentSkills || !s.IsBuiltIn)
            .Where(s => effectiveSkillTargetId == "All" || s.InstalledPaths.ContainsKey(effectiveSkillTargetId))
            .Where(s => string.IsNullOrEmpty(normalizedQuery)
                || s.Name.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                || s.Id.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(s.SourceRepo) && s.SourceRepo.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(s.PluginName) && s.PluginName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(s => s.InstanceStatuses.Values.Contains(SkillUpdateStatus.UpdateAvailable) ? 0
                : s.InstanceStatuses.Values.Contains(SkillUpdateStatus.MissingSource) ? 1
                : s.InstanceStatuses.Values.Contains(SkillUpdateStatus.ModifiedLocally) ? 2
                : 3)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ShortSkillTargetLabel(SkillTargetInstance target) => target.AgentTarget switch
    {
        SkillAgentTarget.AntigravityGlobal     => "Antigravity",
        SkillAgentTarget.OpenAiCodex           => "Codex",
        SkillAgentTarget.GitHubCopilot         => "Copilot",
        SkillAgentTarget.ClaudeCode            => "Claude Code",
        SkillAgentTarget.Cursor                => "Cursor",
        SkillAgentTarget.UniversalAgentsGlobal => "Universal (.agents)",
        _                                      => target.DisplayName
    };

    private static string BuildSkillsSettingsDependencyKey(AppSettings settings)
    {
        string workspaces = string.Join('|',
            (settings.WorkspaceFolders ?? [])
            .Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path))
            .Select(w => w.Path.Trim()));
        return $"{settings.ShowBuiltInAgentSkills}:{workspaces}";
    }

    private static string ShortTargetLabel(McpTargetInstance target) => target.AgentTarget switch
    {
        McpAgentTarget.Antigravity   => "Antigravity",
        McpAgentTarget.OpenAiCodex   => "Codex",
        McpAgentTarget.GitHubCopilot => "Copilot",
        McpAgentTarget.ClaudeCode    => target.IsGlobal ? "Claude Code" : target.DisplayName,
        McpAgentTarget.VsCode        => target.IsGlobal ? "VS Code" : target.DisplayName,
        McpAgentTarget.Cursor        => "Cursor",
        McpAgentTarget.ClaudeDesktop => "Claude Desktop",
        _                            => target.DisplayName
    };

    private static string FormatTransportLabel(McpTransportKind transport) => transport switch
    {
        McpTransportKind.Stdio          => "STDIO",
        McpTransportKind.StreamableHttp => "HTTP",
        McpTransportKind.Sse            => "SSE",
        _                               => "MCP"
    };

    private static string FormatSafeEndpointPreview(McpServerDefinition def)
    {
        string raw = def.DisplayEndpoint;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Configured";
        }

        return raw.Length <= 56 ? raw : raw[..53] + "…";
    }

    private static string BuildSettingsDependencyKey(AppSettings settings)
    {
        string workspaces = string.Join('|',
            (settings.WorkspaceFolders ?? [])
            .Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path))
            .Select(w => w.Path.Trim()));
        return $"{settings.ShowBuiltInMcps}:{workspaces}";
    }
}

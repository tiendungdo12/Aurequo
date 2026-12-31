using System.Diagnostics;
using System.IO;
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Localization;
using Aurequo.Core.Models;
using Aurequo.Core.Security;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Aurequo.App.Components.Common.FluentSettingsControls;
using static Microsoft.UI.Reactor.Factories;
using NativeGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Aurequo.App.Components.Pages;

/// <summary>Gallery-style settings using native Toolkit controls through generated Reactor wrappers.</summary>
public class SettingsPage : Component
{
    private sealed record SettingsSlice(
        AppSettings Settings,
        AppUpdateCheckResult? AppUpdateResult,
        bool IsCheckingAppUpdate);

    private sealed record SettingsFeedback(bool IsSuccess, Func<string, string> ResolveTitle, Func<string, string> ResolveMessage);
    private sealed record WorkspaceFolderProbe(
        bool RootExists,
        string[] DetectedSkillSubpaths,
        string[] DetectedMcpConfigs);

    private static ToggleSwitchElement SettingsToggle(bool isOn, Action<bool> onToggled, string onLabel, string offLabel) =>
        ToggleSwitch(isOn, onToggled, onLabel, offLabel)
            .HAlign(HorizontalAlignment.Right)
            .OnMountAdd(static toggle => toggle.Loaded += AlignSettingsToggleTrack)
            .OnUnmountAdd(static toggle => toggle.Loaded -= AlignSettingsToggleTrack);

    private static void AlignSettingsToggleTrack(object sender, RoutedEventArgs args)
    {
        if (sender is not ToggleSwitch toggle || FindToggleLayout(toggle) is not NativeGrid layout)
        {
            return;
        }

        // WinUI puts its track in the first column and its status in the last.
        // Move the native parts, keeping the thumb behavior and visual states intact.
        foreach (var child in layout.Children.OfType<FrameworkElement>())
        {
            switch (child.Name)
            {
                case "OuterBorder" or "SwitchKnobBounds" or "SwitchKnob":
                    NativeGrid.SetColumn(child, 2);
                    break;
                case "OnContentPresenter" or "OffContentPresenter":
                    NativeGrid.SetColumn(child, 0);
                    break;
            }
        }

        layout.MinWidth = 0;
        layout.HorizontalAlignment = HorizontalAlignment.Right;
    }

    private static NativeGrid? FindToggleLayout(DependencyObject node)
    {
        if (node is NativeGrid grid && grid.ColumnDefinitions.Count == 3 &&
            grid.Children.Any(static child => child is FrameworkElement { Name: "SwitchKnobBounds" }))
        {
            return grid;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            if (FindToggleLayout(VisualTreeHelper.GetChild(node, i)) is NativeGrid layout)
            {
                return layout;
            }
        }

        return null;
    }

    private static readonly Dictionary<uint, SolidColorBrush> s_comboBrushCache = new();
    private static readonly string[] WorkspaceSkillProbeSubpaths =
    [
        ".github/skills",
        ".grok/skills",
        ".cursor/skills",
        ".codex/skills",
        ".claude/skills"
    ];

    private static readonly string[] WorkspaceMcpConfigProbePaths =
    [
        ".mcp.json",
        ".vscode/mcp.json",
        ".cursor/mcp.json"
    ];

    private static IReadOnlyDictionary<string, WorkspaceFolderProbe> ProbeWorkspaceFolders(IReadOnlyList<WorkspaceFolderEntry> folders)
    {
        var map = new Dictionary<string, WorkspaceFolderProbe>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder.Path)) continue;
            string root = SkillSafetyGuard.NormalizePath(folder.Path);
            if (!Directory.Exists(root))
            {
                map[root] = new WorkspaceFolderProbe(false, [], []);
                continue;
            }

            var detectedSkills = WorkspaceSkillProbeSubpaths
                .Where(sub => Directory.Exists(Path.Combine(root, sub.Replace('/', Path.DirectorySeparatorChar))))
                .ToArray();
            var detectedMcps = WorkspaceMcpConfigProbePaths
                .Where(rel => File.Exists(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))))
                .ToArray();
            map[root] = new WorkspaceFolderProbe(true, detectedSkills, detectedMcps);
        }

        return map;
    }

    private readonly AppStore _store;
    private readonly Action<bool> _setStartup;
    private readonly Func<bool> _getStartup;
    private readonly Func<Task<string?>> _pickFolderAsync;
    private readonly Action<string> _openFolder;
    private readonly Func<string?> _readGitHubPat;
    private readonly Func<string, bool> _saveGitHubPat;
    private readonly Func<bool> _deleteGitHubPat;
    private readonly Func<string?> _readGitLabToken;
    private readonly Func<string, bool> _saveGitLabToken;
    private readonly Func<bool> _deleteGitLabToken;
    private readonly Func<CancellationToken, Task<AppUpdateCheckResult>>? _checkAppUpdatesAsync;
    private readonly Action<string> _openExternalUrl;
    private readonly AppDistributionChannel? _distributionChannelOverride;
    private readonly Func<AppSettings, IReadOnlyList<AgentDetectionStatus>> _detectAgents;

    public SettingsPage() : this(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null) { }

    public SettingsPage(
        AppStore? store,
        Action<bool>? setStartup = null,
        Func<bool>? getStartup = null,
        Func<Task<string?>>? pickFolderAsync = null,
        Action<string>? openFolder = null,
        Func<string?>? readGitHubPat = null,
        Func<string, bool>? saveGitHubPat = null,
        Func<bool>? deleteGitHubPat = null,
        Func<string?>? readGitLabToken = null,
        Func<string, bool>? saveGitLabToken = null,
        Func<bool>? deleteGitLabToken = null,
        Func<CancellationToken, Task<AppUpdateCheckResult>>? checkAppUpdatesAsync = null,
        Action<string>? openExternalUrl = null,
        AppDistributionChannel? distributionChannelOverride = null,
        Func<AppSettings, IReadOnlyList<AgentDetectionStatus>>? detectAgents = null)
    {
        _store = store ?? AppStore.Current;
        _setStartup = setStartup ?? (enabled =>
        {
            if (PackageIdentityHelper.HasPackageIdentity)
            {
                PackageIdentityHelper.SetStartupTaskEnabled(enabled, PackageIdentityHelper.DefaultStartupTaskId);
                return;
            }

            new StartupRegistryService().SetEnabled(enabled);
        });
        _getStartup = getStartup ?? (() =>
            PackageIdentityHelper.HasPackageIdentity
                ? PackageIdentityHelper.IsStartupTaskEnabled(PackageIdentityHelper.DefaultStartupTaskId)
                : new StartupRegistryService().IsEnabled());
        _pickFolderAsync = pickFolderAsync ?? (async () =>
            (await PickFolderAsync(new FolderPickerOptions
            {
                Title = AppStrings.Get(_store.GetSnapshot().Settings.Language, "Settings.Workspaces.Add"),
                SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.ComputerFolder
            }))?.Path);
        _openFolder = openFolder ?? DefaultOpenFolder;
        _readGitHubPat = readGitHubPat ?? Win32CredentialStore.ReadGitHubSkillsPat;
        _saveGitHubPat = saveGitHubPat ?? Win32CredentialStore.SaveGitHubSkillsPat;
        _deleteGitHubPat = deleteGitHubPat ?? Win32CredentialStore.DeleteGitHubSkillsPat;
        _readGitLabToken = readGitLabToken ?? Win32CredentialStore.ReadGitLabSkillsToken;
        _saveGitLabToken = saveGitLabToken ?? Win32CredentialStore.SaveGitLabSkillsToken;
        _deleteGitLabToken = deleteGitLabToken ?? Win32CredentialStore.DeleteGitLabSkillsToken;
        _checkAppUpdatesAsync = checkAppUpdatesAsync;
        _openExternalUrl = openExternalUrl ?? LaunchExternalUrl;
        _distributionChannelOverride = distributionChannelOverride;
        _detectAgents = detectAgents ?? (s => AgentCatalog.DetectAll(s));
    }

    private SettingsSlice ReadSettingsSlice()
    {
        AppState snapshot = _store.GetSnapshot();
        return new SettingsSlice(snapshot.Settings, snapshot.AppUpdateResult, snapshot.IsCheckingAppUpdate);
    }

    public override Element Render()
    {
        uint dpi = UseDpi();
        var settingsScrollRef = this.UseElementRef<Microsoft.UI.Xaml.Controls.ScrollViewer>();
        var settingsHeaderRef = this.UseElementRef<Border>();
        var settingsHostRef = this.UseElementRef<Border>();
        var slice = UseExternalStore(_store.Subscribe, ReadSettingsSlice);
        AppSettings settings = slice.Settings;
        AppUpdateCheckResult? appUpdateResult = slice.AppUpdateResult;
        bool isCheckingAppUpdate = slice.IsCheckingAppUpdate;
        AppDistributionChannel channel = _distributionChannelOverride ?? AppBuildInfo.DistributionChannel;
        string lang = settings.Language;
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);
        var (isColorDialogOpen, setColorDialogOpen) = UseState(false);
        var (draftAccentColor, setDraftAccentColor) = UseState(
            AccentColorService.TryParseHex(settings.CustomAccentColor, out var initCustom)
                ? initCustom
                : Windows.UI.Color.FromArgb(0xFF, 0x00, 0x78, 0xD4));
        var (accentComboNonce, setAccentComboNonce) = UseState(0);
        var (startupFeedback, setStartupInlineFeedback) = UseState<SettingsFeedback?>(null);
        var (workspaceFeedback, setWorkspaceInlineFeedback) = UseState<SettingsFeedback?>(null);
        var (patInput, setPatInput) = UseState(string.Empty);
        var (savedPat, setSavedPat) = UseState<string?>(null, threadSafe: true);
        var (revealPat, setRevealPat) = UseState(false);
        var (patFeedback, setPatInlineFeedback) = UseState<SettingsFeedback?>(null);
        var (gitLabTokenInput, setGitLabTokenInput) = UseState(string.Empty);
        var (savedGitLabToken, setSavedGitLabToken) = UseState<string?>(null, threadSafe: true);
        var (revealGitLabToken, setRevealGitLabToken) = UseState(false);
        var (gitLabTokenFeedback, setGitLabTokenInlineFeedback) = UseState<SettingsFeedback?>(null);

        void RouteSettingsFeedback(SettingsFeedback? next, Action<SettingsFeedback?> setInline, string toastId)
        {
            if (next is { IsSuccess: true })
            {
                setInline(null);
                _store.ShowToast(AppToastTone.Success, next.ResolveTitle, next.ResolveMessage, automationId: toastId);
                return;
            }

            setInline(next);
        }

        void setStartupFeedback(SettingsFeedback? next) => RouteSettingsFeedback(next, setStartupInlineFeedback, "Settings_StartupToast");
        void setWorkspaceFeedback(SettingsFeedback? next) => RouteSettingsFeedback(next, setWorkspaceInlineFeedback, "Settings_WorkspaceToast");
        void setPatFeedback(SettingsFeedback? next) => RouteSettingsFeedback(next, setPatInlineFeedback, "Settings_PatToast");
        void setGitLabTokenFeedback(SettingsFeedback? next) => RouteSettingsFeedback(next, setGitLabTokenInlineFeedback, "Settings_GitLabToast");
        var (copiedTokenKey, setCopiedTokenKey) = UseState<string?>(null);
        bool hasPat = !string.IsNullOrEmpty(savedPat);
        bool hasGitLabToken = !string.IsNullOrEmpty(savedGitLabToken);
        var (aboutExpanded, setAboutExpanded) = UseState(_store.SessionAboutExpanded);
        var (agentsExpanded, setAgentsExpanded) = UseState(false);
        var (workspacesExpanded, setWorkspacesExpanded) = UseState((settings.WorkspaceFolders ?? []).Count > 0);
        var (tokensExpanded, setTokensExpanded) = UseState(false);
        var (removingWorkspacePath, setRemovingWorkspacePath) = UseState<string?>(null);

        string agentVisibilityKey = string.Join(',',
            (settings.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>())
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key}={(int)kv.Value}"));
        var agentsProbe = UseResource(
            ct => Task.Run(() => _detectAgents(settings), ct),
            deps: [agentVisibilityKey]);
        IReadOnlyList<AgentDetectionStatus> agentStatuses = agentsProbe switch
        {
            AsyncValue<IReadOnlyList<AgentDetectionStatus>>.Data data => data.Value,
            AsyncValue<IReadOnlyList<AgentDetectionStatus>>.Reloading reloading => reloading.Previous,
            _ => []
        };

        string workspaceProbeKey = string.Join('\n', (settings.WorkspaceFolders ?? []).Select(static w => w.Path));
        var workspaceProbe = UseResource(
            ct => Task.Run(() => ProbeWorkspaceFolders(settings.WorkspaceFolders ?? []), ct),
            deps: [workspaceProbeKey]);
        IReadOnlyDictionary<string, WorkspaceFolderProbe>? workspaceProbes = workspaceProbe switch
        {
            AsyncValue<IReadOnlyDictionary<string, WorkspaceFolderProbe>>.Data data => data.Value,
            AsyncValue<IReadOnlyDictionary<string, WorkspaceFolderProbe>>.Reloading reloading => reloading.Previous,
            _ => null
        };

        var aboutExpandedRef = UseRef(_store.SessionAboutExpanded);
        aboutExpandedRef.Current = aboutExpanded;

        UseEffect(() =>
        {
            bool mounted = true;
            _ = Task.Run(() =>
            {
                try
                {
                    bool actualState = _getStartup();
                    if (mounted && _store.GetSnapshot().Settings.LaunchAtStartup != actualState)
                    {
                        _store.UpdateSettings(s => s with { LaunchAtStartup = actualState });
                    }
                }
                catch
                {
                }

                try
                {
                    string? rawPat = _readGitHubPat()?.Trim();
                    string? rawGitLab = _readGitLabToken()?.Trim();
                    if (mounted)
                    {
                        setSavedPat(string.IsNullOrEmpty(rawPat) ? null : rawPat);
                        setSavedGitLabToken(string.IsNullOrEmpty(rawGitLab) ? null : rawGitLab);
                    }
                }
                catch
                {
                    if (mounted)
                    {
                        setSavedPat(null);
                        setSavedGitLabToken(null);
                    }
                }
            });

            return () => mounted = false;
        }, []);

        bool osIsDark = UseExternalStore(SystemTheme.Subscribe, static () => SystemTheme.IsDark);
        ElementTheme resolvedTheme = SystemTheme.ResolveTheme(settings.Theme, osIsDark);

        string[] languageLabels =
        [
            L("Settings.Language.FollowSystem"),
            AppLanguage.Supported[0].NativeName,
            AppLanguage.Supported[1].NativeName
        ];
        int languageIndex = AppLanguage.NormalizeSetting(settings.Language) switch
        {
            AppLanguage.EnglishUsCode => 1,
            AppLanguage.VietnameseCode => 2,
            _ => 0
        };

        string[] themes = [L("Settings.Theme.Light"), L("Settings.Theme.Dark"), L("Settings.Theme.System")];
        int theme = settings.Theme.ToLowerInvariant() switch { "light" => 0, "dark" => 1, _ => 2 };

        string[] backdrops = AurequoTokens.BackdropPresets;
        string[] localizedBackdropLabels =
        [
            L("Backdrop.None"),
            L("Backdrop.Mica"),
            L("Backdrop.MicaAlt"),
            L("Backdrop.AcrylicBase"),
            L("Backdrop.AcrylicThin"),
            L("Backdrop.Glass")
        ];
        static int BackdropIndex(string? value, BackdropPreset fallback)
        {
            string label = AurequoTokens.GetBackdropLabel(AurequoTokens.ParseBackdropPreset(value, fallback));
            int idx = Array.IndexOf(AurequoTokens.BackdropPresets, label);
            return idx >= 0 ? idx : Array.IndexOf(AurequoTokens.BackdropPresets, AurequoTokens.GetBackdropLabel(fallback));
        }

        int backdrop = BackdropIndex(settings.Backdrop, BackdropPreset.Mica);
        int widgetBackdrop = BackdropIndex(settings.WidgetBackdrop, BackdropPreset.AcrylicBase);
        SkillAgentTarget[] installTargets =
        [
            SkillAgentTarget.AntigravityGlobal,
            SkillAgentTarget.OpenAiCodex,
            SkillAgentTarget.ClaudeCode,
            SkillAgentTarget.GitHubCopilot,
            SkillAgentTarget.Cursor,
            SkillAgentTarget.OpenCode,
            SkillAgentTarget.UniversalAgentsGlobal,
            SkillAgentTarget.Workspace
        ];
        string[] installTargetLabels =
        [
            "Antigravity (global)",
            "OpenAI Codex (global)",
            "Claude Code (global)",
            "GitHub Copilot (global)",
            "Grok Build (global)",
            "OpenCode (global)",
            "Universal agents (.agents)",
            L("Settings.Workspaces.TargetWorkspace")
        ];
        int defaultInstallTargetIndex = Math.Max(0, Array.IndexOf(installTargets, settings.DefaultSkillInstallTarget));

        static void LaunchUrl(string url) => LaunchExternalUrl(url);

        Element ActionCard(string title, string description, string icon, string url, string id) =>
            FluentCard(
                header: title,
                description: description,
                headerIcon: Icon(FontIcon(icon)),
                isClickEnabled: true,
                onClick: () => LaunchUrl(url),
                actionIconToolTip: L("Settings.About.OpenInBrowser"),
                automationId: id);

        static SolidColorBrush CachedBrush(Windows.UI.Color color)
        {
            uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            if (!s_comboBrushCache.TryGetValue(key, out SolidColorBrush? brush))
            {
                brush = new SolidColorBrush(color);
                s_comboBrushCache[key] = brush;
            }
            return brush;
        }

        ComboBoxElement WithThemeComboResources(ComboBoxElement combo)
        {
            var bg = AccentColorService.ResolveControlColor("ComboBoxBackground", settings, resolvedTheme);
            var bgHover = AccentColorService.ResolveControlColor("ComboBoxBackgroundPointerOver", settings, resolvedTheme);
            var bgPressed = AccentColorService.ResolveControlColor("ComboBoxBackgroundPressed", settings, resolvedTheme);
            var border = AccentColorService.ResolveControlColor("ComboBoxBorderBrush", settings, resolvedTheme);
            var dropDown = AccentColorService.ResolveControlColor("ComboBoxDropDownBackground", settings, resolvedTheme);
            return combo.Resources(r => r
                .Set("ComboBoxBackground", CachedBrush(bg))
                .Set("ComboBoxBackgroundPointerOver", CachedBrush(bgHover))
                .Set("ComboBoxBackgroundPressed", CachedBrush(bgPressed))
                .Set("ComboBoxBorderBrush", CachedBrush(border))
                .Set("ComboBoxDropDownBackground", CachedBrush(dropDown)));
        }

        Element Row(string title, string description, string icon, Element control, string id) =>
            FluentCard(
                header: title,
                description: description,
                headerIcon: Icon(FontIcon(icon)),
                content: (control is ComboBoxElement combo ? WithThemeComboResources(combo) : control)
                    .AutomationId(id)
                    .AutomationName(title),
                automationId: id + "_Card");

        Element? RenderStoredTokenPreview(
            string tokenKey,
            string? storedValue,
            bool isRevealed,
            Action onToggleReveal,
            string automationPrefix)
        {
            if (string.IsNullOrEmpty(storedValue))
            {
                return null;
            }

            string displayed = isRevealed ? storedValue : MaskTokenValue(storedValue);
            bool isCopied = string.Equals(copiedTokenKey, tokenKey, StringComparison.Ordinal);

            return FlexRow(
                Border(
                    TextBlock(displayed)
                        .FontFamily("Cascadia Mono, Consolas")
                        .FontSize(12)
                        .IsTextSelectionEnabled(true)
                        .Set(tb => TextContextMenuHelper.Attach(tb, lang))
                        .AutomationId($"{automationPrefix}_Value")
                        .AutomationName($"{L("Settings.Tokens.CurrentValue")}: {MaskTokenValue(storedValue)}"))
                .Padding(10, 6)
                .CornerRadius(6)
                .Background(Theme.LayerFill)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .MaxWidth(340)
                .VAlign(VerticalAlignment.Center),
                Button(
                    HStack(6,
                        Icon(FontIcon(FluentIcons.Shield, 12)),
                        Caption(isRevealed ? L("Settings.Tokens.HideToken") : L("Settings.Tokens.ShowToken"))),
                    onToggleReveal)
                .ToolTip(isRevealed ? L("Settings.Tokens.HideToken") : L("Settings.Tokens.ShowToken"))
                .AutomationId($"{automationPrefix}_Reveal")
                .AutomationName(isRevealed ? L("Settings.Tokens.HideToken") : L("Settings.Tokens.ShowToken")),
                Button(
                    HStack(6,
                        Icon(FontIcon(isCopied ? FluentIcons.CheckMark : FluentIcons.Copy, 12)),
                        Caption(isCopied ? L("Settings.Tokens.Copied") : L("Settings.Tokens.CopyToken"))),
                    () =>
                    {
                        CopyTextToClipboard(storedValue);
                        setCopiedTokenKey(tokenKey);
                    })
                .ToolTip(L("Settings.Tokens.CopyToken"))
                .AutomationId($"{automationPrefix}_Copy")
                .AutomationName(L("Settings.Tokens.CopyToken"))
            ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 6, AlignItems = FlexAlign.Center };
        }

        Element RenderGitLabTokenCard() =>
            FluentCard(
                header: L("Settings.Tokens.GitLabHeader"),
                description: hasGitLabToken
                    ? L("Settings.Tokens.GitLabSavedDesc")
                    : L("Settings.Tokens.GitLabOptionalDesc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                contentAlignment: FluentContentAlignment.Vertical,
                embedded: true,
                automationId: "Setting_GitLabSkillsToken_Card",
                content: VStack(8,
                    AurequoTokens.FluentBadge(
                        hasGitLabToken ? L("Common.Configured") : L("Common.NotSet"),
                        hasGitLabToken ? BadgeTone.Success : BadgeTone.Neutral)
                        .HAlign(HorizontalAlignment.Left),
                    RenderStoredTokenPreview(
                        "gitlab",
                        savedGitLabToken,
                        revealGitLabToken,
                        () => setRevealGitLabToken(!revealGitLabToken),
                        "Setting_GitLabSkillsToken"),
                    FlexRow(
                        PasswordBox(gitLabTokenInput, value =>
                        {
                            setGitLabTokenInput(value);
                            setGitLabTokenFeedback(null);
                        }, placeholderText: hasGitLabToken ? L("Settings.Tokens.GitLabPlaceholderReplace") : L("Settings.Tokens.GitLabPlaceholderNew"))
                            .PasswordRevealMode(PasswordRevealMode.Peek)
                            .Width(AurequoTokens.SettingsControlWidth)
                            .AutomationId("Setting_GitLabSkillsToken_Input")
                            .AutomationName(L("Settings.Tokens.GitLabHeader")),
                        Button(L("Common.Save"), () =>
                        {
                            string token = gitLabTokenInput.Trim();
                            if (string.IsNullOrWhiteSpace(token)) return;
                            if (_saveGitLabToken(token))
                            {
                                setGitLabTokenInput(string.Empty);
                                setSavedGitLabToken(token);
                                setRevealGitLabToken(false);
                                if (string.Equals(copiedTokenKey, "gitlab", StringComparison.Ordinal))
                                {
                                    setCopiedTokenKey(null);
                                }
                                setGitLabTokenFeedback(new SettingsFeedback(
                                    true,
                                    l => AppStrings.Get(l, "Settings.Tokens.GitLabSavedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.SavedDesc")));
                            }
                            else
                            {
                                setGitLabTokenFeedback(new SettingsFeedback(
                                    false,
                                    l => AppStrings.Get(l, "Settings.Tokens.SaveFailedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.SaveFailedTitle")));
                            }
                        })
                            .AccentButton()
                            .IsEnabled(!string.IsNullOrWhiteSpace(gitLabTokenInput))
                            .AutomationId("Setting_GitLabSkillsToken_Save"),
                        Button(L("Common.Clear"), () =>
                        {
                            if (_deleteGitLabToken())
                            {
                                setGitLabTokenInput(string.Empty);
                                setSavedGitLabToken(null);
                                setRevealGitLabToken(false);
                                if (string.Equals(copiedTokenKey, "gitlab", StringComparison.Ordinal))
                                {
                                    setCopiedTokenKey(null);
                                }
                                setGitLabTokenFeedback(new SettingsFeedback(
                                    true,
                                    l => AppStrings.Get(l, "Settings.Tokens.GitLabClearedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.GitLabClearedMsg")));
                            }
                            else
                            {
                                setGitLabTokenFeedback(new SettingsFeedback(
                                    false,
                                    l => AppStrings.Get(l, "Settings.Tokens.ClearFailedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.ClearFailedTitle")));
                            }
                        })
                            .IsEnabled(hasGitLabToken)
                            .AutomationId("Setting_GitLabSkillsToken_Clear")
                    ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 8, AlignItems = FlexAlign.Center },
                    ifNotNull(gitLabTokenFeedback, feedback =>
                        ((feedback.IsSuccess
                            ? InfoBar(feedback.ResolveTitle(lang), feedback.ResolveMessage(lang)).Success()
                            : InfoBar(feedback.ResolveTitle(lang), feedback.ResolveMessage(lang)).Error()) with
                        {
                            IsOpen = true,
                            OnClosed = () => setGitLabTokenFeedback(null)
                        })
                        .IsClosable(true)
                        .AutomationId("Setting_GitLabSkillsToken_Feedback")
                        .WithKey($"gitlab-feedback:{lang}"))));

        Element Group(string heading, params Element?[] cards) => VStack(8,
            BodyStrong(heading).HeadingLevel(Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2),
            VStack(4, cards.Where(c => c != null).Select(c => c!).ToArray()).HAlign(HorizontalAlignment.Stretch));

        async Task AddWorkspaceFolderAsync()
        {
            try
            {
                string? picked = await _pickFolderAsync();
                if (string.IsNullOrWhiteSpace(picked))
                {
                    return;
                }

                string normalized = SkillSafetyGuard.NormalizePath(picked);
                var current = _store.GetSnapshot().Settings.WorkspaceFolders;
                if (current.Any(w => string.Equals(SkillSafetyGuard.NormalizePath(w.Path), normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    setWorkspaceFeedback(new SettingsFeedback(
                        false,
                        l => AppStrings.Get(l, "Settings.Workspaces.AlreadyTitle"),
                        l => AppStrings.Format(l, "Settings.Workspaces.AlreadyMsg", normalized)));
                    return;
                }

                string displayName = Path.GetFileName(normalized) is { Length: > 0 } folderName
                    ? folderName
                    : normalized;

                var entry = new WorkspaceFolderEntry
                {
                    Path = normalized,
                    DisplayName = displayName,
                    IsEnabled = true,
                    PreferredSkillFolder = ".agents/skills"
                };

                _store.UpdateSettings(s => s with
                {
                    WorkspaceFolders = s.WorkspaceFolders.Append(entry).ToArray()
                });
            setWorkspacesExpanded(true);

                string defaultTarget = Path.Combine(normalized, ".agents", "skills");
                setWorkspaceFeedback(new SettingsFeedback(
                    true,
                    l => AppStrings.Get(l, "Settings.Workspaces.AddedTitle"),
                    l => AppStrings.Format(l, "Settings.Workspaces.AddedMsg", normalized, defaultTarget)));
            }
            catch (Exception ex)
            {
                setWorkspaceFeedback(new SettingsFeedback(false, l => AppStrings.Get(l, "Settings.Workspaces.AddFailedTitle"), _ => ex.Message));
            }
        }

        void ToggleWorkspace(string workspacePath, bool enabled)
        {
            string normalizedTarget = SkillSafetyGuard.NormalizePath(workspacePath);
            _store.UpdateSettings(s => s with
            {
                WorkspaceFolders = s.WorkspaceFolders
                    .Select(w => string.Equals(SkillSafetyGuard.NormalizePath(w.Path), normalizedTarget, StringComparison.OrdinalIgnoreCase)
                        ? w with { IsEnabled = enabled }
                        : w)
                    .ToArray()
            });
        }

        void RemoveWorkspace(string workspacePath, string displayName)
        {
            string normalizedTarget = SkillSafetyGuard.NormalizePath(workspacePath);
            _store.UpdateSettings(s => s with
            {
                WorkspaceFolders = s.WorkspaceFolders
                    .Where(w => !string.Equals(SkillSafetyGuard.NormalizePath(w.Path), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                    .ToArray()
            });
            setWorkspaceFeedback(new SettingsFeedback(true, l => AppStrings.Get(l, "Settings.Workspaces.RemovedTitle"), l => AppStrings.Format(l, "Settings.Workspaces.RemovedMsg", displayName)));
        }

        Element RenderWorkspaceRow(WorkspaceFolderEntry captured, int index)
        {
            string normalizedRoot = SkillSafetyGuard.NormalizePath(captured.Path);
            string displayName = !string.IsNullOrWhiteSpace(captured.DisplayName)
                ? captured.DisplayName
                : (Path.GetFileName(normalizedRoot) is { Length: > 0 } folderName ? folderName : normalizedRoot);

            string installSubpath = SkillsScannerService.ResolveWorkspaceInstallSubpath(captured);
            string installTarget = SkillSafetyGuard.ResolveSafeChildPath(normalizedRoot, installSubpath);
            WorkspaceFolderProbe? probe = null;
            if (workspaceProbes is not null && workspaceProbes.TryGetValue(normalizedRoot, out var foundProbe))
            {
                probe = foundProbe;
            }

            var status = probe is { RootExists: false }
                ? Caption(L("Settings.Workspaces.Unavailable")).SemiBold()
                : !captured.IsEnabled ? Caption(L("Settings.Workspaces.ScanDisabled")).Foreground(Theme.SecondaryText) : null;

            // These are path hints from the settings probe, not results from the live scan.
            // Keep them available even when the workspace is excluded from scanning.
            string[] detected = probe is { RootExists: true }
                ? [.. probe.DetectedSkillSubpaths, .. probe.DetectedMcpConfigs.Select(rel => Lf("Settings.Workspaces.DetectedMcp", rel))]
                : [];

            string scanLabel = L("Settings.Workspaces.Scan");
            return Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto], [GridSize.Auto],
                Border(Icon(FontIcon(FluentIcons.Folder)))
                    .Width(20)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(0, 0, 16, 0)
                    .AutomationId($"WorkspaceFolder_Icon_{index}")
                    .Grid(0, 0),
                VStack(2,
                    Body(displayName).MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(displayName)
                        .AutomationId($"WorkspaceFolder_Name_{index}"),
                    Caption(normalizedRoot).Foreground(Theme.SecondaryText)
                        .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(normalizedRoot)
                        .AutomationId($"WorkspaceFolder_Path_{index}"),
                    Caption(Lf("Settings.Workspaces.InstallsTo", installSubpath)).Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.Wrap).ToolTip(installTarget)
                        .AutomationId($"WorkspaceFolder_InstallLocation_{index}"),
                    status?.TextWrapping(TextWrapping.Wrap)
                        .AutomationId($"WorkspaceFolder_Status_{index}"),
                    detected.Length > 0
                        ? Caption(Lf("Settings.Workspaces.Detected", string.Join(", ", detected)))
                            .Foreground(Theme.SecondaryText).TextWrapping(TextWrapping.Wrap)
                            .AutomationId($"WorkspaceFolder_Detected_{index}")
                        : null)
                    .Margin(0, 0, 16, 0)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 1),
                SettingsToggle(captured.IsEnabled, val => ToggleWorkspace(captured.Path, val), scanLabel, scanLabel)
                    .MinWidth(0)
                    .VAlign(VerticalAlignment.Center)
                    .AutomationId($"WorkspaceFolder_Toggle_{index}")
                    .AutomationName(Lf("Settings.Workspaces.EnableAria", displayName))
                    .Grid(0, 2),
                OverflowMenu.RenderHierarchical(
                    $"WorkspaceFolder_Overflow_{index}",
                    Lf("Settings.Workspaces.ActionsAria", displayName),
                    (OverflowMenuEntry[]) [
                        new OverflowMenuAction(L("Settings.Workspaces.OpenExplorer"), () => _openFolder(normalizedRoot),
                            $"WorkspaceFolder_Open_{index}", FluentIcons.OpenWindow),
                        new OverflowMenuAction(L("Settings.Workspaces.CopyPath"), () => CopyTextToClipboard(normalizedRoot),
                            $"WorkspaceFolder_CopyPath_{index}", FluentIcons.Copy),
                        new OverflowMenuSeparator(),
                        new OverflowMenuAction(L("Settings.Workspaces.RemoveTitle"), () => setRemovingWorkspacePath(normalizedRoot),
                            $"WorkspaceFolder_Remove_{index}", IsDestructive: true)
                    ],
                    subtle: true,
                    useCenteredIcon: true)
                    .Margin(8, 0, 0, 0)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 3))
                .Padding(16, 10)
                .HAlign(HorizontalAlignment.Stretch)
                .Set(static grid => grid.UseLayoutRounding = true)
                .AutomationId($"WorkspaceFolder_Row_{index}")
                .WithKey($"ws:{normalizedRoot}");
        }

        Element RenderWorkspacesAndExtensionsSection()
        {
            var folders = settings.WorkspaceFolders ?? [];
            int enabledFolders = folders.Count(static folder => folder.IsEnabled);
            Element[] RenderWorkspaceItems() => folders.Count == 0
                ? [
                    FluentCard(
                        header: L("Settings.Workspaces.EmptyTitle"),
                        description: L("Settings.Workspaces.EmptyDesc"),
                        headerIcon: Icon(FontIcon(FluentIcons.Folder)),
                        embedded: true,
                        automationId: "WorkspaceFolders_EmptyCard")
                ]
                : folders.Select(RenderWorkspaceRow).ToArray();

            Element RenderGitHubTokenCard() => FluentCard(
                header: L("Settings.Tokens.GitHubHeader"),
                description: hasPat
                    ? L("Settings.Tokens.GitHubSavedDesc")
                    : L("Settings.Tokens.GitHubOptionalDesc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                contentAlignment: FluentContentAlignment.Vertical,
                embedded: true,
                automationId: "Setting_GitHubSkillsPat_Card",
                content: VStack(8,
                    AurequoTokens.FluentBadge(
                        hasPat ? L("Common.Configured") : L("Common.NotSet"),
                        hasPat ? BadgeTone.Success : BadgeTone.Neutral)
                        .HAlign(HorizontalAlignment.Left),
                    RenderStoredTokenPreview(
                        "github",
                        savedPat,
                        revealPat,
                        () => setRevealPat(!revealPat),
                        "Setting_GitHubSkillsPat"),
                    FlexRow(
                        PasswordBox(patInput, v =>
                        {
                            setPatInput(v);
                            setPatFeedback(null);
                        }, placeholderText: hasPat ? L("Settings.Tokens.GitHubPlaceholderReplace") : L("Settings.Tokens.GitHubPlaceholderNew"))
                            .PasswordRevealMode(PasswordRevealMode.Peek)
                            .Width(AurequoTokens.SettingsControlWidth)
                            .AutomationId("Setting_GitHubSkillsPat_Input")
                            .AutomationName(L("Settings.Tokens.GitHubHeader")),
                        Button(L("Common.Save"), () =>
                        {
                            string trimmed = patInput.Trim();
                            if (string.IsNullOrWhiteSpace(trimmed)) return;
                            bool saved = _saveGitHubPat(trimmed);
                            if (saved)
                            {
                                setPatInput(string.Empty);
                                setSavedPat(trimmed);
                                setRevealPat(false);
                                if (string.Equals(copiedTokenKey, "github", StringComparison.Ordinal))
                                {
                                    setCopiedTokenKey(null);
                                }
                                setPatFeedback(new SettingsFeedback(
                                    true,
                                    l => AppStrings.Get(l, "Settings.Tokens.GitHubSavedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.SavedDesc")));
                            }
                            else
                            {
                                setPatFeedback(new SettingsFeedback(
                                    false,
                                    l => AppStrings.Get(l, "Settings.Tokens.SaveFailedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.SaveFailedTitle")));
                            }
                        })
                            .AccentButton()
                            .IsEnabled(!string.IsNullOrWhiteSpace(patInput))
                            .AutomationId("Setting_GitHubSkillsPat_Save"),
                        Button(L("Common.Clear"), () =>
                        {
                            bool deleted = _deleteGitHubPat();
                            if (deleted)
                            {
                                setPatInput(string.Empty);
                                setSavedPat(null);
                                setRevealPat(false);
                                if (string.Equals(copiedTokenKey, "github", StringComparison.Ordinal))
                                {
                                    setCopiedTokenKey(null);
                                }
                                setPatFeedback(new SettingsFeedback(
                                    true,
                                    l => AppStrings.Get(l, "Settings.Tokens.GitHubClearedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.GitHubClearedMsg")));
                            }
                            else
                            {
                                setPatFeedback(new SettingsFeedback(
                                    false,
                                    l => AppStrings.Get(l, "Settings.Tokens.ClearFailedTitle"),
                                    l => AppStrings.Get(l, "Settings.Tokens.ClearFailedTitle")));
                            }
                        })
                            .IsEnabled(hasPat)
                            .AutomationId("Setting_GitHubSkillsPat_Clear")
                    ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 8, AlignItems = FlexAlign.Center },
                    ifNotNull(patFeedback, fb =>
                        ((fb.IsSuccess
                            ? InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Success()
                            : InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Error())
                        with
                        {
                            IsOpen = true,
                            OnClosed = () => setPatFeedback(null)
                        })
                        .IsClosable(true)
                        .AutomationId("Setting_GitHubSkillsPat_Feedback")
                        .WithKey($"pat-feedback:{lang}"))
                ).HAlign(HorizontalAlignment.Stretch));

            int configuredTokenCount = (hasPat ? 1 : 0) + (hasGitLabToken ? 1 : 0);
            string tokensBadgeText = configuredTokenCount switch
            {
                2 => L("Settings.Tokens.TwoConfigured"),
                1 => L("Settings.Tokens.OneConfigured"),
                _ => L("Common.NotSet")
            };
            BadgeTone tokensBadgeTone = configuredTokenCount > 0 ? BadgeTone.Success : BadgeTone.Neutral;

            int detectedAgentCount = agentStatuses.Count(a => a.IsDetected);
            int visibleAgentCount = agentStatuses.Count(a => a.IsVisible);

            Element[] RenderAgentVisibilityItems()
            {
                string[] modeLabels =
                [
                    L("Settings.Agents.ModeAuto"),
                    L("Settings.Agents.ModeAlwaysShow"),
                    L("Settings.Agents.ModeHidden")
                ];

                var items = new List<Element>(agentStatuses.Count);
                foreach (AgentDetectionStatus status in agentStatuses)
                {
                    AgentDetectionStatus captured = status;
                    string capLabel = (captured.Entry.SupportsMcp, captured.Entry.SupportsSkills) switch
                    {
                        (true, true) => L("Settings.Agents.CapMcpSkills"),
                        (true, false) => L("Settings.Agents.CapMcpOnly"),
                        _ => L("Settings.Agents.CapSkillsOnly")
                    };
                    string pathPreview = captured.McpConfigPath ?? captured.SkillsRootPath ?? string.Empty;
                    int selectedModeIdx = captured.ConfiguredMode switch
                    {
                        AgentVisibilityMode.AlwaysShow => 1,
                        AgentVisibilityMode.Hidden => 2,
                        _ => 0
                    };

                    Element statusBadge = AurequoTokens.FluentBadge(
                        captured.IsDetected ? L("Settings.Agents.DetectedBadge") : L("Settings.Agents.NotFoundBadge"),
                        captured.IsDetected ? BadgeTone.Success : BadgeTone.Neutral);

                    Element modeCombo = WithThemeComboResources(ComboBox(modeLabels, selectedModeIdx, idx =>
                    {
                        AgentVisibilityMode nextMode = idx switch
                        {
                            1 => AgentVisibilityMode.AlwaysShow,
                            2 => AgentVisibilityMode.Hidden,
                            _ => AgentVisibilityMode.Auto
                        };
                        if (nextMode == captured.ConfiguredMode)
                        {
                            return;
                        }

                        _store.UpdateSettings(s =>
                        {
                            var map = new Dictionary<string, AgentVisibilityMode>(
                                s.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>(),
                                StringComparer.OrdinalIgnoreCase);
                            if (nextMode == AgentVisibilityMode.Auto)
                            {
                                map.Remove(captured.Entry.Key);
                            }
                            else
                            {
                                map[captured.Entry.Key] = nextMode;
                            }
                            return s with { AgentVisibility = map };
                        });
                    }).AutomationName($"{captured.Entry.DisplayName} visibility"))
                    .Width(196)
                    .AutomationId($"Setting_AgentVisibility_{captured.Entry.Key}");

                    items.Add(FluentCard(
                        header: captured.Entry.DisplayName,
                        description: string.IsNullOrWhiteSpace(pathPreview) ? capLabel : $"{capLabel} - {pathPreview}",
                        headerIcon: AgentBrandIcon.RenderMini(captured.Entry.McpTargetId ?? captured.Entry.SkillTargetId ?? captured.Entry.Key, 18),
                        content: HStack(8, statusBadge, modeCombo).VAlign(VerticalAlignment.Center),
                        embedded: true,
                        automationId: $"Setting_AgentRow_{captured.Entry.Key}")
                        .WithKey($"agent-vis:{captured.Entry.Key}:{lang}"));
                }

                return items.ToArray();
            }

            Element agentsExpander = FluentExpander(
                header: L("Settings.Agents.Title"),
                description: L("Settings.Agents.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Bot)),
                content: HStack(8,
                    AurequoTokens.FluentBadge(
                        Lf("Settings.Agents.Summary", detectedAgentCount, visibleAgentCount),
                        detectedAgentCount > 0 ? BadgeTone.Success : BadgeTone.Neutral)
                        .IsHitTestVisible(false),
                    Button(
                            Caption(L("Settings.Agents.RunSetup")).SemiBold(),
                            () => _store.RequestOpenQuickSetup())
                        .SubtleButton()
                        .Padding(8, 4)
                        .AutomationName(L("Settings.Agents.RunSetup"))
                        .AutomationId("Setting_Agents_RunSetupButton"))
                    .VAlign(VerticalAlignment.Center),
                isExpanded: agentsExpanded,
                onExpandedChanged: setAgentsExpanded,
                items: agentsExpanded ? RenderAgentVisibilityItems() : [],
                automationId: "Setting_Agents_Expander",
                isContentInteractive: true);

            Element workspaceExpander = FluentExpander(
                header: L("Settings.Workspaces.Header"),
                description: folders.Count == 0
                    ? L("Settings.Workspaces.Desc")
                    : Lf("Settings.Workspaces.ScanSummary", enabledFolders, folders.Count),
                headerIcon: Icon(FontIcon(FluentIcons.Folder)),
                content: Button(
                        HStack(8, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Settings.Workspaces.Add")).SemiBold()),
                        () => { _ = AddWorkspaceFolderAsync(); })
                    .AccentButton()
                    .AutomationId("WorkspaceFolders_AddButton")
                    .AutomationName(L("Settings.Workspaces.Add")),
                isExpanded: workspacesExpanded,
                onExpandedChanged: setWorkspacesExpanded,
                items: workspacesExpanded ? RenderWorkspaceItems() : [],
                toolTip: L("Settings.Workspaces.ProbeTooltip"),
                automationId: "WorkspaceFolders_Section",
                isContentInteractive: true);

            Element tokensExpander = FluentExpander(
                header: L("Settings.Tokens.Header"),
                description: L("Settings.Tokens.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                content: AurequoTokens.FluentBadge(tokensBadgeText, tokensBadgeTone),
                isExpanded: tokensExpanded,
                onExpandedChanged: setTokensExpanded,
                items: tokensExpanded ? [RenderGitHubTokenCard(), RenderGitLabTokenCard()] : [],
                automationId: "Setting_SourceTokens_Expander");

            return Group(L("Settings.Group.Workspaces"),
                agentsExpander,
                workspaceExpander,
                ifNotNull(workspaceFeedback, fb =>
                    ((fb.IsSuccess
                        ? InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Success()
                        : InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Error())
                    with
                    {
                        IsOpen = true,
                        OnClosed = () => setWorkspaceFeedback(null)
                    })
                    .IsClosable(true)
                    .AutomationId("WorkspaceFolders_Feedback")
                    .WithKey($"workspace-feedback:{lang}")),
                Row(
                    L("Settings.DefaultTarget.Title"),
                    L("Settings.DefaultTarget.Desc"),
                    FluentIcons.Download,
                    ComboBox(
                        installTargets
                            .Select((target, idx) => AgentBrandIcon.RenderComboOption(
                                installTargetLabels[idx],
                                AgentBrandIcon.TargetIconKey(target)))
                            .ToArray(),
                        defaultInstallTargetIndex,
                        index =>
                        {
                            if (index >= 0 && index < installTargets.Length)
                            {
                                _store.UpdateSettings(s => s with { DefaultSkillInstallTarget = installTargets[index] });
                            }
                        })
                    .AutomationName(L("Settings.DefaultTarget.Title"))
                    .Width(AurequoTokens.SettingsControlWidth),
                    "Setting_DefaultSkillInstallTarget"),
                tokensExpander)
            .AutomationId("AgentSkills_Section");
        }

        string removingWorkspaceName = removingWorkspacePath ?? string.Empty;
        if (removingWorkspacePath is not null)
        {
            var match = (settings.WorkspaceFolders ?? []).FirstOrDefault(w =>
                string.Equals(SkillSafetyGuard.NormalizePath(w.Path), removingWorkspacePath, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !string.IsNullOrWhiteSpace(match.DisplayName))
            {
                removingWorkspaceName = match.DisplayName;
            }
        }

        var removeWorkspaceDialog = (ContentDialog(
            L("Settings.Workspaces.RemoveTitle"),
            TextBlock(Lf("Settings.Workspaces.RemoveMsg", removingWorkspaceName))
                .TextWrapping(TextWrapping.Wrap)
                .AutomationId("RemoveWorkspace_Message"),
            primaryButtonText: L("Common.Remove")) with
        {
            IsOpen = removingWorkspacePath is not null,
            CloseButtonText = L("Common.Cancel"),
            DefaultButton = ContentDialogButton.None,
            OnClosed = result =>
            {
                if (result == ContentDialogResult.Primary && removingWorkspacePath is { } path)
                {
                    RemoveWorkspace(path, removingWorkspaceName);
                }
                setRemovingWorkspacePath(null);
            }
        }).AutomationId("RemoveWorkspace_Dialog");

        void OpenCustomColorDialog()
        {
            Windows.UI.Color seed = AccentColorService.TryParseHex(settings.CustomAccentColor, out var parsed)
                ? parsed
                : AccentColorService.ReadSystemRamp().Base;
            setDraftAccentColor(seed);
            setColorDialogOpen(true);
        }

        Element accentColorDialog = (ContentDialog(
            L("Settings.Accent.DialogTitle"),
            isColorDialogOpen
                ? VStack(12,
                    (ColorPicker(draftAccentColor, setDraftAccentColor) with
                    {
                        ColorSpectrumShape = Microsoft.UI.Xaml.Controls.ColorSpectrumShape.Box
                    })
                    .Set(cp =>
                    {
                        cp.IsAlphaEnabled = false;
                        cp.IsColorPreviewVisible = true;
                        cp.IsColorSliderVisible = true;
                        cp.IsHexInputVisible = true;
                        cp.IsColorChannelTextInputVisible = false;
                        cp.IsMoreButtonVisible = true;
                    })
                    .HAlign(HorizontalAlignment.Center)
                    .AutomationName(L("Settings.Accent.DialogTitle"))
                    .AutomationId("Setting_AccentColorPicker"))
                .HAlign(HorizontalAlignment.Center)
                : Empty(),
            primaryButtonText: L("Common.Apply")) with
        {
            IsOpen = isColorDialogOpen,
            CloseButtonText = L("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            OnClosed = result =>
            {
                setColorDialogOpen(false);
                if (result != ContentDialogResult.Primary && settings.UseSystemAccentColor)
                {
                    setAccentComboNonce(accentComboNonce + 1);
                }
            }
        })
        .ConfigureNativeFooter(
            _ =>
            {
                string hex = AccentColorService.ToHex(draftAccentColor);
                _store.UpdateSettings(s => s with
                {
                    UseSystemAccentColor = false,
                    CustomAccentColor = hex
                });
                setColorDialogOpen(false);
            },
            primaryButtonAutomationId: "Setting_AccentColor_Apply",
            maxWidth: 420,
            minWidth: 368)
        .AutomationId("Setting_AccentColor_Dialog");

        Element RenderAccentColorRow()
        {
            string[] accentOptions =
            [
                L("Settings.Accent.UseSystemColor"),
                L("Settings.Accent.CustomColor")
            ];
            int accentOptionIndex = settings.UseSystemAccentColor ? 0 : 1;

            Element modeCombo = WithThemeComboResources(ComboBox(accentOptions, accentOptionIndex, index =>
            {
                if (index == 0)
                {
                    if (!settings.UseSystemAccentColor)
                    {
                        _store.UpdateSettings(s => s with { UseSystemAccentColor = true });
                    }
                }
                else if (index == 1)
                {
                    OpenCustomColorDialog();
                }
            }).AutomationName(L("Settings.Accent.Title")))
            .WithKey($"accent-mode:{accentComboNonce}")
            .Width(AurequoTokens.SettingsControlWidth)
            .AutomationId("Setting_AccentColor_Mode");

            Element trailingControl;
            if (settings.UseSystemAccentColor)
            {
                trailingControl = modeCombo;
            }
            else
            {
                Windows.UI.Color activeCustomColor = AccentColorService.TryParseHex(settings.CustomAccentColor, out var parsed)
                    ? parsed
                    : AccentColorService.ReadSystemRamp().Base;
                string activeHex = AccentColorService.ToHex(activeCustomColor);

                Element customizeButton = Button(
                    HStack(6,
                        Border(Empty())
                            .Size(14, 14)
                            .CornerRadius(7)
                            .BorderBrush(Theme.CardStroke)
                            .BorderThickness(1)
#pragma warning disable REACTOR_THEME_004
                            .Background(new SolidColorBrush(activeCustomColor))
#pragma warning restore REACTOR_THEME_004
                            .VAlign(VerticalAlignment.Center),
                        Caption(activeHex).SemiBold().VAlign(VerticalAlignment.Center)),
                    OpenCustomColorDialog)
                    .Height(32)
                    .Padding(10, 4)
                    .ToolTip(Lf("Settings.Accent.ChangeColor", activeHex))
                    .AutomationName(Lf("Settings.Accent.ChangeColor", activeHex))
                    .AutomationId("Setting_AccentColor_CustomizeButton")
                    .VAlign(VerticalAlignment.Center);

                trailingControl = HStack(8, customizeButton, modeCombo)
                    .VAlign(VerticalAlignment.Center);
            }

            return FluentCard(
                header: L("Settings.Accent.Title"),
                description: L("Settings.Accent.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Color)),
                content: trailingControl,
                automationId: "Setting_AccentColor_Card");
        }

        Element RenderSeasonalThemeSection()
        {
            string normalizedMode = SeasonalThemeResolver.NormalizeSetting(settings.SeasonalTheme);
            SeasonalHolidaySchedule schedule = SeasonalThemeResolver.GetSchedule(normalizedMode);

            string[] modeKeys = SeasonalThemeResolver.SettingModes;
            string[] modeLabels =
            [
                L("Settings.Seasonal.ModeAuto"),
                L("Settings.Seasonal.ModeNone"),
                L("Settings.Seasonal.ModeNewYear"),
                L("Settings.Seasonal.ModeLunarNewYear")
            ];
            int modeIndex = Math.Max(0, Array.IndexOf(modeKeys, normalizedMode));

            string activeLabel = schedule.ActiveKind switch
            {
                SeasonalThemeKind.NewYear => L("Settings.Seasonal.ModeNewYear"),
                SeasonalThemeKind.LunarNewYear => L("Settings.Seasonal.ModeLunarNewYear"),
                _ => L("Settings.Seasonal.NoneActive")
            };

            string descriptionText = Lf(
                "Settings.Seasonal.Desc",
                activeLabel,
                schedule.LunarNewYearDate.ToString("dd/MM/yyyy"),
                schedule.LunarCanChiYear);

            return Row(
                L("Settings.Seasonal.Title"),
                descriptionText,
                FluentIcons.Calendar,
                ComboBox(modeLabels, modeIndex, index =>
                {
                    if (index >= 0 && index < modeKeys.Length &&
                        !string.Equals(settings.SeasonalTheme, modeKeys[index], StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { SeasonalTheme = modeKeys[index] });
                    }
                })
                .AutomationName(L("Settings.Seasonal.Title"))
                .Width(AurequoTokens.SettingsControlWidth),
                "Setting_SeasonalTheme");
        }

        Element RenderAppUpdateCard()
        {
            string channelLabel = channel == AppDistributionChannel.MicrosoftStore
                ? L("Settings.About.ChannelStore")
                : L("Settings.About.ChannelStandalone");

            string statusDesc = isCheckingAppUpdate
                ? L("Settings.Updates.Checking")
                : appUpdateResult?.Status switch
                {
                    AppUpdateStatus.UpdateAvailable when !string.IsNullOrWhiteSpace(appUpdateResult.LatestVersion) =>
                        Lf("Settings.Updates.Available", appUpdateResult.LatestVersion, AppBuildInfo.AppVersion, channelLabel),
                    AppUpdateStatus.UpToDate =>
                        Lf("Settings.Updates.UpToDate", AppBuildInfo.AppVersion, channelLabel),
                    AppUpdateStatus.Error =>
                        Lf("Settings.Updates.Error", appUpdateResult.ErrorMessage ?? L("Common.NotSet")),
                    _ => Lf("Settings.Updates.CurrentDesc", AppBuildInfo.AppVersion, channelLabel)
                };

            Element? actionBtn = appUpdateResult is { Status: AppUpdateStatus.UpdateAvailable }
                ? Button(
                        channel == AppDistributionChannel.MicrosoftStore
                            ? L("Settings.Updates.OpenStore")
                            : L("Settings.Updates.OpenGitHub"),
                        () => _openExternalUrl(AppUpdateService.ResolveActionUrl(appUpdateResult, channel)))
                    .AccentButton()
                    .AutomationId("Setting_AppUpdates_Action")
                : null;

            Element checkBtn = Button(
                    isCheckingAppUpdate ? L("Settings.Updates.Checking") : L("Settings.Updates.CheckNow"),
                    () => _ = _store.AppUpdates.CheckManuallyAsync(_checkAppUpdatesAsync))
                .IsEnabled(!isCheckingAppUpdate)
                .AutomationId("Setting_AppUpdates_CheckButton")
                .AutomationName(L("Settings.Updates.CheckNow"));

            Element trailing = actionBtn is not null
                ? HStack(8, actionBtn, checkBtn).VAlign(VerticalAlignment.Center)
                : checkBtn;

            return FluentCard(
                header: L("Settings.Updates.Header"),
                description: statusDesc,
                headerIcon: Icon(FontIcon(FluentIcons.Download)),
                content: trailing,
                automationId: "Setting_AppUpdates_Card");
        }

        // Hide the redundant GitHub self-update card & toggle in all real app runs (Store manages updates).
        // Explicit Standalone channel override remains supported for unit/UI tests.
        bool showAppSelfUpdates = _distributionChannelOverride == AppDistributionChannel.Standalone;
        bool isSeasonalThemeEnabled = !string.Equals(
            SeasonalThemeResolver.NormalizeSetting(settings.SeasonalTheme),
            SeasonalThemeResolver.NoneMode,
            StringComparison.OrdinalIgnoreCase);

        Element appearanceSection = Group(L("Settings.Group.Appearance"),
            Row(L("Settings.Language.Title"), L("Settings.Language.Desc"), FluentIcons.Globe,
                ComboBox(languageLabels, languageIndex, index =>
                {
                    string nextLang = index switch
                    {
                        1 => AppLanguage.EnglishUsCode,
                        2 => AppLanguage.VietnameseCode,
                        _ => AppLanguage.SystemCode
                    };
                    if (!string.Equals(settings.Language, nextLang, StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { Language = nextLang });
                    }
                }).AutomationName(L("Settings.Language.Title")).Width(AurequoTokens.SettingsControlWidth), "Setting_Language"),
            Row(L("Settings.Theme.Title"), L("Settings.Theme.Desc"), FluentIcons.Color,
                ComboBox(themes, theme, index =>
                {
                    string nextTheme = index switch { 0 => "Light", 1 => "Dark", _ => "System" };
                    if (!string.Equals(settings.Theme, nextTheme, StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { Theme = nextTheme });
                    }
                }).AutomationName(L("Settings.Theme.Title")).Width(AurequoTokens.SettingsControlWidth), "Setting_ThemeMode"),
            RenderAccentColorRow(),
            RenderSeasonalThemeSection(),
            FluentCard(
                header: L("Settings.SeasonalEffects.Title"),
                description: L("Settings.SeasonalEffects.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Sparkle)),
                content: SettingsToggle(
                        settings.EnableSeasonalEffects,
                        value => _store.UpdateSettings(s => s with { EnableSeasonalEffects = value }),
                        L("Common.On"),
                        L("Common.Off"))
                    .IsEnabled(isSeasonalThemeEnabled)
                    .AutomationId("Setting_SeasonalEffects")
                    .AutomationName(L("Settings.SeasonalEffects.Title")),
                isEnabled: isSeasonalThemeEnabled,
                automationId: "Setting_SeasonalEffects_Card"),
            Row(L("Settings.Backdrop.Title"), L("Settings.Backdrop.Desc"), FluentIcons.Desktop,
                ComboBox(localizedBackdropLabels, backdrop, index =>
                {
                    if (index >= 0 && index < backdrops.Length
                        && !string.Equals(settings.Backdrop, backdrops[index], StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { Backdrop = backdrops[index] });
                    }
                }).AutomationName(L("Settings.Backdrop.Title")).Width(AurequoTokens.SettingsControlWidth), "Setting_Backdrop"),
            Row(L("Settings.WidgetBackdrop.Title"), L("Settings.WidgetBackdrop.Desc"), FluentIcons.Widget,
                ComboBox(localizedBackdropLabels, widgetBackdrop, index =>
                {
                    if (index >= 0 && index < backdrops.Length
                        && !string.Equals(settings.WidgetBackdrop, backdrops[index], StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { WidgetBackdrop = backdrops[index] });
                    }
                }).AutomationName(L("Settings.WidgetBackdrop.Title")).Width(AurequoTokens.SettingsControlWidth), "Setting_WidgetBackdrop"),
            Row(L("Settings.KeepLit.Title"), L("Settings.KeepLit.Desc"), FluentIcons.Brightness,
                SettingsToggle(settings.KeepBackdropLitWhenInactive, value => _store.UpdateSettings(s => s with { KeepBackdropLitWhenInactive = value }), L("Common.On"), L("Common.Off")), "Setting_KeepBackdropLit"));

        Element integrationSection = Group(L("Settings.Group.Integration"),
            ifNotNull(startupFeedback, fb =>
                ((fb.IsSuccess
                    ? InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Success()
                    : InfoBar(fb.ResolveTitle(lang), fb.ResolveMessage(lang)).Error())
                with
                {
                    IsOpen = true,
                    OnClosed = () => setStartupFeedback(null)
                })
                .IsClosable(true)
                .AutomationId("Setting_Startup_Feedback")
                .WithKey($"startup-feedback:{lang}")),
            Row(L("Settings.CloseToTray.Title"), L("Settings.CloseToTray.Desc"), FluentIcons.OpenWindow,
                SettingsToggle(settings.CloseToTray, value => _store.UpdateSettings(s => s with { CloseToTray = value }), L("Common.On"), L("Common.Off")), "Setting_CloseToTray"),
            Row(L("Settings.LaunchAtStartup.Title"), L("Settings.LaunchAtStartup.Desc"), FluentIcons.Play,
                SettingsToggle(settings.LaunchAtStartup, value =>
                {
                    try
                    {
                        _setStartup(value);
                        _store.UpdateSettings(s => s with { LaunchAtStartup = value });
                        setStartupFeedback(null);
                    }
                    catch
                    {
                        bool actual = settings.LaunchAtStartup;
                        try { actual = _getStartup(); } catch { /* Keep the last known value. */ }
                        _store.UpdateSettings(s => s with { LaunchAtStartup = actual });
                        setStartupFeedback(new SettingsFeedback(false, l => AppStrings.Get(l, "Settings.LaunchAtStartup.ErrorTitle"), l => AppStrings.Get(l, "Settings.LaunchAtStartup.ErrorMsg")));
                    }
                }, L("Common.On"), L("Common.Off")), "Setting_LaunchAtStartup"),
            Row(L("Settings.StartInTray.Title"), L("Settings.StartInTray.Desc"), FluentIcons.Pin,
                SettingsToggle(settings.StartMinimized, value => _store.UpdateSettings(s => s with { StartMinimized = value }), L("Common.On"), L("Common.Off")), "Setting_StartMinimized"),
            Row(L("Settings.Notifications.Title"), L("Settings.Notifications.Desc"), FluentIcons.Notification,
                SettingsToggle(settings.EnableSkillUpdateNotifications, value => _store.UpdateSettings(s => s with { EnableSkillUpdateNotifications = value }), L("Common.On"), L("Common.Off")), "Setting_SkillUpdateNotifications"),
            showAppSelfUpdates
                ? Row(L("Settings.AppUpdates.AutoCheckTitle"), L("Settings.AppUpdates.AutoCheckDesc"), FluentIcons.Download,
                    SettingsToggle(settings.EnableBackgroundAppUpdateChecks, value => _store.UpdateSettings(s => s with { EnableBackgroundAppUpdateChecks = value }), L("Common.On"), L("Common.Off")), "Setting_AppUpdateChecks")
                : null);

        Element workspacesSection = RenderWorkspacesAndExtensionsSection();

        Element aboutSection = Group(L("Settings.Group.About"),
            FluentExpander(
                header: "Aurequo",
                description: L("Shell.TitleBarSubtitle"),
                headerIcon: AgentBrandIcon.RenderAppLogo(20),
                content: Body(AppBuildInfo.AppVersion).Foreground(Theme.SecondaryText),
                isExpanded: aboutExpanded,
                onExpandedChanged: expanded =>
                {
                    _store.SessionAboutExpanded = expanded;
                    aboutExpandedRef.Current = expanded;
                    setAboutExpanded(expanded);
                },
                items: [
                    FluentCard(
                        header: "Microsoft.UI.Reactor",
                        description: L("Settings.About.ReactorDesc"),
                        content: AurequoTokens.FluentBadge($"v{AppBuildInfo.ReactorVersion}", isAccent: true),
                        embedded: true,
                        automationId: "About_Reactor"),
                    FluentCard(
                        header: "Windows App SDK",
                        description: L("Settings.About.WasdkDesc"),
                        content: AurequoTokens.FluentBadge($"v{AppBuildInfo.WindowsAppSdkVersion}"),
                        embedded: true,
                        automationId: "About_WindowsAppSdk"),
                    FluentCard(
                        header: ".NET Runtime",
                        description: L("Settings.About.DotNetDesc"),
                        content: AurequoTokens.FluentBadge(AppBuildInfo.DotNetVersion),
                        embedded: true,
                        automationId: "About_DotNet"),
                    FluentCard(
                        header: L("Settings.About.OsArchTitle"),
                        description: AppBuildInfo.OsVersion,
                        content: AurequoTokens.FluentBadge(AppBuildInfo.Architecture),
                        embedded: true,
                        automationId: "About_OsArch"),
                    FluentCard(
                        header: L("Settings.About.ChannelTitle"),
                        description: AppBuildInfo.AppVersion,
                        content: AurequoTokens.FluentBadge(
                            channel == AppDistributionChannel.MicrosoftStore
                                ? L("Settings.About.ChannelStore")
                                : L("Settings.About.ChannelStandalone"),
                            isAccent: channel == AppDistributionChannel.MicrosoftStore),
                        embedded: true,
                        automationId: "About_Channel")
                ],
                automationId: "AboutExpander"),
            showAppSelfUpdates ? RenderAppUpdateCard() : null,
#if DEBUG
            Component<DevDependenciesCard>(),
#endif
            ActionCard(L("Settings.About.RepoTitle"), L("Settings.About.RepoDesc"), FluentIcons.Code, AppBuildInfo.GitHubRepoUrl, "About_GitHubRepo"),
            ActionCard(L("Settings.About.IssueTitle"), L("Settings.About.IssueDesc"), FluentIcons.Warning, AppBuildInfo.ReportIssueUrl, "About_ReportIssue"),
            ActionCard(L("Settings.About.LicenseTitle"), L("Settings.About.LicenseDesc"), FluentIcons.Shield, AppBuildInfo.LicenseUrl, "About_License"));

        Element settingsHeader = Border(
                VStack(4,
                    Title(L("Settings.Title"))
                        .HeadingLevel(Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1),
                    Caption(L("Settings.Subtitle"))
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText)))
            .Ref(settingsHeaderRef)
            .Margin(AurequoTokens.PageHorizontalMargin, AurequoTokens.PageVerticalMargin, AurequoTokens.PageHorizontalMargin, 12)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(static b => b.UseLayoutRounding = true)
            .AutomationId("SettingsHeader");

        Element settingsContent = VStack(24,
                appearanceSection,
                integrationSection,
                workspacesSection,
                aboutSection)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("SettingsContent")
            .Set(static el => el.UseLayoutRounding = true);

        static void SnapSettingsSymmetricMargins(
            Microsoft.UI.Xaml.Controls.ScrollViewer sv,
            FrameworkElement? header,
            FrameworkElement target,
            uint fallbackDpi)
        {
            // Always read ActualWidth (never ViewportWidth) so Auto scrollbar toggles never cause mid-scroll margin shifts.
            double vw = sv.ActualWidth;
            if (vw <= 0)
            {
                return;
            }

            double scale = sv.XamlRoot?.RasterizationScale is > 0
                ? sv.XamlRoot.RasterizationScale
                : (fallbackDpi > 0 ? fallbackDpi / 96.0 : 1.0);

            double minMargin = AurequoTokens.PageHorizontalMargin;
            double available = Math.Max(0, vw - (minMargin * 2));
            double contentWidth = Math.Min(AurequoTokens.SettingsMaxWidth, available);

            double rawLeftDip = Math.Max(minMargin, (vw - contentWidth) / 2.0);
            double leftDip = Math.Floor(rawLeftDip * scale) / scale;
            double rawRightDip = Math.Max(minMargin, vw - contentWidth - leftDip);
            double rightDip = Math.Floor(rawRightDip * scale) / scale;
            double headerTopDip = Math.Round(AurequoTokens.PageVerticalMargin * scale) / scale;
            double headerBottomDip = Math.Round(12.0 * scale) / scale;
            double bodyTopDip = Math.Round(4.0 * scale) / scale;
            double bottomDip = Math.Round(32.0 * scale) / scale;

            double epsilon = 0.25 / scale;
            if (header is not null
                && (Math.Abs(header.Margin.Left - leftDip) >= epsilon
                    || Math.Abs(header.Margin.Right - rightDip) >= epsilon
                    || Math.Abs(header.Margin.Top - headerTopDip) >= epsilon))
            {
                header.Margin = new Thickness(leftDip, headerTopDip, rightDip, headerBottomDip);
            }

            if (Math.Abs(target.Margin.Left - leftDip) >= epsilon
                || Math.Abs(target.Margin.Right - rightDip) >= epsilon
                || Math.Abs(target.Margin.Top - bodyTopDip) >= epsilon)
            {
                target.Margin = new Thickness(leftDip, bodyTopDip, rightDip, bottomDip);
            }
        }

        UseEffect(() =>
        {
            if (settingsScrollRef.Current is { } sv && settingsHostRef.Current is { } host)
            {
                SnapSettingsSymmetricMargins(sv, settingsHeaderRef.Current, host, dpi);
            }
        }, dpi);

        Element scrollHost = ScrollViewer(
            Border(settingsContent)
                .Ref(settingsHostRef)
                .Margin(AurequoTokens.PageHorizontalMargin, 4, AurequoTokens.PageHorizontalMargin, 32)
                .HAlign(HorizontalAlignment.Stretch)
                .Set(static b => b.UseLayoutRounding = true))
            .Ref(settingsScrollRef)
            .OnMount(el =>
            {
                var sv = (Microsoft.UI.Xaml.Controls.ScrollViewer)el;
                void Resnap()
                {
                    if (settingsHostRef.Current is { } host)
                    {
                        SnapSettingsSymmetricMargins(sv, settingsHeaderRef.Current, host, dpi);
                    }
                }
                sv.Loaded += (_, _) => Resnap();
                sv.SizeChanged += (_, _) => Resnap();
            })
            .Set(static sv =>
            {
                sv.IsScrollInertiaEnabled = true;
                sv.IsVerticalRailEnabled = true;
                sv.VerticalScrollMode = ScrollMode.Auto;
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                sv.HorizontalScrollMode = ScrollMode.Disabled;
            })
            .AutomationId("SettingsPage");

        Element pageLayout = Grid(
            [GridSize.Star()],
            [GridSize.Auto, GridSize.Star()],
            settingsHeader.Grid(0, 0),
            Border(scrollHost).Grid(1, 0));

        return Grid([GridSize.Star()], [GridSize.Star()],
            pageLayout.Grid(0, 0),
            removeWorkspaceDialog.Grid(0, 0),
            accentColorDialog.Grid(0, 0));
    }

    private static string MaskTokenValue(string token)
    {
        if (token.Length <= 8)
        {
            return new string('•', Math.Max(6, token.Length));
        }

        int sepIndex = token.IndexOfAny(['_', '-']);
        int prefixLength = sepIndex is >= 1 and <= 5 ? sepIndex + 1 : 4;
        if (prefixLength + 4 >= token.Length)
        {
            prefixLength = 2;
        }

        return string.Concat(token.AsSpan(0, prefixLength), "••••••••", token.AsSpan(token.Length - 4));
    }

    private static void CopyTextToClipboard(string value)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(value);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch
        {
        }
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

    private static void LaunchExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
            }
        }
    }
}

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
using static Aurequo.App.Components.SettingsCardElement;
using static Aurequo.App.Components.SettingsExpanderElement;
using static Microsoft.UI.Reactor.Factories;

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
        bool DefaultInstallExists,
        string[] DetectedSkillSubpaths,
        string[] DetectedMcpConfigs);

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
            string defaultInstall = Path.Combine(root, ".agents", "skills");
            var detectedSkills = WorkspaceSkillProbeSubpaths
                .Where(sub => Directory.Exists(Path.Combine(root, sub.Replace('/', Path.DirectorySeparatorChar))))
                .ToArray();
            var detectedMcps = WorkspaceMcpConfigProbePaths
                .Where(rel => File.Exists(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))))
                .ToArray();
            map[root] = new WorkspaceFolderProbe(Directory.Exists(defaultInstall), detectedSkills, detectedMcps);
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
    private readonly Func<CancellationToken, Task<AppUpdateCheckResult>> _checkAppUpdatesAsync;
    private readonly Action<string> _openExternalUrl;
    private readonly AppDistributionChannel? _distributionChannelOverride;

    public SettingsPage() : this(null, null, null, null, null, null, null, null, null, null, null, null, null, null) { }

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
        AppDistributionChannel? distributionChannelOverride = null)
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
        _checkAppUpdatesAsync = checkAppUpdatesAsync ?? (ct => new AppUpdateService().CheckForUpdateAsync(
            AppBuildInfo.AppVersion,
            (_readGitHubPat ?? Win32CredentialStore.ReadGitHubSkillsPat)(),
            ct));
        _openExternalUrl = openExternalUrl ?? LaunchExternalUrl;
        _distributionChannelOverride = distributionChannelOverride;
    }

    private SettingsSlice ReadSettingsSlice()
    {
        AppState snapshot = _store.GetSnapshot();
        return new SettingsSlice(snapshot.Settings, snapshot.AppUpdateResult, snapshot.IsCheckingAppUpdate);
    }

    public override Element Render()
    {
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
        var (startupFeedback, setStartupFeedback) = UseState<SettingsFeedback?>(null);
        var (workspaceFeedback, setWorkspaceFeedback) = UseState<SettingsFeedback?>(null);
        var (patInput, setPatInput) = UseState(string.Empty);
        var (savedPat, setSavedPat) = UseState<string?>(null, threadSafe: true);
        var (revealPat, setRevealPat) = UseState(false);
        var (patFeedback, setPatFeedback) = UseState<SettingsFeedback?>(null);
        var (gitLabTokenInput, setGitLabTokenInput) = UseState(string.Empty);
        var (savedGitLabToken, setSavedGitLabToken) = UseState<string?>(null, threadSafe: true);
        var (revealGitLabToken, setRevealGitLabToken) = UseState(false);
        var (gitLabTokenFeedback, setGitLabTokenFeedback) = UseState<SettingsFeedback?>(null);
        var (copiedTokenKey, setCopiedTokenKey) = UseState<string?>(null);
        bool hasPat = !string.IsNullOrEmpty(savedPat);
        bool hasGitLabToken = !string.IsNullOrEmpty(savedGitLabToken);
        var (aboutExpanded, setAboutExpanded) = UseState(_store.SessionAboutExpanded);
        var (workspacesExpanded, setWorkspacesExpanded) = UseState((settings.WorkspaceFolders ?? []).Count > 0);
        var (tokensExpanded, setTokensExpanded) = UseState(false);
        var (removingWorkspacePath, setRemovingWorkspacePath) = UseState<string?>(null);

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
            "Universal agents (.agents)",
            L("Settings.Workspaces.TargetWorkspace")
        ];
        int defaultInstallTargetIndex = Math.Max(0, Array.IndexOf(installTargets, settings.DefaultSkillInstallTarget));

        static void LaunchUrl(string url) => LaunchExternalUrl(url);

        Element ActionCard(string title, string description, string icon, string url, string id) =>
            SettingsCard(
                header: title,
                description: description,
                headerIcon: Icon(FontIcon(icon)),
                isClickEnabled: true,
                onClick: () => LaunchUrl(url),
                actionIconToolTip: L("Settings.About.OpenInBrowser")
            )
            .AutomationId(id)
            .HAlign(HorizontalAlignment.Stretch);

        ComboBoxElement WithThemeComboResources(ComboBoxElement combo)
        {
            var bg = AccentColorService.ResolveControlColor("ComboBoxBackground", settings, resolvedTheme);
            var bgHover = AccentColorService.ResolveControlColor("ComboBoxBackgroundPointerOver", settings, resolvedTheme);
            var bgPressed = AccentColorService.ResolveControlColor("ComboBoxBackgroundPressed", settings, resolvedTheme);
            var border = AccentColorService.ResolveControlColor("ComboBoxBorderBrush", settings, resolvedTheme);
            var dropDown = AccentColorService.ResolveControlColor("ComboBoxDropDownBackground", settings, resolvedTheme);
            return combo.Resources(r => r
                .Set("ComboBoxBackground", new SolidColorBrush(bg))
                .Set("ComboBoxBackgroundPointerOver", new SolidColorBrush(bgHover))
                .Set("ComboBoxBackgroundPressed", new SolidColorBrush(bgPressed))
                .Set("ComboBoxBorderBrush", new SolidColorBrush(border))
                .Set("ComboBoxDropDownBackground", new SolidColorBrush(dropDown)));
        }

        Element Row(string title, string description, string icon, Element control, string id) =>
            SettingsCard(
                    header: title,
                    description: description,
                    headerIcon: Icon(FontIcon(icon)),
                    content: (control is ComboBoxElement combo ? WithThemeComboResources(combo) : control)
                        .AutomationId(id)
                        .AutomationName(title))
                .AutomationId(id + "_Card").HAlign(HorizontalAlignment.Stretch);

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
            SettingsCard(
                header: L("Settings.Tokens.GitLabHeader"),
                description: hasGitLabToken
                    ? L("Settings.Tokens.GitLabSavedDesc")
                    : L("Settings.Tokens.GitLabOptionalDesc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                contentAlignment: CommunityToolkit.WinUI.Controls.ContentAlignment.Vertical,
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
                        .WithKey($"gitlab-feedback:{lang}"))))
            .AutomationId("Setting_GitLabSkillsToken_Card")
            .HAlign(HorizontalAlignment.Stretch);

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

        Element RenderWorkspaceCard(WorkspaceFolderEntry entry, int index)
        {
            var captured = entry;
            string normalizedRoot = SkillSafetyGuard.NormalizePath(captured.Path);
            string displayName = !string.IsNullOrWhiteSpace(captured.DisplayName)
                ? captured.DisplayName
                : (Path.GetFileName(normalizedRoot) is { Length: > 0 } folderName ? folderName : normalizedRoot);

            string defaultInstallTarget = Path.Combine(normalizedRoot, ".agents", "skills");
            WorkspaceFolderProbe? probe = null;
            if (workspaceProbes is not null && workspaceProbes.TryGetValue(normalizedRoot, out var foundProbe))
            {
                probe = foundProbe;
            }

            var badges = new List<Element>();
            if (probe is null)
            {
                badges.Add(AurequoTokens.FluentBadge(L("Settings.Workspaces.Checking"), BadgeTone.Neutral));
            }
            else
            {
                badges.Add(AurequoTokens.FluentBadge(
                    probe.DefaultInstallExists
                        ? "Default: .agents/skills (ready)"
                        : "Default: .agents/skills (install target)",
                    BadgeTone.Accent));

                if (probe.DetectedSkillSubpaths.Length > 0)
                {
                    foreach (string sub in probe.DetectedSkillSubpaths)
                    {
                        badges.Add(AurequoTokens.FluentBadge($"Detected: {sub}", BadgeTone.Success));
                    }
                }
                else
                {
                    badges.Add(AurequoTokens.FluentBadge("No .github/.grok/.cursor/.codex/.claude skills found", BadgeTone.Neutral));
                }

                foreach (string mcpRel in probe.DetectedMcpConfigs)
                {
                    badges.Add(AurequoTokens.FluentBadge($"MCP: {mcpRel}", BadgeTone.Success));
                }
            }

            return SettingsCard(
                header: displayName,
                description: $"{normalizedRoot} · Install target: {defaultInstallTarget}",
                headerIcon: Icon(FontIcon(FluentIcons.Folder)),
                contentAlignment: CommunityToolkit.WinUI.Controls.ContentAlignment.Vertical,
                content: VStack(8,
                    FlexRow(badges.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 },
                    FlexRow(
                        ToggleSwitch(
                            captured.IsEnabled,
                            val => ToggleWorkspace(captured.Path, val),
                            onContent: L("Common.Enabled"),
                            offContent: L("Common.Disabled"))
                            .AutomationId($"WorkspaceFolder_Toggle_{index}")
                            .AutomationName($"Enable workspace {displayName}"),
                        Button(L("Common.OpenFolder"), () => _openFolder(normalizedRoot))
                            .SubtleButton()
                            .AutomationId($"WorkspaceFolder_Open_{index}")
                            .AutomationName($"Open {displayName} in Explorer"),
                        Button(L("Common.Remove"), () => setRemovingWorkspacePath(normalizedRoot))
                            .SubtleButton()
                            .AutomationId($"WorkspaceFolder_Remove_{index}")
                            .AutomationName($"Remove workspace {displayName}")
                    ) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 8, AlignItems = FlexAlign.Center }
                ).HAlign(HorizontalAlignment.Stretch)
            )
            .WithKey($"ws:{normalizedRoot}")
            .AutomationId($"WorkspaceFolder_Card_{index}")
            .HAlign(HorizontalAlignment.Stretch);
        }

        Element RenderWorkspacesAndExtensionsSection()
        {
            var folders = settings.WorkspaceFolders ?? [];
            Element[] workspaceItems = folders.Count == 0
                ? [
                    SettingsCard(
                        header: L("Settings.Workspaces.EmptyTitle"),
                        description: L("Settings.Workspaces.EmptyDesc"),
                        headerIcon: Icon(FontIcon(FluentIcons.Folder))
                    ).AutomationId("WorkspaceFolders_EmptyCard").HAlign(HorizontalAlignment.Stretch)
                ]
                : folders.Select(RenderWorkspaceCard).ToArray();

            Element githubTokenCard = SettingsCard(
                header: L("Settings.Tokens.GitHubHeader"),
                description: hasPat
                    ? L("Settings.Tokens.GitHubSavedDesc")
                    : L("Settings.Tokens.GitHubOptionalDesc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                contentAlignment: CommunityToolkit.WinUI.Controls.ContentAlignment.Vertical,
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
                ).HAlign(HorizontalAlignment.Stretch)
            ).AutomationId("Setting_GitHubSkillsPat_Card").HAlign(HorizontalAlignment.Stretch);

            int configuredTokenCount = (hasPat ? 1 : 0) + (hasGitLabToken ? 1 : 0);
            string tokensBadgeText = configuredTokenCount switch
            {
                2 => L("Settings.Tokens.TwoConfigured"),
                1 => L("Settings.Tokens.OneConfigured"),
                _ => L("Common.NotSet")
            };
            BadgeTone tokensBadgeTone = configuredTokenCount > 0 ? BadgeTone.Success : BadgeTone.Neutral;

            Element workspaceExpander = (SettingsExpander(
                header: L("Settings.Workspaces.Header"),
                description: L("Settings.Workspaces.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Folder)),
                content: Button(
                        HStack(8, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Settings.Workspaces.Add")).SemiBold()),
                        () => _ = AddWorkspaceFolderAsync())
                    .AccentButton()
                    .AutomationId("WorkspaceFolders_AddButton")
                    .AutomationName(L("Settings.Workspaces.Add")),
                items: workspaceItems) with
            {
                IsExpanded = workspacesExpanded || folders.Count > 0
            })
            .OnMount(el =>
            {
                var exp = (CommunityToolkit.WinUI.Controls.SettingsExpander)el;
                exp.RegisterPropertyChangedCallback(
                    CommunityToolkit.WinUI.Controls.SettingsExpander.IsExpandedProperty,
                    (_, _) =>
                    {
                        if (exp.IsLoaded && exp.XamlRoot is not null)
                        {
                            setWorkspacesExpanded(exp.IsExpanded);
                        }
                    });
            })
            .ToolTip("Probes .github/skills, .cursor/skills, .codex/skills, .claude/skills, .agents/skills, .mcp.json, .vscode/mcp.json, and .cursor/mcp.json.")
            .AutomationId("WorkspaceFolders_Section")
            .HAlign(HorizontalAlignment.Stretch);

            Element tokensExpander = (SettingsExpander(
                header: L("Settings.Tokens.Header"),
                description: L("Settings.Tokens.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Key)),
                content: AurequoTokens.FluentBadge(tokensBadgeText, tokensBadgeTone),
                items: [githubTokenCard, RenderGitLabTokenCard()]) with
            {
                IsExpanded = tokensExpanded
            })
            .OnMount(el =>
            {
                var exp = (CommunityToolkit.WinUI.Controls.SettingsExpander)el;
                exp.RegisterPropertyChangedCallback(
                    CommunityToolkit.WinUI.Controls.SettingsExpander.IsExpandedProperty,
                    (_, _) =>
                    {
                        if (exp.IsLoaded && exp.XamlRoot is not null)
                        {
                            setTokensExpanded(exp.IsExpanded);
                        }
                    });
            })
            .AutomationId("Setting_SourceTokens_Expander")
            .HAlign(HorizontalAlignment.Stretch);

            return Group(L("Settings.Group.Workspaces"),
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
                    ComboBox(installTargetLabels, defaultInstallTargetIndex, index =>
                    {
                        if (index >= 0 && index < installTargets.Length)
                        {
                            _store.UpdateSettings(s => s with { DefaultSkillInstallTarget = installTargets[index] });
                        }
                    }).Width(AurequoTokens.SettingsControlWidth),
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
            VStack(12,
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
            .HAlign(HorizontalAlignment.Center),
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
            }))
            .WithKey($"accent-mode:{accentComboNonce}")
            .Width(AurequoTokens.SettingsControlWidth)
            .AutomationId("Setting_AccentColor_Mode")
            .AutomationName(L("Settings.Accent.Title"));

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

            return SettingsCard(
                header: L("Settings.Accent.Title"),
                description: L("Settings.Accent.Desc"),
                headerIcon: Icon(FontIcon(FluentIcons.Color)),
                content: trailingControl)
                .AutomationId("Setting_AccentColor_Card")
                .HAlign(HorizontalAlignment.Stretch);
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
                L("Settings.Seasonal.ModeChristmas"),
                L("Settings.Seasonal.ModeNewYear"),
                L("Settings.Seasonal.ModeLunarNewYear")
            ];
            int modeIndex = Math.Max(0, Array.IndexOf(modeKeys, normalizedMode));

            string activeLabel = schedule.ActiveKind switch
            {
                SeasonalThemeKind.Christmas => L("Settings.Seasonal.ModeChristmas"),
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
                FluentIcons.Sparkle,
                ComboBox(modeLabels, modeIndex, index =>
                {
                    if (index >= 0 && index < modeKeys.Length &&
                        !string.Equals(settings.SeasonalTheme, modeKeys[index], StringComparison.OrdinalIgnoreCase))
                    {
                        _store.UpdateSettings(s => s with { SeasonalTheme = modeKeys[index] });
                    }
                }).Width(AurequoTokens.SettingsControlWidth),
                "Setting_SeasonalTheme");
        }

        async Task CheckForAppUpdatesAsync()
        {
            if (isCheckingAppUpdate)
            {
                return;
            }

            _store.SetAppUpdateState(isChecking: true);
            try
            {
                AppUpdateCheckResult result = await _checkAppUpdatesAsync(CancellationToken.None);
                _store.SetAppUpdateState(isChecking: false, result);
            }
            catch (Exception ex)
            {
                _store.SetAppUpdateState(
                    isChecking: false,
                    new AppUpdateCheckResult(
                        AppUpdateStatus.Error,
                        AppBuildInfo.AppVersion,
                        ReleaseUrl: AppBuildInfo.ReleasesUrl,
                        CheckedAt: DateTimeOffset.UtcNow,
                        ErrorMessage: ex.Message));
            }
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
                    () => _ = CheckForAppUpdatesAsync())
                .IsEnabled(!isCheckingAppUpdate)
                .AutomationId("Setting_AppUpdates_CheckButton")
                .AutomationName(L("Settings.Updates.CheckNow"));

            Element trailing = actionBtn is not null
                ? HStack(8, actionBtn, checkBtn).VAlign(VerticalAlignment.Center)
                : checkBtn;

            return SettingsCard(
                header: L("Settings.Updates.Header"),
                description: statusDesc,
                headerIcon: Icon(FontIcon(FluentIcons.Download)),
                content: trailing)
                .AutomationId("Setting_AppUpdates_Card")
                .HAlign(HorizontalAlignment.Stretch);
        }

        bool isSeasonalThemeEnabled = !string.Equals(
            SeasonalThemeResolver.NormalizeSetting(settings.SeasonalTheme),
            SeasonalThemeResolver.NoneMode,
            StringComparison.OrdinalIgnoreCase);

        return ScrollView(
            VStack(24,
                VStack(4,
                    Title(L("Settings.Title"))
                        .HeadingLevel(Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1),
                    Caption(L("Settings.Subtitle"))
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText)),
                Group(L("Settings.Group.Appearance"),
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
                        }).Width(AurequoTokens.SettingsControlWidth), "Setting_Language"),
                    Row(L("Settings.Theme.Title"), L("Settings.Theme.Desc"), FluentIcons.Color,
                        ComboBox(themes, theme, index =>
                        {
                            string nextTheme = index switch { 0 => "Light", 1 => "Dark", _ => "System" };
                            if (!string.Equals(settings.Theme, nextTheme, StringComparison.OrdinalIgnoreCase))
                            {
                                _store.UpdateSettings(s => s with { Theme = nextTheme });
                            }
                        }).Width(AurequoTokens.SettingsControlWidth), "Setting_ThemeMode"),
                    RenderAccentColorRow(),
                    RenderSeasonalThemeSection(),
                    SettingsCard(
                        header: L("Settings.SeasonalEffects.Title"),
                        description: L("Settings.SeasonalEffects.Desc"),
                        headerIcon: Icon(FontIcon(FluentIcons.Sparkle)),
                        content: ToggleSwitch(
                                settings.EnableSeasonalEffects,
                                value => _store.UpdateSettings(s => s with { EnableSeasonalEffects = value }),
                                L("Common.On"),
                                L("Common.Off"))
                            .IsEnabled(isSeasonalThemeEnabled)
                            .AutomationId("Setting_SeasonalEffects")
                            .AutomationName(L("Settings.SeasonalEffects.Title")))
                        .IsEnabled(isSeasonalThemeEnabled)
                        .Opacity(isSeasonalThemeEnabled ? 1.0 : 0.55)
                        .AutomationId("Setting_SeasonalEffects_Card")
                        .HAlign(HorizontalAlignment.Stretch),
                    Row(L("Settings.Backdrop.Title"), L("Settings.Backdrop.Desc"), FluentIcons.Desktop,
                        ComboBox(localizedBackdropLabels, backdrop, index =>
                        {
                            if (index >= 0 && index < backdrops.Length
                                && !string.Equals(settings.Backdrop, backdrops[index], StringComparison.OrdinalIgnoreCase))
                            {
                                _store.UpdateSettings(s => s with { Backdrop = backdrops[index] });
                            }
                        }).Width(AurequoTokens.SettingsControlWidth), "Setting_Backdrop"),
                    Row(L("Settings.WidgetBackdrop.Title"), L("Settings.WidgetBackdrop.Desc"), FluentIcons.Widget,
                        ComboBox(localizedBackdropLabels, widgetBackdrop, index =>
                        {
                            if (index >= 0 && index < backdrops.Length
                                && !string.Equals(settings.WidgetBackdrop, backdrops[index], StringComparison.OrdinalIgnoreCase))
                            {
                                _store.UpdateSettings(s => s with { WidgetBackdrop = backdrops[index] });
                            }
                        }).Width(AurequoTokens.SettingsControlWidth), "Setting_WidgetBackdrop"),
                    Row(L("Settings.KeepLit.Title"), L("Settings.KeepLit.Desc"), FluentIcons.Brightness,
                        ToggleSwitch(settings.KeepBackdropLitWhenInactive, value => _store.UpdateSettings(s => s with { KeepBackdropLitWhenInactive = value }), L("Common.On"), L("Common.Off")), "Setting_KeepBackdropLit")),
                Group(L("Settings.Group.Integration"),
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
                        ToggleSwitch(settings.CloseToTray, value => _store.UpdateSettings(s => s with { CloseToTray = value }), L("Common.On"), L("Common.Off")), "Setting_CloseToTray"),
                    Row(L("Settings.LaunchAtStartup.Title"), L("Settings.LaunchAtStartup.Desc"), FluentIcons.Play,
                        ToggleSwitch(settings.LaunchAtStartup, value =>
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
                        ToggleSwitch(settings.StartMinimized, value => _store.UpdateSettings(s => s with { StartMinimized = value }), L("Common.On"), L("Common.Off")), "Setting_StartMinimized"),
                    Row(L("Settings.Notifications.Title"), L("Settings.Notifications.Desc"), FluentIcons.Notification,
                        ToggleSwitch(settings.EnableSkillUpdateNotifications, value => _store.UpdateSettings(s => s with { EnableSkillUpdateNotifications = value }), L("Common.On"), L("Common.Off")), "Setting_SkillUpdateNotifications"),
                    Row(L("Settings.AppUpdates.AutoCheckTitle"), L("Settings.AppUpdates.AutoCheckDesc"), FluentIcons.Download,
                        ToggleSwitch(settings.EnableAppUpdateChecks, value => _store.UpdateSettings(s => s with { EnableAppUpdateChecks = value }), L("Common.On"), L("Common.Off")), "Setting_AppUpdateChecks")),
                RenderWorkspacesAndExtensionsSection(),
                removeWorkspaceDialog,
                accentColorDialog,
                Group(L("Settings.Group.About"),
                    (SettingsExpander(
                        header: "Aurequo",
                        description: L("Shell.TitleBarSubtitle"),
                        headerIcon: null,
                        content: Body(AppBuildInfo.AppVersion).Foreground(Theme.SecondaryText),
                        items: [
                            SettingsCard(
                                header: "Microsoft.UI.Reactor",
                                description: L("Settings.About.ReactorDesc"),
                                content: AurequoTokens.FluentBadge($"v{AppBuildInfo.ReactorVersion}", isAccent: true)
                            ).AutomationId("About_Reactor"),

                            SettingsCard(
                                header: "Windows App SDK",
                                description: L("Settings.About.WasdkDesc"),
                                content: AurequoTokens.FluentBadge($"v{AppBuildInfo.WindowsAppSdkVersion}")
                            ).AutomationId("About_WindowsAppSdk"),

                            SettingsCard(
                                header: ".NET Runtime",
                                description: L("Settings.About.DotNetDesc"),
                                content: AurequoTokens.FluentBadge(AppBuildInfo.DotNetVersion)
                            ).AutomationId("About_DotNet"),

                            SettingsCard(
                                header: L("Settings.About.OsArchTitle"),
                                description: AppBuildInfo.OsVersion,
                                content: AurequoTokens.FluentBadge(AppBuildInfo.Architecture)
                            ).AutomationId("About_OsArch"),

                            SettingsCard(
                                header: L("Settings.About.ChannelTitle"),
                                description: AppBuildInfo.AppVersion,
                                content: AurequoTokens.FluentBadge(
                                    channel == AppDistributionChannel.MicrosoftStore
                                        ? L("Settings.About.ChannelStore")
                                        : L("Settings.About.ChannelStandalone"),
                                    isAccent: channel == AppDistributionChannel.MicrosoftStore)
                            ).AutomationId("About_Channel")
                        ]
                    ) with { IsExpanded = aboutExpanded })
                    .Set(exp =>
                    {
                        AgentBrandIcon.BindThemeAwareAppLogo(
                            exp,
                            () => exp.HeaderIcon as Microsoft.UI.Xaml.Controls.ImageIcon,
                            icon => exp.HeaderIcon = icon);
                    })
                    .OnMount(el =>
                    {
                        var exp = (CommunityToolkit.WinUI.Controls.SettingsExpander)el;
                        exp.RegisterPropertyChangedCallback(
                            CommunityToolkit.WinUI.Controls.SettingsExpander.IsExpandedProperty,
                            (_, _) =>
                            {
                                if (exp.IsExpanded)
                                {
                                    _store.SessionAboutExpanded = true;
                                    aboutExpandedRef.Current = true;
                                    setAboutExpanded(true);
                                }
                                else if (exp.IsLoaded && exp.XamlRoot is not null)
                                {
                                    _store.SessionAboutExpanded = false;
                                    aboutExpandedRef.Current = false;
                                    setAboutExpanded(false);
                                }
                            });
                        exp.Loaded += (_, _) =>
                        {
                            bool desired = _store.SessionAboutExpanded || aboutExpandedRef.Current;
                            if (desired && !exp.IsExpanded)
                            {
                                exp.IsExpanded = true;
                            }
                        };
                    })
                    .AutomationId("AboutExpander"),
                    RenderAppUpdateCard(),
                    ActionCard(L("Settings.About.RepoTitle"), L("Settings.About.RepoDesc"), FluentIcons.Code, AppBuildInfo.GitHubRepoUrl, "About_GitHubRepo"),
                    ActionCard(L("Settings.About.IssueTitle"), L("Settings.About.IssueDesc"), FluentIcons.Warning, AppBuildInfo.ReportIssueUrl, "About_ReportIssue"),
                    ActionCard(L("Settings.About.LicenseTitle"), L("Settings.About.LicenseDesc"), FluentIcons.Shield, AppBuildInfo.LicenseUrl, "About_License"))
            ).MaxWidth(AurequoTokens.SettingsMaxWidth).HAlign(HorizontalAlignment.Stretch).AutomationId("SettingsContent")
                .Set(static el => el.UseLayoutRounding = true)
                .Margin(AurequoTokens.PageHorizontalMargin, AurequoTokens.PageVerticalMargin, AurequoTokens.PageHorizontalMargin, 32)
        ).Set(static el => el.UseLayoutRounding = true).AutomationId("SettingsPage");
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

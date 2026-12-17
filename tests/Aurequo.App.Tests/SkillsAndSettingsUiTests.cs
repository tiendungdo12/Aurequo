using System.Text.Json;
using System.Text;
using Aurequo.App.Components;
using Aurequo.App.Components.Pages;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SkillsAndSettingsUiTests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public async Task SettingsPage_WorkspaceFolders_AddCancelToggleOpenRemoveAndExcludeDisabledFromSkills()
    {
        using var paths = new TestPathsScope();
        string wsA = paths.CreateWorkspace("ProjectAlpha", ".github/skills", ".cursor/skills", ".codex/skills", ".claude/skills", ".agents/skills");
        string wsB = paths.CreateWorkspace("ProjectBeta");

        TestPathsScope.WriteSkill(
            Path.Combine(wsA, ".github", "skills"),
            "alpha-ws-skill",
            "---\nname: alpha-ws-skill\ndescription: Workspace A skill\n---\n\n# Alpha WS\n");
        TestPathsScope.WriteSkill(
            Path.Combine(wsB, ".agents", "skills"),
            "beta-ws-skill",
            "---\nname: beta-ws-skill\ndescription: Workspace B skill\n---\n\n# Beta WS\n");

        var pickerQueue = new Queue<string?>(new[] { null, wsA, wsA, wsB });
        var openedFolders = new List<string>();

        using var scope = new IsolatedStoreScope();

        await MountAsync(CreateHermeticSettingsPage(
            scope.Store,
            pickFolderAsync: () => Task.FromResult(pickerQueue.Count > 0 ? pickerQueue.Dequeue() : null),
            openFolder: p => openedFolders.Add(p)));

        var addBtn = FindByAutomationId<Button>("WorkspaceFolders_AddButton");

        // 1. Cancel picker (null) -> no-op; expanding Workspace folders reveals empty state card
        await InvokeAsync(addBtn, 200);
        var workspaceExpander = FindByAutomationId<CommunityToolkit.WinUI.Controls.SettingsExpander>("WorkspaceFolders_Section");
        workspaceExpander.IsExpanded = true;
        await WaitForUiAsync(160);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolders_EmptyCard"));
        Assert.AreEqual(0, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);

        // 2. Add wsA -> card shows detected subdirs + default .agents/skills
        await InvokeAsync(addBtn, 240);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolder_Card_0"));
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual(".agents/skills", scope.Store.GetSnapshot().Settings.WorkspaceFolders[0].PreferredSkillFolder);
        CollectionAssert.Contains(Texts(), "Detected: .github/skills");
        CollectionAssert.Contains(Texts(), "Detected: .cursor/skills");
        CollectionAssert.Contains(Texts(), "Detected: .codex/skills");
        CollectionAssert.Contains(Texts(), "Detected: .claude/skills");
        CollectionAssert.Contains(Texts(), "Default: .agents/skills (ready)");

        // 3. Duplicate wsA -> feedback error, still 1 folder
        await InvokeAsync(addBtn, 220);
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual("Workspace already added", FindByAutomationId<InfoBar>("WorkspaceFolders_Feedback").Title);

        // 4. Open in Explorer invokes injected openFolder
        await InvokeAsync(FindByAutomationId<Button>("WorkspaceFolder_Open_0"), 150);
        CollectionAssert.Contains(openedFolders, SkillSafetyGuard.NormalizePath(wsA));

        // 5. Add wsB, toggle wsB disabled
        await InvokeAsync(addBtn, 220);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolder_Card_1"));
        await ToggleAsync(FindByAutomationId<ToggleSwitch>("WorkspaceFolder_Toggle_1"), false, 200);
        Assert.IsFalse(scope.Store.GetSnapshot().Settings.WorkspaceFolders[1].IsEnabled);

        // 6. Verify SkillsPage includes enabled wsA and excludes disabled wsB
        var registry = new StubGitHubSkillsRegistryService(Array.Empty<UpstreamSkillEntry>());
        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: registry));
        await WaitForUiAsync(250);
        await ResetSkillsPageFiltersAsync();

        var targetFilter = FindByAutomationId<ComboBox>("Skills_TargetFilter");
        var targetLabels = targetFilter.Items.Select(i => i?.ToString() ?? string.Empty).ToArray();
        Assert.IsTrue(targetLabels.Any(l => l.Contains("ProjectAlpha", StringComparison.OrdinalIgnoreCase)), $"Expected ProjectAlpha in [{string.Join(", ", targetLabels)}]");
        Assert.IsFalse(targetLabels.Any(l => l.Contains("ProjectBeta", StringComparison.OrdinalIgnoreCase)), $"Disabled ProjectBeta must not appear in [{string.Join(", ", targetLabels)}]");
        Assert.IsTrue(Texts().Contains("alpha-ws-skill"));
        Assert.IsFalse(Texts().Contains("beta-ws-skill"));

        // 7. Remove wsA in SettingsPage
        await MountAsync(CreateHermeticSettingsPage(scope.Store));
        await InvokeAsync(FindByAutomationId<Button>("WorkspaceFolder_Remove_0"), 220);
        var removeWorkspace = await WaitForElementAsync<ContentDialog>("RemoveWorkspace_Dialog", includePopups: true);
        await ClickDialogButtonAsync(removeWorkspace, "Remove");
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual(SkillSafetyGuard.NormalizePath(wsB), SkillSafetyGuard.NormalizePath(scope.Store.GetSnapshot().Settings.WorkspaceFolders[0].Path));
    }

    [UITestMethod]
    public async Task SettingsPage_DefaultInstallTargetAndGitHubGitLabTokens_ArePersistedSecurely()
    {
        using var scope = new IsolatedStoreScope();
        var patStore = new InMemoryPatStore();
        string? gitLabToken = null;
        int gitLabSaves = 0;
        int gitLabDeletes = 0;

        try
        {
            var page = new SettingsPage(
                store: scope.Store,
                readGitHubPat: patStore.Read,
                saveGitHubPat: patStore.Save,
                deleteGitHubPat: patStore.Delete,
                readGitLabToken: () => gitLabToken,
                saveGitLabToken: token => { gitLabToken = token; gitLabSaves++; return true; },
                deleteGitLabToken: () => { gitLabToken = null; gitLabDeletes++; return true; });
            await MountAsync(page);

            var installTarget = FindByAutomationId<ComboBox>("Setting_DefaultSkillInstallTarget");
            await SelectComboAsync(installTarget, 1, 180);
            Assert.AreEqual(SkillAgentTarget.OpenAiCodex, scope.Store.GetSnapshot().Settings.DefaultSkillInstallTarget);

            // Expand collapsed Source Access Tokens expander before interacting with token inputs
            var tokensExpander = FindByAutomationId<CommunityToolkit.WinUI.Controls.SettingsExpander>("Setting_SourceTokens_Expander");
            Assert.IsFalse(tokensExpander.IsExpanded, "Source access tokens expander should start collapsed by default.");
            tokensExpander.IsExpanded = true;
            await WaitForUiAsync(200);

            // GitHub PAT save/preview/reveal/copy/clear uses isolated in-memory delegates.
            await SetPasswordAsync(FindByAutomationId<PasswordBox>("Setting_GitHubSkillsPat_Input"), "pat_hermetic_sample_123");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Save"), 200);
            Assert.AreEqual("pat_hermetic_sample_123", patStore.Pat);
            Assert.AreEqual(1, patStore.SaveCount);
            Assert.AreEqual("GitHub token saved", FindByAutomationId<InfoBar>("Setting_GitHubSkillsPat_Feedback").Title);

            var patValueText = await WaitForElementAsync<TextBlock>("Setting_GitHubSkillsPat_Value");
            Assert.IsTrue(patValueText.Text.Contains("pat_", StringComparison.Ordinal) && patValueText.Text.Contains("_123", StringComparison.Ordinal) && patValueText.Text.Contains("••••", StringComparison.Ordinal),
                $"Expected masked PAT preview, got '{patValueText.Text}'.");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Reveal"), 140);
            Assert.AreEqual("pat_hermetic_sample_123", FindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value").Text);
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Reveal"), 140);
            Assert.IsTrue(FindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value").Text.Contains("••••", StringComparison.Ordinal));
            var copyPatBtn = FindByAutomationId<Button>("Setting_GitHubSkillsPat_Copy");
            await InvokeAsync(copyPatBtn, 140);

            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Clear"), 200);
            Assert.IsNull(patStore.Pat);
            Assert.AreEqual(1, patStore.DeleteCount);
            Assert.IsNull(TryFindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value"));

            // GitLab token save/clear is independently routed through the credential delegates.
            await SetPasswordAsync(FindByAutomationId<PasswordBox>("Setting_GitLabSkillsToken_Input"), "example_gitlab_123");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitLabSkillsToken_Save"), 200);
            Assert.AreEqual("example_gitlab_123", gitLabToken);
            Assert.AreEqual(1, gitLabSaves);
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitLabSkillsToken_Clear"), 200);
            Assert.IsNull(gitLabToken);
            Assert.AreEqual(1, gitLabDeletes);

            // Show built-in switches were intentionally removed from Settings UI (stay hidden by default)
            Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInSkills"));
            Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInMcps"));
            await ToggleAsync(FindByAutomationId<ToggleSwitch>("Setting_SkillUpdateNotifications"), false, 160);

            var finalSettings = scope.Store.GetSnapshot().Settings;
            Assert.IsFalse(finalSettings.ShowBuiltInAgentSkills);
            Assert.IsFalse(finalSettings.ShowBuiltInMcps);
            Assert.IsFalse(finalSettings.EnableSkillUpdateNotifications);
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task SkillsPage_ConcurrentRefreshClicks_AreSerializedSafely()
    {
        using var paths = new TestPathsScope();
        const string skillContent = "---\nname: refresh-skill\ndescription: Refresh fixture\n---\n";
        string skillHash = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillContent));
        string skillDirectory = Path.Combine(paths.UserProfileDir, ".agents", "skills", "refresh-skill");
        Directory.CreateDirectory(skillDirectory);
        File.WriteAllText(Path.Combine(skillDirectory, "SKILL.md"), skillContent);
        File.WriteAllText(Path.Combine(skillDirectory, ".aurequo-skill.json"), JsonSerializer.Serialize(new AurequoSkillMetadata
        {
            SkillId = "refresh-skill",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "skills/refresh-skill",
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SKILL.md"] = skillHash }
        }));
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int refreshCount = 0;

        var slowRegistry = new GatedRegistryService(
            onRefresh: async (forceRefresh, ct) =>
            {
                if (forceRefresh)
                {
                    Interlocked.Increment(ref refreshCount);
                }
                await gate.Task.WaitAsync(ct);
            });

        using var scope = new IsolatedStoreScope();

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: slowRegistry));
        await ResetSkillsPageFiltersAsync();

        // Release initial mount scan
        gate.TrySetResult(true);
        await WaitForUiAsync(250);

        // Set a fresh gate for concurrent global rescan check
        gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int beforeRefresh = refreshCount;

        scope.Store.TriggerRescan();
        await WaitForUiAsync(60);
        // Second global rescan while busy must be blocked by isMutating / semaphore gate
        scope.Store.TriggerRescan();
        await WaitForUiAsync(60);

        gate.TrySetResult(true);
        await WaitForUiAsync(280);

        Assert.AreEqual(beforeRefresh + 1, refreshCount);
    }

    [UITestMethod]
    public async Task SettingsPage_WideViewport_UsesConfiguredMaxWidthAndCentersSymmetrically()
    {
        using var scope = new IsolatedStoreScope();
        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;

        try
        {
            await MountAsync(CreateHermeticSettingsPage(scope.Store));
            double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1600 * scale),
                (int)Math.Round(850 * scale)));
            await WaitForUiAsync(280);

            var page = FindByAutomationId<FrameworkElement>("SettingsPage");
            var content = FindByAutomationId<FrameworkElement>("SettingsContent");
            var bounds = BoundsRelativeTo(content, page);
            double leftGap = bounds.Left;
            double rightGap = page.ActualWidth - bounds.Right;

            Assert.IsTrue(content.ActualWidth >= 960,
                $"SettingsContent should expand to configured MaxWidth (~1040), but was {content.ActualWidth:F1} DIP.");
            Assert.IsTrue(Math.Abs(leftGap - rightGap) <= 24,
                $"SettingsContent should be symmetrically centered on wide windows, got leftGap={leftGap:F1}, rightGap={rightGap:F1}.");
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
        }
    }

    [UITestMethod]
    public async Task SkillsPage_MultiSelect_BulkInstall_BulkSync_AndBulkDelete()
    {
        using var paths = new TestPathsScope();
        string agSkills = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills");
        string codexSkills = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        Directory.CreateDirectory(codexSkills);

        TestPathsScope.WriteSkill(agSkills, "alpha-skill", "---\nname: alpha-skill\ndescription: Alpha v2\n---\n# Alpha v2\n");
        TestPathsScope.WriteSkill(agSkills, "beta-skill", "---\nname: beta-skill\ndescription: Beta v2\n---\n# Beta v2\n");
        TestPathsScope.WriteSkill(codexSkills, "beta-skill", "---\nname: beta-skill\ndescription: Beta v1\n---\n# Beta v1\n");

        using var scope = new IsolatedStoreScope();
        var registry = new StubGitHubSkillsRegistryService([]);

        try
        {
            await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: registry), settleMs: 360);
            await ResetSkillsPageFiltersAsync();

            // 1. Select all -> Install to Codex (only alpha-skill installed; beta-skill v1 NOT overwritten)
            await EnterSelectModeAsync("Skills");
            await InvokeAsync(FindByAutomationId<Button>("Skills_SelectAll"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkInstall"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_codex", true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            Assert.IsTrue(Directory.Exists(Path.Combine(codexSkills, "alpha-skill")), "Bulk Install to… must install missing alpha-skill to Codex.");
            string betaOnCodexAfterInstall = File.ReadAllText(Path.Combine(codexSkills, "beta-skill", "SKILL.md"));
            Assert.IsTrue(betaOnCodexAfterInstall.Contains("Beta v1", StringComparison.Ordinal), "Bulk Install to… must NOT overwrite existing beta-skill on Codex.");

            // 2. Select beta-skill -> Bulk Sync to Codex (overwrites Beta v1 with primary Beta v2)
            await EnterSelectModeAsync("Skills");
            var betaCheckBox = Tree(FindByAutomationId<FrameworkElement>("Skills_InstalledList"))
                .OfType<CheckBox>()
                .FirstOrDefault(cb => string.Equals(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(cb), "beta-skill", StringComparison.Ordinal));
            Assert.IsNotNull(betaCheckBox, "Expected CheckBox for beta-skill in Skills_InstalledList during select mode.");
            await ToggleCheckBoxElementAsync(betaCheckBox, true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkSync"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_codex", true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            string betaOnCodexAfterSync = File.ReadAllText(Path.Combine(codexSkills, "beta-skill", "SKILL.md"));
            Assert.IsTrue(betaOnCodexAfterSync.Contains("Beta v2", StringComparison.Ordinal), "Bulk Sync must overwrite beta-skill on Codex with primary Beta v2.");

            // 3. Select all -> Bulk Delete from Codex only (uncheck Antigravity)
            await EnterSelectModeAsync("Skills");
            await InvokeAsync(FindByAutomationId<Button>("Skills_SelectAll"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkDelete"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_antigravity", false);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            Assert.IsFalse(Directory.Exists(Path.Combine(codexSkills, "alpha-skill")));
            Assert.IsFalse(Directory.Exists(Path.Combine(codexSkills, "beta-skill")));
            Assert.IsTrue(Directory.Exists(Path.Combine(agSkills, "alpha-skill")));
            Assert.IsTrue(Directory.Exists(Path.Combine(agSkills, "beta-skill")));
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }

        static async Task EnterSelectModeAsync(string prefix)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                if (TryFindByAutomationId<Button>($"{prefix}_SelectMode") is { IsEnabled: true } btn)
                {
                    await InvokeAsync(btn, 180);
                    if (TryFindByAutomationId<Button>($"{prefix}_SelectAll") is not null)
                    {
                        return;
                    }
                }
                await WaitForUiAsync(80);
            }
            Assert.Fail($"Timed out waiting for {prefix}_SelectMode to become enabled and enter select mode.");
        }

        static async Task ToggleBulkTargetAsync(string automationId, bool desired)
        {
            var box = await WaitForElementAsync<CheckBox>(automationId, includePopups: true);
            await ToggleCheckBoxElementAsync(box, desired);
        }

        static async Task ToggleCheckBoxElementAsync(CheckBox box, bool desired)
        {
            if (box.IsChecked == desired) return;
            var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(box);
            if (peer?.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle) is Microsoft.UI.Xaml.Automation.Provider.IToggleProvider toggle)
            {
                toggle.Toggle();
            }
            else
            {
                box.IsChecked = desired;
            }
            await WaitForUiAsync(140);
        }
    }

    private sealed class GatedRegistryService(Func<bool, CancellationToken, Task> onRefresh) : IGitHubSkillsRegistryService
    {
        public Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default) =>
            Task.FromResult("main");

        public async Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            await onRefresh(forceRefresh, cancellationToken).ConfigureAwait(false);
            return [];
        }

        public Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UpstreamSkillEntry>>([]);

        public Task<SkillManifest?> FetchSkillManifestAsync(UpstreamSkillEntry skill, CancellationToken cancellationToken = default) =>
            Task.FromResult<SkillManifest?>(null);

        public Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }
}

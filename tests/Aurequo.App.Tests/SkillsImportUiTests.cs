using System.Text;
using System.Text.Json;
using Aurequo.App.Components.Pages;
using Aurequo.App.State;
using Aurequo.Core.Models;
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
public sealed class SkillsImportUiTests
{
    [UITestMethod]
    public async Task SkillsPage_ShowsInstalledDetailsAndImportsOnlySelectedLinkSkill()
    {
        using var paths = new TestPathsScope();
        Directory.CreateDirectory(Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills"));
        using var scope = new IsolatedStoreScope();
        string workspace = paths.CreateWorkspace("ImportFixture", ".agents/skills");
        scope.Store.UpdateSettings(settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Import Fixture" } },
            DefaultSkillInstallTarget = SkillAgentTarget.Workspace
        });

        const string installedContent = "---\nname: installed-skill\ndescription: Already present\n---\nInstalled content";
        const string newContent = "---\nname: new-skill\ndescription: Selected for import\n---\nNew content";
        const string ignoredContent = "---\nname: ignored-skill\ndescription: Not selected\n---\nIgnored content";
        var provider = new ImportTestSourceProvider(new[]
        {
            CreateEntry("installed-skill", "plugins/winui/skills/installed-skill", installedContent),
            CreateEntry("new-skill", "plugins/winui/skills/new-skill", newContent),
            CreateEntry("ignored-skill", "plugins/winui/skills/ignored-skill", ignoredContent)
        });
        var providers = new SkillSourceProviderResolver(new ISkillSourceProvider[] { provider });
        var registry = new StubGitHubSkillsRegistryService([]);
        var scanner = new SkillsScannerService(registry, paths.UserProfileDir, providers);
        var sync = new SkillsSyncService(scanner, registry, paths.UserProfileDir, providers);
        var importer = new SkillImportService(providers, scanner, sync, () => scope.Store.GetSnapshot().Settings);

        string skillRoot = Path.Combine(workspace, ".agents", "skills");
        string installedDirectory = Path.Combine(skillRoot, "installed-skill");
        Directory.CreateDirectory(installedDirectory);
        File.WriteAllText(Path.Combine(installedDirectory, "SKILL.md"), installedContent);
        var metadata = new AurequoSkillMetadata
        {
            SkillId = "installed-skill",
            SourceHost = SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "plugins/winui/skills/installed-skill",
            PluginName = "winui",
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(installedContent))
            }
        };
        File.WriteAllText(Path.Combine(installedDirectory, ".aurequo-skill.json"), JsonSerializer.Serialize(metadata));

        var page = new SkillsPage(scope.Store, scanner, sync, registry, _ => { }, providers, importer);
        await MountAsync(page, settleMs: 260);
        await ResetSkillsPageFiltersAsync();

        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Skills_InstalledList"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Skills_AddFromLink"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_TabSelector"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_DiscoverList"));

        await InvokeAsync(FindByAutomationId<Button>("Skills_AddFromLink"), 160);
        var dialog = await WaitForElementAsync<ContentDialog>("ImportSkills_Dialog", includePopups: true);
        Assert.AreEqual(1, Tree(dialog).OfType<Button>().Count(b => b.Content?.ToString() == "Cancel"),
            "Import skills dialog must use only the single native ContentDialog footer Cancel button.");
        await SetTextAsync(
            FindByAutomationId<TextBox>("ImportSkills_LinkInput", includePopups: true),
            "https://github.com/owner/repo/tree/main/plugins/winui");
        await InvokeAsync(FindByAutomationId<Button>("ImportSkills_Scan", includePopups: true), 180);

        string installedKey = SafeId("GitHub:owner/repo@main:plugins/winui/skills/installed-skill:installed-skill");
        string newSkillKey = SafeId("GitHub:owner/repo@main:plugins/winui/skills/new-skill:new-skill");
        var installedCheck = await WaitForElementAsync<CheckBox>($"ImportSkills_Select_{installedKey}", includePopups: true);
        var newSkillCheck = await WaitForElementAsync<CheckBox>($"ImportSkills_Select_{newSkillKey}", includePopups: true);
        Assert.IsFalse(installedCheck.IsEnabled, "Already installed skills must not be selectable again.");
        Assert.IsTrue(newSkillCheck.IsEnabled);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("ImportSkills_SelectAll_winui", includePopups: true));

        newSkillCheck.IsChecked = true;
        await WaitForUiAsync(100);
        var installButton = FindByAutomationId<Button>("ImportSkills_Install", includePopups: true);
        Assert.IsTrue(installButton.IsEnabled);
        await ClickDialogButtonAsync(dialog, "ImportSkills_Install", settleMs: 350);
        await WaitForUiAsync(450);

        Assert.IsTrue(File.Exists(Path.Combine(skillRoot, "new-skill", "SKILL.md")));
        Assert.IsFalse(Directory.Exists(Path.Combine(skillRoot, "ignored-skill")));
        var installedMetadata = JsonSerializer.Deserialize<AurequoSkillMetadata>(
            File.ReadAllText(Path.Combine(skillRoot, "new-skill", ".aurequo-skill.json")));
        Assert.AreEqual(SkillSourceHost.GitHub, installedMetadata?.SourceHost);
        Assert.AreEqual("winui", installedMetadata?.PluginName);
    }

    [UITestMethod]
    public async Task SkillsPage_MissingSourceShowsInfoBarAndKeepLocalRemovesTrackingOnce()
    {
        using var paths = new TestPathsScope();
        Directory.CreateDirectory(Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills"));
        using var scope = new IsolatedStoreScope();
        string workspace = paths.CreateWorkspace("MissingSourceFixture", ".agents/skills");
        scope.Store.UpdateSettings(settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Missing Source Fixture" } }
        });

        const string removedContent = "---\nname: removed-skill\ndescription: Removed upstream\n---\nLocal copy";
        const string otherContent = "---\nname: other-skill\ndescription: Still upstream\n---\nOther";
        var provider = new ImportTestSourceProvider(new[]
        {
            CreateEntry("other-skill", "plugins/winui/skills/other-skill", otherContent)
        });
        var providers = new SkillSourceProviderResolver(new ISkillSourceProvider[] { provider });
        var registry = new StubGitHubSkillsRegistryService([]);
        var scanner = new SkillsScannerService(registry, paths.UserProfileDir, providers);
        var sync = new SkillsSyncService(scanner, registry, paths.UserProfileDir, providers);
        var importer = new SkillImportService(providers, scanner, sync, () => scope.Store.GetSnapshot().Settings);

        string skillRoot = Path.Combine(workspace, ".agents", "skills");
        string skillDirectory = Path.Combine(skillRoot, "removed-skill");
        Directory.CreateDirectory(skillDirectory);
        File.WriteAllText(Path.Combine(skillDirectory, "SKILL.md"), removedContent);
        File.WriteAllText(Path.Combine(skillDirectory, ".aurequo-skill.json"), JsonSerializer.Serialize(new AurequoSkillMetadata
        {
            SkillId = "removed-skill",
            SourceHost = SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "plugins/winui/skills/removed-skill",
            PluginName = "winui",
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(removedContent))
            }
        }));

        int missingNotifications = 0;
        scope.Store.MissingSourceDetected += skills => missingNotifications += skills.Count;
        await MountAsync(new SkillsPage(scope.Store, scanner, sync, registry, _ => { }, providers, importer), settleMs: 260);
        await ResetSkillsPageFiltersAsync();
        await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);

        await WaitForElementAsync<InfoBar>("Skills_MissingSourceInfoBar", timeoutMs: 5000);
        Assert.AreEqual(1, scope.Store.GetSnapshot().MissingSourceCount);
        Assert.AreEqual(1, missingNotifications);

        string safeCatalogKey = SafeId("GitHub:owner/repo@main:plugins/winui/skills/removed-skill:removed-skill");
        await InvokeAsync(FindByAutomationId<Button>($"Skill_KeepLocal_{safeCatalogKey}"), 260);
        await WaitForUiAsync(280);

        Assert.IsFalse(File.Exists(Path.Combine(skillDirectory, ".aurequo-skill.json")));
        Assert.AreEqual(0, scope.Store.GetSnapshot().MissingSourceCount);
        Assert.AreEqual(1, missingNotifications, "Recovering from missing-source status must not emit a duplicate notification.");
    }

    [UITestMethod]
    public async Task SkillsPage_ImportDialog_ShowsInstalledAgents_AllowsSecondTarget_AndSurfacesErrors()
    {
        using var paths = new TestPathsScope();
        Directory.CreateDirectory(Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills"));
        using var scope = new IsolatedStoreScope();
        string workspace = paths.CreateWorkspace("AgentMatrixFixture", ".agents/skills");
        scope.Store.UpdateSettings(settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Agent Matrix" } },
            DefaultSkillInstallTarget = SkillAgentTarget.Workspace
        });

        const string sharedContent = "---\nname: shared-skill\ndescription: Already installed in workspace\n---\nShared";
        const string failingContent = "---\nname: failing-skill\ndescription: Fails download\n---\nFailing";
        var provider = new ImportTestSourceProvider(
            new[]
            {
                CreateEntry("shared-skill", "plugins/winui/skills/shared-skill", sharedContent),
                CreateEntry("failing-skill", "plugins/winui/skills/failing-skill", failingContent)
            },
            failingSkillId: "failing-skill");
        var providers = new SkillSourceProviderResolver(new ISkillSourceProvider[] { provider });
        var registry = new StubGitHubSkillsRegistryService([]);
        var scanner = new SkillsScannerService(registry, paths.UserProfileDir, providers);
        var sync = new SkillsSyncService(scanner, registry, paths.UserProfileDir, providers);
        var importer = new SkillImportService(providers, scanner, sync, () => scope.Store.GetSnapshot().Settings);

        string wsSkillDir = Path.Combine(workspace, ".agents", "skills", "shared-skill");
        Directory.CreateDirectory(wsSkillDir);
        File.WriteAllText(Path.Combine(wsSkillDir, "SKILL.md"), sharedContent);
        File.WriteAllText(Path.Combine(wsSkillDir, ".aurequo-skill.json"), JsonSerializer.Serialize(new AurequoSkillMetadata
        {
            SkillId = "shared-skill",
            SourceHost = SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "plugins/winui/skills/shared-skill",
            PluginName = "winui",
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(sharedContent))
            }
        }));

        await MountAsync(new SkillsPage(scope.Store, scanner, sync, registry, _ => { }, providers, importer), settleMs: 260);
        await ResetSkillsPageFiltersAsync();

        try
        {
            await InvokeAsync(FindByAutomationId<Button>("Skills_AddFromLink"), 160);
            var dialog = await WaitForElementAsync<ContentDialog>("ImportSkills_Dialog", includePopups: true);
            var linkInput = FindByAutomationId<TextBox>("ImportSkills_LinkInput", includePopups: true);
            Assert.AreEqual("GitHub or GitLab project link", linkInput.PlaceholderText,
                "Import dialog link input placeholder must use the concise wording without URL example.");
            await SetTextAsync(
                linkInput,
                "https://github.com/owner/repo");
            await InvokeAsync(FindByAutomationId<Button>("ImportSkills_Scan", includePopups: true), 200);

            string sharedKey = SafeId("GitHub:owner/repo@main:plugins/winui/skills/shared-skill:shared-skill");
            string failingKey = SafeId("GitHub:owner/repo@main:plugins/winui/skills/failing-skill:failing-skill");

            var installedAgentsRow = await WaitForElementAsync<FrameworkElement>($"ImportSkills_InstalledAgents_{sharedKey}", includePopups: true);
            string installedChipTexts = string.Join(" ", Tree(installedAgentsRow).OfType<TextBlock>().Select(t => t.Text));
            Assert.IsTrue(installedChipTexts.Contains("Agent Matrix", StringComparison.Ordinal),
                $"Expected installed agent chip to include 'Agent Matrix', found: '{installedChipTexts}'.");

            var sharedCheck = FindByAutomationId<CheckBox>($"ImportSkills_Select_{sharedKey}", includePopups: true);
            Assert.IsFalse(sharedCheck.IsEnabled, "Skill installed in currently selected workspace target must be disabled.");

            // Switch target to Antigravity Global (index 0) -> shared-skill becomes selectable for second agent
            var targetCombo = FindByAutomationId<ComboBox>("ImportSkills_TargetSelect", includePopups: true);
            await SelectComboAsync(targetCombo, 0, 180);
            Assert.IsTrue(sharedCheck.IsEnabled, "Skill installed only in workspace must be selectable when targeting Antigravity Global.");

            // Try installing failing-skill -> real error message is surfaced in ImportSkills_Error
            var failingCheck = FindByAutomationId<CheckBox>($"ImportSkills_Select_{failingKey}", includePopups: true);
            failingCheck.IsChecked = true;
            await WaitForUiAsync(100);
            await ClickDialogButtonAsync(dialog, "ImportSkills_Install", settleMs: 320);

            var errorBar = await WaitForElementAsync<InfoBar>("ImportSkills_Error", includePopups: true);
            Assert.IsTrue(errorBar.Message.Contains("Simulated download HTTP 404", StringComparison.Ordinal),
                $"Expected actual per-item error in ImportSkills_Error, got: '{errorBar.Message}'.");

            // Uncheck failing-skill, select shared-skill, and install onto Antigravity Global
            failingCheck.IsChecked = false;
            sharedCheck.IsChecked = true;
            await WaitForUiAsync(100);
            await ClickDialogButtonAsync(dialog, "ImportSkills_Install", settleMs: 360);
            await WaitForUiAsync(300);

            Assert.IsTrue(File.Exists(Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills", "shared-skill", "SKILL.md")));
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    private static UpstreamSkillEntry CreateEntry(string id, string relativePath, string content)
    {
        string sha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(content));
        return new UpstreamSkillEntry
        {
            SkillId = id,
            SourceHost = SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            PluginName = "winui",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = relativePath,
            SkillMdBlobSha = sha,
            TreeSha = "fixture-tree",
            Files = new[] { new UpstreamSkillFile("SKILL.md", sha, Encoding.UTF8.GetByteCount(content)) }
        };
    }

    private static string SafeId(string value) =>
        new(value.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray());

    private sealed class ImportTestSourceProvider(IReadOnlyList<UpstreamSkillEntry> entries, string? failingSkillId = null) : ISkillSourceProvider
    {
        private readonly Dictionary<string, string> _content = new(StringComparer.OrdinalIgnoreCase)
        {
            ["installed-skill"] = "---\nname: installed-skill\ndescription: Already present\n---\nInstalled content",
            ["new-skill"] = "---\nname: new-skill\ndescription: Selected for import\n---\nNew content",
            ["ignored-skill"] = "---\nname: ignored-skill\ndescription: Not selected\n---\nIgnored content",
            ["shared-skill"] = "---\nname: shared-skill\ndescription: Already installed in workspace\n---\nShared",
            ["failing-skill"] = "---\nname: failing-skill\ndescription: Fails download\n---\nFailing"
        };
        private SkillSourceTree? _cachedTree;

        public SkillSourceHost Host => SkillSourceHost.GitHub;

        public Task<SkillSourceTree> FetchTreeAsync(
            SkillSourceRef source,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!forceRefresh && _cachedTree is not null)
            {
                return Task.FromResult(_cachedTree);
            }

            _cachedTree = new SkillSourceTree(
                source with { Branch = source.Branch ?? "main" },
                source.Branch ?? "main",
                entries.Where(entry => string.IsNullOrWhiteSpace(source.Subpath)
                        || entry.RelativePath.StartsWith(source.Subpath + "/", StringComparison.OrdinalIgnoreCase))
                    .Select(entry => entry with { SourceUrl = source.SourceUrl, SourceHost = Host })
                    .ToArray());
            return Task.FromResult(_cachedTree);
        }

        public Task<SkillManifest?> FetchManifestAsync(
            SkillSourceRef source,
            UpstreamSkillEntry skill,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<SkillManifest?>(SkillManifestParser.ParseContent(_content[skill.SkillId], skill.SkillId));
        }

        public async Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
            SkillSourceRef source,
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(failingSkillId)
                && string.Equals(skill.SkillId, failingSkillId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated download HTTP 404");
            }

            string content = _content[skill.SkillId];
            Directory.CreateDirectory(stagingDirectory);
            await File.WriteAllTextAsync(Path.Combine(stagingDirectory, "SKILL.md"), content, cancellationToken);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(content))
            };
        }
    }
}
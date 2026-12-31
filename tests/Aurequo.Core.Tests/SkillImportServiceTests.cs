using System.Text;
using System.Text.Json;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public sealed class SkillImportServiceTests
{
    [TestMethod]
    public async Task ScanAndInstall_OnlyInstallsSelectedNewSkillsAndPersistsProvenance()
    {
        string userProfile = Path.Combine(Path.GetTempPath(), "AurequoImportTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(userProfile);
        try
        {
            const string installedContent = "---\nname: installed-skill\ndescription: Already installed\n---\nInstalled";
            const string selectedContent = "---\nname: selected-skill\ndescription: Selected\n---\nSelected";
            const string unselectedContent = "---\nname: unselected-skill\ndescription: Not selected\n---\nUnselected";

            var provider = new InMemorySkillSourceProvider(
            [
                CreateEntry("installed-skill", "plugins/winui/skills/installed-skill", installedContent, "winui"),
                CreateEntry("selected-skill", "plugins/winui/skills/selected-skill", selectedContent, "winui"),
                CreateEntry("unselected-skill", "plugins/winui/skills/unselected-skill", unselectedContent, "winui")
            ]);
            provider.SetContent("installed-skill", installedContent);
            provider.SetContent("selected-skill", selectedContent);
            provider.SetContent("unselected-skill", unselectedContent);
            var providers = new SkillSourceProviderResolver([provider]);
            var scanner = new SkillsScannerService(
                registry: null,
                userProfileOverride: userProfile,
                providers: providers);
            var settings = new AppSettings();
            var target = scanner.ResolveTargetInstances(settings)
                .Single(candidate => candidate.AgentTarget == SkillAgentTarget.UniversalAgentsGlobal);

            string installedDirectory = Path.Combine(target.RootPath, "installed-skill");
            Directory.CreateDirectory(installedDirectory);
            File.WriteAllText(Path.Combine(installedDirectory, "SKILL.md"), installedContent);
            await File.WriteAllTextAsync(
                Path.Combine(installedDirectory, ".aurequo-skill.json"),
                JsonSerializer.Serialize(new AurequoSkillMetadata
                {
                    SkillId = "installed-skill",
                    SourceHost = SkillSourceHost.GitHub,
                    SourceUrl = "https://github.com/owner/repo",
                    SourceRepo = "owner/repo",
                    Branch = "main",
                    RelativePath = "plugins/winui/skills/installed-skill",
                    FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(installedContent))
                    }
                }));

            using var registry = new GitHubSkillsRegistryService();
            var sync = new SkillsSyncService(scanner, registry, userProfile, providers);
            var importer = new SkillImportService(providers, scanner, sync, () => settings);

            IReadOnlyList<SkillImportCandidate> candidates = await importer.ScanAsync("owner/repo");

            candidates.Should().HaveCount(3);
            candidates.Should().OnlyContain(candidate => candidate.PluginName == "winui");
            candidates.Single(candidate => candidate.Entry.SkillId == "installed-skill").AlreadyInstalled.Should().BeTrue();
            candidates.Single(candidate => candidate.Entry.SkillId == "selected-skill").AlreadyInstalled.Should().BeFalse();
            provider.FetchCount.Should().Be(1);

            SkillImportResult install = await importer.InstallAsync(
            [
                candidates.Single(candidate => candidate.Entry.SkillId == "installed-skill"),
                candidates.Single(candidate => candidate.Entry.SkillId == "selected-skill")
            ],
            target);

            install.InstalledCount.Should().Be(1);
            install.SkippedCount.Should().Be(1);
            install.FailedCount.Should().Be(0);
            provider.DownloadedSkillIds.Should().Equal("selected-skill");
            Directory.Exists(Path.Combine(target.RootPath, "selected-skill")).Should().BeTrue();
            Directory.Exists(Path.Combine(target.RootPath, "unselected-skill")).Should().BeFalse();

            AurequoSkillMetadata? metadata = JsonSerializer.Deserialize<AurequoSkillMetadata>(
                await File.ReadAllTextAsync(Path.Combine(target.RootPath, "selected-skill", ".aurequo-skill.json")));
            metadata.Should().NotBeNull();
            metadata!.SourceHost.Should().Be(SkillSourceHost.GitHub);
            metadata.SourceUrl.Should().Be("https://github.com/owner/repo");
            metadata.PluginName.Should().Be("winui");
        }
        finally
        {
            if (Directory.Exists(userProfile))
            {
                Directory.Delete(userProfile, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task ScanAsync_InvalidLinkFailsBeforeCallingAnyProvider()
    {
        var provider = new InMemorySkillSourceProvider([]);
        var providers = new SkillSourceProviderResolver([provider]);
        using var registry = new GitHubSkillsRegistryService();
        var scanner = new SkillsScannerService(registry, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), providers);
        var importer = new SkillImportService(providers, scanner, new SkillsSyncService(scanner, registry, providers: providers), () => new AppSettings());

        await FluentActions.Awaiting(() => importer.ScanAsync("http://unsupported.invalid/owner/repo"))
            .Should()
            .ThrowAsync<ArgumentException>();
        provider.FetchCount.Should().Be(0);
    }

    [TestMethod]
    public async Task ScanAsync_PopulatesInstalledTargetsAcrossAgents_ReadsStringEnumMetadata_AndAllowsInstallToSecondTarget()
    {
        string userProfile = Path.Combine(Path.GetTempPath(), "AurequoMultiAgentImport_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(userProfile);
        Directory.CreateDirectory(Path.Combine(userProfile, ".agents", "skills"));
        Directory.CreateDirectory(Path.Combine(userProfile, ".gemini", "config", "skills"));
        Directory.CreateDirectory(Path.Combine(userProfile, ".codex", "skills"));
        try
        {
            const string sharedContent = "---\nname: shared-skill\ndescription: Installed in Agents and Local Antigravity\n---\nShared";
            const string localOnlyContent = "---\nname: local-only-skill\ndescription: Installed locally without Aurequo metadata\n---\nLocal";

            var provider = new InMemorySkillSourceProvider(
            [
                CreateEntry("shared-skill", "plugins/winui/skills/shared-skill", sharedContent, "winui"),
                CreateEntry("local-only-skill", "plugins/winui/skills/local-only-skill", localOnlyContent, "winui")
            ]);
            provider.SetContent("shared-skill", sharedContent);
            provider.SetContent("local-only-skill", localOnlyContent);
            var providers = new SkillSourceProviderResolver([provider]);
            var scanner = new SkillsScannerService(registry: null, userProfileOverride: userProfile, providers: providers);
            var settings = new AppSettings();
            var targets = scanner.ResolveTargetInstances(settings);
            var agentsTarget = targets.Single(t => !t.IsReadOnly && t.AgentTarget == SkillAgentTarget.UniversalAgentsGlobal);
            var antigravityTarget = targets.Single(t => !t.IsReadOnly && t.AgentTarget == SkillAgentTarget.AntigravityGlobal);
            var codexTarget = targets.Single(t => !t.IsReadOnly && t.AgentTarget == SkillAgentTarget.OpenAiCodex);

            // 1. Write shared-skill into UniversalAgentsGlobal with string enum "SourceHost": "GitHub"
            string agentsSkillDir = Path.Combine(agentsTarget.RootPath, "shared-skill");
            Directory.CreateDirectory(agentsSkillDir);
            File.WriteAllText(Path.Combine(agentsSkillDir, "SKILL.md"), sharedContent);
            string sharedSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(sharedContent));
            File.WriteAllText(Path.Combine(agentsSkillDir, ".aurequo-skill.json"), $$"""
                {
                  "SchemaVersion": 1,
                  "SkillId": "shared-skill",
                  "SourceHost": "GitHub",
                  "SourceUrl": "https://github.com/owner/repo",
                  "PluginName": "winui",
                  "SourceRepo": "owner/repo",
                  "Branch": "main",
                  "RelativePath": "plugins/winui/skills/shared-skill",
                  "FileBlobShas": { "SKILL.md": "{{sharedSha}}" }
                }
                """);

            // 2. Write local-only-skill into AntigravityGlobal WITHOUT .aurequo-skill.json
            string antigravitySkillDir = Path.Combine(antigravityTarget.RootPath, "local-only-skill");
            Directory.CreateDirectory(antigravitySkillDir);
            File.WriteAllText(Path.Combine(antigravitySkillDir, "SKILL.md"), localOnlyContent);

            // Verify scanner deserialized "SourceHost": "GitHub" properly
            SkillsScanResult scanResult = await scanner.ScanAsync(settings, forceRefresh: true);
            SkillItem scannedShared = scanResult.Skills.Single(s => s.Id == "shared-skill");
            scannedShared.IsProjectCustom.Should().BeFalse();
            scannedShared.SourceRepo.Should().Be("owner/repo");
            scannedShared.GetStatus(agentsTarget.TargetId).Should().Be(SkillUpdateStatus.UpToDate);

            using var registry = new GitHubSkillsRegistryService();
            var sync = new SkillsSyncService(scanner, registry, userProfile, providers);
            var importer = new SkillImportService(providers, scanner, sync, () => settings);

            IReadOnlyList<SkillImportCandidate> candidates = await importer.ScanAsync("owner/repo");
            var sharedCand = candidates.Single(c => c.Entry.SkillId == "shared-skill");
            var localOnlyCand = candidates.Single(c => c.Entry.SkillId == "local-only-skill");

            sharedCand.EffectiveInstalledTargets.Select(t => t.TargetId).Should().Contain(agentsTarget.TargetId);
            sharedCand.IsInstalledOnTarget(agentsTarget.TargetId).Should().BeTrue();
            sharedCand.IsInstalledOnTarget(codexTarget.TargetId).Should().BeFalse();

            localOnlyCand.EffectiveInstalledTargets.Select(t => t.TargetId).Should().Contain(antigravityTarget.TargetId);
            localOnlyCand.IsInstalledOnTarget(antigravityTarget.TargetId).Should().BeTrue();
            localOnlyCand.IsInstalledOnTarget(codexTarget.TargetId).Should().BeFalse();

            // Installing shared-skill onto Codex (a second agent) succeeds; installing onto UniversalAgentsGlobal skips
            SkillImportResult installCodex = await importer.InstallAsync([sharedCand, localOnlyCand], codexTarget);
            installCodex.InstalledCount.Should().Be(2);
            installCodex.FailedCount.Should().Be(0);
            File.Exists(Path.Combine(codexTarget.RootPath, "shared-skill", "SKILL.md")).Should().BeTrue();
            File.Exists(Path.Combine(codexTarget.RootPath, "local-only-skill", "SKILL.md")).Should().BeTrue();

            SkillImportResult skipAgents = await importer.InstallAsync([sharedCand], agentsTarget);
            skipAgents.InstalledCount.Should().Be(0);
            skipAgents.SkippedCount.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(userProfile))
            {
                Directory.Delete(userProfile, recursive: true);
            }
        }
    }

    private static UpstreamSkillEntry CreateEntry(string id, string path, string content, string pluginName)
    {
        string sha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(content));
        return new UpstreamSkillEntry
        {
            SkillId = id,
            SourceHost = SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            PluginName = pluginName,
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = path,
            SkillMdBlobSha = sha,
            TreeSha = "fixture-tree",
            Files = [new UpstreamSkillFile("SKILL.md", sha, Encoding.UTF8.GetByteCount(content))]
        };
    }

    private sealed class InMemorySkillSourceProvider(IReadOnlyList<UpstreamSkillEntry> entries) : ISkillSourceProvider
    {
        private readonly Dictionary<string, string> _contentBySkillId = new(StringComparer.OrdinalIgnoreCase);
        private SkillSourceTree? _cachedTree;

        public SkillSourceHost Host => SkillSourceHost.GitHub;
        public int FetchCount { get; private set; }
        public List<string> DownloadedSkillIds { get; } = [];

        public void SetContent(string skillId, string content) => _contentBySkillId[skillId] = content;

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

            FetchCount++;
            _cachedTree = new SkillSourceTree(
                source with { Branch = source.Branch ?? "main" },
                source.Branch ?? "main",
                entries.Select(entry => entry with
                {
                    SourceHost = Host,
                    SourceUrl = source.SourceUrl
                }).ToArray());
            return Task.FromResult(_cachedTree);
        }

        public Task<SkillManifest?> FetchManifestAsync(
            SkillSourceRef source,
            UpstreamSkillEntry skill,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string content = _contentBySkillId[skill.SkillId];
            return Task.FromResult<SkillManifest?>(SkillManifestParser.ParseContent(content, skill.SkillId));
        }

        public async Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
            SkillSourceRef source,
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default)
        {
            DownloadedSkillIds.Add(skill.SkillId);
            string content = _contentBySkillId[skill.SkillId];
            string destination = Path.Combine(stagingDirectory, "SKILL.md");
            Directory.CreateDirectory(stagingDirectory);
            await File.WriteAllTextAsync(destination, content, cancellationToken);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(content))
            };
        }
    }
}
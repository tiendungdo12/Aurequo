using System.Net;
using System.Text;
using System.Text.Json;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class SkillsScannerAndSyncTests
{
    private string _tempDir = null!;
    private string _fakeProfileDir = null!;
    private string _workspaceDir = null!;
    private string _cachePath = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AurequoScannerSyncTest_" + Guid.NewGuid().ToString("N"));
        _fakeProfileDir = Path.Combine(_tempDir, "Profile");
        _workspaceDir = Path.Combine(_tempDir, "Workspace");
        _cachePath = Path.Combine(_tempDir, "skills-tree-cache.json");

        Directory.CreateDirectory(_fakeProfileDir);
        Directory.CreateDirectory(_workspaceDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class RouteMapHttpHandler(Func<Uri, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responder(request.RequestUri!));
        }
    }

    private AppSettings CreateIsolatedSettings(
        bool showBuiltIn = false) => new()
        {
            WorkspaceFolders =
            [
                new WorkspaceFolderEntry
                {
                    Path = _workspaceDir,
                    DisplayName = "TestWorkspace",
                    IsEnabled = true,
                    PreferredSkillFolder = ".agents/skills"
                }
            ],
            ShowBuiltInAgentSkills = showBuiltIn
        };

    [TestMethod]
    public async Task ScanAsync_IgnoresDirectoriesWithoutSkillMd_SkipsDotDirs_AndFindsGroupedSkills()
    {
        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        // Non-skill reference dir (no SKILL.md)
        Directory.CreateDirectory(Path.Combine(wsSkills, "references"));
        File.WriteAllText(Path.Combine(wsSkills, "references", "guide.md"), "# Ref");

        // Hidden dot directory even with SKILL.md must be skipped
        Directory.CreateDirectory(Path.Combine(wsSkills, ".hidden-skill"));
        File.WriteAllText(Path.Combine(wsSkills, ".hidden-skill", "SKILL.md"), "---\nname: hidden\n---\n");

        // Grouped skill (depth 2): reactor/reactor-dsl/SKILL.md + nested references/ inside skill root
        Directory.CreateDirectory(Path.Combine(wsSkills, "reactor", "reactor-dsl", "references"));
        File.WriteAllText(Path.Combine(wsSkills, "reactor", "reactor-dsl", "SKILL.md"), "---\nname: reactor-dsl\ndescription: Reactor DSL\n---\nBody");
        File.WriteAllText(Path.Combine(wsSkills, "reactor", "reactor-dsl", "references", "SKILL.md"), "---\nname: nested-ignored\n---\n");

        var scanner = new SkillsScannerService(new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null), _fakeProfileDir);
        var result = await scanner.ScanAsync(CreateIsolatedSettings());

        result.Skills.Should().ContainSingle(s => s.Id == "reactor-dsl");
        result.Skills.Should().NotContain(s => s.Id == "references");
        result.Skills.Should().NotContain(s => s.Id == ".hidden-skill");
        result.Skills.Should().NotContain(s => s.Id == "nested-ignored");
    }

    [TestMethod]
    public async Task ScanAsync_StructuralBuiltInDetection_LocksAllFiveAgentFamilies_AndHonorsToggle()
    {
        // 1. Copilot bundled (.bundled-version)
        string copilotBundled = Path.Combine(_fakeProfileDir, ".copilot", "skills", "docx");
        Directory.CreateDirectory(copilotBundled);
        File.WriteAllText(Path.Combine(copilotBundled, ".bundled-version"), "0.22.333");
        File.WriteAllText(Path.Combine(copilotBundled, "SKILL.md"), "---\nname: docx\ndescription: Bundled docx\n---\n");

        // 2. Codex system (.codex/skills/.system + marker)
        string codexSystemRoot = Path.Combine(_fakeProfileDir, ".codex", "skills", ".system");
        Directory.CreateDirectory(Path.Combine(codexSystemRoot, "imagegen"));
        File.WriteAllText(Path.Combine(codexSystemRoot, ".codex-system-skills.marker"), "abc");
        File.WriteAllText(Path.Combine(codexSystemRoot, "imagegen", "SKILL.md"), "---\nname: imagegen\ndescription: Codex system\n---\n");

        // 3. Cursor built-in (.cursor/skills-cursor/.sync-manifest.json)
        string cursorBuiltInRoot = Path.Combine(_fakeProfileDir, ".cursor", "skills-cursor");
        Directory.CreateDirectory(Path.Combine(cursorBuiltInRoot, "cursor-helper"));
        File.WriteAllText(Path.Combine(cursorBuiltInRoot, ".sync-manifest.json"), "{}");
        File.WriteAllText(Path.Combine(cursorBuiltInRoot, "cursor-helper", "SKILL.md"), "---\nname: cursor-helper\ndescription: Cursor built-in\n---\n");

        // 4. Antigravity builtin & plugins
        string agyBuiltIn = Path.Combine(_fakeProfileDir, ".gemini", "antigravity", "builtin", "skills", "agy-core");
        Directory.CreateDirectory(agyBuiltIn);
        File.WriteAllText(Path.Combine(agyBuiltIn, "SKILL.md"), "---\nname: agy-core\ndescription: Built-in\n---\n");

        string agyPlugin = Path.Combine(_fakeProfileDir, ".gemini", "config", "plugins", "android-cli", "skills", "android-cli");
        Directory.CreateDirectory(agyPlugin);
        File.WriteAllText(Path.Combine(agyPlugin, "SKILL.md"), "---\nname: android-cli\ndescription: Plugin skill\n---\n");

        // 5. Claude plugins
        string claudePlugin = Path.Combine(_fakeProfileDir, ".claude", "plugins", "my-plugin", "skills", "claude-plug");
        Directory.CreateDirectory(claudePlugin);
        File.WriteAllText(Path.Combine(claudePlugin, "SKILL.md"), "---\nname: claude-plug\ndescription: Claude plugin\n---\n");

        var scanner = new SkillsScannerService(new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null), _fakeProfileDir);

        var hiddenResult = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: false));
        hiddenResult.Skills.Should().BeEmpty();

        var visibleResult = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: true));
        visibleResult.Skills.Select(s => s.Id).Should().BeEquivalentTo(
            "docx", "imagegen", "cursor-helper", "agy-core", "android-cli", "claude-plug");
        visibleResult.Skills.Should().OnlyContain(s =>
            s.IsBuiltIn &&
            s.InstanceStatuses.Values.Any(st => st == SkillUpdateStatus.BuiltInReadOnly));
        visibleResult.BuiltInSkillsCount.Should().Be(6);
    }

    [TestMethod]
    public async Task VerifySafetyPath_BlocksAllBuiltInLayouts_ReadOnlyTargets_AndPathTraversal()
    {
        string copilotBundled = Path.Combine(_fakeProfileDir, ".copilot", "skills", "docx");
        Directory.CreateDirectory(copilotBundled);
        File.WriteAllText(Path.Combine(copilotBundled, ".bundled-version"), "1.0");

        string codexSystem = Path.Combine(_fakeProfileDir, ".codex", "skills", ".system");
        Directory.CreateDirectory(Path.Combine(codexSystem, "imagegen"));
        File.WriteAllText(Path.Combine(codexSystem, ".codex-system-skills.marker"), "1");

        string cursorBuiltIn = Path.Combine(_fakeProfileDir, ".cursor", "skills-cursor");
        Directory.CreateDirectory(cursorBuiltIn);
        File.WriteAllText(Path.Combine(cursorBuiltIn, ".sync-manifest.json"), "{}");

        string agyBuiltIn = Path.Combine(_fakeProfileDir, ".gemini", "antigravity", "builtin", "skills");
        string agyPlugins = Path.Combine(_fakeProfileDir, ".gemini", "config", "plugins");
        string claudePlugins = Path.Combine(_fakeProfileDir, ".claude", "plugins");

        var sync = new SkillsSyncService(scanner: null, registry: null, userProfileOverride: _fakeProfileDir);

        var readOnlyTarget = new SkillTargetInstance
        {
            TargetId = "readonly:test",
            AgentTarget = SkillAgentTarget.OpenAiCodex,
            DisplayName = "Readonly",
            RootPath = Path.Combine(_fakeProfileDir, ".codex", "skills"),
            IsGlobal = true,
            IsReadOnly = true
        };

        var dummySkill = new SkillItem
        {
            Id = "test-skill",
            Name = "test-skill",
            Description = "desc",
            Group = "grp",
            SourceRepo = "owner/repo",
            RelativeSourcePath = "skills/test-skill",
            UpstreamFiles = [new UpstreamSkillFile("SKILL.md", "abc", 3)]
        };

        // Read-only SkillTargetInstance
        await FluentActions.Invoking(() => sync.InstallSkillAsync(dummySkill, readOnlyTarget))
            .Should().ThrowAsync<InvalidOperationException>();

        // Path traversal / dot IDs
        var writableTarget = readOnlyTarget with { TargetId = "global:codex", IsReadOnly = false };
        await FluentActions.Invoking(() => sync.UninstallSkillAsync("../escape", writableTarget))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.UninstallSkillAsync(".system", writableTarget))
            .Should().ThrowAsync<InvalidOperationException>();

        // Copilot .bundled-version inside writable ~/.copilot/skills
        var copilotTarget = new SkillTargetInstance
        {
            TargetId = "global:copilot",
            AgentTarget = SkillAgentTarget.GitHubCopilot,
            DisplayName = "Copilot",
            RootPath = Path.Combine(_fakeProfileDir, ".copilot", "skills"),
            IsGlobal = true,
            IsReadOnly = false
        };
        await FluentActions.Invoking(() => sync.UninstallSkillAsync("docx", copilotTarget))
            .Should().ThrowAsync<InvalidOperationException>();

        // Direct VerifySafetyPath checks across all built-in/plugin roots even if IsReadOnly=false is spoofed
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(codexSystem, "imagegen", userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(cursorBuiltIn, "cursor-helper", userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(agyBuiltIn, "agy-core", userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(agyPlugins, "android-cli", userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(claudePlugins, "claude-plug", userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public async Task ScanAsync_DynamicClassification_AndUpdateAllSkipsModifiedLocallyAndCustom()
    {
        const string skillUpToDateContent = "---\nname: skill-uptodate\ndescription: Up to date\n---\nV1";
        const string skillUpdateReadyV1 = "---\nname: skill-update\ndescription: Old\n---\nV1";
        const string skillUpdateReadyV2 = "---\nname: skill-update\ndescription: New\n---\nV2";
        const string skillModifiedBaseline = "---\nname: skill-modified\ndescription: Base\n---\nV1";
        const string skillModifiedLocalEdit = "---\nname: skill-modified\ndescription: Local Edit\n---\nEdited locally";

        string shaUpToDate = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillUpToDateContent));
        string shaUpdateV1 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillUpdateReadyV1));
        string shaUpdateV2 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillUpdateReadyV2));
        string shaModifiedBase = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillModifiedBaseline));

        string treeJson = $$"""
            {
              "sha": "tree-latest",
              "truncated": false,
              "tree": [
                { "path": "skills/skill-uptodate/SKILL.md", "type": "blob", "sha": "{{shaUpToDate}}", "size": 10 },
                { "path": "skills/skill-update/SKILL.md", "type": "blob", "sha": "{{shaUpdateV2}}", "size": 10 },
                { "path": "skills/skill-modified/SKILL.md", "type": "blob", "sha": "{{shaUpdateV2}}", "size": 10 }
              ]
            }
            """;

        var handler = new RouteMapHttpHandler(uri =>
        {
            if (uri.Host == "api.github.com")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
                };
            }

            if (uri.AbsolutePath.Contains("skill-update/SKILL.md", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(skillUpdateReadyV2, Encoding.UTF8, "text/plain")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);
        var sync = new SkillsSyncService(scanner, registry, _fakeProfileDir);

        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        string wsTargetId = $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills";

        // 1. UpToDate (CRLF on disk vs LF upstream SHA!)
        string dirUpToDate = Path.Combine(wsSkills, "skill-uptodate");
        Directory.CreateDirectory(dirUpToDate);
        File.WriteAllText(Path.Combine(dirUpToDate, "SKILL.md"), skillUpToDateContent.Replace("\n", "\r\n", StringComparison.Ordinal));
        WriteAurequoMeta(dirUpToDate, "skill-uptodate", "microsoft/winappCli", "skills/skill-uptodate", shaUpToDate);

        // 2. UpdateAvailable (local matches .aurequo-skill.json V1, upstream has V2)
        string dirUpdate = Path.Combine(wsSkills, "skill-update");
        Directory.CreateDirectory(dirUpdate);
        File.WriteAllText(Path.Combine(dirUpdate, "SKILL.md"), skillUpdateReadyV1);
        WriteAurequoMeta(dirUpdate, "skill-update", "microsoft/winappCli", "skills/skill-update", shaUpdateV1);

        // 3. ModifiedLocally (local differs from .aurequo-skill.json baseline)
        string dirModified = Path.Combine(wsSkills, "skill-modified");
        Directory.CreateDirectory(dirModified);
        File.WriteAllText(Path.Combine(dirModified, "SKILL.md"), skillModifiedLocalEdit);
        WriteAurequoMeta(dirModified, "skill-modified", "microsoft/winappCli", "skills/skill-modified", shaModifiedBase);

        // 4. Custom skill without Aurequo provenance is local and is never matched by name or lockfile.
        string dirCustom = Path.Combine(wsSkills, "my-custom");
        Directory.CreateDirectory(dirCustom);
        File.WriteAllText(Path.Combine(dirCustom, "SKILL.md"), "---\nname: my-custom\ndescription: Custom\n---\n");

        // 7. MissingSource (.aurequo-skill.json points to removed skill in cleanly fetched repo)
        string dirMissing = Path.Combine(wsSkills, "skill-removed");
        Directory.CreateDirectory(dirMissing);
        File.WriteAllText(Path.Combine(dirMissing, "SKILL.md"), skillUpToDateContent);
        WriteAurequoMeta(dirMissing, "skill-removed", "microsoft/winappCli", "skills/skill-removed", shaUpToDate);

        var settings = CreateIsolatedSettings();
        var scan = await scanner.ScanAsync(settings, forceRefresh: true);

        scan.Skills.First(s => s.Id == "skill-uptodate").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpToDate);
        scan.Skills.First(s => s.Id == "skill-update").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpdateAvailable);
        scan.Skills.First(s => s.Id == "skill-modified").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.ModifiedLocally);
        scan.Skills.First(s => s.Id == "my-custom").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.ProjectCustomProtected);
        scan.Skills.First(s => s.Id == "skill-removed").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.MissingSource);

        // Only the installed metadata-backed skill is eligible for update.
        scan.UpdateAvailableCount.Should().Be(1);

        // UpdateAll updates the selected install and leaves locally modified/custom skills untouched.
        int updated = await sync.UpdateAllAsync(settings);
        updated.Should().Be(1);

        File.ReadAllText(Path.Combine(dirUpdate, "SKILL.md")).Should().Be(skillUpdateReadyV2);
        File.ReadAllText(Path.Combine(dirModified, "SKILL.md")).Should().Be(skillModifiedLocalEdit);
    }

    [TestMethod]
    public async Task Sync_InstallAndAtomicUpdate_WritesAurequoSkillJson_AndPreservesExistingOnFailure()
    {
        const string v1 = "---\nname: atomic-skill\ndescription: V1\n---\nV1";
        const string v2 = "---\nname: atomic-skill\ndescription: V2\n---\nV2";
        string shaV1 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(v1));
        string shaV2 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(v2));

        bool failNextDownload = false;

        var handler = new RouteMapHttpHandler(uri =>
        {
            if (uri.Host == "raw.githubusercontent.com")
            {
                if (failNextDownload)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("corrupted payload", Encoding.UTF8, "text/plain")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(v1, Encoding.UTF8, "text/plain")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);
        var sync = new SkillsSyncService(scanner, registry, _fakeProfileDir);

        var target = new SkillTargetInstance
        {
            TargetId = $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills",
            AgentTarget = SkillAgentTarget.Workspace,
            DisplayName = "TestWorkspace (.agents/skills)",
            RootPath = Path.Combine(_workspaceDir, ".agents", "skills"),
            IsGlobal = false,
            IsReadOnly = false,
            WorkspacePath = _workspaceDir,
            RelativeSubpath = ".agents/skills"
        };

        var skillV1 = new SkillItem
        {
            Id = "atomic-skill",
            Name = "atomic-skill",
            Description = "V1",
            Group = "WinUI",
            SourceRepo = "microsoft/winappCli",
            RelativeSourcePath = "skills/atomic-skill",
            Branch = "main",
            UpstreamTreeSha = "tree-1",
            UpstreamSkillMdBlobSha = shaV1,
            UpstreamFiles = [new UpstreamSkillFile("SKILL.md", shaV1, v1.Length)]
        };

        // 1. Fresh install writes files + .aurequo-skill.json, leaving no staging dir behind
        (await sync.InstallSkillAsync(skillV1, target)).Should().BeTrue();
        string installedDir = Path.Combine(target.RootPath, "atomic-skill");
        File.ReadAllText(Path.Combine(installedDir, "SKILL.md")).Should().Be(v1);
        File.Exists(Path.Combine(installedDir, ".aurequo-skill.json")).Should().BeTrue();
        Directory.GetDirectories(target.RootPath, ".aurequo-staging-*").Should().BeEmpty();

        var meta = JsonSerializer.Deserialize<AurequoSkillMetadata>(
            File.ReadAllText(Path.Combine(installedDir, ".aurequo-skill.json")));
        meta!.SourceRepo.Should().Be("microsoft/winappCli");
        meta.FileBlobShas["SKILL.md"].Should().Be(shaV1);

        // 2. Failed update (SHA mismatch in staging) MUST throw and keep V1 completely intact
        failNextDownload = true;
        var skillV2 = skillV1 with
        {
            UpstreamSkillMdBlobSha = shaV2,
            UpstreamFiles = [new UpstreamSkillFile("SKILL.md", shaV2, v2.Length)]
        };

        await FluentActions.Invoking(() => sync.UpdateSkillAsync(skillV2, target))
            .Should().ThrowAsync<InvalidDataException>();

        File.ReadAllText(Path.Combine(installedDir, "SKILL.md")).Should().Be(v1);
        Directory.GetDirectories(target.RootPath, ".aurequo-staging-*").Should().BeEmpty();
        Directory.GetDirectories(target.RootPath, ".aurequo-backup-*").Should().BeEmpty();
    }

    [TestMethod]
    public async Task ISkillsScannerService_ScanAsyncOverloads_1Arg_2Arg_3Arg_AllCompileAndExecute()
    {
        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills", "overload-skill");
        Directory.CreateDirectory(wsSkills);
        File.WriteAllText(Path.Combine(wsSkills, "SKILL.md"), "---\nname: overload-skill\ndescription: Test\n---\nBody");

        ISkillsScannerService scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);
        var settings = CreateIsolatedSettings();
        using var cts = new CancellationTokenSource();

        var oneArg = await scanner.ScanAsync(settings);
        var twoArg = await scanner.ScanAsync(settings, cts.Token);
        var threeArg = await scanner.ScanAsync(settings, true, cts.Token);

        oneArg.Skills.Should().ContainSingle(s => s.Id == "overload-skill");
        twoArg.Skills.Should().ContainSingle(s => s.Id == "overload-skill");
        threeArg.Skills.Should().ContainSingle(s => s.Id == "overload-skill");
    }

    [TestMethod]
    public async Task SkillSafetyGuard_NestedBundledVersionParent_DetectsBuiltInAndBlocksInstallAndUninstall()
    {
        string bundledPack = Path.Combine(_fakeProfileDir, ".copilot", "skills", "bundled-pack");
        string childSkill = Path.Combine(bundledPack, "child-skill");
        Directory.CreateDirectory(childSkill);
        File.WriteAllText(Path.Combine(bundledPack, ".bundled-version"), "1.2.3");
        File.WriteAllText(Path.Combine(childSkill, "SKILL.md"), "---\nname: child-skill\ndescription: Nested bundled\n---\n");

        SkillSafetyGuard.IsBuiltInSkillDirectory(childSkill, _fakeProfileDir).Should().BeTrue();

        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(
                bundledPack,
                "child-skill",
                childSkill,
                targetIsReadOnly: false,
                userProfileOverride: _fakeProfileDir))
            .Should().Throw<InvalidOperationException>();

        var scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);
        var sync = new SkillsSyncService(scanner, registry: null, userProfileOverride: _fakeProfileDir);

        var scanVisible = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: true), CancellationToken.None);
        var childItem = scanVisible.Skills.Single(s => s.Id == "child-skill");
        childItem.IsBuiltIn.Should().BeTrue();
        childItem.GetStatus("global:copilot").Should().Be(SkillUpdateStatus.BuiltInReadOnly);

        var spoofedWritablePackTarget = new SkillTargetInstance
        {
            TargetId = "global:copilot-pack",
            AgentTarget = SkillAgentTarget.GitHubCopilot,
            DisplayName = "Copilot Pack",
            RootPath = bundledPack,
            IsGlobal = true,
            IsReadOnly = false
        };

        await FluentActions.Invoking(() => sync.UninstallSkillAsync("child-skill", spoofedWritablePackTarget))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.InstallSkillAsync(childItem, spoofedWritablePackTarget))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [TestMethod]
    public async Task ScanAsync_LockFileWithoutAurequoMetadata_RemainsLocalAndDoesNotCallSource()
    {
        const string skillMd = "---\nname: lock-url-skill\ndescription: Lock URL\n---\nV1";
        int requestCount = 0;
        var handler = new RouteMapHttpHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);

        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        string skillDir = Path.Combine(wsSkills, "lock-url-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), skillMd);
        File.WriteAllText(Path.Combine(_workspaceDir, "skills-lock.json"), """
            {
              "version": 1,
              "skills": {
                "lock-url-skill": {
                  "source": "https://github.com/ownerC/repoC.git",
                  "skillPath": "skills/lock-url-skill/SKILL.md"
                }
              }
            }
            """);

        var settings = CreateIsolatedSettings();
        var scan = await scanner.ScanAsync(settings, forceRefresh: true, CancellationToken.None);

        var localSkill = scan.Skills.Single(s => s.Id == "lock-url-skill");
        localSkill.SourceRepo.Should().Be("Local Agent");
        localSkill.IsProjectCustom.Should().BeTrue();
        string wsTargetId = $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills";
        localSkill.GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.ProjectCustomProtected);
        scan.UpdateAvailableCount.Should().Be(0);
        requestCount.Should().Be(0);
    }

    [TestMethod]
    public void ResolveTargetInstances_InvalidPreferredSkillFolderTraversal_FallsBackSafelyInsideWorkspace()
    {
        var scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);

        var settings = new AppSettings
        {
            WorkspaceFolders =
            [
                new WorkspaceFolderEntry
                {
                    Path = _workspaceDir,
                    DisplayName = "TraversalTest",
                    IsEnabled = true,
                    PreferredSkillFolder = "../../outside"
                },
                new WorkspaceFolderEntry
                {
                    Path = _workspaceDir,
                    DisplayName = "RootedTest",
                    IsEnabled = true,
                    PreferredSkillFolder = Path.Combine(Path.GetPathRoot(_workspaceDir)!, "outside")
                }
            ],
        };

        var targets = scanner.ResolveTargetInstances(settings);
        var wsTargets = targets.Where(t => !t.IsGlobal).ToList();

        wsTargets.Should().ContainSingle();
        wsTargets[0].RelativeSubpath.Should().Be(".agents/skills");
        wsTargets[0].RootPath.Should().Be(SkillSafetyGuard.NormalizePath(Path.Combine(_workspaceDir, ".agents", "skills")));
    }

    [TestMethod]
    public async Task ScanAsync_ClaudePluginsDepth5CacheLayout_DiscoversAndProtectsAsBuiltInReadOnly()
    {
        string claudeDepth5Skill = Path.Combine(
            _fakeProfileDir,
            ".claude",
            "plugins",
            "cache",
            "official-mkt",
            "my-plugin",
            "1.0.0",
            "skills",
            "deep-claude-skill");
        Directory.CreateDirectory(claudeDepth5Skill);
        File.WriteAllText(Path.Combine(claudeDepth5Skill, "SKILL.md"), "---\nname: deep-claude-skill\ndescription: Depth 5 plugin\n---\n");

        var scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);

        var hidden = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: false), CancellationToken.None);
        hidden.Skills.Should().NotContain(s => s.Id == "deep-claude-skill");

        var visible = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: true), CancellationToken.None);
        var item = visible.Skills.Single(s => s.Id == "deep-claude-skill");
        item.IsBuiltIn.Should().BeTrue();
        item.GetStatus("readonly:claude-plugins").Should().Be(SkillUpdateStatus.BuiltInReadOnly);
    }

    [TestMethod]
    public async Task SkillSafetyGuard_BundledVersionBoundary_DoesNotLockWorkspaceOrUserCopilotSkills()
    {
        // 1. Stray .bundled-version above both userProfile and workspace must NOT lock workspace skills
        File.WriteAllText(Path.Combine(_tempDir, ".bundled-version"), "stray-root");
        string wsSkillsRoot = Path.Combine(_workspaceDir, ".agents", "skills");
        string wsSkillDir = Path.Combine(wsSkillsRoot, "my-skill");
        Directory.CreateDirectory(wsSkillDir);
        File.WriteAllText(Path.Combine(wsSkillDir, "SKILL.md"), "---\nname: my-skill\ndescription: Workspace\n---\n");

        SkillSafetyGuard.IsBuiltInSkillDirectory(wsSkillDir, _fakeProfileDir).Should().BeFalse();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(
                wsSkillsRoot,
                "my-skill",
                wsSkillDir,
                targetIsReadOnly: false,
                userProfileOverride: _fakeProfileDir))
            .Should().NotThrow();

        // 2. Stray .bundled-version inside <profile>\Projects must NOT lock <profile>\Projects\repo\.agents\skills\my-skill
        string projectsDir = Path.Combine(_fakeProfileDir, "Projects");
        string profileRepoSkillDir = Path.Combine(projectsDir, "repo", ".agents", "skills", "my-skill");
        Directory.CreateDirectory(profileRepoSkillDir);
        File.WriteAllText(Path.Combine(projectsDir, ".bundled-version"), "stray-projects");
        File.WriteAllText(Path.Combine(profileRepoSkillDir, "SKILL.md"), "---\nname: my-skill\ndescription: Repo\n---\n");

        SkillSafetyGuard.IsBuiltInSkillDirectory(profileRepoSkillDir, _fakeProfileDir).Should().BeFalse();

        // 3. Direct and nested .copilot\skills bundled packs MUST still be detected as built-in
        string copilotSkillsRoot = Path.Combine(_fakeProfileDir, ".copilot", "skills");
        string directBundledDir = Path.Combine(copilotSkillsRoot, "direct-bundled");
        Directory.CreateDirectory(directBundledDir);
        File.WriteAllText(Path.Combine(directBundledDir, ".bundled-version"), "1.0.0");
        SkillSafetyGuard.IsBuiltInSkillDirectory(directBundledDir, _fakeProfileDir).Should().BeTrue();

        string packChildDir = Path.Combine(copilotSkillsRoot, "pack", "child");
        Directory.CreateDirectory(packChildDir);
        File.WriteAllText(Path.Combine(copilotSkillsRoot, "pack", ".bundled-version"), "1.0.0");
        SkillSafetyGuard.IsBuiltInSkillDirectory(packChildDir, _fakeProfileDir).Should().BeTrue();

        // 4. Stray .bundled-version at .copilot or .copilot\skills root must NOT lock user-installed Copilot skills
        File.WriteAllText(Path.Combine(_fakeProfileDir, ".copilot", ".bundled-version"), "stray-copilot");
        File.WriteAllText(Path.Combine(copilotSkillsRoot, ".bundled-version"), "stray-copilot-skills");
        string copilotUserSkillDir = Path.Combine(copilotSkillsRoot, "user-skill");
        Directory.CreateDirectory(copilotUserSkillDir);
        File.WriteAllText(Path.Combine(copilotUserSkillDir, "SKILL.md"), "---\nname: user-skill\ndescription: User Copilot\n---\n");

        SkillSafetyGuard.IsBuiltInSkillDirectory(copilotUserSkillDir, _fakeProfileDir).Should().BeFalse();
        FluentActions.Invoking(() => SkillSafetyGuard.VerifySafetyPath(
                copilotSkillsRoot,
                "user-skill",
                copilotUserSkillDir,
                targetIsReadOnly: false,
                userProfileOverride: _fakeProfileDir))
            .Should().NotThrow();

        // Verify scanner does not misclassify or hide workspace/user-copilot skills under stray markers
        var scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);
        var scan = await scanner.ScanAsync(CreateIsolatedSettings(showBuiltIn: false), CancellationToken.None);

        var wsItem = scan.Skills.Single(s => s.Id == "my-skill");
        wsItem.IsBuiltIn.Should().BeFalse();
        wsItem.GetStatus($"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills")
            .Should().Be(SkillUpdateStatus.ProjectCustomProtected);

        var copilotUserItem = scan.Skills.Single(s => s.Id == "user-skill");
        copilotUserItem.IsBuiltIn.Should().BeFalse();
        copilotUserItem.GetStatus("global:copilot").Should().Be(SkillUpdateStatus.ProjectCustomProtected);
    }

    [TestMethod]
    public void SkillSafetyGuard_NormalizePath_PreservesDriveRootSeparator_AndTrimsSubdirTrailingSeparator()
    {
        SkillSafetyGuard.NormalizePath(@"C:\").Should().Be(@"C:\");
        SkillSafetyGuard.NormalizePath(@"C:\Users\alice\").Should().Be(@"C:\Users\alice");
    }

    [TestMethod]
    public void ResolveTargetInstances_PreferredSkillFolderWithNullChar_FallsBackSafelyToDefault()
    {
        var scanner = new SkillsScannerService(
            new GitHubSkillsRegistryService(cachePath: _cachePath, patProvider: () => null),
            _fakeProfileDir);

        var settings = new AppSettings
        {
            WorkspaceFolders =
            [
                new WorkspaceFolderEntry
                {
                    Path = _workspaceDir,
                    DisplayName = "NullCharTest",
                    IsEnabled = true,
                    PreferredSkillFolder = "bad\0path"
                }
            ],
        };

        var targets = scanner.ResolveTargetInstances(settings);
        var wsTargets = targets.Where(t => !t.IsGlobal).ToList();

        wsTargets.Should().ContainSingle();
        wsTargets[0].RelativeSubpath.Should().Be(".agents/skills");
        wsTargets[0].RootPath.Should().Be(SkillSafetyGuard.NormalizePath(Path.Combine(_workspaceDir, ".agents", "skills")));
    }

    [TestMethod]
    [DataRow("https://github.com/owner/repo/tree/..")]
    [DataRow("https://github.com/owner/repo/tree/%2e%2e")]
    [DataRow("https://github.com/owner/repo/tree/.")]
    [DataRow("https://github.com/owner/repo/tree/%2e")]
    [DataRow("https://github.com/owner/repo/tree/main/..")]
    [DataRow("https://github.com/owner/repo/tree/main/%2e%2e")]
    [DataRow("github.com/owner/repo/tree/%2e%2e")]
    [DataRow("https://github.com/owner/repo/tree/main%5c..")]
    [DataRow("https://github.com/owner/repo/tree/main%5C..")]
    [DataRow("https://github.com/owner/repo/tree/%5c..")]
    [DataRow("https://github.com/owner/repo/tree/%252e%252e")]
    [DataRow("https://github.com/owner/repo/tree/%252e")]
    [DataRow("https://github.com/owner/repo/tree/main/%252e%252e")]
    [DataRow("https://github.com/owner/repo/tree/main/..%2f..")]
    [DataRow("https://github.com/owner/repo/tree/%2e%2e%2fmain")]
    [DataRow("https://github.com/owner/repo/tree/main%2f..")]
    [DataRow("https://github.com/owner/repo/tree/main%5cfeature")]
    [DataRow("https://github.com/owner/repo/tree/main/sub%5cdir")]
    public void TryParseGitHubSource_RejectsDotAndEncodedDotPathSegments(string input)
    {
        bool ok = SkillSourceRepo.TryParseGitHubSource(input, out string ownerRepo, out string? branch, out string? subpath);

        ok.Should().BeFalse();
        ownerRepo.Should().BeEmpty();
        branch.Should().BeNull();
        subpath.Should().BeNull();
    }

    [TestMethod]
    [DataRow("https://github.com/owner/repo/tree/v1.2.0", "owner/repo", "v1.2.0", null)]
    [DataRow("https://github.com/microsoft/win.dev-skills", "microsoft/win.dev-skills", null, null)]
    [DataRow("https://github.com/org.name/repo.name.git", "org.name/repo.name", null, null)]
    [DataRow("https://github.com/owner/repo/tree/feature.v2/sub.dir/skills", "owner/repo", "feature.v2", "sub.dir/skills")]
    public void TryParseGitHubSource_AcceptsValidDottedNamesAndBranches(
        string input,
        string expectedOwnerRepo,
        string? expectedBranch,
        string? expectedSubpath)
    {
        bool ok = SkillSourceRepo.TryParseGitHubSource(input, out string ownerRepo, out string? branch, out string? subpath);

        ok.Should().BeTrue();
        ownerRepo.Should().Be(expectedOwnerRepo);
        branch.Should().Be(expectedBranch);
        subpath.Should().Be(expectedSubpath);
    }

    [TestMethod]
    public void SkillSourceRepo_FromUserInput_TreeUrlWithNullBranchOverride_PreservesParsedBranchAndSubpath()
    {
        var parsed = SkillSourceRepo.FromUserInput(
            "https://github.com/microsoft/winappCli/tree/feature-v2/plugins/winui",
            branchOverride: null,
            subpathOverride: null);

        parsed.Should().NotBeNull();
        parsed!.OwnerRepo.Should().Be("microsoft/winappCli");
        parsed.Branch.Should().Be("feature-v2");
        parsed.SkillsSubpath.Should().Be("plugins/winui");
    }

    [TestMethod]
    public async Task ScanAsync_MultiBranchSameOwnerRepo_PreservesBothBranchItemsAndDistinctCatalogKeys()
    {
        const string mainSkill = "---\nname: main-skill\ndescription: Main\n---\nMain";
        const string devSkill = "---\nname: dev-skill\ndescription: Dev\n---\nDev";
        string mainSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(mainSkill));
        string devSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(devSkill));
        var requestsByBranch = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var handler = new RouteMapHttpHandler(uri =>
        {
            string branch = uri.AbsolutePath.EndsWith("/dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "main";
            requestsByBranch[branch] = requestsByBranch.GetValueOrDefault(branch) + 1;
            string skillId = branch == "dev" ? "dev-skill" : "main-skill";
            string sha = branch == "dev" ? devSha : mainSha;
            string treeJson = $$"""
                {
                  "sha": "tree-sha",
                  "truncated": false,
                  "tree": [
                    { "path": "skills/{{skillId}}/SKILL.md", "type": "blob", "sha": "{{sha}}", "size": 10 }
                  ]
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);

        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        string installedMainDir = Path.Combine(wsSkills, "main-skill");
        string installedDevDir = Path.Combine(wsSkills, "dev-skill");
        Directory.CreateDirectory(installedMainDir);
        Directory.CreateDirectory(installedDevDir);
        File.WriteAllText(Path.Combine(installedMainDir, "SKILL.md"), mainSkill);
        File.WriteAllText(Path.Combine(installedDevDir, "SKILL.md"), devSkill);
        WriteAurequoMeta(installedMainDir, "main-skill", "owner/repo", "skills/main-skill", mainSha, branch: "main");
        WriteAurequoMeta(installedDevDir, "dev-skill", "owner/repo", "skills/dev-skill", devSha, branch: "dev");

        var settings = CreateIsolatedSettings();

        var scan = await scanner.ScanAsync(settings, forceRefresh: true, CancellationToken.None);

        scan.Skills.Should().HaveCount(2);
        scan.Skills.Select(s => s.Branch).Should().BeEquivalentTo(["main", "dev"]);
        scan.Skills.Select(s => s.CatalogKey).Distinct(StringComparer.OrdinalIgnoreCase).Should().HaveCount(2);
        requestsByBranch.Should().ContainKey("main").And.ContainKey("dev");
        requestsByBranch["main"].Should().Be(1);
        requestsByBranch["dev"].Should().Be(1);

        string wsTargetId = $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills";
        scan.Skills.Single(s => s.Branch == "main").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpToDate);
        scan.Skills.Single(s => s.Branch == "dev").GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpToDate);
    }

    [TestMethod]
    public async Task ScanAsync_OnlyReturnsInstalledSkills_AndQueriesMetadataSourcesOnce()
    {
        const string trackedSkillMd = "---\nname: tracked-skill\ndescription: Tracked\n---\nTracked";
        const string notInstalledSkillMd = "---\nname: not-installed\ndescription: Catalog only\n---\nNot installed";
        string trackedSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(trackedSkillMd));
        string notInstalledSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(notInstalledSkillMd));
        int requestCount = 0;

        string treeJson = $$"""
            {
              "sha": "tree-installed-only",
              "truncated": false,
              "tree": [
                { "path": "skills/tracked-skill/SKILL.md", "type": "blob", "sha": "{{trackedSha}}", "size": 10 },
                { "path": "skills/not-installed/SKILL.md", "type": "blob", "sha": "{{notInstalledSha}}", "size": 10 }
              ]
            }
            """;

        var handler = new RouteMapHttpHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);

        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        string trackedDir = Path.Combine(wsSkills, "tracked-skill");
        string customDir = Path.Combine(wsSkills, "local-custom");
        Directory.CreateDirectory(trackedDir);
        Directory.CreateDirectory(customDir);
        File.WriteAllText(Path.Combine(trackedDir, "SKILL.md"), trackedSkillMd);
        File.WriteAllText(Path.Combine(customDir, "SKILL.md"), "---\nname: local-custom\ndescription: Custom\n---\n");
        WriteAurequoMeta(trackedDir, "tracked-skill", "acme/my-skill", "skills/tracked-skill", trackedSha);

        var scan = await scanner.ScanAsync(CreateIsolatedSettings(), forceRefresh: true, CancellationToken.None);

        scan.Skills.Select(skill => skill.Id).Should().BeEquivalentTo(["tracked-skill", "local-custom"]);
        scan.Skills.Should().NotContain(skill => skill.Id == "not-installed");
        scan.Skills.Single(skill => skill.Id == "tracked-skill").GetStatus(
            $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills").Should().Be(SkillUpdateStatus.UpToDate);
        scan.Skills.Single(skill => skill.Id == "local-custom").IsProjectCustom.Should().BeTrue();
        requestCount.Should().Be(1);
    }

    [TestMethod]
    public async Task ScanAsync_MissingSourceRequiresSuccessfulTreeCheck()
    {
        const string installedSkillMd = "---\nname: removed-skill\ndescription: Installed\n---\nV1";
        const string anotherSkillMd = "---\nname: another-skill\ndescription: Still upstream\n---\nV1";
        string installedSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(installedSkillMd));
        string anotherSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(anotherSkillMd));

        string treeJson = $$"""
            {
              "sha": "tree-removed",
              "truncated": false,
              "tree": [
                { "path": "skills/another-skill/SKILL.md", "type": "blob", "sha": "{{anotherSha}}", "size": 10 }
              ]
            }
            """;

        string wsSkills = Path.Combine(_workspaceDir, ".agents", "skills");
        string installedDir = Path.Combine(wsSkills, "removed-skill");
        Directory.CreateDirectory(installedDir);
        File.WriteAllText(Path.Combine(installedDir, "SKILL.md"), installedSkillMd);
        WriteAurequoMeta(installedDir, "removed-skill", "acme/my-skill", "skills/removed-skill", installedSha);

        var settings = CreateIsolatedSettings();
        var cleanHandler = new RouteMapHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
        });
        string wsTargetId = $"workspace:{SkillSafetyGuard.NormalizePath(_workspaceDir)}|.agents/skills";
        using (var cleanHttp = new HttpClient(cleanHandler))
        using (var cleanRegistry = new GitHubSkillsRegistryService(cleanHttp, _cachePath, patProvider: () => null))
        {
            var cleanScanner = new SkillsScannerService(cleanRegistry, _fakeProfileDir);
            var cleanScan = await cleanScanner.ScanAsync(settings, forceRefresh: true, CancellationToken.None);
            cleanScan.Skills.Should().ContainSingle(skill => skill.Id == "removed-skill");
            cleanScan.Skills.Single().GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.MissingSource);
            cleanScan.MissingSourceCount.Should().Be(1);
        }

        var rateLimitHandler = new RouteMapHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        using var rateLimitHttp = new HttpClient(rateLimitHandler);
        using var rateLimitRegistry = new GitHubSkillsRegistryService(
            rateLimitHttp,
            Path.Combine(_tempDir, "rate-limited-cache.json"),
            patProvider: () => null);
        var rateLimitScanner = new SkillsScannerService(rateLimitRegistry, _fakeProfileDir);
        var rateLimitedScan = await rateLimitScanner.ScanAsync(settings, forceRefresh: true, CancellationToken.None);
        rateLimitedScan.Skills.Single().GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpToDate);
        rateLimitedScan.MissingSourceCount.Should().Be(0);
        rateLimitedScan.Warnings.Should().NotBeEmpty();

        var truncatedHandler = new RouteMapHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"sha\":\"partial\",\"truncated\":true,\"tree\":[]}", Encoding.UTF8, "application/json")
        });
        using var truncatedHttp = new HttpClient(truncatedHandler);
        using var truncatedRegistry = new GitHubSkillsRegistryService(
            truncatedHttp,
            Path.Combine(_tempDir, "truncated-cache.json"),
            patProvider: () => null);
        var truncatedScanner = new SkillsScannerService(truncatedRegistry, _fakeProfileDir);
        var truncatedScan = await truncatedScanner.ScanAsync(settings, forceRefresh: true, CancellationToken.None);
        truncatedScan.Skills.Single().GetStatus(wsTargetId).Should().Be(SkillUpdateStatus.UpToDate);
        truncatedScan.MissingSourceCount.Should().Be(0);
        truncatedScan.Warnings.Should().NotBeEmpty();
    }

    [TestMethod]
    public async Task ScanAsync_MergesLocalUnlinkedCopyIntoMatchingUpstreamTrackedSkill_WithoutDuplicateRows()
    {
        const string skillId = "shared-skill";
        const string content = "---\nname: shared-skill\ndescription: Shared fixture\n---\nBody\n";
        string sha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(content));

        // Copy 1 on Antigravity has .aurequo-skill.json provenance
        string agySkillDir = Path.Combine(_fakeProfileDir, ".gemini", "config", "skills", skillId);
        Directory.CreateDirectory(agySkillDir);
        File.WriteAllText(Path.Combine(agySkillDir, "SKILL.md"), content);
        WriteAurequoMeta(agySkillDir, skillId, "owner/repo", $"skills/{skillId}", sha);

        // Copy 2 on Codex has no .aurequo-skill.json (local copy of the exact same skill ID)
        string codexSkillDir = Path.Combine(_fakeProfileDir, ".codex", "skills", skillId);
        Directory.CreateDirectory(codexSkillDir);
        File.WriteAllText(Path.Combine(codexSkillDir, "SKILL.md"), content);

        var handler = new RouteMapHttpHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("/git/trees/", StringComparison.Ordinal))
            {
                string treeJson = JsonSerializer.Serialize(new
                {
                    sha = "tree-1",
                    truncated = false,
                    tree = new[]
                    {
                        new { path = $"skills/{skillId}/SKILL.md", mode = "100644", type = "blob", sha, url = "" }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(http, _cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, _fakeProfileDir);
        var result = await scanner.ScanAsync(CreateIsolatedSettings(), forceRefresh: true, CancellationToken.None);

        result.Skills.Where(s => s.Id == skillId).Should().ContainSingle();
        SkillItem merged = result.Skills.Single(s => s.Id == skillId);
        merged.InstalledPaths.Should().ContainKey("global:antigravity");
        merged.InstalledPaths.Should().ContainKey("global:codex");
    }

    private static void WriteAurequoMeta(
        string dir,
        string skillId,
        string sourceRepo,
        string relPath,
        string skillMdSha,
        string branch = "main",
        string? sourceUrl = null,
        SkillSourceHost sourceHost = SkillSourceHost.GitHub,
        string? pluginName = null)
    {
        var meta = new AurequoSkillMetadata
        {
            SchemaVersion = 1,
            SkillId = skillId,
            SourceHost = sourceHost,
            SourceUrl = sourceUrl,
            PluginName = pluginName,
            SourceRepo = sourceRepo,
            Branch = branch,
            RelativePath = relPath,
            UpstreamTreeSha = "tree-v1",
            SkillMdBlobSha = skillMdSha,
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SKILL.md"] = skillMdSha
            },
            InstalledAtUtc = DateTimeOffset.UtcNow
        };
        File.WriteAllText(Path.Combine(dir, ".aurequo-skill.json"), JsonSerializer.Serialize(meta));
    }
}

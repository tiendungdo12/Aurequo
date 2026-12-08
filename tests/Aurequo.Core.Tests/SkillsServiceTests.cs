using System;
using System.IO;
using System.Threading.Tasks;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Tests;

[TestClass]
public class SkillsServiceTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AurequoSkillsTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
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

    [TestMethod]
    public void ParseSkillMetadata_WithYamlFrontmatter_ExtractsNameAndDescription()
    {
        string skillDir = Path.Combine(_tempDir, "test-skill");
        Directory.CreateDirectory(skillDir);
        string skillMd = """
            ---
            name: winui-test
            description: "Test description for WinUI skill"
            ---

            # Instructions
            Body content here.
            """;
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), skillMd);

        var (name, desc) = SkillsScannerService.ParseSkillMetadata(skillDir, "test-skill");

        Assert.AreEqual("winui-test", name);
        Assert.AreEqual("Test description for WinUI skill", desc);
    }

    [TestMethod]
    public void ParseSkillMetadata_WithoutFrontmatter_ExtractsFallback()
    {
        string skillDir = Path.Combine(_tempDir, "plain-skill");
        Directory.CreateDirectory(skillDir);
        string skillMd = """
            # Plain Skill
            This is a summary of the plain skill without frontmatter.
            """;
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), skillMd);

        var (name, desc) = SkillsScannerService.ParseSkillMetadata(skillDir, "plain-skill");

        Assert.AreEqual("plain-skill", name);
        Assert.IsTrue(desc.Contains("plain skill without frontmatter"));
    }

    [TestMethod]
    public void ComputeDirectoryHash_SameContent_ReturnsSameHash()
    {
        string dir1 = Path.Combine(_tempDir, "dir1");
        string dir2 = Path.Combine(_tempDir, "dir2");
        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);

        File.WriteAllText(Path.Combine(dir1, "a.txt"), "hello world");
        File.WriteAllText(Path.Combine(dir2, "a.txt"), "hello world");

        string hash1 = SkillsScannerService.ComputeDirectoryHash(dir1);
        string hash2 = SkillsScannerService.ComputeDirectoryHash(dir2);

        Assert.IsFalse(string.IsNullOrEmpty(hash1));
        Assert.AreEqual(hash1, hash2);

        // Modifying one file changes hash
        File.WriteAllText(Path.Combine(dir2, "a.txt"), "hello modified world");
        string hash3 = SkillsScannerService.ComputeDirectoryHash(dir2);
        Assert.AreNotEqual(hash1, hash3);
    }

    [TestMethod]
    public async Task SkillsScanner_DetectsStatusCorrectly()
    {
        string fakeProfile = Path.Combine(_tempDir, "Profile");
        string workspaceDir = Path.Combine(_tempDir, "Workspace");
        string cachePath = Path.Combine(_tempDir, "cache.json");
        Directory.CreateDirectory(fakeProfile);

        string wsSkills = Path.Combine(workspaceDir, ".agents", "skills");
        Directory.CreateDirectory(wsSkills);

        // Install winui-code-review into workspace with .aurequo-skill.json pointing to an older SHA
        const string oldSkillMd = "---\nname: winui-code-review\ndescription: Old version\n---\nOld Body";
        const string newSkillMd = "---\nname: winui-code-review\ndescription: Code review skill\n---\nBody";
        string oldSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(System.Text.Encoding.UTF8.GetBytes(oldSkillMd));
        string newSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(System.Text.Encoding.UTF8.GetBytes(newSkillMd));

        string installedSkill = Path.Combine(wsSkills, "winui-code-review");
        Directory.CreateDirectory(installedSkill);
        File.WriteAllText(Path.Combine(installedSkill, "SKILL.md"), oldSkillMd);
        File.WriteAllText(Path.Combine(installedSkill, ".aurequo-skill.json"), System.Text.Json.JsonSerializer.Serialize(new AurequoSkillMetadata
        {
            SkillId = "winui-code-review",
            SourceRepo = "microsoft/winappCli",
            Branch = "main",
            RelativePath = "plugins/winui/agent-plugin/skills/winui-code-review",
            SkillMdBlobSha = oldSha,
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SKILL.md"] = oldSha },
            InstalledAtUtc = DateTimeOffset.UtcNow
        }));

        // Add a custom skill in workspace (ProjectCustomProtected)
        string customSkill = Path.Combine(wsSkills, "my-custom-tool");
        Directory.CreateDirectory(customSkill);
        File.WriteAllText(Path.Combine(customSkill, "SKILL.md"), "# Custom tool\nMy tool");

        using var http = new HttpClient(new StubTreeHandler(newSha));
        var registry = new GitHubSkillsRegistryService(http, cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, fakeProfile);

        var settings = new AppSettings
        {
            WorkspaceFolders = [new WorkspaceFolderEntry { Path = workspaceDir, DisplayName = "Workspace", IsEnabled = true }]
        };

        var result = await scanner.ScanAsync(settings, forceRefresh: true);

        Assert.IsNotNull(result);
        Assert.IsTrue(result.Skills.Count >= 2);

        string wsTargetId = $"workspace:{SkillSafetyGuard.NormalizePath(workspaceDir)}|.agents/skills";
        var reviewSkill = result.Skills.FirstOrDefault(s => s.Id == "winui-code-review");
        Assert.IsNotNull(reviewSkill);
        Assert.AreEqual(SkillUpdateStatus.UpdateAvailable, reviewSkill.GetStatus(wsTargetId));

        var customItem = result.Skills.FirstOrDefault(s => s.Id == "my-custom-tool");
        Assert.IsNotNull(customItem);
        Assert.IsTrue(customItem.IsProjectCustom);
        Assert.AreEqual(SkillUpdateStatus.ProjectCustomProtected, customItem.GetStatus(wsTargetId));
    }

    [TestMethod]
    public async Task SkillsSync_Install_Update_Uninstall_Works()
    {
        string fakeProfile = Path.Combine(_tempDir, "Profile");
        string workspaceDir = Path.Combine(_tempDir, "Workspace");
        string cachePath = Path.Combine(_tempDir, "cache.json");
        Directory.CreateDirectory(fakeProfile);
        Directory.CreateDirectory(workspaceDir);

        string currentPayload = "Setup skill v1";
        var handler = new StubSyncHandler(() => currentPayload);
        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, cachePath, patProvider: () => null);
        var scanner = new SkillsScannerService(registry, fakeProfile);
        var sync = new SkillsSyncService(scanner, registry, fakeProfile);

        var target = new SkillTargetInstance
        {
            TargetId = $"workspace:{SkillSafetyGuard.NormalizePath(workspaceDir)}|.agents/skills",
            AgentTarget = SkillAgentTarget.Workspace,
            DisplayName = "Workspace (.agents/skills)",
            RootPath = Path.Combine(workspaceDir, ".agents", "skills"),
            IsGlobal = false,
            IsReadOnly = false,
            WorkspacePath = workspaceDir,
            RelativeSubpath = ".agents/skills"
        };

        string shaV1 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(System.Text.Encoding.UTF8.GetBytes("Setup skill v1"));
        var skillV1 = new SkillItem
        {
            Id = "winui-setup",
            Name = "winui-setup",
            Description = "Setup",
            Group = "WinUI",
            SourceRepo = "microsoft/winappCli",
            RelativeSourcePath = "plugins/winui/agent-plugin/skills/winui-setup",
            Branch = "main",
            UpstreamSkillMdBlobSha = shaV1,
            UpstreamFiles = [new UpstreamSkillFile("SKILL.md", shaV1, 14)]
        };

        // 1. Install
        bool installed = await sync.InstallSkillAsync(skillV1, target);
        Assert.IsTrue(installed);
        string installedPath = Path.Combine(workspaceDir, ".agents", "skills", "winui-setup", "SKILL.md");
        Assert.IsTrue(File.Exists(installedPath));
        Assert.AreEqual("Setup skill v1", File.ReadAllText(installedPath));

        // 2. Update
        currentPayload = "Setup skill v2";
        string shaV2 = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(System.Text.Encoding.UTF8.GetBytes("Setup skill v2"));
        var skillV2 = skillV1 with
        {
            UpstreamSkillMdBlobSha = shaV2,
            UpstreamFiles = [new UpstreamSkillFile("SKILL.md", shaV2, 14)]
        };
        bool updated = await sync.UpdateSkillAsync(skillV2, target);
        Assert.IsTrue(updated);
        Assert.AreEqual("Setup skill v2", File.ReadAllText(installedPath));

        // 3. Uninstall
        bool uninstalled = await sync.UninstallSkillAsync("winui-setup", target);
        Assert.IsTrue(uninstalled);
        Assert.IsFalse(Directory.Exists(Path.Combine(workspaceDir, ".agents", "skills", "winui-setup")));
    }

    private sealed class StubTreeHandler(string skillMdSha) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string json = $$"""
                {
                  "sha": "tree-1",
                  "truncated": false,
                  "tree": [
                    { "path": "plugins/winui/agent-plugin/skills/winui-code-review/SKILL.md", "type": "blob", "sha": "{{skillMdSha}}", "size": 20 }
                  ]
                }
                """;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class StubSyncHandler(Func<string> getContent) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(getContent(), System.Text.Encoding.UTF8, "text/plain")
            });
        }
    }
}

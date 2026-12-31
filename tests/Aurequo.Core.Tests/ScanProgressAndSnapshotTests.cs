using System.Collections.Concurrent;
using System.Text;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class ScanProgressAndSnapshotTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Aurequo_ScanSnap_{Guid.NewGuid():N}");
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
    public async Task McpScanner_ScanAsync_EmitsMonotonicProgressMilestonesAndReaches100Percent()
    {
        string userProfile = Path.Combine(_tempDir, "profile");
        string appData = Path.Combine(_tempDir, "appdata");
        string localAppData = Path.Combine(_tempDir, "local");
        string agyDir = Path.Combine(userProfile, ".gemini", "config");
        Directory.CreateDirectory(agyDir);
        Directory.CreateDirectory(appData);
        Directory.CreateDirectory(localAppData);

        File.WriteAllText(
            Path.Combine(agyDir, "mcp_config.json"),
            """
            {
              "mcpServers": {
                "context7": { "command": "npx", "args": ["-y", "@upstash/context7-mcp"] }
              }
            }
            """,
            new UTF8Encoding(false));

        var scanner = new McpScannerService(
            userProfileOverride: userProfile,
            appDataOverride: appData,
            stashPathOverride: Path.Combine(_tempDir, "stash.json"),
            localAppDataOverride: localAppData);

        var reported = new ConcurrentQueue<ScanProgress>();
        var progress = new SyncProgress<ScanProgress>(p => reported.Enqueue(p));

        McpScanResult result = await scanner.ScanAsync(AppSettings.Default, progress);
        ScanProgress[] events = reported.ToArray();

        result.Items.Should().ContainSingle(i => i.CanonicalId == "context7");
        events.Should().NotBeEmpty();
        events.First().Stage.Should().Be(ScanStage.ResolvingTargets);
        events.Should().Contain(e => e.Stage == ScanStage.ScanningLocal);
        events.Should().Contain(e => e.Stage == ScanStage.Indexing);
        events.Last().Stage.Should().Be(ScanStage.Completed);
        events.Last().Percent.Should().Be(100);
        events.Last().ItemsFound.Should().Be(1);

        for (int i = 1; i < events.Length; i++)
        {
            events[i].Percent.Should().BeGreaterThanOrEqualTo(events[i - 1].Percent);
        }
    }

    [TestMethod]
    public async Task SkillsScanner_ScanAsync_EmitsProgressAndInvokesLocalPreviewBeforeUpstreamCheck()
    {
        string userProfile = Path.Combine(_tempDir, "profile");
        string skillDir = Path.Combine(userProfile, ".agents", "skills", "demo-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(
            Path.Combine(skillDir, "SKILL.md"),
            """
            ---
            name: Demo Skill
            description: Local skill backed by upstream repo
            ---
            # Demo
            """,
            new UTF8Encoding(false));

        File.WriteAllText(
            Path.Combine(skillDir, ".aurequo-skill.json"),
            """
            {
              "schemaVersion": 1,
              "sourceHost": "GitHub",
              "skillId": "demo-skill",
              "sourceRepo": "owner/repo",
              "branch": "main",
              "relativePath": "skills/demo-skill",
              "skillMdBlobSha": "old-sha"
            }
            """,
            new UTF8Encoding(false));

        bool sawLocalReadyBeforeUpstreamFetch = false;
        bool fetchedUpstream = false;
        var fakeProvider = new FakeSkillSourceProvider(onFetch: () =>
        {
            fetchedUpstream = true;
            var source = new SkillSourceRef(
                SkillSourceHost.GitHub,
                "https://github.com",
                "owner/repo",
                "main",
                null,
                "https://github.com/owner/repo");
            return new SkillSourceTree(
                Source: source,
                ResolvedBranch: "main",
                Skills:
                [
                    new UpstreamSkillEntry
                    {
                        SkillId = "demo-skill",
                        SourceRepo = "owner/repo",
                        Branch = "main",
                        RelativePath = "skills/demo-skill",
                        SkillMdBlobSha = "new-sha",
                        Files = [new UpstreamSkillFile("SKILL.md", "new-sha", 42)]
                    }
                ]);
        });

        var resolver = new SkillSourceProviderResolver([fakeProvider]);
        var scanner = new SkillsScannerService(
            registry: null,
            userProfileOverride: userProfile,
            providers: resolver,
            appDataOverride: Path.Combine(_tempDir, "appdata"),
            localAppDataOverride: Path.Combine(_tempDir, "local"));

        var reported = new ConcurrentQueue<ScanProgress>();
        var progress = new SyncProgress<ScanProgress>(p => reported.Enqueue(p));
        SkillsScanResult? localPreview = null;

        SkillsScanResult finalResult = await scanner.ScanAsync(
            AppSettings.Default,
            forceRefresh: true,
            progress: progress,
            onLocalReady: preview =>
            {
                localPreview = preview;
                if (!fetchedUpstream)
                {
                    sawLocalReadyBeforeUpstreamFetch = true;
                }
            });

        sawLocalReadyBeforeUpstreamFetch.Should().BeTrue("local skills should publish before upstream network fetches start");
        localPreview.Should().NotBeNull();
        localPreview!.Skills.Should().ContainSingle(s => s.Id == "demo-skill");
        finalResult.Skills.Should().ContainSingle(s => s.Id == "demo-skill");

        ScanProgress[] events = reported.ToArray();
        events.Should().Contain(e => e.Stage == ScanStage.ScanningLocal);
        events.Should().Contain(e => e.Stage == ScanStage.CheckingUpstream);
        events.Last().Stage.Should().Be(ScanStage.Completed);
        events.Last().Percent.Should().Be(100);
    }

    [TestMethod]
    public void InventorySnapshotStore_RoundTripsMcpAndSkills_AndInvalidatesOnSettingsChange()
    {
        string snapshotPath = Path.Combine(_tempDir, "cache", "inventory-snapshot.json");
        var store = new InventorySnapshotStore(snapshotPath);
        AppSettings baseSettings = AppSettings.Default;

        var mcpDef = new McpServerDefinition
        {
            Id = "context7",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@upstash/context7-mcp"]
        };
        var mcpScan = new McpScanResult
        {
            Targets =
            [
                new McpTargetInstance
                {
                    TargetId = "global:antigravity",
                    AgentTarget = McpAgentTarget.Antigravity,
                    DisplayName = "Antigravity",
                    ConfigPath = @"C:\Users\test\.gemini\config\mcp_config.json",
                    AgentKey = AgentCatalog.KeyAntigravity
                }
            ],
            Items =
            [
                new McpInventoryItem
                {
                    CanonicalId = "context7",
                    DisplayName = "context7",
                    PrimaryDefinition = mcpDef,
                    TargetStates = new Dictionary<string, McpTargetEntryState>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["global:antigravity"] = McpTargetEntryState.Enabled
                    },
                    NativeKeyByTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["global:antigravity"] = "context7"
                    },
                    DefinitionsByTarget = new Dictionary<string, McpServerDefinition>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["global:antigravity"] = mcpDef
                    }
                }
            ],
            ScannedAt = DateTimeOffset.UtcNow
        };

        var skillsScan = new SkillsScanResult
        {
            Targets =
            [
                new SkillTargetInstance
                {
                    TargetId = "global:agents",
                    AgentTarget = SkillAgentTarget.UniversalAgentsGlobal,
                    DisplayName = "Universal Agents",
                    RootPath = @"C:\Users\test\.agents\skills",
                    IsGlobal = true
                }
            ],
            Skills =
            [
                new SkillItem
                {
                    Id = "winui-design",
                    Name = "WinUI Design",
                    Description = "Fluent UI guidance",
                    Group = "Custom / Project",
                    SourceRepo = "Local Agent",
                    RelativeSourcePath = string.Empty,
                    IsProjectCustom = true,
                    InstanceStatuses = new Dictionary<string, SkillUpdateStatus>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["global:agents"] = SkillUpdateStatus.ProjectCustomProtected
                    }
                }
            ],
            ScannedAt = DateTimeOffset.UtcNow
        };

        store.SaveMcp(baseSettings, mcpScan);
        store.SaveSkills(baseSettings, skillsScan);

        InventorySnapshotStore.SnapshotDocument? loaded = store.TryLoad(baseSettings);
        loaded.Should().NotBeNull();
        loaded!.Mcp.Should().NotBeNull();
        loaded.Skills.Should().NotBeNull();
        loaded.Mcp!.Items.Should().ContainSingle(i => i.CanonicalId == "context7");
        // Verify case-insensitive dictionary normalization survived JSON round-trip
        loaded.Mcp.Items[0].GetState("GLOBAL:ANTIGRAVITY").Should().Be(McpTargetEntryState.Enabled);
        loaded.Skills!.Skills.Should().ContainSingle(s => s.Id == "winui-design");
        loaded.Skills.Skills[0].GetStatus("GLOBAL:AGENTS").Should().Be(SkillUpdateStatus.ProjectCustomProtected);

        // Changing discovery scope settings invalidates the snapshot cleanly
        AppSettings changedSettings = baseSettings with { ShowBuiltInMcps = !baseSettings.ShowBuiltInMcps };
        store.TryLoad(changedSettings).Should().BeNull();
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private sealed class FakeSkillSourceProvider(Func<SkillSourceTree> onFetch) : ISkillSourceProvider
    {
        public SkillSourceHost Host => SkillSourceHost.GitHub;

        public Task<SkillSourceTree> FetchTreeAsync(SkillSourceRef source, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(onFetch());

        public Task<SkillManifest?> FetchManifestAsync(SkillSourceRef source, UpstreamSkillEntry skill, CancellationToken cancellationToken = default) =>
            Task.FromResult<SkillManifest?>(null);

        public Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
            SkillSourceRef source,
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }
}

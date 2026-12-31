using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Aurequo.Core.Tests;

[TestClass]
public sealed class V103AgentsAndJsoncTests
{
    private string _tempRoot = string.Empty;
    private string _userProfile = string.Empty;
    private string _appData = string.Empty;
    private string _localAppData = string.Empty;
    private string _stashPath = string.Empty;

    [TestInitialize]
    public void SetUp()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"aurequo-v103-tests-{Guid.NewGuid():N}");
        _userProfile = Path.Combine(_tempRoot, "profile");
        _appData = Path.Combine(_tempRoot, "roaming");
        _localAppData = Path.Combine(_tempRoot, "local");
        _stashPath = Path.Combine(_localAppData, "Aurequo", "mcp-stash.json");
        Directory.CreateDirectory(_userProfile);
        Directory.CreateDirectory(_appData);
        Directory.CreateDirectory(_localAppData);
    }

    [TestCleanup]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    private McpScannerService CreateScanner() =>
        new(
            stashStore: new McpStashStore(_stashPath),
            userProfileOverride: _userProfile,
            appDataOverride: _appData,
            stashPathOverride: _stashPath,
            localAppDataOverride: _localAppData);

    private McpSyncService CreateSync() =>
        new(
            stashStore: new McpStashStore(_stashPath),
            userProfileOverride: _userProfile,
            stashPathOverride: _stashPath);

    [TestMethod]
    public void JsoncSpanPatcher_UpsertToggleRemove_PreservesCommentsTrailingCommasAndUnicode()
    {
        const string initial = """
            // Cấu hình Zed cá nhân - không được làm mất comment tiếng Việt
            {
              "ui_font_size": 16,
              /* Giữ nguyên khối context_servers */
              "context_servers": {
                // Server mặc định
                "microsoft_learn": {
                  "enabled": true,
                  "url": "https://learn.microsoft.com/api/mcp",
                },
              },
              "theme": {
                "mode": "system",
              },
            }
            """;

        string afterInsert = JsoncSpanPatcher.UpsertProperty(
            initial,
            ["context_servers"],
            "windbg",
            """
            {
              "command": "DbgX.Mcp.Proxy.exe",
              "args": []
            }
            """);

        afterInsert.Should().Contain("// Cấu hình Zed cá nhân - không được làm mất comment tiếng Việt");
        afterInsert.Should().Contain("/* Giữ nguyên khối context_servers */");
        afterInsert.Should().Contain("// Server mặc định");
        afterInsert.Should().Contain("\"ui_font_size\": 16");
        afterInsert.Should().Contain("\"theme\"");
        afterInsert.Should().Contain("\"windbg\"");

        bool toggled = JsoncSpanPatcher.TrySetBooleanProperty(
            afterInsert,
            ["context_servers", "microsoft_learn"],
            "enabled",
            false,
            out string afterToggle);

        toggled.Should().BeTrue();
        afterToggle.Should().Contain("\"enabled\": false");
        afterToggle.Should().Contain("// Server mặc định");

        string afterRemove = JsoncSpanPatcher.RemoveProperty(
            afterToggle,
            ["context_servers"],
            "windbg",
            out bool removed);

        removed.Should().BeTrue();
        afterRemove.Should().NotContain("\"windbg\"");
        afterRemove.Should().Contain("\"microsoft_learn\"");
        afterRemove.Should().Contain("// Cấu hình Zed cá nhân - không được làm mất comment tiếng Việt");
        afterRemove.Should().Contain("\"theme\"");
    }

    [TestMethod]
    public async Task ZedMcpConfigAdapter_ReadsFlatAndNestedCommands_AndTogglesNativeEnabledPreservingComments()
    {
        string zedDir = Path.Combine(_appData, "Zed");
        Directory.CreateDirectory(zedDir);
        string settingsPath = Path.Combine(zedDir, "settings.json");

        await File.WriteAllTextAsync(settingsPath, """
            // Zed user settings
            {
              "ui_font_size": 15,
              "context_servers": {
                // Flat stdio format
                "WinDbg": {
                  "command": "DbgX.Mcp.Proxy.exe",
                  "args": ["--quiet"],
                },
                // Nested command object format
                "nested_tool": {
                  "command": {
                    "path": "npx",
                    "args": ["-y", "@org/tool"],
                    "env": { "MODE": "prod" },
                  },
                },
                // Remote HTTP with enabled flag
                "microsoft_learn": {
                  "enabled": true,
                  "url": "https://learn.microsoft.com/api/mcp",
                },
              },
            }
            """);

        var scanner = CreateScanner();
        var sync = CreateSync();
        var scan = await scanner.ScanAsync(AppSettings.Default);

        McpTargetInstance zedTarget = scan.Targets.Single(t => t.TargetId == "global:zed");
        zedTarget.IsInstalledOrDetected.Should().BeTrue();

        scan.Items.Should().Contain(i => i.CanonicalId == "windbg" && i.PrimaryDefinition.Command == "DbgX.Mcp.Proxy.exe");
        scan.Items.Should().Contain(i => i.CanonicalId == "nested-tool" && i.PrimaryDefinition.Command == "npx" && i.PrimaryDefinition.Env["MODE"] == "prod");
        scan.Items.Should().Contain(i => i.CanonicalId == "microsoft-learn" && i.GetState("global:zed") == McpTargetEntryState.Enabled);

        // Toggle via native enabled = false (must NOT stash and must preserve comments)
        McpMutationResult disabled = await sync.SetEnabledAsync(zedTarget, "microsoft_learn", enabled: false);
        disabled.Success.Should().BeTrue();
        File.Exists(settingsPath + ".aurequo.bak").Should().BeTrue();

        string updatedRaw = await File.ReadAllTextAsync(settingsPath);
        updatedRaw.Should().Contain("// Zed user settings");
        updatedRaw.Should().Contain("\"ui_font_size\": 15");
        updatedRaw.Should().Contain("\"enabled\": false");

        var rescan = await scanner.ScanAsync(AppSettings.Default);
        rescan.Items.Single(i => i.CanonicalId == "microsoft-learn")
            .GetState("global:zed").Should().Be(McpTargetEntryState.DisabledNative);

        // Re-enable cleanly
        McpMutationResult reenabled = await sync.SetEnabledAsync(zedTarget, "microsoft_learn", enabled: true);
        reenabled.Success.Should().BeTrue();
        var finalScan = await scanner.ScanAsync(AppSettings.Default);
        finalScan.Items.Single(i => i.CanonicalId == "microsoft-learn")
            .GetState("global:zed").Should().Be(McpTargetEntryState.Enabled);
    }

    [TestMethod]
    public async Task OpenCodeAdapterAndSkills_ReadsV1AndV2_WritesV2PreservingComments_AndScansOpenCodeSkills()
    {
        string ocDir = Path.Combine(_userProfile, ".config", "opencode");
        Directory.CreateDirectory(ocDir);
        string ocConfig = Path.Combine(ocDir, "opencode.jsonc");

        await File.WriteAllTextAsync(ocConfig, """
            // OpenCode config
            {
              "plugins": ["example-plugin"],
              "mcp": {
                "legacy_srv": {
                  "type": "remote",
                  "url": "https://legacy.example/mcp",
                  "enabled": true,
                },
                "servers": {
                  "v2_srv": {
                    "type": "local",
                    "command": ["npx", "-y", "@upstash/context7-mcp"],
                    "environment": { "API_KEY": "secret" },
                    "disabled": false,
                  },
                },
              },
            }
            """);

        // Also seed a skill under ~/.config/opencode/skills
        string skillDir = Path.Combine(ocDir, "skills", "opencode-demo");
        Directory.CreateDirectory(skillDir);
        await File.WriteAllTextAsync(Path.Combine(skillDir, "SKILL.md"), """
            ---
            name: opencode-demo
            description: Demo OpenCode skill
            ---
            # OpenCode Demo
            """);

        var scanner = CreateScanner();
        var sync = CreateSync();
        var mcpScan = await scanner.ScanAsync(AppSettings.Default);

        McpTargetInstance ocTarget = mcpScan.Targets.Single(t => t.TargetId == "global:opencode");
        mcpScan.Items.Should().Contain(i => i.CanonicalId == "legacy-srv" && i.GetState("global:opencode") == McpTargetEntryState.Enabled);
        string[] expectedArgs = ["-y", "@upstash/context7-mcp"];
        mcpScan.Items.Should().Contain(i => i.CanonicalId == "v2-srv"
            && i.PrimaryDefinition.Command == "npx"
            && i.PrimaryDefinition.Args.SequenceEqual(expectedArgs)
            && i.PrimaryDefinition.Env["API_KEY"] == "secret");

        // Toggle v2 (writes disabled: true) and v1 (writes enabled: false) while keeping comments
        (await sync.SetEnabledAsync(ocTarget, "v2_srv", enabled: false)).Success.Should().BeTrue();
        (await sync.SetEnabledAsync(ocTarget, "legacy_srv", enabled: false)).Success.Should().BeTrue();

        // Upsert new server -> goes into v2 mcp.servers
        var addedDef = new McpServerDefinition
        {
            Id = "new-remote",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://new.example/mcp"
        };
        (await sync.UpsertServerAsync(ocTarget, "new-remote", addedDef)).Success.Should().BeTrue();

        string raw = await File.ReadAllTextAsync(ocConfig);
        raw.Should().Contain("// OpenCode config");
        raw.Should().Contain("\"plugins\": [\"example-plugin\"]");
        raw.Should().Contain("\"new-remote\"");

        var rescan = await scanner.ScanAsync(AppSettings.Default);
        rescan.Items.Single(i => i.CanonicalId == "v2-srv").GetState("global:opencode").Should().Be(McpTargetEntryState.DisabledNative);
        rescan.Items.Single(i => i.CanonicalId == "legacy-srv").GetState("global:opencode").Should().Be(McpTargetEntryState.DisabledNative);
        rescan.Items.Single(i => i.CanonicalId == "new-remote").GetState("global:opencode").Should().Be(McpTargetEntryState.Enabled);

        // Verify OpenCode Skills discovery
        var skillScanner = new SkillsScannerService(
            registry: null,
            userProfileOverride: _userProfile,
            providers: null,
            appDataOverride: _appData,
            localAppDataOverride: _localAppData);
        var skillScan = await skillScanner.ScanAsync(AppSettings.Default);
        skillScan.Targets.Should().Contain(t => t.TargetId == "global:opencode");
        skillScan.Skills.Should().Contain(s => s.Name == "opencode-demo" && s.InstalledPaths.ContainsKey("global:opencode"));
    }

    [TestMethod]
    public async Task NewJsonTargets_VsCodeInsiders_JetBrains_VisualStudio_DetectScanAndSync()
    {
        // Seed VS Code Insiders, JetBrains, and Visual Studio configs
        string vsciDir = Path.Combine(_appData, "Code - Insiders", "User");
        Directory.CreateDirectory(vsciDir);
        await File.WriteAllTextAsync(Path.Combine(vsciDir, "mcp.json"), """
            {
              "servers": {
                "ida": { "type": "stdio", "command": "ida-mcp.exe" }
              }
            }
            """);

        string jbDir = Path.Combine(_userProfile, ".jetbrains", "mcp");
        Directory.CreateDirectory(jbDir);
        await File.WriteAllTextAsync(Path.Combine(jbDir, "mcp.json"), """
            {
              "mcpServers": {
                "burp-mcp": { "url": "http://127.0.0.1:9876/sse" }
              }
            }
            """);

        await File.WriteAllTextAsync(Path.Combine(_userProfile, ".mcp.json"), """
            {
              "servers": {
                "vs-tool": { "type": "http", "url": "https://vs.example/mcp" }
              }
            }
            """);

        var scanner = CreateScanner();
        var sync = CreateSync();
        var scan = await scanner.ScanAsync(AppSettings.Default);

        scan.Targets.Select(t => t.TargetId).Should().Contain(["global:vscode-insiders", "global:jetbrains", "global:visual-studio"]);
        scan.Items.Should().Contain(i => i.CanonicalId == "ida" && i.GetState("global:vscode-insiders") == McpTargetEntryState.Enabled);
        scan.Items.Should().Contain(i => i.CanonicalId == "burp-mcp" && i.GetState("global:jetbrains") == McpTargetEntryState.Enabled);
        scan.Items.Should().Contain(i => i.CanonicalId == "vs-tool" && i.GetState("global:visual-studio") == McpTargetEntryState.Enabled);

        // Sync JetBrains server to VS Code Insiders -> writes under "servers" with "type": "sse"
        McpTargetInstance vsciTarget = scan.Targets.Single(t => t.TargetId == "global:vscode-insiders");
        McpServerDefinition burpDef = scan.Items.Single(i => i.CanonicalId == "burp-mcp").PrimaryDefinition;
        (await sync.SyncToTargetAsync(burpDef, vsciTarget)).Success.Should().BeTrue();

        string vsciUpdated = await File.ReadAllTextAsync(vsciTarget.ConfigPath);
        vsciUpdated.Should().Contain("\"servers\"").And.Contain("\"burp-mcp\"").And.Contain("\"type\": \"sse\"");
    }

    [TestMethod]
    public async Task AgentVisibility_AutoDetectsAppFolder_HidesAndSkipsScan_AndRoundTripsSettings()
    {
        // Only create Zed app folder (no settings.json yet!) and Codex config file
        Directory.CreateDirectory(Path.Combine(_appData, "Zed"));
        string codexDir = Path.Combine(_userProfile, ".codex");
        Directory.CreateDirectory(codexDir);
        await File.WriteAllTextAsync(Path.Combine(codexDir, "config.toml"), """
            [mcp_servers.alpha]
            command = "npx"
            args = ["-y", "alpha"]
            """);

        var scanner = CreateScanner();

        // Auto mode: Zed (app folder exists) and Codex (config exists) are visible; Visual Studio is NOT detected
        var autoScan = await scanner.ScanAsync(AppSettings.Default);
        autoScan.Targets.Select(t => t.TargetId).Should().Contain("global:zed");
        autoScan.Targets.Select(t => t.TargetId).Should().Contain("global:codex");
        autoScan.Targets.Select(t => t.TargetId).Should().NotContain("global:visual-studio");
        autoScan.Items.Should().ContainSingle(i => i.CanonicalId == "alpha");

        // Hidden mode on Codex + AlwaysShow on Visual Studio: Codex is skipped & its servers disappear; Visual Studio appears
        var customSettings = new AppSettings
        {
            AgentVisibility = new Dictionary<string, AgentVisibilityMode>(StringComparer.OrdinalIgnoreCase)
            {
                [AgentCatalog.KeyCodex] = AgentVisibilityMode.Hidden,
                [AgentCatalog.KeyVisualStudio] = AgentVisibilityMode.AlwaysShow
            },
            HasDismissedOnboardingBanner = true
        };

        var filteredScan = await scanner.ScanAsync(customSettings);
        filteredScan.Targets.Select(t => t.TargetId).Should().NotContain("global:codex");
        filteredScan.Targets.Select(t => t.TargetId).Should().Contain("global:visual-studio");
        filteredScan.Items.Should().NotContain(i => i.CanonicalId == "alpha");

        // Verify AppSettingsService JSON round-trip preserves AgentVisibility & HasDismissedOnboardingBanner
        string settingsFile = Path.Combine(_localAppData, "Aurequo", "settings.json");
        var settingsService = new AppSettingsService(settingsFile);
        settingsService.Update(_ => customSettings);

        var reloadedService = new AppSettingsService(settingsFile);
        reloadedService.Current.HasDismissedOnboardingBanner.Should().BeTrue();
        reloadedService.Current.GetAgentVisibility(AgentCatalog.KeyCodex).Should().Be(AgentVisibilityMode.Hidden);
        reloadedService.Current.GetAgentVisibility(AgentCatalog.KeyVisualStudio).Should().Be(AgentVisibilityMode.AlwaysShow);
        reloadedService.Current.GetAgentVisibility(AgentCatalog.KeyZed).Should().Be(AgentVisibilityMode.Auto);

        // Clean-machine skills fallback: empty profile still exposes global:agents unless Hidden
        string emptyProfile = Path.Combine(_tempRoot, "empty-profile");
        Directory.CreateDirectory(emptyProfile);
        var cleanSkillScanner = new SkillsScannerService(null, emptyProfile, null, Path.Combine(_tempRoot, "empty-roaming"), Path.Combine(_tempRoot, "empty-local"));
        cleanSkillScanner.ResolveTargetInstances(AppSettings.Default)
            .Should().ContainSingle(t => t.TargetId == "global:agents");
        cleanSkillScanner.ResolveTargetInstances(new AppSettings
        {
            AgentVisibility = new Dictionary<string, AgentVisibilityMode> { [AgentCatalog.KeyUniversalAgents] = AgentVisibilityMode.Hidden }
        }).Should().BeEmpty();
    }
}

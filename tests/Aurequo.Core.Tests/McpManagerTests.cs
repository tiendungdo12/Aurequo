using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class McpManagerTests
{
    private string _tempDir = null!;
    private string _fakeProfileDir = null!;
    private string _fakeAppDataDir = null!;
    private string _workspaceDir = null!;
    private string _stashPath = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AurequoMcpTests_" + Guid.NewGuid().ToString("N"));
        _fakeProfileDir = Path.Combine(_tempDir, "UserProfile");
        _fakeAppDataDir = Path.Combine(_tempDir, "AppDataRoaming");
        _workspaceDir = Path.Combine(_tempDir, "MyProject");
        _stashPath = Path.Combine(_tempDir, "LocalAppData", "Aurequo", "mcp-stash.json");

        Directory.CreateDirectory(_fakeProfileDir);
        Directory.CreateDirectory(_fakeAppDataDir);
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

    private sealed class MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private McpScannerService CreateScanner() =>
        new(
            stashStore: new McpStashStore(_stashPath),
            userProfileOverride: _fakeProfileDir,
            appDataOverride: _fakeAppDataDir);

    private McpSyncService CreateSync(HttpClient? httpClient = null) =>
        new(
            stashStore: new McpStashStore(_stashPath),
            httpClient: httpClient,
            userProfileOverride: _fakeProfileDir);

    private WorkspaceFolderEntry CreateWorkspaceEntry() => new()
    {
        Path = _workspaceDir,
        DisplayName = "MyProject",
        IsEnabled = true
    };

    // =========================================================================
    // 1. JsonMcpConfigAdapter Tests
    // =========================================================================

    [TestMethod]
    public async Task JsonAdapter_Antigravity_MapsServerUrl_AndPreservesExtraPropertiesRoundTrip()
    {
        string configPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        await File.WriteAllTextAsync(configPath, """
            {
              "mcpServers": {
                "microsoft-learn": {
                  "serverUrl": "https://learn.microsoft.com/api/mcp",
                  "headers": {
                    "X-Custom-Header": "val-1"
                  },
                  "autoApprove": ["search_docs", "fetch_doc"],
                  "customVendorFlag": true
                }
              }
            }
            """);

        var target = new McpTargetInstance
        {
            TargetId = "global:antigravity",
            AgentTarget = McpAgentTarget.Antigravity,
            DisplayName = "Antigravity",
            ConfigPath = configPath,
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        var adapter = new JsonMcpConfigAdapter(_fakeProfileDir);
        var servers = await adapter.ReadServersAsync(target);

        servers.Should().ContainKey("microsoft-learn");
        McpServerDefinition loaded = servers["microsoft-learn"];
        loaded.Transport.Should().Be(McpTransportKind.StreamableHttp);
        loaded.Url.Should().Be("https://learn.microsoft.com/api/mcp");
        loaded.Headers["X-Custom-Header"].Should().Be("val-1");
        loaded.ExtraProperties.Should().ContainKey("autoApprove");
        loaded.ExtraProperties.Should().ContainKey("customVendorFlag");

        // Update URL and round-trip back to disk
        McpServerDefinition updated = loaded with { Url = "https://learn.microsoft.com/api/mcp/v2" };
        await adapter.UpsertServerAsync(target, "microsoft-learn", updated);

        string rawWritten = await File.ReadAllTextAsync(configPath);
        JsonObject root = JsonNode.Parse(rawWritten)!.AsObject();
        JsonObject entry = root["mcpServers"]!["microsoft-learn"]!.AsObject();
        entry["serverUrl"]!.GetValue<string>().Should().Be("https://learn.microsoft.com/api/mcp/v2");
        entry.ContainsKey("url").Should().BeFalse("Antigravity must write 'serverUrl', not 'url'");
        entry["customVendorFlag"]!.GetValue<bool>().Should().BeTrue();
        entry["autoApprove"]!.AsArray().Select(n => n!.GetValue<string>()).Should().Equal("search_docs", "fetch_doc");

        // First-edit backup must have been created with original content
        string bakPath = configPath + ".aurequo.bak";
        File.Exists(bakPath).Should().BeTrue();
        (await File.ReadAllTextAsync(bakPath)).Should().Contain("https://learn.microsoft.com/api/mcp\"");
    }

    [TestMethod]
    public async Task JsonAdapter_SymlinkSafeAtomicWrite_PreservesSymlink_AndCreatesSingleBackup()
    {
        string realDir = Path.Combine(_fakeProfileDir, ".gemini", "config");
        string linkDir = Path.Combine(_fakeProfileDir, ".gemini", "antigravity");
        Directory.CreateDirectory(realDir);
        Directory.CreateDirectory(linkDir);

        string realPath = Path.Combine(realDir, "mcp_config.json");
        string linkPath = Path.Combine(linkDir, "mcp_config.json");
        const string initialContent = """
            {
              "mcpServers": {
                "orig": {
                  "serverUrl": "https://example.com/orig"
                }
              }
            }
            """;
        await File.WriteAllTextAsync(realPath, initialContent);

        bool symlinkCreated = false;
        try
        {
            File.CreateSymbolicLink(linkPath, realPath);
            symlinkCreated = true;
        }
        catch (UnauthorizedAccessException)
        {
            // Non-elevated Windows without Developer Mode cannot create symlinks; verify fallback path directly below
        }

        string editPath = symlinkCreated ? linkPath : realPath;
        var target = new McpTargetInstance
        {
            TargetId = "global:antigravity",
            AgentTarget = McpAgentTarget.Antigravity,
            DisplayName = "Antigravity",
            ConfigPath = editPath,
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        var adapter = new JsonMcpConfigAdapter(_fakeProfileDir);

        // First edit
        await adapter.UpsertServerAsync(target, "added-1", new McpServerDefinition
        {
            Id = "added-1",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://example.com/one"
        });

        // Second edit
        await adapter.UpsertServerAsync(target, "added-2", new McpServerDefinition
        {
            Id = "added-2",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://example.com/two"
        });

        if (symlinkCreated)
        {
            var linkInfo = new FileInfo(linkPath);
            linkInfo.LinkTarget.Should().NotBeNull("atomic write must never destroy the symlink");
            McpSafetyGuard.ResolveFinalTargetPath(linkPath).Should().Be(Path.GetFullPath(realPath));
        }

        // Real target must have both edits
        string realAfter = await File.ReadAllTextAsync(realPath);
        realAfter.Should().Contain("added-1").And.Contain("added-2").And.Contain("orig");

        // Backup must exist ONLY on the real file and still contain the ORIGINAL pre-edit content
        string realBak = realPath + ".aurequo.bak";
        File.Exists(realBak).Should().BeTrue();
        string bakText = await File.ReadAllTextAsync(realBak);
        bakText.Should().Be(initialContent);
        bakText.Should().NotContain("added-1");
    }

    [TestMethod]
    public async Task JsonAdapter_ClaudeCode_PreservesUnrelatedRootKeys_AndSupportsProjectScopedServers()
    {
        string claudePath = Path.Combine(_fakeProfileDir, ".claude.json");
        string projectKey = _workspaceDir.Replace('\\', '/');
        await File.WriteAllTextAsync(claudePath, $$"""
            {
              "machineID": "machine-secret-123",
              "userID": "user-uuid-456",
              "numStartups": 42,
              "mcpServers": {
                "global-srv": {
                  "type": "http",
                  "url": "https://global.example/mcp"
                }
              },
              "projects": {
                "{{projectKey}}": {
                  "allowedTools": ["Bash"],
                  "mcpServers": {
                    "proj-srv": {
                      "command": "npx",
                      "args": ["-y", "@org/proj-mcp"]
                    }
                  }
                }
              }
            }
            """);

        var globalTarget = new McpTargetInstance
        {
            TargetId = "global:claude-code",
            AgentTarget = McpAgentTarget.ClaudeCode,
            DisplayName = "Claude Code",
            ConfigPath = claudePath,
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        var projectTarget = new McpTargetInstance
        {
            TargetId = $"claude-project:{McpSafetyGuard.NormalizePath(_workspaceDir)}",
            AgentTarget = McpAgentTarget.ClaudeCode,
            DisplayName = "Claude Code (MyProject)",
            ConfigPath = claudePath,
            WorkspacePath = McpSafetyGuard.NormalizePath(_workspaceDir),
            ClaudeProjectKey = projectKey,
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        var adapter = new JsonMcpConfigAdapter(_fakeProfileDir);

        var globalServers = await adapter.ReadServersAsync(globalTarget);
        globalServers.Should().ContainKey("global-srv");

        var projectServers = await adapter.ReadServersAsync(projectTarget);
        projectServers.Should().ContainKey("proj-srv");

        // Mutate both global and project-scoped sections
        await adapter.UpsertServerAsync(globalTarget, "new-global", new McpServerDefinition
        {
            Id = "new-global",
            Transport = McpTransportKind.Stdio,
            Command = "node",
            Args = ["server.js"]
        });

        await adapter.UpsertServerAsync(projectTarget, "new-proj", new McpServerDefinition
        {
            Id = "new-proj",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://proj.example/mcp"
        });

        // Verify machineID, userID, numStartups, and project allowedTools are untouched
        JsonObject root = JsonNode.Parse(await File.ReadAllTextAsync(claudePath))!.AsObject();
        root["machineID"]!.GetValue<string>().Should().Be("machine-secret-123");
        root["userID"]!.GetValue<string>().Should().Be("user-uuid-456");
        root["numStartups"]!.GetValue<int>().Should().Be(42);
        root["mcpServers"]!["new-global"]!["command"]!.GetValue<string>().Should().Be("node");
        root["projects"]![projectKey]!["allowedTools"]!.AsArray()[0]!.GetValue<string>().Should().Be("Bash");
        root["projects"]![projectKey]!["mcpServers"]!["new-proj"]!["url"]!.GetValue<string>().Should().Be("https://proj.example/mcp");
    }

    [TestMethod]
    public async Task JsonAdapter_VsCode_UsesServersRootKey_PreservesInputs_AndParsesJsonc()
    {
        string vsCodePath = Path.Combine(_fakeAppDataDir, "Code", "User", "mcp.json");
        Directory.CreateDirectory(Path.GetDirectoryName(vsCodePath)!);
        await File.WriteAllTextAsync(vsCodePath, """
            {
              // User-defined prompt inputs must be preserved
              "inputs": [
                {
                  "id": "github_token",
                  "type": "promptString",
                  "description": "GitHub Token",
                  "password": true
                }
              ],
              "servers": {
                "github": {
                  "type": "http",
                  "url": "https://api.githubcopilot.com/mcp/",
                  "headers": {
                    "Authorization": "Bearer ${input:github_token}"
                  },
                }
              }
            }
            """);

        var target = new McpTargetInstance
        {
            TargetId = "global:vscode",
            AgentTarget = McpAgentTarget.VsCode,
            DisplayName = "VS Code",
            ConfigPath = vsCodePath,
            ExistsOnDisk = true,
            NativeRootKey = "servers"
        };

        var adapter = new JsonMcpConfigAdapter(_fakeProfileDir);
        var servers = await adapter.ReadServersAsync(target);
        servers.Should().ContainKey("github");
        McpSafetyGuard.ContainsVsCodeInputVariables(servers["github"]).Should().BeTrue();

        await adapter.UpsertServerAsync(target, "local-fs", new McpServerDefinition
        {
            Id = "local-fs",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@modelcontextprotocol/server-filesystem", "."]
        });

        JsonObject root = JsonNode.Parse(await File.ReadAllTextAsync(vsCodePath))!.AsObject();
        root.ContainsKey("mcpServers").Should().BeFalse("VS Code must use 'servers', not 'mcpServers'");
        root["inputs"]!.AsArray().Count.Should().Be(1);
        root["inputs"]![0]!["id"]!.GetValue<string>().Should().Be("github_token");
        root["servers"]!["local-fs"]!["type"]!.GetValue<string>().Should().Be("stdio");
        root["servers"]!["local-fs"]!["command"]!.GetValue<string>().Should().Be("npx");
    }

    // =========================================================================
    // 2. CodexTomlMcpConfigAdapter Tests

    [TestMethod]
    [DataRow("edit")]
    [DataRow("add")]
    [DataRow("remove")]
    [DataRow("toggle")]
    [DataRow("dotted-toggle")]
    [DataRow("missing")]
    public async Task CodexTomlAdapter_EditsRootInlineServersWithoutChangingOtherEntries(string operation)
    {
        const string sibling = "b = { command='python', custom = { n = 0x10 } }";
        const string preamble = "# Header\nmodel = 'gpt-5'\n";
        const string suffix = " # Keep inline comment\n\n[features]\n# Keep section comment\nexample = true\n";
        string a = operation == "dotted-toggle"
            ? "a.command = 'node', a.opaque = 0x2a"
            : "a = { command = 'node', opaque = 0x2a }";
        string original = $"{preamble}mcp_servers = {{ {a}, {sibling} }}{suffix}";
        var target = new McpTargetInstance
        {
            TargetId = "global:codex",
            AgentTarget = McpAgentTarget.OpenAiCodex,
            DisplayName = "Codex",
            ConfigPath = Path.Combine(_fakeProfileDir, ".codex", "config.toml"),
            ExistsOnDisk = true,
            NativeRootKey = "mcp_servers"
        };
        Directory.CreateDirectory(Path.GetDirectoryName(target.ConfigPath)!);
        await File.WriteAllTextAsync(target.ConfigPath, original);
        var adapter = new CodexTomlMcpConfigAdapter(_fakeProfileDir);
        var before = await adapter.ReadServersAsync(target);
        before.Keys.Should().BeEquivalentTo(["a", "b"]);

        string changeKey = operation == "add" ? "docs.new" : "a";
        switch (operation)
        {
            case "edit":
            case "add":
                await adapter.UpsertServerAsync(target, changeKey, before["a"] with
                {
                    Id = changeKey,
                    Command = "pwsh",
                    Env = new Dictionary<string, string> { ["A.B"] = "hello" }
                });
                break;
            case "remove":
                (await adapter.RemoveServerAsync(target, "a")).Should().BeTrue();
                break;
            case "toggle":
            case "dotted-toggle":
                (await adapter.SetNativeEnabledAsync(target, "a", false)).Should().BeTrue();
                break;
            case "missing":
                (await adapter.RemoveServerAsync(target, "absent")).Should().BeFalse();
                break;
        }

        var after = await adapter.ReadServersAsync(target);
        after["b"].Command.Should().Be("python");
        after["b"].ExtraProperties["custom"].GetProperty("n").GetInt32().Should().Be(16);
        string output = await File.ReadAllTextAsync(target.ConfigPath);
        output.Should().StartWith(preamble + "mcp_servers = {").And.EndWith(suffix).And.Contain(sibling);
        if (operation == "missing")
        {
            output.Should().Be(original);
            File.Exists(target.ConfigPath + ".aurequo.bak").Should().BeFalse();
        }
        else
        {
            (await File.ReadAllTextAsync(target.ConfigPath + ".aurequo.bak")).Should().Be(original);
        }

        switch (operation)
        {
            case "edit":
            case "add":
                after[changeKey].Command.Should().Be("pwsh");
                after[changeKey].Env["A.B"].Should().Be("hello");
                after[changeKey].ExtraProperties["opaque"].GetInt32().Should().Be(42);
                if (operation == "add") after["a"].Command.Should().Be("node");
                break;
            case "remove":
                after.Keys.Should().ContainSingle().Which.Should().Be("b");
                break;
            case "toggle":
            case "dotted-toggle":
                after["a"].NativeEnabled.Should().BeFalse();
                output.Should().Contain("opaque = 0x2a");
                break;
        }
    }
    // =========================================================================

    [TestMethod]
    public async Task CodexTomlAdapter_PreservesCommentsAnd13Sections_QuotesHyphenatedKeys_AndTogglesNativeEnabled()
    {
        string codexPath = Path.Combine(_fakeProfileDir, ".codex", "config.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(codexPath)!);

        const string originalToml = """
            # Top-level Codex configuration comment
            model = "gpt-5.4"
            model_reasoning_effort = "high"
            approval_policy = "on-request"

            [sandbox]
            mode = "workspace-write"

            [shell_environment_policy]
            inherit = "core"

            [features]
            web_search = true

            [analytics]
            enabled = false

            [tui]
            notifications = true

            [history]
            persistence = "save-all"

            [profiles.fast]
            model = "gpt-5.4-mini"

            [projects."D:\\Projects\\Aurequo"]
            trust_level = "trusted"

            [plugins."official-plugin"]
            enabled = true

            [notice]
            hide_full_access_warning = true

            [otel]
            exporter = "none"

            [tools]
            web_search = true

            # Built-in Codex WindowsApps REPL server
            [mcp_servers.node_repl]
            command = "C:\\Program Files\\WindowsApps\\OpenAI.Codex_1.0.0_x64__abc\\node.exe"
            args = ["repl.js"]

            # Microsoft Learn MCP server
            [mcp_servers."microsoft-learn"]
            url = "https://learn.microsoft.com/api/mcp"
            enabled = true
            bearer_token_env_var = "MS_LEARN_TOKEN"

            [mcp_servers."microsoft-learn".http_headers]
            "X-API-Key" = "secret-123"
            """;

        await File.WriteAllTextAsync(codexPath, originalToml);

        var target = new McpTargetInstance
        {
            TargetId = "global:codex",
            AgentTarget = McpAgentTarget.OpenAiCodex,
            DisplayName = "OpenAI Codex",
            ConfigPath = codexPath,
            ExistsOnDisk = true,
            NativeRootKey = "mcp_servers"
        };

        var adapter = new CodexTomlMcpConfigAdapter(_fakeProfileDir);
        adapter.SupportsNativeEnabled(target).Should().BeTrue();

        // Read existing servers
        var servers = await adapter.ReadServersAsync(target);
        servers.Should().ContainKeys("node_repl", "microsoft-learn");
        servers["microsoft-learn"].Url.Should().Be("https://learn.microsoft.com/api/mcp");
        servers["microsoft-learn"].NativeEnabled.Should().BeTrue();
        servers["microsoft-learn"].Headers["X-API-Key"].Should().Be("secret-123");
        servers["microsoft-learn"].ExtraProperties.Should().ContainKey("bearer_token_env_var");

        // 1. Toggle native enabled = false on microsoft-learn
        (await adapter.SetNativeEnabledAsync(target, "microsoft-learn", false)).Should().BeTrue();

        string afterDisable = await File.ReadAllTextAsync(codexPath);
        afterDisable.Should().Contain("# Top-level Codex configuration comment");
        afterDisable.Should().Contain("# Microsoft Learn MCP server");
        afterDisable.Should().Contain("[projects.\"D:\\\\Projects\\\\Aurequo\"]");
        afterDisable.Should().Contain("[plugins.\"official-plugin\"]");
        afterDisable.Should().Contain("[otel]");
        afterDisable.Should().Contain("[tools]");
        afterDisable.Should().Contain("enabled = false");

        var afterDisableRead = await adapter.ReadServersAsync(target);
        afterDisableRead["microsoft-learn"].NativeEnabled.Should().BeFalse();

        // 2. Upsert a new hyphenated STDIO server with env vars
        await adapter.UpsertServerAsync(target, "context7-docs", new McpServerDefinition
        {
            Id = "context7-docs",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@upstash/context7-mcp"],
            Env = new Dictionary<string, string> { ["CONTEXT7_API_KEY"] = "ctx-secret-999" },
            NativeEnabled = true
        });

        string afterUpsert = await File.ReadAllTextAsync(codexPath);
        afterUpsert.Should().Contain("[mcp_servers.\"context7-docs\"]");
        afterUpsert.Should().Contain("[mcp_servers.\"context7-docs\".env]");
        afterUpsert.Should().Contain("CONTEXT7_API_KEY = \"ctx-secret-999\"");
        afterUpsert.Should().Contain("model = \"gpt-5.4\"");
        afterUpsert.Should().Contain("# Top-level Codex configuration comment");

        var afterUpsertRead = await adapter.ReadServersAsync(target);
        afterUpsertRead["context7-docs"].Command.Should().Be("npx");
        afterUpsertRead["context7-docs"].Args.Should().Equal("-y", "@upstash/context7-mcp");
        afterUpsertRead["context7-docs"].Env["CONTEXT7_API_KEY"].Should().Be("ctx-secret-999");

        // 3. Remove context7-docs and verify its main table + .env subtable are both gone while all 13+ sections remain
        (await adapter.RemoveServerAsync(target, "context7-docs")).Should().BeTrue();
        string afterRemove = await File.ReadAllTextAsync(codexPath);
        afterRemove.Should().NotContain("context7-docs");
        afterRemove.Should().Contain("[sandbox]");
        afterRemove.Should().Contain("[shell_environment_policy]");
        afterRemove.Should().Contain("[features]");
        afterRemove.Should().Contain("[analytics]");
        afterRemove.Should().Contain("[tui]");
        afterRemove.Should().Contain("[history]");
        afterRemove.Should().Contain("[profiles.fast]");
        afterRemove.Should().Contain("[notice]");
        afterRemove.Should().Contain("[mcp_servers.node_repl]");
        afterRemove.Should().Contain("[mcp_servers.\"microsoft-learn\"]");
    }

    // =========================================================================
    // 3. McpSafetyGuard Tests (Built-in Locks & Secret Masking)
    // =========================================================================

    [TestMethod]
    public async Task SafetyGuard_BlocksAllReadOnlyBuiltInServers_Plugins_AgyNode_AndCodexNodeRepl()
    {
        // 1. Antigravity plugin config
        string pluginPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "plugins", "chrome-devtools", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(pluginPath)!);
        await File.WriteAllTextAsync(pluginPath, """{ "mcpServers": { "chrome": { "command": "node", "args": ["index.js"] } } }""");

        var pluginTarget = new McpTargetInstance
        {
            TargetId = "readonly:antigravity-plugin:chrome-devtools",
            AgentTarget = McpAgentTarget.AntigravityPlugin,
            DisplayName = "Antigravity Plugin (chrome-devtools)",
            ConfigPath = pluginPath,
            IsReadOnly = false, // Even if caller spoofs IsReadOnly = false, structural path lock must block!
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        // 2. Internal agy-node runtime entry inside writable Antigravity config
        string agyPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(agyPath)!);
        await File.WriteAllTextAsync(agyPath, """
            {
              "mcpServers": {
                "internal-runtime": {
                  "command": "C:\\Users\\junn\\.antigravity\\bin\\agy-node.exe",
                  "args": ["worker.js"]
                }
              }
            }
            """);

        var agyTarget = new McpTargetInstance
        {
            TargetId = "global:antigravity",
            AgentTarget = McpAgentTarget.Antigravity,
            DisplayName = "Antigravity",
            ConfigPath = agyPath,
            IsReadOnly = false,
            ExistsOnDisk = true,
            NativeRootKey = "mcpServers"
        };

        // 3. Codex node_repl & WindowsApps\OpenAI.Codex_* server
        string codexPath = Path.Combine(_fakeProfileDir, ".codex", "config.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(codexPath)!);
        await File.WriteAllTextAsync(codexPath, """
            [mcp_servers.node_repl]
            command = "node"

            [mcp_servers.codex_bundled_helper]
            command = "C:\\Program Files\\WindowsApps\\OpenAI.Codex_2.4.1_x64__xyz\\helper.exe"
            """);

        var codexTarget = new McpTargetInstance
        {
            TargetId = "global:codex",
            AgentTarget = McpAgentTarget.OpenAiCodex,
            DisplayName = "OpenAI Codex",
            ConfigPath = codexPath,
            IsReadOnly = false,
            ExistsOnDisk = true,
            NativeRootKey = "mcp_servers"
        };

        var sync = CreateSync();

        await FluentActions.Invoking(() => sync.RemoveServerAsync(pluginTarget, "chrome"))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.SetEnabledAsync(agyTarget, "internal-runtime", false))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.RemoveServerAsync(agyTarget, "internal-runtime"))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.SetEnabledAsync(codexTarget, "node_repl", false))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.RemoveServerAsync(codexTarget, "node_repl"))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => sync.SetEnabledAsync(codexTarget, "codex_bundled_helper", false))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [TestMethod]
    public void SafetyGuard_SecretMasking_MasksSensitiveKeysOnly()
    {
        var input = new Dictionary<string, string>
        {
            ["OPENAI_API_KEY"] = "example-openai-val-1234567890",
            ["GITHUB_TOKEN"] = "example-gh-val-abcdefghijk12345",
            ["CLIENT_SECRET"] = "shortsec",
            ["Authorization"] = "Bearer example-header.payload-value",
            ["DB_PASSWORD"] = "p@ssw0rd!",
            ["NODE_ENV"] = "production",
            ["Accept"] = "application/json"
        };

        IReadOnlyDictionary<string, string> masked = McpSafetyGuard.MaskSensitiveDictionary(input);

        masked["OPENAI_API_KEY"].Should().NotContain("1234567890").And.Contain("••••");
        masked["GITHUB_TOKEN"].Should().NotContain("abcdefghijk").And.Contain("••••");
        masked["CLIENT_SECRET"].Should().Be("••••••••");
        masked["Authorization"].Should().NotContain("example-header").And.Contain("••••");
        masked["DB_PASSWORD"].Should().Be("••••••••");
        masked["NODE_ENV"].Should().Be("production");
        masked["Accept"].Should().Be("application/json");
    }

    // =========================================================================
    // 4. Stash Store + Enable/Disable Round-Trip & Cross-Agent Sync Tests
    // =========================================================================

    [TestMethod]
    public async Task SyncService_StashDisableAndRestore_PreservesFullConfigLosslessly_AndAppearsAsDisabledStashed()
    {
        string agyPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(agyPath)!);
        await File.WriteAllTextAsync(agyPath, """
            {
              "mcpServers": {
                "my-tool": {
                  "command": "npx",
                  "args": ["-y", "@acme/my-tool", "--port", "8080"],
                  "env": {
                    "API_KEY": "super-secret-value",
                    "LOG_LEVEL": "debug"
                  },
                  "cwd": "D:\\Work",
                  "timeout": 45,
                  "alwaysAllow": ["read_item"]
                }
              }
            }
            """);

        var scanner = CreateScanner();
        var sync = CreateSync();

        var initialScan = await scanner.ScanAsync([CreateWorkspaceEntry()], showBuiltInMcps: false);
        McpTargetInstance agyTarget = initialScan.Targets.Single(t => t.TargetId == "global:antigravity");
        initialScan.Items.Single(i => i.CanonicalId == "my-tool")
            .GetState("global:antigravity").Should().Be(McpTargetEntryState.Enabled);

        // Disable -> stashed + removed from live config
        McpMutationResult disableRes = await sync.SetEnabledAsync(agyTarget, "my-tool", enabled: false);
        disableRes.Success.Should().BeTrue();

        JsonObject liveAfterDisable = JsonNode.Parse(await File.ReadAllTextAsync(agyPath))!.AsObject();
        liveAfterDisable["mcpServers"]!.AsObject().ContainsKey("my-tool").Should().BeFalse();

        // Scanner must still show the server with state DisabledStashed
        var stashedScan = await scanner.ScanAsync([CreateWorkspaceEntry()], showBuiltInMcps: false);
        McpInventoryItem stashedItem = stashedScan.Items.Single(i => i.CanonicalId == "my-tool");
        stashedItem.GetState("global:antigravity").Should().Be(McpTargetEntryState.DisabledStashed);
        stashedScan.DisabledCount.Should().Be(1);
        stashedScan.ActiveInstancesCount.Should().Be(0);

        // Re-enable -> restored 100% verbatim + removed from stash
        McpMutationResult enableRes = await sync.SetEnabledAsync(agyTarget, "my-tool", enabled: true);
        enableRes.Success.Should().BeTrue();

        var restoredScan = await scanner.ScanAsync([CreateWorkspaceEntry()], showBuiltInMcps: false);
        McpInventoryItem restoredItem = restoredScan.Items.Single(i => i.CanonicalId == "my-tool");
        restoredItem.GetState("global:antigravity").Should().Be(McpTargetEntryState.Enabled);

        McpServerDefinition restoredDef = restoredItem.GetDefinition("global:antigravity");
        restoredDef.Command.Should().Be("npx");
        restoredDef.Args.Should().Equal("-y", "@acme/my-tool", "--port", "8080");
        restoredDef.Env["API_KEY"].Should().Be("super-secret-value");
        restoredDef.Env["LOG_LEVEL"].Should().Be("debug");
        restoredDef.WorkingDirectory.Should().Be("D:\\Work");
        restoredDef.TimeoutSeconds.Should().Be(45);
        restoredDef.ExtraProperties.Should().ContainKey("alwaysAllow");

        // Stash must now be empty for this entry
        (await new McpStashStore(_stashPath).GetAsync("global:antigravity", "my-tool")).Should().BeNull();
    }

    [TestMethod]
    public async Task SyncAndScanner_ClaudeProjectSoleServerStashed_RemainsVisibleAndRestoresIntoOriginalProjectKey()
    {
        string claudePath = Path.Combine(_fakeProfileDir, ".claude.json");
        string projectKey = _workspaceDir.Replace('\\', '/');
        await File.WriteAllTextAsync(claudePath, $$"""
            {
              "machineID": "keep-me-intact",
              "projects": {
                "{{projectKey}}": {
                  "allowedTools": ["Read"],
                  "mcpServers": {
                    "sole-proj-mcp": {
                      "command": "npx",
                      "args": ["-y", "@acme/sole-proj-mcp"],
                      "env": { "PROJ_TOKEN": "tok-123" }
                    }
                  }
                }
              }
            }
            """);

        var scanner = CreateScanner();
        var sync = CreateSync();
        string expectedTargetId = $"claude-project:{McpSafetyGuard.NormalizePath(_workspaceDir)}";

        var initialScan = await scanner.ScanAsync([], showBuiltInMcps: false);
        McpTargetInstance projTarget = initialScan.Targets.Single(t => t.TargetId.Equals(expectedTargetId, StringComparison.OrdinalIgnoreCase));
        initialScan.Items.Single(i => i.CanonicalId == "sole-proj-mcp")
            .GetState(expectedTargetId).Should().Be(McpTargetEntryState.Enabled);

        // Disable (stash) the sole server in this Claude project -> projects[key].mcpServers becomes empty {}
        (await sync.SetEnabledAsync(projTarget, "sole-proj-mcp", enabled: false)).Success.Should().BeTrue();

        // Next ScanAsync must STILL materialize the claude-project target and surface DisabledStashed!
        var stashedScan = await scanner.ScanAsync([], showBuiltInMcps: false);
        stashedScan.Targets.Should().Contain(t => t.TargetId.Equals(expectedTargetId, StringComparison.OrdinalIgnoreCase));
        McpTargetInstance stashedTarget = stashedScan.Targets.Single(t => t.TargetId.Equals(expectedTargetId, StringComparison.OrdinalIgnoreCase));
        McpInventoryItem stashedItem = stashedScan.Items.Single(i => i.CanonicalId == "sole-proj-mcp");
        stashedItem.GetState(expectedTargetId).Should().Be(McpTargetEntryState.DisabledStashed);
        stashedScan.DisabledCount.Should().Be(1);

        // Re-enable from stash -> must restore into the EXACT original forward-slash project key without duplicating
        (await sync.SetEnabledAsync(stashedTarget, "sole-proj-mcp", enabled: true)).Success.Should().BeTrue();

        JsonObject root = JsonNode.Parse(await File.ReadAllTextAsync(claudePath))!.AsObject();
        root["machineID"]!.GetValue<string>().Should().Be("keep-me-intact");
        JsonObject projectsObj = root["projects"]!.AsObject();
        projectsObj.Count.Should().Be(1, "restoring must match existing project key instead of duplicating");
        projectsObj[projectKey]!["allowedTools"]!.AsArray()[0]!.GetValue<string>().Should().Be("Read");
        projectsObj[projectKey]!["mcpServers"]!["sole-proj-mcp"]!["env"]!["PROJ_TOKEN"]!.GetValue<string>().Should().Be("tok-123");

        var restoredScan = await scanner.ScanAsync([], showBuiltInMcps: false);
        restoredScan.Items.Single(i => i.CanonicalId == "sole-proj-mcp")
            .GetState(expectedTargetId).Should().Be(McpTargetEntryState.Enabled);
    }

    [TestMethod]
    public async Task SyncService_SyncToTarget_TranslatesJsonToml_ServerUrlUrl_ServersMcpServers_AndWarnsOnVsCodeInputs()
    {
        var scanner = CreateScanner();
        var sync = CreateSync();
        var targets = await scanner.ResolveTargetsAsync([CreateWorkspaceEntry()]);

        McpTargetInstance agyTarget = targets.Single(t => t.TargetId == "global:antigravity");
        McpTargetInstance codexTarget = targets.Single(t => t.TargetId == "global:codex");
        McpTargetInstance vsCodeTarget = targets.Single(t => t.TargetId == "global:vscode");

        // 1. Source from VS Code with ${input:api_key} -> Sync to Antigravity (must warn + write serverUrl)
        var vsCodeSource = new McpServerDefinition
        {
            Id = "microsoft-learn",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://learn.microsoft.com/api/mcp",
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ${input:api_key}" }
        };

        McpMutationResult toAgy = await sync.SyncToTargetAsync(vsCodeSource, agyTarget);
        toAgy.Success.Should().BeTrue();
        toAgy.Warnings.Should().ContainSingle(w => w.Contains("${input:", StringComparison.Ordinal));

        string agyJson = await File.ReadAllTextAsync(agyTarget.ConfigPath);
        agyJson.Should().Contain("\"mcpServers\"").And.Contain("\"serverUrl\"");

        // 2. Sync to Codex TOML -> writes [mcp_servers."microsoft-learn"] + url + [mcp_servers."microsoft-learn".http_headers]
        McpMutationResult toCodex = await sync.SyncToTargetAsync(vsCodeSource, codexTarget);
        toCodex.Success.Should().BeTrue();
        toCodex.Warnings.Should().ContainSingle(w => w.Contains("${input:", StringComparison.Ordinal));

        string codexToml = await File.ReadAllTextAsync(codexTarget.ConfigPath);
        codexToml.Should().Contain("[mcp_servers.\"microsoft-learn\"]");
        codexToml.Should().Contain("url = \"https://learn.microsoft.com/api/mcp\"");
        codexToml.Should().Contain("[mcp_servers.\"microsoft-learn\".http_headers]");

        // 3. Sync from Codex back to VS Code -> writes "servers" + "url" + NO ${input:} warning since destination IS VS Code
        var codexAdapter = new CodexTomlMcpConfigAdapter(_fakeProfileDir);
        McpServerDefinition readFromCodex = (await codexAdapter.ReadServersAsync(codexTarget))["microsoft-learn"];
        McpMutationResult toVsCode = await sync.SyncToTargetAsync(readFromCodex, vsCodeTarget);
        toVsCode.Success.Should().BeTrue();
        toVsCode.Warnings.Should().BeEmpty();

        string vsCodeJson = await File.ReadAllTextAsync(vsCodeTarget.ConfigPath);
        vsCodeJson.Should().Contain("\"servers\"").And.Contain("\"url\"");
        vsCodeJson.Should().NotContain("\"mcpServers\"");
    }

    // =========================================================================
    // 5. Cross-Agent Fingerprint Grouping & Built-In Filtering Tests
    // =========================================================================

    [TestMethod]
    public async Task Scanner_GroupsMismatchedNamesAcrossAgents_PreservesNativeKeys_AndFiltersBuiltIns()
    {
        // Antigravity: microsoft-learn, burp-mcp, ida (uvx ida-pro-mcp), plus internal agy-node
        string agyPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(agyPath)!);
        await File.WriteAllTextAsync(agyPath, """
            {
              "mcpServers": {
                "microsoft-learn": {
                  "serverUrl": "https://learn.microsoft.com/api/mcp"
                },
                "burp-mcp": {
                  "serverUrl": "http://127.0.0.1:9876/sse"
                },
                "ida": {
                  "command": "uvx",
                  "args": ["ida-pro-mcp"]
                },
                "agy-internal": {
                  "command": "C:\\Tools\\agy-node.exe",
                  "args": ["internal.js"]
                }
              }
            }
            """);

        // Codex: microsoft_learn, burp, ida-pro-mcp, plus built-in node_repl
        string codexPath = Path.Combine(_fakeProfileDir, ".codex", "config.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(codexPath)!);
        await File.WriteAllTextAsync(codexPath, """
            [mcp_servers.microsoft_learn]
            url = "https://learn.microsoft.com/api/mcp/"
            enabled = true

            [mcp_servers.burp]
            url = "http://localhost:9876/sse"
            enabled = false

            [mcp_servers."ida-pro-mcp"]
            command = "C:\\Tools\\ida-pro-mcp.exe"

            [mcp_servers.node_repl]
            command = "C:\\Program Files\\WindowsApps\\OpenAI.Codex_1.0.0_x64__abc\\node.exe"
            """);

        // Antigravity Plugin (read-only)
        string pluginPath = Path.Combine(_fakeProfileDir, ".gemini", "config", "plugins", "android-cli", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(pluginPath)!);
        await File.WriteAllTextAsync(pluginPath, """
            {
              "mcpServers": {
                "android-mcp": {
                  "command": "android-mcp"
                }
              }
            }
            """);

        // Workspace .mcp.json
        await File.WriteAllTextAsync(Path.Combine(_workspaceDir, ".mcp.json"), """
            {
              "mcpServers": {
                "workspace-db": {
                  "command": "node",
                  "args": ["./scripts/db-mcp.js"]
                }
              }
            }
            """);

        var scanner = CreateScanner();

        // 1. With showBuiltInMcps = false: hides agy-internal, node_repl, android-mcp
        McpScanResult hiddenResult = await scanner.ScanAsync([CreateWorkspaceEntry()], showBuiltInMcps: false);
        hiddenResult.BuiltInCount.Should().Be(0);
        hiddenResult.TotalServers.Should().Be(4); // microsoft-learn, burp, ida, workspace-db
        hiddenResult.ActiveInstancesCount.Should().Be(6); // agy(3) + codex(2: ms-learn, ida) + workspace(1)
        hiddenResult.DisabledCount.Should().Be(1); // codex burp enabled=false

        McpInventoryItem msLearn = hiddenResult.Items.Single(i => i.NativeKeyByTarget.Values.Contains("microsoft-learn"));
        msLearn.GetNativeKey("global:antigravity").Should().Be("microsoft-learn");
        msLearn.GetNativeKey("global:codex").Should().Be("microsoft_learn");
        msLearn.GetState("global:antigravity").Should().Be(McpTargetEntryState.Enabled);
        msLearn.GetState("global:codex").Should().Be(McpTargetEntryState.Enabled);

        McpInventoryItem burp = hiddenResult.Items.Single(i => i.NativeKeyByTarget.Values.Contains("burp-mcp"));
        burp.GetNativeKey("global:antigravity").Should().Be("burp-mcp");
        burp.GetNativeKey("global:codex").Should().Be("burp");
        burp.GetState("global:antigravity").Should().Be(McpTargetEntryState.Enabled);
        burp.GetState("global:codex").Should().Be(McpTargetEntryState.DisabledNative);

        McpInventoryItem ida = hiddenResult.Items.Single(i => i.NativeKeyByTarget.Values.Contains("ida"));
        ida.GetNativeKey("global:antigravity").Should().Be("ida");
        ida.GetNativeKey("global:codex").Should().Be("ida-pro-mcp");

        // 2. With showBuiltInMcps = true: exposes all 3 built-ins locked as ReadOnlyBuiltIn
        McpScanResult visibleResult = await scanner.ScanAsync([CreateWorkspaceEntry()], showBuiltInMcps: true);
        visibleResult.BuiltInCount.Should().Be(3);
        visibleResult.TotalServers.Should().Be(7);

        visibleResult.Items.Single(i => i.CanonicalId == "node-repl")
            .GetState("global:codex").Should().Be(McpTargetEntryState.ReadOnlyBuiltIn);
        visibleResult.Items.Single(i => i.CanonicalId == "agy-internal")
            .GetState("global:antigravity").Should().Be(McpTargetEntryState.ReadOnlyBuiltIn);
        visibleResult.Items.Single(i => i.CanonicalId == "android-mcp")
            .GetState("readonly:antigravity-plugin:android-cli").Should().Be(McpTargetEntryState.ReadOnlyBuiltIn);
    }

    [TestMethod]
    public async Task Scanner_CorruptConfigFile_SurfacesWarningWithoutFailingOtherTargets()
    {
        string copilotPath = Path.Combine(_fakeProfileDir, ".copilot", "mcp-config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(copilotPath)!);
        await File.WriteAllTextAsync(copilotPath, "{ invalid json !!!");

        string cursorPath = Path.Combine(_fakeProfileDir, ".cursor", "mcp.json");
        Directory.CreateDirectory(Path.GetDirectoryName(cursorPath)!);
        await File.WriteAllTextAsync(cursorPath, """
            {
              "mcpServers": {
                "healthy-cursor": {
                  "url": "https://cursor.example/mcp"
                }
              }
            }
            """);

        var scanner = CreateScanner();
        var result = await scanner.ScanAsync([], showBuiltInMcps: false);

        result.Warnings.Should().ContainSingle(w => w.Contains("GitHub Copilot", StringComparison.OrdinalIgnoreCase));
        result.Items.Should().ContainSingle(i => i.CanonicalId == "healthy-cursor");
    }

    // =========================================================================
    // 6. McpJsonSnippetParser Tests
    // =========================================================================

    [TestMethod]
    public void SnippetParser_ParsesMcpServers_Servers_SingleObject_NamedFragment_AndReportsErrors()
    {
        // 1. Standard {"mcpServers": {...}}
        McpSnippetParseResult r1 = McpJsonSnippetParser.Parse("""
            {
              "mcpServers": {
                "fs": { "command": "npx", "args": ["-y", "@modelcontextprotocol/server-filesystem", "."] },
                "learn": { "serverUrl": "https://learn.microsoft.com/api/mcp" }
              }
            }
            """);
        r1.IsSuccess.Should().BeTrue();
        r1.Servers.Should().HaveCount(2);
        r1.Servers[0].Transport.Should().Be(McpTransportKind.Stdio);
        r1.Servers[1].Transport.Should().Be(McpTransportKind.StreamableHttp);

        // 2. VS Code {"servers": {...}} with ${input:...} warning
        McpSnippetParseResult r2 = McpJsonSnippetParser.Parse("""
            {
              "servers": {
                "gh": {
                  "type": "http",
                  "url": "https://api.githubcopilot.com/mcp/",
                  "headers": { "Authorization": "Bearer ${input:gh_pat}" }
                }
              }
            }
            """);
        r2.IsSuccess.Should().BeTrue();
        r2.Servers.Should().ContainSingle(s => s.Id == "gh");
        r2.Warnings.Should().ContainSingle(w => w.Contains("${input:", StringComparison.Ordinal));

        // 3. Single server definition object
        McpSnippetParseResult r3 = McpJsonSnippetParser.Parse("""
            {
              "command": "uvx",
              "args": ["mcp-server-git"]
            }
            """, defaultServerId: "git-mcp");
        r3.IsSuccess.Should().BeTrue();
        r3.Servers.Should().ContainSingle(s => s.Id == "git-mcp" && s.Command == "uvx");

        // 4. Bare README fragment without outer braces
        McpSnippetParseResult r4 = McpJsonSnippetParser.Parse("""
            "context7": {
              "command": "npx",
              "args": ["-y", "@upstash/context7-mcp"]
            }
            """);
        r4.IsSuccess.Should().BeTrue();
        r4.Servers.Should().ContainSingle(s => s.Id == "context7");

        // 5. Validation errors
        McpJsonSnippetParser.Parse("").IsSuccess.Should().BeFalse();
        McpJsonSnippetParser.Parse("{ bad json").IsSuccess.Should().BeFalse();
        McpJsonSnippetParser.Parse("[]").IsSuccess.Should().BeFalse();
        McpJsonSnippetParser.Parse("""{ "mcpServers": { "broken": { "args": "not-an-array" } } }""")
            .Errors.Should().ContainSingle(e => e.Contains("args", StringComparison.OrdinalIgnoreCase));
        McpJsonSnippetParser.Parse("""{ "mcpServers": { "empty": {} } }""")
            .Errors.Should().ContainSingle(e => e.Contains("command", StringComparison.OrdinalIgnoreCase));
    }

    // =========================================================================
    // 7. Health Check & Debounced File Watcher Tests
    // =========================================================================

    [TestMethod]
    public async Task HealthCheck_ValidatesStdioBinaryAndHttpEndpoints()
    {
        // Create a real temp executable script for deterministic STDIO test
        string tempCmd = Path.Combine(_tempDir, "fake-mcp.cmd");
        await File.WriteAllTextAsync(tempCmd, "@echo off\r\n");

        int callCount = 0;
        var handler = new MockHttpHandler(req =>
        {
            callCount++;
            if (req.RequestUri!.AbsoluteUri.Contains("/ok", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (req.RequestUri.AbsoluteUri.Contains("/head-fallback", StringComparison.Ordinal))
            {
                return req.Method == HttpMethod.Head
                    ? new HttpResponseMessage(HttpStatusCode.MethodNotAllowed)
                    : new HttpResponseMessage(HttpStatusCode.OK);
            }

            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        });

        using var http = new HttpClient(handler);
        var sync = CreateSync(http);

        // Existing STDIO executable
        McpHealthCheckResult stdioOk = await sync.CheckHealthAsync(new McpServerDefinition
        {
            Id = "local",
            Transport = McpTransportKind.Stdio,
            Command = tempCmd
        });
        stdioOk.IsHealthy.Should().BeTrue();
        stdioOk.Detail.Should().Be(Path.GetFullPath(tempCmd));

        // Missing STDIO executable
        McpHealthCheckResult stdioMissing = await sync.CheckHealthAsync(new McpServerDefinition
        {
            Id = "missing",
            Transport = McpTransportKind.Stdio,
            Command = "definitely-not-installed-aurequo-mcp-99999"
        });
        stdioMissing.IsHealthy.Should().BeFalse();

        // HTTP 200 OK
        McpHealthCheckResult httpOk = await sync.CheckHealthAsync(new McpServerDefinition
        {
            Id = "remote-ok",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://mcp.example/ok"
        });
        httpOk.IsHealthy.Should().BeTrue();

        // HTTP 405 on HEAD -> falls back to GET 200 OK
        McpHealthCheckResult httpFallback = await sync.CheckHealthAsync(new McpServerDefinition
        {
            Id = "remote-fallback",
            Transport = McpTransportKind.Sse,
            Url = "https://mcp.example/head-fallback"
        });
        httpFallback.IsHealthy.Should().BeTrue();
        callCount.Should().BeGreaterThanOrEqualTo(3);

        // HTTP 502 Bad Gateway
        McpHealthCheckResult httpFail = await sync.CheckHealthAsync(new McpServerDefinition
        {
            Id = "remote-down",
            Transport = McpTransportKind.StreamableHttp,
            Url = "https://mcp.example/down"
        });
        httpFail.IsHealthy.Should().BeFalse();
    }

    [TestMethod]
    public async Task ConfigWatcher_DebouncesExternalEdits_AndIgnoresAurequoTempAndBackupFiles()
    {
        string watchedFile = Path.Combine(_workspaceDir, ".mcp.json");
        await File.WriteAllTextAsync(watchedFile, "{}");

        var tcs = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int triggerCount = 0;

        using var watcher = new McpConfigWatcher(TimeSpan.FromMilliseconds(120));
        watcher.ConfigsChanged += (_, paths) =>
        {
            Interlocked.Increment(ref triggerCount);
            tcs.TrySetResult(paths);
        };
        watcher.UpdateWatchedFiles([watchedFile]);

        // Writing ignored .aurequo.bak / .aurequo.tmp files must not fire
        await File.WriteAllTextAsync(watchedFile + ".aurequo.bak", "{}");
        await File.WriteAllTextAsync(watchedFile + ".aurequo.tmp", "{}");
        await Task.Delay(220);
        triggerCount.Should().Be(0);

        // Rapid burst of writes to the watched file should debounce cleanly
        await File.WriteAllTextAsync(watchedFile, """{"mcpServers": {"a": {"command": "node"}}}""");
        await File.WriteAllTextAsync(watchedFile, """{"mcpServers": {"b": {"command": "node"}}}""");

        Task completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        completed.Should().Be(tcs.Task, "watcher should notify on external edit to watched config file");

        IReadOnlyList<string> changed = await tcs.Task;
        changed.Should().Contain(McpSafetyGuard.NormalizePath(watchedFile));
    }
}

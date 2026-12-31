using System.Net;
using System.Text;
using System.Text.Json;
using Aurequo.App.Components.Pages;
using Aurequo.App.State;
using Aurequo.Core.Mcp;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class McpPageUiTests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public async Task McpPage_ViewSwitching_SearchFocusCtrlF_AndDynamicFilters()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "context7": {
                  "command": "cmd.exe",
                  "args": ["/c", "echo", "context7"]
                },
                "docs-http": {
                  "serverUrl": "https://mcp.example.test/mcp"
                },
                "events-sse": {
                  "serverUrl": "https://mcp.example.test/sse"
                }
              }
            }
            """);
        fixture.WriteCodexConfig(
            """
            model = "gpt-5"

            [mcp_servers."docs-http"]
            url = "https://mcp.example.test/mcp"
            enabled = false
            """);

        using var scope = new IsolatedStoreScope();

        try
        {
            await MountAsync(fixture.CreatePage(scope.Store), settleMs: 360);
            await ResetMcpPageFiltersAsync();

            // 1. Live inventory shared with AppStore; the list stays compact and details follow selection
            var inventory = scope.Store.GetSnapshot().McpInventory;
            Assert.IsNotNull(inventory, "McpPage should publish scanned inventory to AppStore.McpInventory.");
            Assert.AreEqual(3, inventory.TotalServers);

            var serverList = FindByAutomationId<ScrollViewer>("Mcp_ServerList");
            Assert.IsTrue(serverList.IsScrollInertiaEnabled, "Use native scroll inertia like Settings.");
            Assert.IsTrue(Tree(serverList).OfType<ItemsRepeater>().Any(), "Keep virtualized MCP rows.");
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_ServerRow_context7"));
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_ServerRow_docs-http"));
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_ServerRow_events-sse"));
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_docs-http"), 160);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_context7"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_events-sse"));

            // 2. Ctrl+F (RequestFocusSearch -> SubscribeSearchFocus) focuses Mcp_SearchInput
            var searchBox = FindByAutomationId<AutoSuggestBox>("Mcp_SearchInput");
            scope.Store.RequestFocusSearch();
            await WaitForUiAsync(180);
            var focused = FocusManager.GetFocusedElement(RootElement.XamlRoot) as DependencyObject;
            bool searchFocused = focused is not null &&
                (ReferenceEquals(focused, searchBox) || Tree(searchBox).Contains(focused));
            Assert.IsTrue(searchFocused, $"Expected Mcp_SearchInput to receive focus on Ctrl+F, actual focus: {focused?.GetType().Name ?? "null"}");

            // 3. Search filtering + zero-match empty card
            await SetAutoSuggestTextAsync(searchBox, "context7");
            await WaitForUiAsync(220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_context7"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));

            await SetAutoSuggestTextAsync(searchBox, "no-such-mcp-server-xyz");
            await WaitForUiAsync(220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_EmptyCard"));

            await SetAutoSuggestTextAsync(searchBox, string.Empty);
            await WaitForUiAsync(220);

            // 4. Dynamic Transport filter (All=0, Stdio=1, StreamableHttp=2, Sse=3)
            var transportFilter = FindByAutomationId<ComboBox>("Mcp_TransportFilter");
            await SelectComboAsync(transportFilter, 2, 220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_context7"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_events-sse"));

            await SelectComboAsync(transportFilter, 3, 220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_events-sse"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));

            await SelectComboAsync(transportFilter, 0, 200);

            // 5. Dynamic Status filter (All=0, Enabled=1, Disabled=2, Built-in=3)
            var statusFilter = FindByAutomationId<ComboBox>("Mcp_StatusFilter");
            await SelectComboAsync(statusFilter, 2, 220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_context7"));
            await SelectComboAsync(statusFilter, 0, 200);

            // 6. Dynamic Target filter (OpenAI Codex)
            var targetFilter = FindByAutomationId<ComboBox>("Mcp_TargetFilter");
            int codexIndex = targetFilter.Items
                .Select((item, idx) => (Label: GetComboItemLabel(item), Index: idx))
                .First(x => x.Label.Contains("Codex", StringComparison.OrdinalIgnoreCase)).Index;
            await SelectComboAsync(targetFilter, codexIndex, 220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_docs-http"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_context7"));
            await SelectComboAsync(targetFilter, 0, 200);

            // 7. Single-view guarantee + Check updates + Open config file seam
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_ViewSelector"),
                "MCP Servers must render unified single view without By Server / By Agent tabs.");
            await InvokeAsync(FindByAutomationId<Button>("Mcp_CheckUpdates"), 240);
            Assert.IsTrue(
                TryFindByAutomationId<InfoBar>("Mcp_Feedback")?.IsOpen == true
                || (scope.Store.GetSnapshot().Toasts?.Any(t => t.AutomationId == "Mcp_FeedbackToast") == true),
                "Check updates must emit either an inline warning/error InfoBar or a Success toast.");

            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_context7"), 180);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_OpenCfgBtn_context7_global_antigravity"), 160);
            CollectionAssert.Contains(fixture.OpenedConfigFiles, fixture.AntigravityConfigPath);

            await ResetMcpPageFiltersAsync();
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_SecretMaskingRevealToggle_AndBuiltInReadOnlyLock()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "github-secret": {
                  "command": "cmd.exe",
                  "args": ["/c", "echo", "secret"],
                  "env": {
                    "GITHUB_TOKEN": "example_supersecretvalue99",
                    "LOG_LEVEL": "info"
                  }
                }
              }
            }
            """);
        fixture.WriteAntigravityPluginConfig(
            "demo-plugin",
            """
            {
              "mcpServers": {
                "plugin-srv": {
                  "command": "cmd.exe",
                  "args": ["/c", "echo", "plugin"]
                }
              }
            }
            """);
        fixture.WriteCodexConfig(
            """
            [mcp_servers.node_repl]
            command = "node"
            args = ["-e", "1"]
            """);

        using var scope = new IsolatedStoreScope(configureSettings: s => s with { ShowBuiltInMcps = false });

        try
        {
            await MountAsync(fixture.CreatePage(scope.Store), settleMs: 360);
            await ResetMcpPageFiltersAsync();

            // 1. Secret value is masked by default, non-sensitive env shown normally
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_github-secret"));
            var initialTexts = Texts();
            Assert.IsTrue(initialTexts.Any(t => t.Contains("GITHUB_TOKEN=", StringComparison.Ordinal) && t.Contains("••••", StringComparison.Ordinal)),
                "Expected masked GITHUB_TOKEN badge.");
            Assert.IsFalse(initialTexts.Any(t => t.Contains("example_supersecretvalue99", StringComparison.Ordinal)),
                "Secret token must NOT be shown verbatim before clicking Reveal secrets.");
            Assert.IsTrue(initialTexts.Any(t => t.Contains("LOG_LEVEL=info", StringComparison.Ordinal)),
                "Non-sensitive env value should remain readable.");

            // 2. Reveal secrets toggle shows and hides secret cleanly
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_github-secret"), 120);
            var revealMenuItem = await WaitForElementAsync<MenuFlyoutItem>(
                "Mcp_RevealSecrets_github-secret",
                includePopups: true);
            await InvokeAsync(revealMenuItem, 200);
            Assert.IsTrue(Texts().Any(t => t.Contains("example_supersecretvalue99", StringComparison.Ordinal)),
                "Secret token should appear after clicking Reveal secrets.");

            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_github-secret"), 120);
            var hideMenuItem = await WaitForElementAsync<MenuFlyoutItem>(
                "Mcp_RevealSecrets_github-secret",
                includePopups: true);
            await InvokeAsync(hideMenuItem, 200);
            Assert.IsFalse(Texts().Any(t => t.Contains("example_supersecretvalue99", StringComparison.Ordinal)),
                "Secret token should be masked again after clicking Hide secrets.");

            // 3. Built-in / plugin MCPs hidden when ShowBuiltInMcps == false
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_node-repl"));
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_plugin-srv"));

            // 4. Enabling ShowBuiltInMcps reveals them strictly locked read-only (no toggle, edit, or remove)
            scope.Store.UpdateSettings(s => s with { ShowBuiltInMcps = true });
            await WaitForUiAsync(320);

            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_ServerRow_node-repl"));
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_ServerRow_plugin-srv"));

            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_node-repl"), 160);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_node-repl"));
            Assert.IsFalse(FindByAutomationId<ToggleSwitch>("Mcp_Toggle_node-repl_global_codex").IsEnabled,
                "Codex node_repl toggle must be locked read-only.");
            Assert.IsFalse(FindByAutomationId<Button>("Mcp_Edit_node-repl").IsEnabled,
                "Codex node_repl Edit button must be disabled.");
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_node-repl"), 120);
            var nodeReplRemove = await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_node-repl", includePopups: true);
            Assert.IsFalse(nodeReplRemove.IsEnabled,
                "Codex node_repl Remove button must be disabled.");
            await DismissAllOpenDialogsAsync();

            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_plugin-srv"), 160);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_plugin-srv"));
            Assert.IsFalse(FindByAutomationId<ToggleSwitch>("Mcp_Toggle_plugin-srv_readonly_antigravity-plugin_demo-plugin").IsEnabled,
                "Antigravity plugin toggle must be locked read-only.");
            Assert.IsFalse(FindByAutomationId<Button>("Mcp_Edit_plugin-srv").IsEnabled,
                "Antigravity plugin Edit button must be disabled.");
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_plugin-srv"), 120);
            var pluginOpenCfgSub = await WaitForElementAsync<MenuFlyoutSubItem>("Mcp_SubMenu_OpenConfig_plugin-srv", includePopups: true);
            Assert.IsFalse(pluginOpenCfgSub.Items.OfType<MenuFlyoutItem>().Any(i =>
                    AutomationProperties.GetAutomationId(i)?.Contains("readonly_", StringComparison.OrdinalIgnoreCase) == true),
                "Open config submenu must never include read-only plugin configs.");
            var pluginRemove = await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_plugin-srv", includePopups: true);
            Assert.IsFalse(pluginRemove.IsEnabled,
                "Antigravity plugin Remove button must be disabled.");

            await ResetMcpPageFiltersAsync();
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_AddFormAndPasteJson_Edit_SyncJsonToToml_HealthCheck_ToggleStash_AndRemove()
    {
        var httpHandler = new StubHttpMessageHandler((req, _) =>
        {
            string url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.StartsWith("https://healthy.mcp.test", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });

        using var fixture = new McpTestFixture(httpHandler);
        fixture.WriteAntigravityConfig("""{ "mcpServers": {} }""");
        fixture.WriteCodexConfig(
            """
            # Existing Codex header comment
            model = "gpt-5"
            """);

        using var scope = new IsolatedStoreScope();

        try
        {
            await MountAsync(fixture.CreatePage(scope.Store), settleMs: 360);
            await ResetMcpPageFiltersAsync();

            // 1. + Add MCP (Form Mode): validation blocks empty submit, sensitive env uses PasswordBox, then saves
            await InvokeAsync(FindByAutomationId<Button>("Mcp_AddButton"), 240);
            var dialog = await WaitForElementAsync<ContentDialog>("McpDialog", includePopups: true);
            Assert.AreEqual(1, Tree(dialog).OfType<Button>().Count(b => b.Content?.ToString() == "Cancel"),
                "Add MCP dialog must use only the single native ContentDialog footer Cancel button.");

            // Submit with no targets selected -> stays open with error bar
            await ClickDialogButtonAsync(dialog, "McpDialog_ConfirmButton");
            Assert.IsNotNull(TryFindByAutomationId<ContentDialog>("McpDialog", includePopups: true));
            Assert.IsTrue(FindByAutomationId<InfoBar>("McpDialog_ErrorBar", includePopups: true).IsOpen);

            // Check Antigravity target, leave required ID/Command blank -> FormField validation blocks submit
            await SetCheckBoxAsync(FindByAutomationId<CheckBox>("McpDialog_Target_global_antigravity", includePopups: true), true);
            await ClickDialogButtonAsync(dialog, "McpDialog_ConfirmButton");
            Assert.IsNotNull(TryFindByAutomationId<ContentDialog>("McpDialog", includePopups: true));

            // Fill valid STDIO server + sensitive env row
            await SetTextAsync(FindByAutomationId<TextBox>("McpDialog_IdInput", includePopups: true), "local-demo");
            await SetTextAsync(FindByAutomationId<TextBox>("McpDialog_CommandInput", includePopups: true), "cmd.exe");
            await SetTextAsync(FindByAutomationId<TextBox>("McpDialog_ArgsInput", includePopups: true), "/c echo hi");

            await InvokeAsync(FindByAutomationId<Button>("McpDialog_AddKvRow", includePopups: true), 180);
            await SetTextAsync(FindByAutomationId<TextBox>("McpDialog_KvKey_0", includePopups: true), "API_TOKEN");
            var secretBox = FindByAutomationId<PasswordBox>("McpDialog_KvVal_0", includePopups: true);
            await SetPasswordAsync(secretBox, "tok_secret_123456");

            await ClickDialogButtonAsync(dialog, "McpDialog_ConfirmButton", settleMs: 320);
            Assert.IsNull(TryFindByAutomationId<ContentDialog>("McpDialog", includePopups: true));
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_local-demo"), 160);
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_Card_local-demo"));

            string agyJson = File.ReadAllText(fixture.AntigravityConfigPath);
            Assert.IsTrue(agyJson.Contains("\"local-demo\"", StringComparison.Ordinal));
            Assert.IsTrue(agyJson.Contains("\"tok_secret_123456\"", StringComparison.Ordinal));
            Assert.IsFalse(Texts().Any(t => t.Contains("tok_secret_123456", StringComparison.Ordinal)));

            // 2. + Add MCP (Paste JSON Mode): keeps identical dialog width + live preview + 1-click install
            await InvokeAsync(FindByAutomationId<Button>("Mcp_AddButton"), 240);
            dialog = await WaitForElementAsync<ContentDialog>("McpDialog", includePopups: true);
            double formDialogWidth = dialog.ActualWidth;
            await SelectTabAsync(FindByAutomationId<FrameworkElement>("McpDialog_ModeSelector", includePopups: true), 1, 220);
            double jsonDialogWidth = dialog.ActualWidth;
            Assert.IsTrue(Math.Abs(formDialogWidth - jsonDialogWidth) <= 2.0,
                $"Add MCP dialog width must remain identical across Form Mode ({formDialogWidth:F1}) and Paste JSON ({jsonDialogWidth:F1}).");

            await SetTextAsync(
                FindByAutomationId<TextBox>("McpDialog_JsonInput", includePopups: true),
                """{"mcpServers":{"remote-docs":{"serverUrl":"https://healthy.mcp.test/mcp"}}}""");
            await WaitForUiAsync(220);

            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("McpDialog_JsonPreview", includePopups: true));
            Assert.IsTrue(TextsIncludingPopups().Any(t => t.Contains("remote-docs", StringComparison.Ordinal)));

            await SetCheckBoxAsync(FindByAutomationId<CheckBox>("McpDialog_Target_global_antigravity", includePopups: true), true);
            await ClickDialogButtonAsync(dialog, "McpDialog_ConfirmButton", settleMs: 320);

            Assert.IsNull(TryFindByAutomationId<ContentDialog>("McpDialog", includePopups: true));
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_remote-docs"), 160);
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_Card_remote-docs"));

            // 3. Edit remote-docs URL
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Edit_remote-docs"), 240);
            dialog = await WaitForElementAsync<ContentDialog>("McpDialog", includePopups: true);
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("McpDialog_ModeSelector", includePopups: true),
                "Edit MCP dialog must hide Form/Paste JSON mode switcher.");
            Assert.AreEqual(1, Tree(dialog).OfType<Button>().Count(b => b.Content?.ToString() == "Cancel"),
                "Edit MCP dialog must use only the single native ContentDialog footer Cancel button.");
            await SetTextAsync(
                FindByAutomationId<TextBox>("McpDialog_UrlInput", includePopups: true),
                "https://healthy.mcp.test/mcp?v=2");
            await ClickDialogButtonAsync(dialog, "McpDialog_ConfirmButton", settleMs: 320);
            Assert.IsNull(TryFindByAutomationId<ContentDialog>("McpDialog", includePopups: true));
            Assert.IsTrue(File.ReadAllText(fixture.AntigravityConfigPath).Contains("https://healthy.mcp.test/mcp?v=2", StringComparison.Ordinal));

            // 4. 2-level Overflow menu: Install to / Update on / Open config (all apps) / Delete
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_remote-docs"), 160);
            var installToSub = await WaitForElementAsync<MenuFlyoutSubItem>(
                "Mcp_SubMenu_InstallTo_remote-docs",
                includePopups: true);
            var updateOnSub = await WaitForElementAsync<MenuFlyoutSubItem>(
                "Mcp_SubMenu_UpdateOn_remote-docs",
                includePopups: true);
            var openConfigSub = await WaitForElementAsync<MenuFlyoutSubItem>(
                "Mcp_SubMenu_OpenConfig_remote-docs",
                includePopups: true);
            Assert.IsNotNull(await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_remote-docs", includePopups: true));
            Assert.IsTrue(updateOnSub.Items.OfType<MenuFlyoutItem>().Any(i => AutomationProperties.GetAutomationId(i) == "Mcp_SyncTarget_remote-docs_global_antigravity"),
                "Update on submenu should include already-installed Antigravity target.");
            Assert.IsTrue(openConfigSub.Items.OfType<MenuFlyoutItem>().Any(i =>
                    AutomationProperties.GetAutomationId(i) == "Mcp_OpenConfig_remote-docs_global_antigravity"
                    && i.Text.Contains("mcp_config.json", StringComparison.OrdinalIgnoreCase)
                    && i.Icon is ImageIcon),
                "Open config submenu must list Antigravity with mcp_config.json and brand ImageIcon.");
            Assert.IsFalse(openConfigSub.Items.OfType<MenuFlyoutItem>().Any(i =>
                    i.Text.Contains("Antigravity Plugin", StringComparison.OrdinalIgnoreCase)),
                "Open config submenu must exclude read-only plugin targets.");
            Assert.IsTrue(openConfigSub.Items.OfType<MenuFlyoutItem>().Any(i =>
                    AutomationProperties.GetAutomationId(i) == "Mcp_OpenConfig_remote-docs_global_codex"
                    && i.Text.Contains("config.toml", StringComparison.OrdinalIgnoreCase)
                    && i.Icon is ImageIcon),
                "Open config submenu must list ALL writable agents (including Codex before install) with config filename and brand ImageIcon.");

            var installSubPeer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(installToSub);
            if (installSubPeer?.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.ExpandCollapse) is Microsoft.UI.Xaml.Automation.Provider.IExpandCollapseProvider subExpander)
            {
                subExpander.Expand();
                await WaitForUiAsync(220);
            }
            var syncMenuItem = await WaitForElementAsync<MenuFlyoutItem>(
                "Mcp_SyncTarget_remote-docs_global_codex",
                includePopups: true);
            Assert.IsTrue(syncMenuItem.Text.Contains("config.toml", StringComparison.OrdinalIgnoreCase),
                $"Context menu install target item should include target settings file name, got '{syncMenuItem.Text}'.");
            Assert.IsInstanceOfType<ImageIcon>(syncMenuItem.Icon,
                "Context menu target item must render the agent's brand ImageIcon.");
            await InvokeAsync(syncMenuItem, 320);
            await WaitForUiAsync(320);

            string codexToml = File.ReadAllText(fixture.CodexConfigPath);
            Assert.IsTrue(codexToml.Contains("# Existing Codex header comment", StringComparison.Ordinal), "Codex comment must be preserved.");
            Assert.IsTrue(codexToml.Contains("model = \"gpt-5\"", StringComparison.Ordinal), "Codex root settings must be preserved.");
            Assert.IsTrue(codexToml.Contains("[mcp_servers.\"remote-docs\"]", StringComparison.Ordinal), "Hyphenated key must be quoted in Codex TOML.");
            Assert.IsTrue(codexToml.Contains("url = \"https://healthy.mcp.test/mcp?v=2\"", StringComparison.Ordinal), "Antigravity serverUrl must translate to Codex url.");
            Assert.IsNotNull(TryFindByAutomationId<ToggleSwitch>("Mcp_Toggle_remote-docs_global_codex"));

            // 5. Test health check (HTTP 200 via stub handler + STDIO cmd.exe)
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Test_remote-docs"), 300);
            var healthToast = scope.Store.GetSnapshot().Toasts?.LastOrDefault(t => t.AutomationId == "Mcp_FeedbackToast");
            Assert.IsNotNull(healthToast, "Passing health check must publish a Success toast.");
            Assert.IsTrue(healthToast.ResolveTitle("en-US").Contains("Health check passed", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue((healthToast.ResolveMessage?.Invoke("en-US") ?? string.Empty).Contains("200", StringComparison.Ordinal));

            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_local-demo"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Test_local-demo"), 260);
            healthToast = scope.Store.GetSnapshot().Toasts?.LastOrDefault(t => t.AutomationId == "Mcp_FeedbackToast");
            Assert.IsNotNull(healthToast);
            Assert.IsTrue(healthToast.ResolveTitle("en-US").Contains("Health check passed", StringComparison.OrdinalIgnoreCase));

            // 6. ToggleSwitch disable/restore: JSON stash round-trip + Codex native enabled = false
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_remote-docs"), 160);
            await ToggleAsync(FindByAutomationId<ToggleSwitch>("Mcp_Toggle_remote-docs_global_antigravity"), false, 320);
            Assert.IsFalse(File.ReadAllText(fixture.AntigravityConfigPath).Contains("\"remote-docs\"", StringComparison.Ordinal),
                "Disabling on JSON agent must remove server from live config.");
            Assert.IsTrue(File.Exists(fixture.StashPath), "Disabling on JSON agent must persist backup in mcp-stash.json.");
            Assert.IsTrue(File.ReadAllText(fixture.StashPath).Contains("remote-docs", StringComparison.Ordinal));
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_remote-docs"),
                "Stashed server must remain visible in UI.");

            await ToggleAsync(FindByAutomationId<ToggleSwitch>("Mcp_Toggle_remote-docs_global_antigravity"), true, 320);
            Assert.IsTrue(File.ReadAllText(fixture.AntigravityConfigPath).Contains("https://healthy.mcp.test/mcp?v=2", StringComparison.Ordinal),
                "Re-enabling must restore full server definition from stash.");

            await ToggleAsync(FindByAutomationId<ToggleSwitch>("Mcp_Toggle_remote-docs_global_codex"), false, 320);
            Assert.IsTrue(File.ReadAllText(fixture.CodexConfigPath).Contains("enabled = false", StringComparison.Ordinal),
                "Disabling on Codex must set native enabled = false in config.toml.");

            // 7. Remove with ContentDialog confirmation (Cancel preserves, Remove deletes + keeps .aurequo.bak)
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_local-demo"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_local-demo"), 120);
            var localDemoRemove = await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_local-demo", includePopups: true);
            await InvokeAsync(localDemoRemove, 240);
            var removeDialog = await WaitForElementAsync<ContentDialog>("McpRemove_Dialog", includePopups: true);
            await ClickDialogButtonAsync(removeDialog, "Cancel", settleMs: 220);
            Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_local-demo"),
                "Cancelling remove dialog must keep server intact.");

            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_local-demo"), 120);
            localDemoRemove = await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_local-demo", includePopups: true);
            await InvokeAsync(localDemoRemove, 240);
            removeDialog = await WaitForElementAsync<ContentDialog>("McpRemove_Dialog", includePopups: true);
            await ClickDialogButtonAsync(removeDialog, "Remove", settleMs: 320);

            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_Card_local-demo"),
                "Confirming remove dialog must delete server card.");
            Assert.IsFalse(File.ReadAllText(fixture.AntigravityConfigPath).Contains("\"local-demo\"", StringComparison.Ordinal));
            Assert.IsTrue(File.Exists(fixture.AntigravityConfigPath + ".aurequo.bak"),
                "First edit must preserve .aurequo.bak backup.");

            await ResetMcpPageFiltersAsync();
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_ResponsiveLayout_NoFilterOverlapOrClipping()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "alpha-mcp": {
                  "command": "cmd.exe",
                  "args": ["/c", "echo", "alpha"]
                },
                "beta-mcp": {
                  "serverUrl": "https://mcp.example.test/mcp"
                }
              }
            }
            """);

        using var scope = new IsolatedStoreScope();
        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;
        double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;

        try
        {
            await MountAsync(fixture.CreatePage(scope.Store), settleMs: 360);
            await ResetMcpPageFiltersAsync();
            var rowLayoutFailures = new List<string>();

            foreach (int dipWidth in new[] { 1200, 1920, 900, 480 })
            {
                appWindow.Resize(new Windows.Graphics.SizeInt32(
                    (int)Math.Round(dipWidth * scale),
                    (int)Math.Round(850 * scale)));
                await WaitForUiAsync(280);

                var page = FindByAutomationId<FrameworkElement>("McpPage");
                var header = FindByAutomationId<FrameworkElement>("McpContent");
                var statusFilter = FindByAutomationId<ComboBox>("Mcp_StatusFilter");
                var searchInput = FindByAutomationId<AutoSuggestBox>("Mcp_SearchInput");
                var serverList = FindByAutomationId<FrameworkElement>("Mcp_ServerList");
                var serverDetail = FindByAutomationId<FrameworkElement>("Mcp_ServerDetail");
                var serverDetailContent = FindByAutomationId<ScrollView>("Mcp_ServerDetailContent_alpha-mcp");
                var addButton = FindByAutomationId<Button>("Mcp_AddButton");

                AssertInsideHorizontally(addButton, page, $"width={dipWidth}");
                AssertInsideHorizontally(searchInput, page, $"width={dipWidth}");
                AssertInsideHorizontally(statusFilter, page, $"width={dipWidth}");

                var rowContainer = FindByAutomationId<FrameworkElement>("Mcp_ServerRow_alpha-mcp_Container");
                var rowButton = FindByAutomationId<Button>("Mcp_ServerRow_alpha-mcp");
                var title = Tree(rowButton).OfType<TextBlock>().FirstOrDefault(text => text.Text == "alpha-mcp");
                if (title is null)
                {
                    rowLayoutFailures.Add($"width={dipWidth}: MCP title was absent from the automation tree.");
                }
                else if (rowContainer.ActualWidth <= 0 || rowButton.ActualWidth <= 0 || title.ActualWidth <= 0)
                {
                    rowLayoutFailures.Add(
                        $"width={dipWidth}: list={serverList.ActualWidth:F1}, row={rowContainer.ActualWidth:F1}, button={rowButton.ActualWidth:F1}, title={title.ActualWidth:F1} DIP.");
                }
                else if (title.ActualWidth <= 40)
                {
                    rowLayoutFailures.Add($"width={dipWidth}: title width was only {title.ActualWidth:F1} DIP.");
                }
                else
                {
                    AssertVisibleBoundsInside(rowContainer, serverList, $"width={dipWidth}: MCP row container");
                    AssertVisibleBoundsInside(title, rowContainer, $"width={dipWidth}: MCP title");
                }

                var transportBadge = Tree(rowContainer).OfType<TextBlock>().FirstOrDefault(text => text.Text == "Stdio");
                if (transportBadge is null || transportBadge.ActualWidth <= 0 || transportBadge.ActualHeight <= 0)
                {
                    rowLayoutFailures.Add($"width={dipWidth}: MCP transport badge was missing or had empty bounds.");
                }
                else if (title is not null)
                {
                    var titleBounds = BoundsRelativeTo(title, rowContainer);
                    var badgeBounds = BoundsRelativeTo(transportBadge, rowContainer);
                    bool overlapsHorizontally = titleBounds.Left < badgeBounds.Right - 1 && badgeBounds.Left < titleBounds.Right - 1;
                    bool overlapsVertically = titleBounds.Top < badgeBounds.Bottom - 1 && badgeBounds.Top < titleBounds.Bottom - 1;
                    if (overlapsHorizontally && overlapsVertically)
                    {
                        rowLayoutFailures.Add($"width={dipWidth}: title and badge overlap ({titleBounds}, {badgeBounds}).");
                    }
                }

                Assert.IsTrue(serverList.ActualWidth > 100, $"width={dipWidth}: MCP list width was {serverList.ActualWidth:F1} DIP.");
                Assert.IsTrue(serverDetail.ActualWidth > 100, $"width={dipWidth}: MCP detail width was {serverDetail.ActualWidth:F1} DIP.");
                AssertVisibleBoundsInside(serverDetailContent, serverDetail,
                    $"width={dipWidth}: MCP detail content scroll viewer");
                Assert.IsTrue(serverDetailContent.VerticalScrollMode != ScrollingScrollMode.Disabled,
                    $"width={dipWidth}: MCP detail must support vertical scrolling when content exceeds its viewport.");
                var listBounds = BoundsRelativeTo(serverList, page);
                var detailBounds = BoundsRelativeTo(serverDetail, page);
                Assert.IsTrue(
                    detailBounds.Right <= page.ActualWidth + 1,
                    $"width={dipWidth}: detail pane extends beyond page bounds: {detailBounds}.");
                if (dipWidth >= 1000)
                {
                    Assert.IsTrue(serverList.ActualHeight >= 80 && serverList.ActualHeight < page.ActualHeight * 0.45,
                        $"width={dipWidth}: tight 2-row MCP table height was {serverList.ActualHeight:F1} of {page.ActualHeight:F1} DIP.");
                    Assert.IsTrue(serverDetail.ActualHeight >= page.ActualHeight * 0.3,
                        $"width={dipWidth}: MCP detail height was {serverDetail.ActualHeight:F1} of {page.ActualHeight:F1} DIP.");
                    AssertNoHorizontalOverlap(listBounds, detailBounds, $"width={dipWidth}: MCP list and detail panes");

                    if (dipWidth == 1920)
                    {
                        var serverSort = FindByAutomationId<Button>("Mcp_Sort_server");
                        var transportSort = FindByAutomationId<Button>("Mcp_Sort_transport");
                        var agentsSort = FindByAutomationId<Button>("Mcp_Sort_agents");
                        var serverHeaderText = Tree(serverSort).OfType<TextBlock>().First(t => t.Text == "Server");
                        var transportHeaderText = Tree(transportSort).OfType<TextBlock>().First(t => t.Text == "Transport");
                        var agentsHeaderText = Tree(agentsSort).OfType<TextBlock>().First(t => t.Text == "Agents");

                        var serverCell = FindByAutomationId<FrameworkElement>("Mcp_ServerRow_alpha-mcp_ServerCell");
                        var transportCell = FindByAutomationId<FrameworkElement>("Mcp_ServerRow_alpha-mcp_TransportCell");
                        var agentsCell = FindByAutomationId<FrameworkElement>("Mcp_ServerRow_alpha-mcp_AgentsCell");

                        double serverDelta = Math.Abs(
                            BoundsRelativeTo(serverHeaderText, page).Left - BoundsRelativeTo(serverCell, page).Left);
                        double transportDelta = Math.Abs(
                            BoundsRelativeTo(transportHeaderText, page).Left - BoundsRelativeTo(transportCell, page).Left);
                        double agentsDelta = Math.Abs(
                            BoundsRelativeTo(agentsHeaderText, page).Left - BoundsRelativeTo(agentsCell, page).Left);

                        Assert.IsTrue(serverDelta <= 2.0,
                            $"width={dipWidth}: MCP 'Server' column header misaligned from row cell by {serverDelta:F2} DIP.");
                        Assert.IsTrue(transportDelta <= 2.0,
                            $"width={dipWidth}: MCP 'Transport' column header misaligned from row cell by {transportDelta:F2} DIP.");
                        Assert.IsTrue(agentsDelta <= 2.0,
                            $"width={dipWidth}: MCP 'Agents' column header misaligned from row cell by {agentsDelta:F2} DIP.");
                    }
                }
                else
                {
                    Assert.IsTrue(serverList.ActualHeight >= 80,
                        $"width={dipWidth}: stacked MCP list pane is only {serverList.ActualHeight:F1} DIP high.");
                    Assert.IsTrue(serverDetail.ActualHeight > 120,
                        $"width={dipWidth}: stacked MCP detail pane is only {serverDetail.ActualHeight:F1} DIP high.");
                    if (dipWidth == 480)
                    {
                        Assert.IsTrue(serverDetailContent.ScrollableHeight > 0,
                            "MCP detail content should scroll when the narrow pane cannot show all of it.");
                    }
                    bool overlapsVertically = listBounds.Top < detailBounds.Bottom - 1 && detailBounds.Top < listBounds.Bottom - 1;
                    Assert.IsFalse(overlapsVertically,
                        $"width={dipWidth}: stacked MCP list and detail panes overlap ({listBounds}, {detailBounds}).");
                }

                var headerBottom = header.TransformToVisual(page).TransformPoint(new Windows.Foundation.Point(0, header.ActualHeight)).Y;
                var statusBottom = statusFilter.TransformToVisual(page).TransformPoint(new Windows.Foundation.Point(0, statusFilter.ActualHeight)).Y;
                var listTop = serverList.TransformToVisual(page).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;

                Assert.IsTrue(
                    statusBottom <= listTop + 1,
                    $"width={dipWidth}: Mcp_StatusFilter bottom ({statusBottom:F1}) overlapped Mcp_ServerList top ({listTop:F1}).");
                Assert.IsTrue(
                    headerBottom <= listTop + 1,
                    $"width={dipWidth}: McpContent bottom ({headerBottom:F1}) overlapped Mcp_ServerList top ({listTop:F1}).");
            }

            Assert.IsFalse(rowLayoutFailures.Count > 0,
                $"MCP row layout failures across supported widths:{Environment.NewLine}{string.Join(Environment.NewLine, rowLayoutFailures)}");
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_InAppShellAt480Px_AndByAgentAt1200Px_NoOverlapOrClippedHeader()
    {
        using var paths = new TestPathsScope();
        string antigravityConfig = Path.Combine(paths.UserProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(antigravityConfig)!);
        File.WriteAllText(
            antigravityConfig,
            """
            {
              "mcpServers": {
                "server-one": { "command": "cmd.exe", "args": ["/c", "echo", "1"] },
                "server-two": { "command": "cmd.exe", "args": ["/c", "echo", "2"] },
                "server-three": { "command": "cmd.exe", "args": ["/c", "echo", "3"] },
                "server-four": { "command": "cmd.exe", "args": ["/c", "echo", "4"] },
                "server-five": { "serverUrl": "https://mcp.example.test/five" }
              }
            }
            """);

        using var scope = new IsolatedStoreScope();
        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;
        double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;

        try
        {
            // 1. Mount inside AppShellComponent directly at narrow 480px to catch FilterBar overlap regressions
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(480 * scale),
                (int)Math.Round(850 * scale)));
            await WaitForUiAsync(180);

            await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 420);
            await ResetMcpPageFiltersAsync();

            var page = FindByAutomationId<FrameworkElement>("McpPage");
            var filterBar = FindByAutomationId<FrameworkElement>("Common_FilterBar");
            var serverList = FindByAutomationId<FrameworkElement>("Mcp_ServerList");
            var filterBounds = BoundsRelativeTo(filterBar, page);
            var listBounds = BoundsRelativeTo(serverList, page);
            Assert.IsTrue(filterBounds.Bottom <= listBounds.Top + 1,
                $"At 480px inside AppShellComponent, FilterBar ({filterBounds}) overlapped Mcp_ServerList ({listBounds}).");

            // 2. Resize to 1200x850 and verify unified view at medium desktop width (no ViewSelector, no TitleBar Rescan)
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1200 * scale),
                (int)Math.Round(850 * scale)));
            await WaitForUiAsync(300);

            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("TitleBar_Rescan"),
                "TitleBar must not contain the redundant Rescan button.");
            Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_ViewSelector"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_CheckUpdates"));

            // 3. Resize to wide 1400x850 and verify Search aligns cleanly with table column + FilterBar ComboBoxes + Sort headers
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1400 * scale),
                (int)Math.Round(850 * scale)));
            await WaitForUiAsync(300);

            var searchAlign = FindByAutomationId<AutoSuggestBox>("Mcp_SearchInput");
            var listAlign = FindByAutomationId<FrameworkElement>("Mcp_ServerList");
            var searchAlignBounds = BoundsRelativeTo(searchAlign, page);
            var listAlignBounds = BoundsRelativeTo(listAlign, page);
            Assert.IsTrue(Math.Abs(searchAlignBounds.Right - listAlignBounds.Right) <= 12,
                $"At 1400px, Mcp_SearchInput right edge ({searchAlignBounds.Right:F1}) must align closely with Mcp_ServerList ({listAlignBounds.Right:F1}).");

            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_Sort_server"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_Sort_transport"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_Sort_agents"));
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Sort_server"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Sort_server"), 160);

            var wideFilterBar = FindByAutomationId<FrameworkElement>("Common_FilterBar");
            var combos = Tree(wideFilterBar).OfType<ComboBox>().ToArray();
            Assert.AreEqual(3, combos.Length, "MCP FilterBar must contain Target, Transport, and Status ComboBoxes.");
            Assert.IsTrue(combos[0].ActualWidth >= 168, $"Target ComboBox should be >= 168px (actual {combos[0].ActualWidth:F1}).");
            Assert.IsTrue(combos[1].ActualWidth >= 180, $"Transport ComboBox should be >= 180px to fit 'Streamable HTTP' (actual {combos[1].ActualWidth:F1}).");
            Assert.IsTrue(combos[2].ActualWidth >= 148, $"Status ComboBox should be >= 148px (actual {combos[2].ActualWidth:F1}).");
            var b0 = BoundsRelativeTo(combos[0], wideFilterBar);
            var b1 = BoundsRelativeTo(combos[1], wideFilterBar);
            var b2 = BoundsRelativeTo(combos[2], wideFilterBar);
            Assert.IsTrue(b1.Left - b0.Right >= 12, $"Gap between Target and Transport must be >= 12px (actual {b1.Left - b0.Right:F1}).");
            Assert.IsTrue(b2.Left - b1.Right >= 12, $"Gap between Transport and Status must be >= 12px (actual {b2.Left - b1.Right:F1}).");
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_SelectiveTargetRemoval_AndCheckUpdatesSelfUpdate()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "test-mcp": {
                  "command": "npx",
                  "args": ["-y", "@demo/test-mcp@1.0.0"]
                }
              }
            }
            """);
        fixture.WriteCodexConfig(
            """
            [mcp_servers.test-mcp]
            command = "npx"
            args = ["-y", "@demo/test-mcp@1.0.0"]
            """);

        var fakeUpdates = new StubMcpUpdateService(item =>
            string.Equals(item.CanonicalId, "test-mcp", StringComparison.OrdinalIgnoreCase)
                ? new McpUpdateCheckResult(
                    item.CanonicalId,
                    McpUpdateStatus.UpdateAvailable,
                    McpPackageEcosystem.Npm,
                    "@demo/test-mcp",
                    "1.0.0",
                    "2.1.0",
                    "Update: v2.1.0",
                    "Pinned 1.0.0 -> latest 2.1.0",
                    DateTimeOffset.UtcNow)
                : new McpUpdateCheckResult(
                    item.CanonicalId,
                    McpUpdateStatus.UpToDate,
                    McpPackageEcosystem.None,
                    null,
                    null,
                    null,
                    "Ready",
                    null,
                    DateTimeOffset.UtcNow));

        using var scope = new IsolatedStoreScope();
        try
        {
            await MountAsync(fixture.CreatePage(scope.Store, fakeUpdates));
            await WaitForElementAsync<FrameworkElement>("Mcp_Card_test-mcp");

            // 1. Check updates reveals Update to v2.1.0 button and updates both target configs
            await InvokeAsync(FindByAutomationId<Button>("Mcp_CheckUpdates"), 280);
            var updateBtn = await WaitForElementAsync<Button>("Mcp_Update_test-mcp");
            await InvokeAsync(updateBtn, 320);

            Assert.IsTrue(File.ReadAllText(fixture.AntigravityConfigPath).Contains("@demo/test-mcp@2.1.0", StringComparison.Ordinal),
                "Updating MCP must bump pinned package version in Antigravity config.");
            Assert.IsTrue(File.ReadAllText(fixture.CodexConfigPath).Contains("@demo/test-mcp@2.1.0", StringComparison.Ordinal),
                "Updating MCP must bump pinned package version in Codex config.");

            // 2. Selective target removal: uncheck Codex -> remove only Antigravity
            await InvokeAsync(FindByAutomationId<Button>("Mcp_Overflow_test-mcp"), 140);
            var removeMenuItem = await WaitForElementAsync<MenuFlyoutItem>("Mcp_Remove_test-mcp", includePopups: true);
            await InvokeAsync(removeMenuItem, 240);

            var removeDialog = await WaitForElementAsync<ContentDialog>("McpRemove_Dialog", includePopups: true);
            var codexCheck = await WaitForElementAsync<CheckBox>("McpRemove_Target_global_codex", includePopups: true);
            await SetCheckBoxAsync(codexCheck, false, 140);
            await ClickDialogButtonAsync(removeDialog, "Remove", settleMs: 320);

            Assert.IsFalse(File.ReadAllText(fixture.AntigravityConfigPath).Contains("test-mcp", StringComparison.Ordinal),
                "Checked target (Antigravity) must be removed.");
            Assert.IsTrue(File.ReadAllText(fixture.CodexConfigPath).Contains("test-mcp", StringComparison.Ordinal),
                "Unchecked target (Codex) must remain intact.");
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_InitialLoad_ShowsPinnedAndCachedVersionsWithoutChecks()
    {
        using var fixture = new McpTestFixture();
        using var scope = new IsolatedStoreScope();
        fixture.WriteAntigravityConfig("""
            { "mcpServers": {
              "unknown-pkg": { "command": "uvx", "args": ["--exclude-newer=1s", "aurequo-no-local-fixture", "stdio"] },
              "fixed-pkg": { "command": "npx", "args": ["-y", "@demo/fixed@1.2.3"] },
              "floating-pkg": { "command": "npx", "args": ["-y", "@demo/floating"] }
            } }
            """);
        var scan = await fixture.Scanner.ScanAsync(scope.Store.GetSnapshot().Settings, CancellationToken.None);
        var cached = new McpUpdateCheckResult("floating-pkg", McpUpdateStatus.UpToDate,
            McpPackageEcosystem.Npm, "@demo/floating", null, "3.2.0", "cached", null, DateTimeOffset.UtcNow);
        McpVersionCache.Save(scan.Items, new Dictionary<string, McpUpdateCheckResult> { [cached.CanonicalId] = cached }, fixture.CachePath);
        int checks = 0;
        await MountAsync(fixture.CreatePage(scope.Store, new StubMcpUpdateService(item =>
        {
            checks++;
            return cached with { CanonicalId = item.CanonicalId, Status = McpUpdateStatus.Error, LatestVersion = null };
        })));
        await ResetMcpPageFiltersAsync();
        var pinned = await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_fixed-pkg_CheckBadge");
        var floating = await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_floating-pkg_CheckBadge");
        Assert.IsTrue(UiTestHarness.Tree(pinned).OfType<TextBlock>().Any(t => t.Text == "v1.2.3"));
        Assert.IsTrue(UiTestHarness.Tree(floating).OfType<TextBlock>().Any(t => t.Text == "v3.2.0"));
        var unknown = await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_unknown-pkg_CheckBadge");
        Assert.IsTrue(UiTestHarness.Tree(unknown).OfType<TextBlock>().Any(t => t.Text == "v…"));
        Assert.AreEqual(0, checks);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_UpdateSummaryBar"));
        await InvokeAsync(FindByAutomationId<Button>("Mcp_CheckUpdates"), 300);
        var clear = await WaitForElementAsync<Button>("Mcp_ClearCheckResults");
        floating = await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_floating-pkg_CheckBadge");
        Assert.IsTrue(UiTestHarness.Tree(floating).OfType<TextBlock>().Any(t => t.Text == "v3.2.0"));
        await InvokeAsync(clear, 250);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_UpdateSummaryBar"));
        floating = await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_floating-pkg_CheckBadge");
        Assert.IsTrue(UiTestHarness.Tree(floating).OfType<TextBlock>().Any(t => t.Text == "v3.2.0"));
    }

    [UITestMethod]
    public async Task McpPage_CheckUpdates_ShowsPerRowBadges_SummaryActions_DiagnosticsCard_AndPinRecheck()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "floating-pkg": {
                  "command": "npx",
                  "args": ["-y", "@demo/floating"]
                },
                "broken-pkg": {
                  "command": "npx",
                  "args": ["-y", "@demo/missing-pkg@1.0.0"]
                }
              }
            }
            """);

        var fakeUpdates = new StubMcpUpdateService(item =>
            string.Equals(item.CanonicalId, "floating-pkg", StringComparison.OrdinalIgnoreCase)
                ? new McpUpdateCheckResult(
                    item.CanonicalId,
                    McpUpdateStatus.UpToDate,
                    McpPackageEcosystem.Npm,
                    "@demo/floating",
                    PinnedVersion: null,
                    LatestVersion: "3.2.0",
                    "v3.2.0 · npm (auto)",
                    "Uses floating latest npm release (current latest: 3.2.0).",
                    DateTimeOffset.UtcNow)
                : new McpUpdateCheckResult(
                    item.CanonicalId,
                    McpUpdateStatus.Error,
                    McpPackageEcosystem.Npm,
                    "@demo/missing-pkg",
                    PinnedVersion: "1.0.0",
                    LatestVersion: null,
                    "Package not found",
                    "npm package '@demo/missing-pkg' could not be resolved from registry.",
                    DateTimeOffset.UtcNow));

        using var scope = new IsolatedStoreScope();
        try
        {
            await MountAsync(fixture.CreatePage(scope.Store, fakeUpdates));
            await ResetMcpPageFiltersAsync();
            await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_floating-pkg");

            await InvokeAsync(FindByAutomationId<Button>("Mcp_CheckUpdates"), 300);

            // 1. Summary bar & per-row check badges
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_UpdateSummaryBar"));
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_floating-pkg_CheckBadge"));
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_broken-pkg_CheckBadge"));

            // 2. View issues filters and selects broken-pkg, showing full diagnostics card + Edit config + Recheck button
            var viewIssuesBtn = await WaitForElementAsync<Button>("Mcp_ViewIssues");
            await InvokeAsync(viewIssuesBtn, 260);
            Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_CheckCard_broken-pkg"));
            var issueDetail = FindByAutomationId<TextBlock>("Mcp_CheckDetail_broken-pkg");
            Assert.IsTrue(issueDetail.Text.Contains("@demo/missing-pkg", StringComparison.Ordinal));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_FixEdit_broken-pkg"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_Recheck_broken-pkg"));

            // 3. Toggle back to show all, select floating-pkg, and Pin v3.2.0
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ViewIssues"), 220);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_ServerRow_floating-pkg"), 220);
            var pinBtn = await WaitForElementAsync<Button>("Mcp_Pin_floating-pkg");
            await InvokeAsync(pinBtn, 320);

            Assert.IsTrue(File.ReadAllText(fixture.AntigravityConfigPath).Contains("@demo/floating@3.2.0", StringComparison.Ordinal),
                "Pinning floating npm package must write @3.2.0 into Antigravity config.");
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task McpPage_MultiSelect_BulkInstall_BulkSync_AndBulkDelete()
    {
        using var fixture = new McpTestFixture();
        fixture.WriteAntigravityConfig(
            """
            {
              "mcpServers": {
                "context7": {
                  "command": "npx",
                  "args": ["-y", "@upstash/context7-mcp"]
                },
                "docs-http": {
                  "serverUrl": "https://mcp.example.test/v2"
                }
              }
            }
            """);
        fixture.WriteCodexConfig(
            """
            model = "gpt-5"

            [mcp_servers."docs-http"]
            url = "https://mcp.example.test/v1"
            enabled = true
            """);
        fixture.WriteAntigravityPluginConfig(
            "demo-plugin",
            """
            {
              "mcpServers": {
                "plugin-readonly": {
                  "command": "node",
                  "args": ["plugin.js"]
                }
              }
            }
            """);

        using var scope = new IsolatedStoreScope(configureSettings: s => s with { ShowBuiltInMcps = true });

        try
        {
            await MountAsync(fixture.CreatePage(scope.Store), settleMs: 360);
            await ResetMcpPageFiltersAsync();

            // 1. Enter Select mode -> Select all -> Cancel -> Re-enter Select mode
            await EnterMcpSelectModeAsync();
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_SelectAll"));
            Assert.IsFalse(FindByAutomationId<Button>("Mcp_BulkInstall").IsEnabled);
            Assert.IsFalse(FindByAutomationId<Button>("Mcp_BulkSync").IsEnabled);
            Assert.IsFalse(FindByAutomationId<Button>("Mcp_BulkDelete").IsEnabled);

            await InvokeAsync(FindByAutomationId<Button>("Mcp_SelectAll"), 160);
            Assert.IsTrue(FindByAutomationId<Button>("Mcp_BulkInstall").IsEnabled);

            await InvokeAsync(FindByAutomationId<Button>("Mcp_CancelSelect"), 160);
            Assert.IsNotNull(TryFindByAutomationId<Button>("Mcp_SelectMode"));

            // 2. Select context7 + docs-http + plugin-readonly -> Install to Codex (only context7 installed; docs-http NOT overwritten)
            await EnterMcpSelectModeAsync();
            await InvokeAsync(FindByAutomationId<Button>("Mcp_SelectAll"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkInstall"), 220);

            var installDialog = await WaitForElementAsync<ContentDialog>("Mcp_BulkDialog", includePopups: true);
            await SetCheckBoxAsync(FindByAutomationId<CheckBox>("Mcp_BulkTarget_global_codex", includePopups: true), true, 140);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkConfirmButton", includePopups: true), 340);

            string codexAfterInstall = File.ReadAllText(fixture.CodexConfigPath);
            Assert.IsTrue(codexAfterInstall.Contains("context7", StringComparison.Ordinal), "Bulk Install to… must add missing context7 to Codex.");
            Assert.IsTrue(codexAfterInstall.Contains("https://mcp.example.test/v1", StringComparison.Ordinal), "Bulk Install to… must NOT overwrite existing docs-http on Codex.");
            Assert.IsFalse(codexAfterInstall.Contains("plugin-readonly", StringComparison.Ordinal), "Built-in read-only MCP must be skipped by bulk Install to….");

            // 3. Select docs-http -> Bulk Sync to Codex (overwrites /v1 with /v2)
            await EnterMcpSelectModeAsync();
            await SetCheckBoxAsync(await WaitForElementAsync<CheckBox>("Mcp_ServerRow_docs-http_Check"), true, 140);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkSync"), 220);

            await WaitForElementAsync<ContentDialog>("Mcp_BulkDialog", includePopups: true);
            await SetCheckBoxAsync(FindByAutomationId<CheckBox>("Mcp_BulkTarget_global_codex", includePopups: true), true, 140);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkConfirmButton", includePopups: true), 340);

            string codexAfterSync = File.ReadAllText(fixture.CodexConfigPath);
            Assert.IsTrue(codexAfterSync.Contains("https://mcp.example.test/v2", StringComparison.Ordinal), "Bulk Sync must overwrite docs-http on Codex with primary /v2 definition.");

            // 4. Select context7 + docs-http -> Bulk Delete (targets pre-checked; uncheck Antigravity so only Codex is removed)
            await EnterMcpSelectModeAsync();
            await SetCheckBoxAsync(await WaitForElementAsync<CheckBox>("Mcp_ServerRow_context7_Check"), true, 140);
            await SetCheckBoxAsync(await WaitForElementAsync<CheckBox>("Mcp_ServerRow_docs-http_Check"), true, 140);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkDelete"), 220);

            await WaitForElementAsync<ContentDialog>("Mcp_BulkDialog", includePopups: true);
            var agDeleteBox = FindByAutomationId<CheckBox>("Mcp_BulkTarget_global_antigravity", includePopups: true);
            var codexDeleteBox = FindByAutomationId<CheckBox>("Mcp_BulkTarget_global_codex", includePopups: true);
            Assert.AreEqual(true, agDeleteBox.IsChecked, "Bulk Delete must pre-check installed writable targets.");
            Assert.AreEqual(true, codexDeleteBox.IsChecked, "Bulk Delete must pre-check installed writable targets.");
            await SetCheckBoxAsync(agDeleteBox, false, 140);
            await InvokeAsync(FindByAutomationId<Button>("Mcp_BulkConfirmButton", includePopups: true), 340);

            string codexAfterDelete = File.ReadAllText(fixture.CodexConfigPath);
            string agAfterDelete = File.ReadAllText(fixture.AntigravityConfigPath);
            Assert.IsFalse(codexAfterDelete.Contains("context7", StringComparison.Ordinal));
            Assert.IsFalse(codexAfterDelete.Contains("docs-http", StringComparison.Ordinal));
            Assert.IsTrue(agAfterDelete.Contains("context7", StringComparison.Ordinal), "Unchecked Antigravity target must be preserved.");
            Assert.IsTrue(agAfterDelete.Contains("docs-http", StringComparison.Ordinal), "Unchecked Antigravity target must be preserved.");
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }

        static async Task EnterMcpSelectModeAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                if (TryFindByAutomationId<Button>("Mcp_SelectMode") is { IsEnabled: true } btn)
                {
                    await InvokeAsync(btn, 180);
                    if (TryFindByAutomationId<Button>("Mcp_SelectAll") is not null)
                    {
                        return;
                    }
                }
                await WaitForUiAsync(80);
            }
            Assert.Fail("Timed out waiting for Mcp_SelectMode to become enabled and enter select mode.");
        }
    }

    private sealed class StubMcpUpdateService(Func<McpInventoryItem, McpUpdateCheckResult> selector) : IMcpUpdateService
    {
        private readonly McpUpdateService _inner = new(enableNetwork: false);

        public Task<IReadOnlyDictionary<string, McpUpdateCheckResult>> CheckUpdatesAsync(
            IReadOnlyList<McpInventoryItem> items,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<string, McpUpdateCheckResult> dict = items.ToDictionary(
                item => item.CanonicalId,
                selector,
                StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(dict);
        }

        public Task<McpUpdateCheckResult> CheckSingleServerAsync(
            McpInventoryItem item,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(selector(item));

        public McpServerDefinition? BuildUpdatedDefinition(McpServerDefinition current, McpUpdateCheckResult checkResult) =>
            _inner.BuildUpdatedDefinition(current, checkResult);

        public McpServerDefinition? BuildPinnedDefinition(McpServerDefinition current, McpUpdateCheckResult checkResult) =>
            _inner.BuildPinnedDefinition(current, checkResult);
    }

    private static async Task SetCheckBoxAsync(CheckBox checkBox, bool isChecked, int settleMs = 150)
    {
        if (checkBox.IsChecked == isChecked)
        {
            return;
        }

        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(checkBox);
        if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
        {
            toggleProvider.Toggle();
        }
        else
        {
            checkBox.IsChecked = isChecked;
        }

        await WaitForUiAsync(settleMs);
    }

    private static async Task ResetMcpPageFiltersAsync()
    {
        if (TryFindByAutomationId<AutoSuggestBox>("Mcp_SearchInput") is { } search && !string.IsNullOrEmpty(search.Text))
        {
            await SetAutoSuggestTextAsync(search, string.Empty, submit: false, settleMs: 140);
        }

        foreach (string filterId in new[] { "Mcp_TargetFilter", "Mcp_TransportFilter", "Mcp_StatusFilter" })
        {
            if (TryFindByAutomationId<ComboBox>(filterId) is { } combo && combo.Items.Count > 0 && combo.SelectedIndex != 0)
            {
                await SelectComboAsync(combo, 0, 120);
            }
        }
    }

    [UITestMethod]
    public async Task QuickSetupDialog_FreshInstall_ReplacesBanner_ConfiguresAgentsAndPersists()
    {
        using var paths = new TestPathsScope();
        using var scope = new IsolatedStoreScope(configureSettings: s => s with { HasCompletedInitialSetup = false });
        Assert.IsTrue(scope.Store.IsFreshInstall, "Fresh temp settings path must be detected as a fresh install.");
        Assert.IsFalse(scope.Store.GetSnapshot().Settings.HasCompletedInitialSetup);

        try
        {
            await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 360);

            // Old MCP onboarding InfoBar is removed; 1-step QuickSetupDialog opens automatically on fresh install
            Assert.IsNull(TryFindByAutomationId<InfoBar>("Mcp_OnboardingBanner"),
                "Old Mcp_OnboardingBanner must be removed in favor of QuickSetupDialog.");

            var dialog = await WaitForElementAsync<ContentDialog>("QuickSetup_Dialog", includePopups: true);
            Assert.IsNotNull(dialog);

            // Change Zed visibility to Hidden right inside QuickSetupDialog and click Done
            var zedCombo = await WaitForElementAsync<ComboBox>("QuickSetup_AgentMode_zed", includePopups: true);
            zedCombo.SelectedIndex = 2; // Hidden
            await WaitForUiAsync(150);

            var doneBtn = await WaitForElementAsync<Button>("QuickSetup_DoneButton", includePopups: true);
            await InvokeAsync(doneBtn, 320);

            Assert.IsTrue(scope.Store.GetSnapshot().Settings.HasCompletedInitialSetup,
                "Completing Quick Setup must persist HasCompletedInitialSetup = true.");
            Assert.AreEqual(Aurequo.Core.Models.AgentVisibilityMode.Hidden,
                scope.Store.GetSnapshot().Settings.GetAgentVisibility(Aurequo.Core.Models.AgentCatalog.KeyZed),
                "Agent visibility selected in Quick Setup Dialog must persist.");
            Assert.IsNull(TryFindByAutomationId<ContentDialog>("QuickSetup_Dialog", includePopups: true));

            // Existing v1.0.2 settings.json upgrade must NOT auto-open QuickSetupDialog
            string upgradePath = Path.Combine(scope.TempDir, "upgrade-settings.json");
            File.WriteAllText(upgradePath, """{ "Theme": "Dark" }""");
            var upgradedSvc = new Aurequo.Core.Services.AppSettingsService(upgradePath);
            Assert.IsFalse(upgradedSvc.IsFreshInstall);
            Assert.IsTrue(upgradedSvc.Current.HasCompletedInitialSetup,
                "Existing settings.json files without HasCompletedInitialSetup must default to completed.");

            // Settings -> Run initial setup button reopens QuickSetupDialog on demand
            scope.Store.RequestNavigate(AppRoute.Settings);
            await WaitForElementAsync<FrameworkElement>("SettingsPage");
            await WaitForUiAsync(260);
            var runSetupBtn = await WaitForElementAsync<Button>("Setting_Agents_RunSetupButton");
            await InvokeAsync(runSetupBtn, 300);
            Assert.IsNotNull(await WaitForElementAsync<ContentDialog>("QuickSetup_Dialog", includePopups: true),
                "Clicking Run initial setup in Settings must reopen QuickSetupDialog.");
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    private sealed class McpTestFixture : IDisposable
    {
        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private readonly HttpClient _httpClient;

        public string RootDir { get; }
        public string UserProfileDir { get; }
        public string AppDataDir { get; }
        public string StashPath { get; }
        public string AntigravityConfigPath => Path.Combine(UserProfileDir, ".gemini", "config", "mcp_config.json");
        public string CodexConfigPath => Path.Combine(UserProfileDir, ".codex", "config.toml");

        public McpStashStore StashStore { get; }
        public McpScannerService Scanner { get; }
        public McpSyncService Sync { get; }
        public List<string> OpenedConfigFiles { get; } = [];

        public McpTestFixture(HttpMessageHandler? httpHandler = null)
        {
            RootDir = Path.Combine(UiTestHarness.TestTempRoot, "mcp-" + Guid.NewGuid().ToString("N"));
            UserProfileDir = Path.Combine(RootDir, "profile");
            AppDataDir = Path.Combine(RootDir, "appdata");
            StashPath = Path.Combine(RootDir, "localappdata", "Aurequo", "mcp-stash.json");

            Directory.CreateDirectory(UserProfileDir);
            Directory.CreateDirectory(AppDataDir);
            Directory.CreateDirectory(Path.GetDirectoryName(StashPath)!);

            _httpClient = httpHandler is not null
                ? new HttpClient(httpHandler, disposeHandler: true)
                : new HttpClient(new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))), disposeHandler: true);

            StashStore = new McpStashStore(StashPath);
            Scanner = new McpScannerService(
                stashStore: StashStore,
                userProfileOverride: UserProfileDir,
                appDataOverride: AppDataDir);
            Sync = new McpSyncService(
                stashStore: StashStore,
                httpClient: _httpClient,
                userProfileOverride: UserProfileDir);
        }

        public void WriteAntigravityConfig(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AntigravityConfigPath)!);
            File.WriteAllText(AntigravityConfigPath, json, Utf8NoBom);
        }

        public void WriteCodexConfig(string toml)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CodexConfigPath)!);
            File.WriteAllText(CodexConfigPath, toml, Utf8NoBom);
        }

        public void WriteAntigravityPluginConfig(string pluginName, string json)
        {
            string path = Path.Combine(UserProfileDir, ".gemini", "config", "plugins", pluginName, "mcp_config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json, Utf8NoBom);
        }

        public string CachePath => Path.Combine(RootDir, "versions.txt");
        public McpPage CreatePage(AppStore store, IMcpUpdateService? updateService = null) =>
            new(store, Scanner, Sync, path => OpenedConfigFiles.Add(path), updateService, CachePath);

        public void Dispose()
        {
            _httpClient.Dispose();
            try
            {
                if (Directory.Exists(RootDir))
                {
                    Directory.Delete(RootDir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }
}

using System.Text;
using Aurequo.App.Components;
using Aurequo.App.Components.Pages;
using Aurequo.App.Components.Tray;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BackdropAndTrayUiTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("System", false, ElementTheme.Light)]
    [DataRow("System", true, ElementTheme.Dark)]
    [DataRow("Light", true, ElementTheme.Light)]
    [DataRow("Dark", false, ElementTheme.Dark)]
    [DataRow(null, true, ElementTheme.Dark)]
    public void ResolveTheme_FollowsSystemOnlyWhenRequested(string? setting, bool osIsDark, ElementTheme expected)
    {
        Assert.AreEqual(expected, SystemTheme.ResolveTheme(setting, osIsDark));
    }

    [UITestMethod]
    public async Task AutoThemeSwitch_BidirectionalLightToDarkAndDarkToLight_UpdatesBackdropAndTitleBar()
    {
        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            Theme = "System",
            Backdrop = AurequoTokens.BackdropAcrylicBaseLabel,
            KeepBackdropLitWhenInactive = true
        });
        using var paths = new TestPathsScope();

        SystemTheme.SetOverrideForTest(false); // Start in Light OS mode
        var probe = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Auto-Theme Bidirectional Probe",
                Width = 960,
                Height = 680,
                Backdrop = AurequoTokens.ToBackdropChoice(
                    AurequoTokens.BackdropAcrylicBaseLabel,
                    keepLit: true,
                    theme: SystemTheme.ResolveTheme(scope.Store.GetSnapshot().Settings)),
                ActivateOnOpen = true
            },
            () => CreateHermeticShell(
                scope.Store,
                paths,
                renderMcpPage: () => Microsoft.UI.Reactor.Factories.Border(null).AutomationId("McpPage")));
        probe.Activate();

        try
        {
            await WaitForUiAsync(280);

            var rootFe = probe.NativeWindow.Content as FrameworkElement;
            Assert.IsNotNull(rootFe);
            var backdrop = probe.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(backdrop);

            // Initial Light state
            Assert.AreEqual(ElementTheme.Light, rootFe.RequestedTheme);
            Assert.AreEqual(ElementTheme.Light, backdrop.ThemeOverride);
            Assert.AreEqual(TitleBarTheme.Light, probe.AppWindow.TitleBar.PreferredTheme);

            // Simulate live OS switch: Light -> Dark (e.g. Auto Dark Mode)
            SystemTheme.SetOverrideForTest(true);
            await probe.Host.WaitForIdleAsync();
            await WaitForUiAsync(300);
            await probe.Host.WaitForIdleAsync();

            Assert.AreEqual(ElementTheme.Dark, rootFe.RequestedTheme, "Root RequestedTheme must follow OS Light -> Dark.");
            Assert.AreEqual(ElementTheme.Dark, backdrop.ThemeOverride, "Backdrop ThemeOverride must follow OS Light -> Dark.");
            Assert.AreEqual(TitleBarTheme.Dark, probe.AppWindow.TitleBar.PreferredTheme, "TitleBar must follow OS Light -> Dark.");

            // Simulate live OS switch: Dark -> Light
            SystemTheme.SetOverrideForTest(false);
            await probe.Host.WaitForIdleAsync();
            await WaitForUiAsync(300);
            await probe.Host.WaitForIdleAsync();

            Assert.AreEqual(ElementTheme.Light, rootFe.RequestedTheme, "Root RequestedTheme must follow OS Dark -> Light.");
            Assert.AreEqual(ElementTheme.Light, backdrop.ThemeOverride, "Backdrop ThemeOverride must follow OS Dark -> Light.");
            Assert.AreEqual(TitleBarTheme.Light, probe.AppWindow.TitleBar.PreferredTheme, "TitleBar must follow OS Dark -> Light.");
        }
        finally
        {
            SystemTheme.SetOverrideForTest(null);
            probe.Close();
        }
    }

    private sealed class HermeticMcpFixtureScope : IDisposable
    {
        public string RootDir { get; }
        public string UserProfileDir { get; }
        public string AppDataDir { get; }
        public string StashPath { get; }
        public string AntigravityConfigPath { get; }
        public string CodexConfigPath { get; }
        public string PluginConfigPath { get; }
        public McpStashStore StashStore { get; }
        public McpScannerService Scanner { get; }
        public McpSyncService Sync { get; }

        public HermeticMcpFixtureScope()
        {
            RootDir = Path.Combine(UiTestHarness.TestTempRoot, "mcp-" + Guid.NewGuid().ToString("N"));
            UserProfileDir = Path.Combine(RootDir, "profile");
            AppDataDir = Path.Combine(RootDir, "appdata");
            StashPath = Path.Combine(RootDir, "localappdata", "mcp-stash.json");

            AntigravityConfigPath = Path.Combine(UserProfileDir, ".gemini", "config", "mcp_config.json");
            CodexConfigPath = Path.Combine(UserProfileDir, ".codex", "config.toml");
            PluginConfigPath = Path.Combine(UserProfileDir, ".gemini", "config", "plugins", "demo-plugin", "mcp_config.json");

            Directory.CreateDirectory(Path.GetDirectoryName(AntigravityConfigPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(CodexConfigPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(PluginConfigPath)!);
            Directory.CreateDirectory(AppDataDir);
            Directory.CreateDirectory(Path.GetDirectoryName(StashPath)!);

            File.WriteAllText(
                AntigravityConfigPath,
                """
                {
                  "mcpServers": {
                    "microsoft-learn": {
                      "serverUrl": "https://learn.microsoft.com/api/mcp"
                    }
                  }
                }
                """,
                new UTF8Encoding(false));

            File.WriteAllText(
                CodexConfigPath,
                """
                model = "o3"

                [mcp_servers.context7]
                command = "npx"
                args = ["-y", "@upstash/context7-mcp"]
                enabled = true

                [mcp_servers.node_repl]
                command = "C:\\Program Files\\WindowsApps\\OpenAI.Codex_1.0.0\\node_repl.exe"
                enabled = true
                """,
                new UTF8Encoding(false));

            File.WriteAllText(
                PluginConfigPath,
                """
                {
                  "mcpServers": {
                    "plugin-helper": {
                      "command": "agy-node",
                      "args": ["helper.js"]
                    }
                  }
                }
                """,
                new UTF8Encoding(false));

            StashStore = new McpStashStore(StashPath);
            Scanner = new McpScannerService(
                stashStore: StashStore,
                userProfileOverride: UserProfileDir,
                appDataOverride: AppDataDir,
                stashPathOverride: StashPath);
            Sync = new McpSyncService(
                stashStore: StashStore,
                userProfileOverride: UserProfileDir,
                stashPathOverride: StashPath);
        }

        public void Dispose()
        {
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

    [UITestMethod]
    public async Task SettingsBackdrop_AllSixPresets_AndKeepLit_UpdateMainWindowAndSeamlessChrome()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(
            scope.Store,
            paths,
            renderMcpPage: () => Microsoft.UI.Reactor.Factories.Border(null).AutomationId("McpPage")));

        scope.Store.RequestNavigate(AppRoute.Settings);
        var initialSettingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(initialSettingsPage);

        var probe = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Backdrop 6-Preset Probe",
                Width = 960,
                Height = 680,
                Backdrop = scope.Store.GetSnapshot().Settings.ToBackdropChoice(),
                ActivateOnOpen = true
            },
            () => CreateHermeticShell(
                scope.Store,
                paths,
                renderMcpPage: () => Microsoft.UI.Reactor.Factories.Border(null).AutomationId("McpPage")));
        probe.Activate();

        try
        {
            await WaitForUiAsync(280);

            var backdropCombo = FindByAutomationId<ComboBox>("Setting_Backdrop");
            Assert.AreEqual(6, backdropCombo.Items.Count, "Window backdrop must expose all 6 presets.");

            var expectedPresets = new (int Index, string Label, BackdropPreset Preset)[]
            {
                (0, AurequoTokens.BackdropNoneLabel, BackdropPreset.None),
                (1, AurequoTokens.BackdropMicaLabel, BackdropPreset.Mica),
                (2, AurequoTokens.BackdropMicaAltLabel, BackdropPreset.MicaAlt),
                (3, AurequoTokens.BackdropAcrylicBaseLabel, BackdropPreset.AcrylicBase),
                (4, AurequoTokens.BackdropAcrylicThinLabel, BackdropPreset.AcrylicThin),
                (5, AurequoTokens.BackdropGlassLabel, BackdropPreset.Glass)
            };

            AurequoSystemBackdrop? windowBackdrop = null;
            foreach (var (index, label, preset) in expectedPresets)
            {
                await SelectComboAsync(backdropCombo, index, 260);
                Assert.AreEqual(label, scope.Store.GetSnapshot().Settings.Backdrop);

                var custom = probe.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
                Assert.IsNotNull(custom, $"Preset '{label}' must retain the window's backdrop instance.");
                windowBackdrop ??= custom;
                Assert.AreSame(windowBackdrop, custom);
                Assert.AreEqual(preset, custom.Preset);
                Assert.IsTrue(custom.KeepLitWhenInactive, "KeepLitWhenInactive defaults to true.");
            }

            // Switch to Acrylic (Thin) and toggle KeepBackdropLitWhenInactive OFF -> ON
            await SelectComboAsync(backdropCombo, 4, 240);
            // Cross-family transition Acrylic -> Mica -> None -> AcrylicThin must settle with veil collapsed
            await SelectComboAsync(backdropCombo, 1, 320); // Mica
            await SelectComboAsync(backdropCombo, 0, 260); // None
            await SelectComboAsync(backdropCombo, 4, 340); // AcrylicThin
            var veilAfterSwitch = TreeIncludingCollapsed(probe.NativeWindow.Content).OfType<Border>()
                .FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "Shell_BackdropTransitionVeil");
            Assert.IsNotNull(veilAfterSwitch, "Shell_BackdropTransitionVeil must remain mounted.");
            Assert.AreEqual(Visibility.Collapsed, veilAfterSwitch.Visibility,
                "Backdrop transition veil must collapse cleanly after cross-family switches.");

            var keepLitToggle = FindByAutomationId<ToggleSwitch>("Setting_KeepBackdropLit");
            Assert.IsTrue(keepLitToggle.IsOn);

            await ToggleAsync(keepLitToggle, false, 260);
            Assert.IsFalse(scope.Store.GetSnapshot().Settings.KeepBackdropLitWhenInactive);
            var unlitBackdrop = probe.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(unlitBackdrop);
            Assert.AreEqual(BackdropPreset.AcrylicThin, unlitBackdrop.Preset);
            Assert.IsFalse(unlitBackdrop.KeepLitWhenInactive);

            await ToggleAsync(keepLitToggle, true, 260);
            var litBackdrop = probe.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(litBackdrop);
            Assert.AreEqual(BackdropPreset.AcrylicThin, litBackdrop.Preset);
            Assert.IsTrue(litBackdrop.KeepLitWhenInactive);

            // Verify seamless TitleBar + NavigationView chrome (no opaque/double-layer pane background overrides)
            var probeRoot = probe.NativeWindow.Content;
            var probeElements = Tree(probeRoot).ToArray();
            var navView = probeElements.OfType<NavigationView>().FirstOrDefault(n => AutomationProperties.GetAutomationId(n) == "MainNavigation");
            Assert.IsNotNull(navView, "MainNavigation must be mounted in AppShellComponent.");
            Assert.IsTrue(
                navView.Background is null or Microsoft.UI.Xaml.Media.SolidColorBrush { Color.A: 0 },
                "NavigationView root Background must remain unset or transparent so TitleBar and expanded pane share one backdrop.");
            foreach (string resKey in new[] { "NavigationViewExpandedPaneBackground", "NavigationViewDefaultPaneBackground", "NavigationViewContentBackground" })
            {
                if (navView.Resources.TryGetValue(resKey, out object? resValue) && resValue is Microsoft.UI.Xaml.Media.SolidColorBrush solid)
                {
                    Assert.AreEqual((byte)0, solid.Color.A, $"NavigationView resource '{resKey}' must remain transparent (A=0) to avoid a TitleBar/pane seam.");
                }
            }

            var contentSurface = probeElements.OfType<Border>().FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "Shell_ContentSurface");
            Assert.IsNotNull(contentSurface, "Shell_ContentSurface must wrap the NavigationHost content area.");
            Assert.IsNotNull(contentSurface.Background, "Shell_ContentSurface must carry a live theme-reactive Fluent surface brush.");
            Assert.AreEqual(8d, contentSurface.CornerRadius.TopLeft, 0.01);

            // Verify Light & Dark theme synchronization on TitleBar caption buttons + content surface
            var themeCombo = FindByAutomationId<ComboBox>("Setting_ThemeMode");
            await SelectComboAsync(themeCombo, 0, 240);
            Assert.AreEqual("Light", scope.Store.GetSnapshot().Settings.Theme);
            Assert.AreEqual(TitleBarTheme.Light, probe.AppWindow.TitleBar.PreferredTheme);

            await SelectComboAsync(themeCombo, 1, 240);
            Assert.AreEqual("Dark", scope.Store.GetSnapshot().Settings.Theme);
            Assert.AreEqual(TitleBarTheme.Dark, probe.AppWindow.TitleBar.PreferredTheme);
        }
        finally
        {
            probe.Close();
        }
    }

    [UITestMethod]
    public async Task SettingsWidgetBackdrop_IndependentOfMainWindow_AndNativeMenuHost()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();
        using var mcpFixture = new HermeticMcpFixtureScope();

        await MountAsync(CreateHermeticShell(
            scope.Store,
            paths,
            renderMcpPage: () => Microsoft.UI.Reactor.Factories.Border(null).AutomationId("McpPage")));
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        var widget = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Widget Backdrop 6-Preset Probe",
                Width = 420,
                Height = 620,
                Style = WindowStyle.None,
                Backdrop = scope.Store.GetSnapshot().Settings.ToWidgetBackdropChoice(),
                ActivateOnOpen = true
            },
            () => new TrayQuickFlyoutComponent(
                scope.Store,
                () => { },
                () => { },
                () => { },
                scanner: mcpFixture.Scanner,
                sync: mcpFixture.Sync));

        using var contextMenu = new TrayContextMenuComponent(scope.Store,
            () => { }, () => { }, () => { }, () => { }, () => { });

        widget.Activate();
        try
        {
            await WaitForUiAsync(280);

            // Default widget backdrop is Acrylic (Base) with KeepLitWhenInactive == true
            var initialWidgetBackdrop = widget.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(initialWidgetBackdrop);
            Assert.AreEqual(BackdropPreset.AcrylicBase, initialWidgetBackdrop.Preset);
            Assert.IsTrue(initialWidgetBackdrop.KeepLitWhenInactive);

            Assert.IsNull(contextMenu.Host.SystemBackdrop);
            Assert.IsFalse(contextMenu.Host.AppWindow.IsVisible);

            var widgetCombo = FindByAutomationId<ComboBox>("Setting_WidgetBackdrop");
            Assert.AreEqual(6, widgetCombo.Items.Count);

            var expectedPresets = new (int Index, string Label, BackdropPreset Preset)[]
            {
                (0, AurequoTokens.BackdropNoneLabel, BackdropPreset.None),
                (1, AurequoTokens.BackdropMicaLabel, BackdropPreset.Mica),
                (2, AurequoTokens.BackdropMicaAltLabel, BackdropPreset.MicaAlt),
                (3, AurequoTokens.BackdropAcrylicBaseLabel, BackdropPreset.AcrylicBase),
                (4, AurequoTokens.BackdropAcrylicThinLabel, BackdropPreset.AcrylicThin),
                (5, AurequoTokens.BackdropGlassLabel, BackdropPreset.Glass)
            };

            AurequoSystemBackdrop? widgetBackdrop = null;
            foreach (var (index, label, preset) in expectedPresets)
            {
                await SelectComboAsync(widgetCombo, index, 240);
                Assert.AreEqual(label, scope.Store.GetSnapshot().Settings.WidgetBackdrop);
                Assert.AreEqual(AurequoTokens.BackdropMicaLabel, scope.Store.GetSnapshot().Settings.Backdrop, "Changing WidgetBackdrop must not mutate Window Backdrop.");

                var active = widget.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
                Assert.IsNotNull(active);
                widgetBackdrop ??= active;
                Assert.AreSame(widgetBackdrop, active);
                Assert.AreEqual(preset, active.Preset);
            }

            // Changing Window Backdrop must leave Widget Backdrop unaffected
            var windowCombo = FindByAutomationId<ComboBox>("Setting_Backdrop");
            await SelectComboAsync(windowCombo, 2, 240);
            Assert.AreEqual(AurequoTokens.BackdropMicaAltLabel, scope.Store.GetSnapshot().Settings.Backdrop);
            Assert.AreEqual(AurequoTokens.BackdropGlassLabel, scope.Store.GetSnapshot().Settings.WidgetBackdrop);
            var stillGlass = widget.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(stillGlass);
            Assert.AreEqual(BackdropPreset.Glass, stillGlass.Preset);

            contextMenu.Show(new Windows.Graphics.PointInt32(300, 300));
            await WaitForUiAsync(300);
            Assert.IsTrue(contextMenu.Menu!.IsOpen);
            Assert.IsNull(contextMenu.Host.SystemBackdrop);
        }
        finally
        {
            widget.Close();
        }
    }

    [UITestMethod]
    public async Task TrayQuickFlyout_FilterPills_QuickToggleStashRestore_BuiltInLock_AndSkillBanner()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            ShowBuiltInMcps = false
        });
        using var mcpFixture = new HermeticMcpFixtureScope();

        int openMainCount = 0;
        int openSettingsCount = 0;
        int openSkillsCount = 0;
        int exitCount = 0;

        await MountAsync(new TrayQuickFlyoutComponent(
            scope.Store,
            onOpenMain: () => openMainCount++,
            onOpenSettings: () => openSettingsCount++,
            onExit: () => exitCount++,
            scanner: mcpFixture.Scanner,
            sync: mcpFixture.Sync,
            onOpenSkills: () => openSkillsCount++), settleMs: 400);

        // 1. Agent filter ComboBox + Check updates button rendered on MCP Servers tab
        var mcpAgentFilter = await WaitForElementAsync<ComboBox>("Tray_McpAgentFilter");
        var mcpCheckUpdates = await WaitForElementAsync<Button>("Tray_McpCheckUpdates");
        Assert.IsNotNull(mcpAgentFilter);
        Assert.IsNotNull(mcpCheckUpdates);

        // Built-ins hidden when ShowBuiltInMcps == false
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpReadOnly_node-repl"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_node-repl"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpReadOnly_plugin-helper"));

        // 2. Filter to Antigravity via dropdown -> only Antigravity server visible
        int agIdx = mcpAgentFilter.Items
            .Select((item, idx) => (Label: GetComboItemLabel(item), Index: idx))
            .First(x => x.Label.Contains("Antigravity", StringComparison.OrdinalIgnoreCase)).Index;
        await SelectComboAsync(mcpAgentFilter, agIdx, 220);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_microsoft-learn"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_context7"));

        // 3. Toggle Antigravity MCP OFF -> stashes into temp stash & removes from live temp config
        var agToggle = FindByAutomationId<ToggleSwitch>("Tray_McpToggle_microsoft-learn");
        Assert.IsTrue(agToggle.IsOn);
        var agRowIcon = await WaitForElementAsync<FrameworkElement>("Tray_McpAgentIcon_microsoft-learn");
        Assert.IsTrue(Tree(agRowIcon).OfType<Image>().Any(), "Tray MCP row must display an agent brand icon.");

        await ToggleAsync(agToggle, false, 350);
        Assert.IsFalse(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_microsoft-learn").IsOn);
        CollectionAssert.Contains(Texts(), "Disabled (Stashed)");

        string liveAfterDisable = File.ReadAllText(mcpFixture.AntigravityConfigPath);
        Assert.IsFalse(liveAfterDisable.Contains("microsoft-learn", StringComparison.Ordinal), "Disabled JSON server must be removed from live config.");
        Assert.IsTrue(File.Exists(mcpFixture.StashPath), "Disabled JSON server must be saved to stash file.");
        Assert.IsTrue(File.ReadAllText(mcpFixture.StashPath).Contains("microsoft-learn", StringComparison.Ordinal));

        // 4. Toggle Antigravity MCP ON -> restores verbatim to live temp config
        await ToggleAsync(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_microsoft-learn"), true, 350);
        Assert.IsTrue(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_microsoft-learn").IsOn);
        string liveAfterEnable = File.ReadAllText(mcpFixture.AntigravityConfigPath);
        Assert.IsTrue(liveAfterEnable.Contains("microsoft-learn", StringComparison.Ordinal));
        Assert.IsTrue(liveAfterEnable.Contains("https://learn.microsoft.com/api/mcp", StringComparison.Ordinal));

        // 5. Switch back to All and enable ShowBuiltInMcps -> read-only built-in shows badge & no toggle
        await SelectComboAsync(mcpAgentFilter, 0, 220);
        scope.Store.UpdateSettings(s => s with { ShowBuiltInMcps = true });
        await WaitForUiAsync(400);

        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Tray_McpReadOnly_node-repl"));
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Tray_McpToggle_node-repl"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Tray_McpReadOnly_plugin-helper"));
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Tray_McpToggle_plugin-helper"));

        // 6. Conditional Skill Updates Banner
        Assert.IsNull(TryFindByAutomationId<Button>("Tray_SkillUpdatesBanner"));
        scope.Store.SetSkillUpdatesAvailableCount(2);
        await WaitForUiAsync(240);

        var banner = await WaitForElementAsync<Button>("Tray_SkillUpdatesBanner");
        CollectionAssert.Contains(Texts(), "2 skill updates ready");
        await InvokeAsync(banner, 120);
        Assert.AreEqual(1, openSkillsCount);

        scope.Store.SetSkillUpdatesAvailableCount(0);
        await WaitForUiAsync(220);
        Assert.IsNull(TryFindByAutomationId<Button>("Tray_SkillUpdatesBanner"));

        // 7. Footer action buttons
        await InvokeAsync(FindByAutomationId<Button>("TrayOpenMain"), 80);
        await InvokeAsync(FindByAutomationId<Button>("TraySettings"), 80);
        await InvokeAsync(FindByAutomationId<Button>("TrayExit"), 80);
        Assert.AreEqual(1, openMainCount);
        Assert.AreEqual(1, openSettingsCount);
        Assert.AreEqual(1, exitCount);
    }

    [UITestMethod]
    public async Task TrayContextMenu_RendersAllFiveItemsAndInvokesCallbacks()
    {
        using var scope = new IsolatedStoreScope();
        int openMcp = 0, openSkills = 0, rescan = 0, settings = 0, exit = 0;

        using var context = new TrayContextMenuComponent(
            scope.Store,
            onOpenMcp: () => openMcp++,
            onRescan: () => rescan++,
            onOpenSettings: () => settings++,
            onExit: () => exit++,
            onOpenSkills: () => openSkills++);

        var cursor = new Windows.Graphics.PointInt32(300, 300);
        string[] ids = ["OpenMcp", "OpenSkills", "Rescan", "Settings", "Exit"];
        string[] labels = ["Open MCP Servers", "Open Agent Skills", "Rescan Configs", "Settings", "Exit Aurequo"];
        for (int i = 0; i < ids.Length; i++)
        {
            context.Show(cursor);
            await WaitForUiAsync(250);
            var menu = context.Menu;
            Assert.IsNotNull(menu);
            Assert.IsTrue(menu.IsOpen);
            Assert.AreEqual(6, menu.Items.Count);
            Assert.IsInstanceOfType<MenuFlyoutSeparator>(menu.Items[4]);
            var rows = menu.Items.OfType<MenuFlyoutItem>().ToArray();
            CollectionAssert.AreEqual(labels, rows.Select(row => row.Text).ToArray());
            Assert.IsInstanceOfType<Microsoft.UI.Xaml.Media.Imaging.SvgImageSource>((rows[0].Icon as ImageIcon)?.Source);
            Assert.AreEqual(FluentIcons.Tool, (rows[1].Icon as FontIcon)?.Glyph);
            Assert.AreEqual(FluentIcons.Refresh, (rows[2].Icon as FontIcon)?.Glyph);
            Assert.AreEqual(FluentIcons.Settings, (rows[3].Icon as FontIcon)?.Glyph);
            Assert.AreEqual(FluentIcons.Power, (rows[4].Icon as FontIcon)?.Glyph);
            Assert.AreEqual("TrayMenu_" + ids[i], AutomationProperties.GetAutomationId(rows[i]));
            await InvokeAsync(rows[i], settleMs: 300);
            Assert.IsFalse(menu.IsOpen);
            Assert.IsFalse(context.Host.AppWindow.IsVisible);
        }

        Assert.AreEqual(1, openMcp);
        Assert.AreEqual(1, openSkills);
        Assert.AreEqual(1, rescan);
        Assert.AreEqual(1, settings);
        Assert.AreEqual(1, exit);

        context.Show(cursor);
        await WaitForUiAsync(250);
        var rescanItem = (MenuFlyoutItem)context.Menu!.Items[2];
        scope.Store.SetIsScanning(true);
        await WaitForUiAsync(150);
        Assert.IsFalse(rescanItem.IsEnabled);

        scope.Store.SetIsScanning(false);
        await WaitForUiAsync(150);
        Assert.IsTrue(rescanItem.IsEnabled);

        scope.Store.UpdateSettings(s => s with { Language = "vi-VN" });
        await WaitForUiAsync(150);
        Assert.AreEqual("Mở MCP Servers", ((MenuFlyoutItem)context.Menu!.Items[0]).Text);
        Assert.AreEqual("Thoát Aurequo", ((MenuFlyoutItem)context.Menu.Items[5]).Text);
    }

    [TestMethod]
    public void SystemTrayController_BuildTooltip_ReflectsInventoryAndSkillUpdates()
    {
        var idle = new AppState(AppSettings.Default, IsScanning: false, SkillUpdatesAvailableCount: 0, McpInventory: null);
        Assert.AreEqual("Aurequo · MCP & Skills Manager", SystemTrayController.BuildTooltip(idle));

        var scanning = idle with { IsScanning = true };
        Assert.AreEqual("Aurequo · Scanning MCP configs…", SystemTrayController.BuildTooltip(scanning));

        var agTarget = new McpTargetInstance
        {
            TargetId = "antigravity",
            AgentTarget = McpAgentTarget.Antigravity,
            DisplayName = "Antigravity",
            ConfigPath = @"C:\temp\mcp_config.json",
            IsReadOnly = false,
            ExistsOnDisk = true
        };
        var codexTarget = new McpTargetInstance
        {
            TargetId = "codex",
            AgentTarget = McpAgentTarget.OpenAiCodex,
            DisplayName = "OpenAI Codex",
            ConfigPath = @"C:\temp\config.toml",
            IsReadOnly = false,
            ExistsOnDisk = true
        };

        var def = new McpServerDefinition { Id = "learn", Transport = McpTransportKind.StreamableHttp, Url = "https://learn.microsoft.com/api/mcp" };
        var item = new McpInventoryItem
        {
            CanonicalId = "learn",
            DisplayName = "learn",
            Fingerprint = "http:learn.microsoft.com/api/mcp",
            PrimaryDefinition = def,
            TargetStates = new Dictionary<string, McpTargetEntryState>
            {
                ["antigravity"] = McpTargetEntryState.Enabled,
                ["codex"] = McpTargetEntryState.Enabled
            },
            NativeKeyByTarget = new Dictionary<string, string>
            {
                ["antigravity"] = "learn",
                ["codex"] = "learn"
            },
            DefinitionsByTarget = new Dictionary<string, McpServerDefinition>
            {
                ["antigravity"] = def,
                ["codex"] = def
            }
        };

        var inventory = new McpScanResult
        {
            Targets = new[] { agTarget, codexTarget },
            Items = new[] { item },
            Warnings = Array.Empty<string>(),
            ScannedAt = Program.FixtureTime
        };

        var activeState = new AppState(AppSettings.Default, IsScanning: false, SkillUpdatesAvailableCount: 0, McpInventory: inventory);
        Assert.AreEqual("Aurequo · 2 MCPs active across 2 agents", SystemTrayController.BuildTooltip(activeState));

        var withUpdates = activeState with { SkillUpdatesAvailableCount = 3 };
        Assert.AreEqual("Aurequo · 2 MCPs active across 2 agents · 3 skill updates", SystemTrayController.BuildTooltip(withUpdates));

        var withSingleUpdate = activeState with { SkillUpdatesAvailableCount = 1 };
        Assert.AreEqual("Aurequo · 2 MCPs active across 2 agents · 1 skill update", SystemTrayController.BuildTooltip(withSingleUpdate));
    }

    [TestMethod]
    public void AurequoTokens_StaticBackdropFactoryCaching_PreservesReferenceEquality()
    {
        var noneChoice = AurequoTokens.ToBackdropChoice(BackdropPreset.None, keepLit: true);
        Assert.AreEqual(BackdropKind.None, noneChoice.Kind);
        Assert.IsNull(noneChoice.Factory);

        foreach (var preset in new[]
        {
            BackdropPreset.Mica,
            BackdropPreset.MicaAlt,
            BackdropPreset.AcrylicBase,
            BackdropPreset.AcrylicThin,
            BackdropPreset.Glass
        })
        {
            foreach (bool keepLit in new[] { false, true })
            {
                var first = AurequoTokens.ToBackdropChoice(preset, keepLit);
                var second = AurequoTokens.ToBackdropChoice(preset, keepLit);

                Assert.IsNotNull(first.Factory, $"Preset {preset} (keepLit={keepLit}) must provide a static factory.");
                Assert.IsTrue(ReferenceEquals(first.Factory, second.Factory), $"Factory delegate for {preset} (keepLit={keepLit}) must be statically cached.");
                Assert.AreEqual(first, second, "BackdropChoice equality must remain stable across re-renders.");
            }
        }
    }

    [UITestMethod]
    public async Task Backdrop_IdempotencyGuard_SkipsRedundantConfigurationApplies_OnSameEffectiveTheme()
    {
        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            Theme = "System",
            Backdrop = AurequoTokens.BackdropMicaLabel,
            KeepBackdropLitWhenInactive = true
        });
        using var paths = new TestPathsScope();

        SystemTheme.SetOverrideForTest(true); // OS is Dark
        var probe = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Idempotency Guard Probe",
                Width = 960,
                Height = 680,
                Backdrop = AurequoTokens.ToBackdropChoice(
                    AurequoTokens.BackdropMicaLabel,
                    keepLit: true,
                    theme: SystemTheme.ResolveTheme(scope.Store.GetSnapshot().Settings)),
                ActivateOnOpen = true
            },
            () => CreateHermeticShell(
                scope.Store,
                paths,
                renderMcpPage: () => Microsoft.UI.Reactor.Factories.Border(null).AutomationId("McpPage")));
        probe.Activate();

        try
        {
            await WaitForUiAsync(300);

            var backdrop = probe.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(backdrop);
            int countAfterMount = backdrop.ConfigurationApplyCount;
            Assert.IsTrue(countAfterMount >= 1, "Backdrop should configure itself on initial attach.");

            // Changing System -> Dark while OS is already Dark must NOT re-apply configuration (zero flicker)
            scope.Store.UpdateSettings(s => s with { Theme = "Dark" });
            await WaitForUiAsync(240);
            Assert.AreEqual(countAfterMount, backdrop.ConfigurationApplyCount,
                "Redundant Theme='Dark' when OS is already Dark must be a zero-flicker no-op.");

            // Changing back Dark -> System while OS is still Dark must also be a zero-flicker no-op
            scope.Store.UpdateSettings(s => s with { Theme = "System" });
            await WaitForUiAsync(240);
            Assert.AreEqual(countAfterMount, backdrop.ConfigurationApplyCount,
                "Redundant Theme='System' when OS is Dark must be a zero-flicker no-op.");

            // Switching OS Dark -> Light when Theme='System' genuinely changes theme and MUST apply
            SystemTheme.SetOverrideForTest(false);
            await WaitForUiAsync(260);
            Assert.IsTrue(backdrop.ConfigurationApplyCount > countAfterMount,
                "Actual effective theme change (Dark -> Light) must apply new backdrop configuration.");
        }
        finally
        {
            SystemTheme.SetOverrideForTest(null);
            probe.Close();
        }
    }

    [UITestMethod]
    public async Task TrayQuickFlyout_FilterPillHighlight_Search_SkillUpdatesTab()
    {
        using var mcpFixture = new HermeticMcpFixtureScope();
        var skillsScanner = new StubSkillsScannerService(mcpFixture.RootDir);
        var skillsSync = new StubSkillsSyncService(skillsScanner);

        using var scope = new IsolatedStoreScope(configureSettings: s => s with { ShowBuiltInMcps = false });
        scope.Store.SetSkillUpdatesAvailableCount(1);

        int openMcpCount = 0;
        int openSkillsCount = 0;
        string? openedMcpServerId = null;
        string? openedSkillKey = null;
        var unsubMcp = scope.Store.SubscribeOpenMcpServer(id => openedMcpServerId = id);
        var unsubSkill = scope.Store.SubscribeOpenSkill(key => openedSkillKey = key);
        try
        {

        await MountAsync(new TrayQuickFlyoutComponent(
            scope.Store,
            () => openMcpCount++,
            () => { },
            () => { },
            scanner: mcpFixture.Scanner,
            sync: mcpFixture.Sync,
            onOpenSkills: () => openSkillsCount++,
            skillsScanner: skillsScanner,
            skillsSync: skillsSync), settleMs: 360);

        Assert.IsNull(TryFindByAutomationId<Button>("Tray_Rescan"), "Tray_Rescan button must be replaced by version badge.");
        var versionBadge = FindByAutomationId<FrameworkElement>("Tray_AppVersion");
        Assert.IsTrue(Tree(versionBadge).OfType<TextBlock>().Any(tb => tb.Text == AppBuildInfo.AppVersion),
            $"Tray_AppVersion badge must display {AppBuildInfo.AppVersion}.");
        scope.Store.UpdateSettings(s => s with { SeasonalTheme = SeasonalThemeResolver.NewYearMode });
        await WaitForUiAsync(160);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Tray_SeasonalBackgroundOverlay"),
            "Tray widget must render seasonal background overlay when seasonal theme is active.");
        scope.Store.UpdateSettings(s => s with { SeasonalTheme = SeasonalThemeResolver.NoneMode });
        await WaitForUiAsync(140);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_SeasonalBackgroundOverlay"));

        // 1. Agent dropdown filter & Check updates & Open-in-app button on MCP Servers tab
        var mcpFilter = await WaitForElementAsync<ComboBox>("Tray_McpAgentFilter");
        var mcpCheckBtn = await WaitForElementAsync<Button>("Tray_McpCheckUpdates");
        await InvokeAsync(mcpCheckBtn, 220);
        Assert.IsTrue(Texts().Any(t => t.Contains("refreshed", StringComparison.OrdinalIgnoreCase)));

        int codexIdx = mcpFilter.Items
            .Select((item, idx) => (Label: GetComboItemLabel(item), Index: idx))
            .First(x => x.Label.Contains("Codex", StringComparison.OrdinalIgnoreCase)).Index;
        await SelectComboAsync(mcpFilter, codexIdx, 220);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_context7"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_microsoft-learn"));

        var openMcpBtn = await WaitForElementAsync<Button>("Tray_McpOpen_context7");
        await InvokeAsync(openMcpBtn, 160);
        Assert.AreEqual(1, openMcpCount);
        Assert.AreEqual("context7", openedMcpServerId);

        // Switch back to All and test Search Bar
        await SelectComboAsync(mcpFilter, 0, 180);
        var searchBox = FindByAutomationId<AutoSuggestBox>("Tray_SearchInput");
        await SetAutoSuggestTextAsync(searchBox, "context7", submit: true, settleMs: 220);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_context7"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Tray_McpRow_microsoft-learn"));

        await SetAutoSuggestTextAsync(searchBox, string.Empty, submit: true, settleMs: 200);

        // 2. Switch to Agent Skills tab -> dropdown agent filter + Check updates + Open in app + 1-click Update
        var tabSelector = FindByAutomationId<FrameworkElement>("Tray_TabSelector");
        var tabTexts = Tree(tabSelector).OfType<TextBlock>().Select(t => t.Text).ToArray();
        CollectionAssert.Contains(tabTexts, "Agent Skills");
        CollectionAssert.DoesNotContain(tabTexts, "Skill Updates");
        await SelectTabAsync(tabSelector, 1, 280);

        Assert.IsNotNull(await WaitForElementAsync<ComboBox>("Tray_SkillAgentFilter"));
        Assert.IsNotNull(await WaitForElementAsync<Button>("Tray_SkillsCheckUpdates"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Tray_SkillsList"));
        var skillsList = FindByAutomationId<FrameworkElement>("Tray_SkillsList");
        Assert.IsTrue(Tree(skillsList).OfType<FrameworkElement>().Any(el =>
                (AutomationProperties.GetAutomationId(el) ?? string.Empty).StartsWith("Tray_SkillAgents_", StringComparison.Ordinal)),
            "Tray skill rows must display agent icon indicators.");
        var openSkillBtn = Tree(skillsList).OfType<Button>().FirstOrDefault(btn =>
            (AutomationProperties.GetAutomationId(btn) ?? string.Empty).StartsWith("Tray_SkillOpen_", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(openSkillBtn, "Skill Updates rows must expose an Open-in-app button.");
        await InvokeAsync(openSkillBtn, 160);
        Assert.AreEqual(1, openSkillsCount);
        Assert.IsFalse(string.IsNullOrWhiteSpace(openedSkillKey));

        var updateBtn = Tree(skillsList).OfType<Button>().FirstOrDefault(btn =>
            (AutomationProperties.GetAutomationId(btn) ?? string.Empty).StartsWith("Tray_SkillUpdate_", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(updateBtn, "Skill Updates tab should render 1-click Update button for outdated skill.");
        await InvokeAsync(updateBtn, 260);
        Assert.AreEqual(0, scope.Store.GetSnapshot().SkillUpdatesAvailableCount,
            "Updating the outdated skill in Tray Widget should bring pending update count to 0.");
        }
        finally
        {
            unsubMcp();
            unsubSkill();
        }
    }

    [UITestMethod]
    public async Task TrayQuickFlyout_GroupedMcpRows_EliminateDuplicatesAndToggleAllTargets()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with { ShowBuiltInMcps = false });
        using var mcpFixture = new HermeticMcpFixtureScope();

        File.WriteAllText(
            mcpFixture.AntigravityConfigPath,
            """
            {
              "mcpServers": {
                "shared-ida": {
                  "command": "uvx",
                  "args": ["idamcp-hub", "stdio"]
                }
              }
            }
            """,
            new UTF8Encoding(false));

        File.WriteAllText(
            mcpFixture.CodexConfigPath,
            """
            model = "o3"

            [mcp_servers."shared-ida"]
            command = "uvx"
            args = ["idamcp-hub", "stdio"]
            enabled = true
            """,
            new UTF8Encoding(false));

        await MountAsync(new TrayQuickFlyoutComponent(
            scope.Store,
            onOpenMain: () => { },
            onOpenSettings: () => { },
            onExit: () => { },
            scanner: mcpFixture.Scanner,
            sync: mcpFixture.Sync), settleMs: 360);

        var mcpList = await WaitForElementAsync<FrameworkElement>("Tray_McpList");
        var sharedRows = Tree(mcpList).OfType<FrameworkElement>()
            .Where(el => AutomationProperties.GetAutomationId(el) == "Tray_McpRow_shared-ida")
            .ToArray();
        Assert.AreEqual(1, sharedRows.Length, "Grouped MCP server across Antigravity and Codex must render exactly once in Tray Widget.");

        var agentsStrip = await WaitForElementAsync<FrameworkElement>("Tray_McpAgents_shared-ida");
        Assert.IsTrue(Tree(agentsStrip).OfType<Image>().Count() >= 2, "Grouped Tray MCP row must render mini brand icons for linked agents.");

        var groupedToggle = FindByAutomationId<ToggleSwitch>("Tray_McpToggle_shared-ida");
        Assert.IsTrue(groupedToggle.IsOn);

        // Toggling OFF in All Agents disables both Antigravity and Codex
        await ToggleAsync(groupedToggle, false, 400);
        Assert.IsFalse(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_shared-ida").IsOn);
        Assert.IsFalse(File.ReadAllText(mcpFixture.AntigravityConfigPath).Contains("shared-ida", StringComparison.Ordinal));
        Assert.IsTrue(File.ReadAllText(mcpFixture.CodexConfigPath).Contains("enabled = false", StringComparison.Ordinal));

        // Toggling ON restores both Antigravity and Codex
        await ToggleAsync(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_shared-ida"), true, 400);
        Assert.IsTrue(FindByAutomationId<ToggleSwitch>("Tray_McpToggle_shared-ida").IsOn);
        Assert.IsTrue(File.ReadAllText(mcpFixture.AntigravityConfigPath).Contains("shared-ida", StringComparison.Ordinal));
        Assert.IsTrue(File.ReadAllText(mcpFixture.CodexConfigPath).Contains("enabled = true", StringComparison.Ordinal));
    }

    private sealed class StubSkillsScannerService : ISkillsScannerService
    {
        public bool IsUpdated { get; set; }
        private readonly SkillTargetInstance _target;

        public StubSkillsScannerService(string rootDir)
        {
            _target = new SkillTargetInstance
            {
                TargetId = "global:antigravity",
                AgentTarget = SkillAgentTarget.AntigravityGlobal,
                DisplayName = "Antigravity (Global)",
                RootPath = Path.Combine(rootDir, "skills"),
                IsGlobal = true
            };
        }

        public Task<SkillsScanResult> ScanAsync(AppSettings settings, CancellationToken cancellationToken) =>
            ScanAsync(settings, forceRefresh: false, cancellationToken);

        public IReadOnlyList<SkillTargetInstance> ResolveTargetInstances(AppSettings settings) =>
            new[] { _target };

        public string ResolveTargetDirectory(SkillAgentTarget target, string? customWorkspacePath = null) =>
            _target.RootPath;

        public Task<SkillsScanResult> ScanAsync(AppSettings settings, bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            SkillUpdateStatus status = IsUpdated ? SkillUpdateStatus.UpToDate : SkillUpdateStatus.UpdateAvailable;
            var skill = new SkillItem
            {
                Id = "skill-alpha",
                Name = "skill-alpha",
                Description = "Stub outdated skill",
                Group = "winappCli",
                SourceRepo = "microsoft/winappCli",
                RelativeSourcePath = "skills/skill-alpha",
                TargetInstances = new[] { _target },
                InstalledPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [_target.TargetId] = Path.Combine(_target.RootPath, "skill-alpha")
                },
                InstanceStatuses = new Dictionary<string, SkillUpdateStatus>(StringComparer.OrdinalIgnoreCase)
                {
                    [_target.TargetId] = status
                }
            };

            return Task.FromResult(new SkillsScanResult
            {
                Targets = new[] { _target },
                Skills = new[] { skill },
                Warnings = Array.Empty<string>(),
                ScannedAt = Program.FixtureTime
            });
        }
    }

    private sealed class StubSkillsSyncService(StubSkillsScannerService scanner) : ISkillsSyncService
    {
        public Task<bool> InstallSkillAsync(SkillItem skill, SkillTargetInstance target, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<bool> UpdateSkillAsync(SkillItem skill, SkillTargetInstance target, CancellationToken cancellationToken = default)
        {
            scanner.IsUpdated = true;
            return Task.FromResult(true);
        }

        public Task<bool> UninstallSkillAsync(string skillId, SkillTargetInstance target, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<bool> KeepSkillAsLocalAsync(SkillItem skill, SkillTargetInstance target, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<int> UpdateAllAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            scanner.IsUpdated = true;
            return Task.FromResult(1);
        }
    }

    [UITestMethod]
    public async Task ShellNavigation_AndMcpTabSwitch_ZeroFlickerNoBrushOrEntranceTransition()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 360);

        // 1. Shell_ContentSurface must NOT attach a BrushTransition (which flashes transparent on Reactor ApplyStyleToElement)
        var contentSurface = await WaitForElementAsync<Border>("Shell_ContentSurface");
        Assert.IsNull(contentSurface.BackgroundTransition,
            "Shell_ContentSurface must not attach BackgroundTransition because Reactor resets Style on re-render.");

        // 2. Selecting NavigationView items (Settings -> Skills -> MCP) plays Reactor Default/Entrance transitions cleanly without crashing or leaving blank pages
        var navView = FindByAutomationId<NavigationView>("MainNavigation");
        navView.SelectedItem = navView.SettingsItem;
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);
        var settingsVisual = ElementCompositionPreview.GetElementVisual(settingsPage);
        Assert.AreEqual(1f, settingsVisual.Opacity, 0.05f, "Settings route must settle cleanly at full opacity.");
        Assert.AreEqual(System.Numerics.Vector3.Zero, settingsVisual.Offset, "Settings route must settle at zero Offset.");

        navView.SelectedItem = navView.MenuItems[1];
        var skillsPage = await WaitForElementAsync<FrameworkElement>("SkillsPage");
        await WaitForRouteVisualSettledAsync(skillsPage);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_ViewSelector"));
        var skillsVisual = ElementCompositionPreview.GetElementVisual(skillsPage);
        Assert.AreEqual(1f, skillsVisual.Opacity, 0.05f, "Skills route must settle cleanly at full opacity.");
        Assert.AreEqual(System.Numerics.Vector3.Zero, skillsVisual.Offset, "Skills route must settle at zero Offset.");

        navView.SelectedItem = navView.MenuItems[0];
        var mcpPage = await WaitForElementAsync<FrameworkElement>("McpPage");
        await WaitForRouteVisualSettledAsync(mcpPage);
        var mcpVisual = ElementCompositionPreview.GetElementVisual(mcpPage);
        Assert.AreEqual(1f, mcpVisual.Opacity, 0.05f, "MCP route must settle cleanly at full opacity.");
        Assert.AreEqual(System.Numerics.Vector3.Zero, mcpVisual.Offset, "MCP route must settle at zero Offset.");

        // 3. Single-view & clean TitleBar guarantees
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("TitleBar_Rescan"), "TitleBar Rescan button must be removed.");
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_ViewSelector"), "MCP ViewSelector tabs must be removed.");
        Assert.IsNotNull(await WaitForElementAsync<Button>("Mcp_CheckUpdates"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_ServerListDetail"));
    }

    [TestMethod]
    public void IconGenerator_BuildsMultiResolutionPngInIcoWithEightFrames()
    {
        byte[] ico = IconGenerator.BuildMultiResolutionIconBytes();
        Assert.IsTrue(ico.Length > 1000, "Multi-res ICO must contain non-empty PNG payloads.");
        Assert.AreEqual(0, ico[0]);
        Assert.AreEqual(0, ico[1]);
        Assert.AreEqual(1, ico[2]); // Type = Icon
        Assert.AreEqual(0, ico[3]);
        ushort count = BitConverter.ToUInt16(ico, 4);
        Assert.AreEqual(IconGenerator.IconSizes.Length, count, "ICO must embed all 8 target resolutions.");

        for (int i = 0; i < count; i++)
        {
            int entryOffset = 6 + (i * 16);
            int expectedSize = IconGenerator.IconSizes[i];
            byte expectedDim = expectedSize >= 256 ? (byte)0 : (byte)expectedSize;
            Assert.AreEqual(expectedDim, ico[entryOffset]);
            Assert.AreEqual(expectedDim, ico[entryOffset + 1]);
            uint bytesInRes = BitConverter.ToUInt32(ico, entryOffset + 8);
            uint imageOffset = BitConverter.ToUInt32(ico, entryOffset + 12);
            Assert.IsTrue(bytesInRes > 64);
            Assert.IsTrue(imageOffset + bytesInRes <= ico.Length);
            if (expectedSize <= 48)
            {
                // Small taskbar/tray frames use standard 32-bit BI_RGB DIB BMP (BITMAPINFOHEADER size=40)
                Assert.AreEqual(40u, BitConverter.ToUInt32(ico, (int)imageOffset));
                Assert.AreEqual(expectedSize, BitConverter.ToInt32(ico, (int)imageOffset + 4));
                Assert.AreEqual(expectedSize * 2, BitConverter.ToInt32(ico, (int)imageOffset + 8));
                Assert.AreEqual((ushort)32, BitConverter.ToUInt16(ico, (int)imageOffset + 14));
            }
            else
            {
                // High-DPI frames use PNG magic header 89 50 4E 47
                Assert.AreEqual(0x89, ico[imageOffset]);
                Assert.AreEqual(0x50, ico[imageOffset + 1]);
                Assert.AreEqual(0x4E, ico[imageOffset + 2]);
                Assert.AreEqual(0x47, ico[imageOffset + 3]);
            }
        }
    }

    [TestMethod]
    public void IconGenerator_SeasonalVariants_RenderDistinctIconsAndCacheInWritableDir()
    {
        byte[] darkBaseIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.None, isDark: true);
        byte[] lightBaseIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.None, isDark: false);
        byte[] darkNewYearIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.NewYear, isDark: true);
        byte[] lightNewYearIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.NewYear, isDark: false);
        byte[] darkTetIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.LunarNewYear, isDark: true);
        byte[] lightTetIco = IconGenerator.BuildMultiResolutionIconBytes(SeasonalThemeKind.LunarNewYear, isDark: false);

        Assert.AreEqual(IconGenerator.IconSizes.Length, BitConverter.ToUInt16(darkNewYearIco, 4));
        Assert.AreEqual(IconGenerator.IconSizes.Length, BitConverter.ToUInt16(darkTetIco, 4));
        Assert.IsFalse(darkBaseIco.SequenceEqual(lightBaseIco), "Dark and Light base ICO variants must be visually distinct.");
        Assert.IsFalse(darkBaseIco.SequenceEqual(darkNewYearIco), "New Year seasonal ICO must differ from base ICO.");
        Assert.IsFalse(darkBaseIco.SequenceEqual(darkTetIco), "Lunar New Year seasonal ICO must differ from base ICO.");
        Assert.IsFalse(darkNewYearIco.SequenceEqual(darkTetIco), "New Year and Lunar New Year ICO variants must be distinct.");
        Assert.IsFalse(darkNewYearIco.SequenceEqual(lightNewYearIco), "Dark and Light New Year ICO variants must be distinct.");
        Assert.IsFalse(darkTetIco.SequenceEqual(lightTetIco), "Dark and Light Tết ICO variants must be distinct.");

        string tempCacheDir = Path.Combine(UiTestHarness.TestTempRoot, $"icon-cache-{Guid.NewGuid():N}");
        try
        {
            string darkPath = IconGenerator.ResolveSeasonalIconPath(SeasonalThemeKind.None, isDark: true, cacheDirectoryOverride: tempCacheDir);
            string lightPath = IconGenerator.ResolveSeasonalIconPath(SeasonalThemeKind.None, isDark: false, cacheDirectoryOverride: tempCacheDir);
            string nyDarkPath = IconGenerator.ResolveSeasonalIconPath(SeasonalThemeKind.NewYear, isDark: true, cacheDirectoryOverride: tempCacheDir);
            string tetLightPath = IconGenerator.ResolveSeasonalIconPath(SeasonalThemeKind.LunarNewYear, isDark: false, cacheDirectoryOverride: tempCacheDir);
            Assert.IsTrue(File.Exists(darkPath) && darkPath.EndsWith("AppIcon-dark.ico", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(File.Exists(lightPath) && lightPath.EndsWith("AppIcon-light.ico", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(File.Exists(nyDarkPath) && nyDarkPath.EndsWith("AppIcon-dark-newyear.ico", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(File.Exists(tetLightPath) && tetLightPath.EndsWith("AppIcon-light-tet.ico", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(new FileInfo(nyDarkPath).Length > 1000);
            Assert.IsTrue(new FileInfo(tetLightPath).Length > 1000);

            Assert.IsNotNull(IconGenerator.BuildSeasonalWindowIcon(SeasonalThemeKind.None, isDark: true, cacheDirectoryOverride: tempCacheDir));
            Assert.IsNotNull(IconGenerator.BuildSeasonalWindowIcon(SeasonalThemeKind.None, isDark: false, cacheDirectoryOverride: tempCacheDir));
            Assert.IsNotNull(IconGenerator.BuildSeasonalWindowIcon(SeasonalThemeKind.NewYear, isDark: true, cacheDirectoryOverride: tempCacheDir));
            Assert.IsNotNull(IconGenerator.BuildSeasonalWindowIcon(SeasonalThemeKind.LunarNewYear, isDark: false, cacheDirectoryOverride: tempCacheDir));
        }
        finally
        {
            try { if (Directory.Exists(tempCacheDir)) Directory.Delete(tempCacheDir, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void AccentColorService_ComputesBalancedRampAndAccessibleTextContrast()
    {
        Assert.IsTrue(AccentColorService.TryParseHex("#4F46E5", out var indigo));
        AccentRamp darkBgRamp = AccentColorService.ComputeRamp(indigo);
        Assert.AreEqual(0xFF, darkBgRamp.TextOnAccentPrimary.R); // White text on deep indigo
        Assert.IsTrue(darkBgRamp.Light1.B >= darkBgRamp.Base.B);
        Assert.IsTrue(darkBgRamp.Dark1.R <= darkBgRamp.Base.R);

        Assert.IsTrue(AccentColorService.TryParseHex("#FACC15", out var brightYellow));
        AccentRamp brightBgRamp = AccentColorService.ComputeRamp(brightYellow);
        Assert.AreEqual(0x00, brightBgRamp.TextOnAccentPrimary.R); // Black text on bright yellow
    }

    [UITestMethod]
    public async Task Settings_LiveLanguageAndAccentColor_SwitchWithoutRestart_AndWidgetAlignmentMatches()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        await MountAsync(new SettingsPage(scope.Store), settleMs: 320);

        // 1. Live Localization: English -> Vietnamese without restart, verifying "Mặc định hệ thống"
        var langCombo = FindByAutomationId<ComboBox>("Setting_Language");
        await SelectComboAsync(langCombo, 2, 260);
        Assert.AreEqual("vi-VN", scope.Store.GetSnapshot().Settings.Language);
        Assert.IsTrue(Texts().Contains("Cài đặt"), "Settings header must switch immediately to Vietnamese.");
        Assert.AreEqual("Mặc định hệ thống", langCombo.Items[0]?.ToString(),
            "Follow System option itself must localize to 'Mặc định hệ thống' when Vietnamese is active.");

        // Unified notification toggle covers both MCP & Skills
        var notifCard = FindByAutomationId<Border>("Setting_SkillUpdateNotifications_Card");
        Assert.IsTrue(Tree(notifCard).OfType<TextBlock>().Any(static t => t.Text == "Thông báo cập nhật"));

        await SelectComboAsync(langCombo, 1, 260);
        Assert.AreEqual("en-US", scope.Store.GetSnapshot().Settings.Language);
        Assert.IsTrue(Texts().Contains("Settings"));
        Assert.AreEqual("Use system setting", langCombo.Items[0]?.ToString());

        // Verify removed Show built-in toggles are not rendered in Settings
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInSkills"));
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInMcps"));

        // 2. Accent Color: 2-option ComboBox ("Use system color" / "Custom color") opening a WinUI 3 ColorPicker dialog
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Setting_AccentColor_Expander"),
            "Legacy Accent expander should be replaced by compact ComboBox + ColorPicker dialog.");
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_UseSystemAccentColor"),
            "Legacy Accent ToggleSwitch should be replaced by Setting_AccentColor_Mode ComboBox.");

        var accentCombo = FindByAutomationId<ComboBox>("Setting_AccentColor_Mode");
        Assert.AreEqual(2, accentCombo.Items.Count);
        Assert.AreEqual("Use system color", accentCombo.Items[0]?.ToString());
        Assert.AreEqual("Custom color", accentCombo.Items[1]?.ToString());
        Assert.AreEqual(0, accentCombo.SelectedIndex);
        Assert.IsNull(TryFindByAutomationId<Button>("Setting_AccentColor_CustomizeButton"));

        try
        {
            await SelectComboAsync(accentCombo, 1, 260);
            var colorDialog = await WaitForElementAsync<ContentDialog>("Setting_AccentColor_Dialog", includePopups: true);
            var picker = await WaitForElementAsync<Microsoft.UI.Xaml.Controls.ColorPicker>("Setting_AccentColorPicker", includePopups: true);
            picker.Color = Windows.UI.Color.FromArgb(0xFF, 0x4F, 0x46, 0xE5);
            await WaitForUiAsync(160);

            await ClickDialogButtonAsync(colorDialog, "Setting_AccentColor_Apply", settleMs: 280);
            Assert.IsFalse(scope.Store.GetSnapshot().Settings.UseSystemAccentColor);
            Assert.AreEqual("#4F46E5", scope.Store.GetSnapshot().Settings.CustomAccentColor);
            Assert.IsNotNull(await WaitForElementAsync<Button>("Setting_AccentColor_CustomizeButton"));

            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_AccentColor_Mode"), 0, 260);
            Assert.IsTrue(scope.Store.GetSnapshot().Settings.UseSystemAccentColor);
            Assert.IsNull(TryFindByAutomationId<Button>("Setting_AccentColor_CustomizeButton"));
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }

        // 3. Tray Widget alignment & WinUI native button tab separation + Glass veil Z-order checks
        using var mcpFixture = new HermeticMcpFixtureScope();
        await MountAsync(new TrayQuickFlyoutComponent(
            scope.Store,
            () => { },
            () => { },
            () => { },
            scanner: mcpFixture.Scanner,
            sync: mcpFixture.Sync), settleMs: 320);

        var tabGroup = FindByAutomationId<FrameworkElement>("Tray_TabSelector");
        var tabButtons = Tree(tabGroup).OfType<Button>().ToArray();
        Assert.AreEqual(2, tabButtons.Length);
        var tab0Bounds = BoundsRelativeTo(tabButtons[0], tabGroup);
        var tab1Bounds = BoundsRelativeTo(tabButtons[1], tabGroup);
        Assert.IsTrue(tab1Bounds.X - (tab0Bounds.X + tab0Bounds.Width) >= 4.0,
            "Tray tabs must render as separated WinUI buttons with clean horizontal spacing.");
        Assert.AreNotEqual(tabButtons[0].Style, tabButtons[1].Style,
            "Selected tab should use AccentButtonStyle while unselected uses default WinUI Button style.");

        var trayVeil = TreeIncludingCollapsed(Program.TestWindow.NativeWindow.Content)
            .OfType<Border>()
            .FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == "Tray_BackdropTransitionVeil");
        Assert.IsNotNull(trayVeil, "Tray_BackdropTransitionVeil must exist in the tray visual tree.");
        Assert.AreEqual(Visibility.Collapsed, trayVeil.Visibility,
            "Tray_BackdropTransitionVeil must stay collapsed when no backdrop transition is running.");
        if (trayVeil.Parent is Grid trayGrid)
        {
            Assert.AreEqual(0, trayGrid.Children.IndexOf(trayVeil),
                "Backdrop transition veil must render behind mainContent so foreground icons/text never blink.");
        }

        var mcpList = FindByAutomationId<ScrollView>("Tray_McpList");
        if (mcpList.Content is FrameworkElement innerPanel)
        {
            Assert.AreEqual(0d, innerPanel.Margin.Right, 0.1,
                "Widget list content must not apply a 8px right margin so cards align flush with toolbar controls.");
        }

        // 4. Unified McpUpdateCount updates NavMcp badge in AppShellComponent
        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 280);
        scope.Store.SetMcpUpdatesAvailableCount(2);
        await WaitForUiAsync(220);
        var navMcpItem = FindByAutomationId<NavigationViewItem>("NavMcp");
        Assert.IsNotNull(navMcpItem.InfoBadge, "MCP update count should surface InfoBadge on NavMcp.");
        Assert.AreEqual(2, navMcpItem.InfoBadge.Value);
        scope.Store.SetMcpUpdatesAvailableCount(0);
    }

    [TestMethod]
    [DataRow(-800, -500, -650, -300)]
    [DataRow(-420, 20, -420, -25)]
    [DataRow(-100, -120, -357, -120)]
    public void TrayContextMenu_AnchorClampsToMonitorWorkArea(int x, int y, int expectedX, int expectedY)
    {
        var bounds = TrayContextMenuComponent.AnchorBounds(new Windows.Graphics.PointInt32(x, y),
            new Windows.Graphics.RectInt32(-650, -300, 294, 276));
        Assert.AreEqual(expectedX, bounds.X);
        Assert.AreEqual(expectedY, bounds.Y);
        Assert.AreEqual(1, bounds.Width);
        Assert.AreEqual(1, bounds.Height);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint color, out byte alpha, out uint flags);

    [UITestMethod]
    public async Task TrayPopupWindowManager_ToggleFlyout_OpensWithoutSwitcherException()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();
        using var manager = new TrayPopupWindowManager(scope.Store, () => { }, () => { });

        manager.SuppressLightDismiss = true;
        manager.ToggleFlyout();
        await WaitForUiAsync(200);
        manager.ShowContextMenu();
        manager.HideAll();
        manager.ShowContextMenu();
        manager.ShowContextMenu();
        await WaitForUiAsync(350);
        var context = manager.ContextMenu;
        Assert.IsNotNull(context);
        var host = context.Host.AppWindow;
        Assert.IsTrue(host.IsVisible);
        Assert.IsFalse(host.IsShownInSwitchers);
        // Windows may round the requested 1px size to its minimum tracking size.
        Assert.IsTrue(host.Size.Width is > 0 and <= 16 && host.Size.Height is > 0 and <= 16);
        var hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(host.Id);
        Assert.IsTrue(GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags));
        Assert.AreEqual(2u, flags & 2u);
        Assert.AreEqual((byte)0, alpha);
        var menu = context.Menu;
        Assert.IsNotNull(menu);
        Assert.IsTrue(menu.IsOpen);
        Assert.IsFalse(menu.IsConstrainedToRootBounds);
        var rows = menu.Items.OfType<MenuFlyoutItem>().ToArray();
        Assert.AreEqual(5, rows.Length);
        Assert.IsTrue(rows.All(row => row.ActualHeight > 0 && row.ActualWidth > 1));
        var presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(context.Host.Content.XamlRoot)
            .SelectMany(p => Tree(p.Child)).OfType<MenuFlyoutPresenter>().Single();
        var first = BoundsRelativeTo(rows[0], presenter);
        var last = BoundsRelativeTo(rows[^1], presenter);
        Assert.IsTrue(first.Top >= 0 && last.Bottom <= presenter.ActualHeight + 1);
        Assert.IsTrue(Math.Abs(first.Top - (presenter.ActualHeight - last.Bottom)) <= 2.5);
        menu.Hide();
        await WaitForUiAsync(350);
        Assert.IsFalse(host.IsVisible);
        manager.ShowContextMenu();
        await WaitForUiAsync(250);
        Assert.IsTrue(context.Menu!.IsOpen);
        manager.HideAll();
        Assert.IsFalse(host.IsVisible);
    }

    [UITestMethod]
    public async Task DarkToLightRuntimeSwitch_ComboBoxPopup_ToggleSwitchOff_AndExpanderChevron_HaveReadableContrast_AndRouteUsesTranslation()
    {
        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            Theme = "Dark",
            Backdrop = AurequoTokens.BackdropMicaLabel,
            Language = "en-US",
            UseSystemAccentColor = true
        });
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 320);

        // Navigate to Settings and wait for Reactor NavigationHost Default/Entrance transition to settle
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        DependencyObject? walker = settingsPage;
        Grid? navHostGrid = null;
        while (walker is not null)
        {
            if (walker is Border border && AutomationProperties.GetAutomationId(border) == "Shell_ContentSurface")
            {
                break;
            }
            if (walker is Grid grid && !ReferenceEquals(walker, settingsPage))
            {
                navHostGrid = grid;
            }
            walker = VisualTreeHelper.GetParent(walker);
        }
        Assert.IsNotNull(navHostGrid, "Settings route must be hosted inside Reactor NavigationHost Grid under Shell_ContentSurface.");
        var settledVisual = ElementCompositionPreview.GetElementVisual(settingsPage);
        Assert.AreEqual(1f, settledVisual.Opacity, 0.05f, "Settings route visual must settle at full opacity.");
        Assert.AreEqual(System.Numerics.Vector3.Zero, settledVisual.Offset, "Settings route visual must settle at zero Offset.");
        Assert.IsTrue(settingsPage.IsHitTestVisible, "Settings route must be hit-test visible after transition completes.");

        // 1. Realize ComboBox popup items in Dark mode first, then switch live Dark -> Light
        var themeCombo = FindByAutomationId<ComboBox>("Setting_ThemeMode");
        themeCombo.IsDropDownOpen = true;
        await WaitForUiAsync(180);
        themeCombo.IsDropDownOpen = false;
        await WaitForUiAsync(120);

        await SelectComboAsync(themeCombo, 0, 380); // Switch to Light
        Assert.AreEqual("Light", scope.Store.GetSnapshot().Settings.Theme);

        // 2. Re-open Theme ComboBox in Light mode: all items must use dark readable foreground (never white-on-white)
        themeCombo.IsDropDownOpen = true;
        await WaitForUiAsync(220);
        var comboItems = ElementsIncludingPopups().OfType<ComboBoxItem>().ToArray();
        Assert.IsTrue(comboItems.Length >= 3, $"Expected >= 3 realized ComboBoxItems, found {comboItems.Length}.");
        foreach (ComboBoxItem item in comboItems)
        {
            TextBlock? labelTb = Tree(item).OfType<TextBlock>().FirstOrDefault();
            Assert.IsNotNull(labelTb, "ComboBoxItem must contain a TextBlock.");
            if (labelTb.Foreground is SolidColorBrush scb)
            {
                Assert.IsTrue(
                    scb.Color.R < 80 && scb.Color.G < 80 && scb.Color.B < 80,
                    $"ComboBoxItem '{labelTb.Text}' had non-dark foreground {scb.Color} after Dark -> Light switch.");
            }
        }
        themeCombo.IsDropDownOpen = false;
        await WaitForUiAsync(140);

        // 3. Check OFF ToggleSwitch template strokes/knobs refreshed to dark Light-theme ink
        var startMinimized = FindByAutomationId<ToggleSwitch>("Setting_StartMinimized");
        Assert.IsFalse(startMinimized.IsOn);
        var templateParts = TreeIncludingCollapsed(startMinimized).ToArray();
        var knobOff = templateParts.OfType<Microsoft.UI.Xaml.Shapes.Shape>()
            .FirstOrDefault(s => s.Name.Equals("SwitchKnobOff", StringComparison.OrdinalIgnoreCase) && s.Visibility == Visibility.Visible)
            ?? templateParts.OfType<Microsoft.UI.Xaml.Shapes.Shape>()
                .FirstOrDefault(s => s.Name.Contains("Knob", StringComparison.OrdinalIgnoreCase)
                    && !s.Name.Contains("Bounds", StringComparison.OrdinalIgnoreCase)
                    && s.Visibility == Visibility.Visible)
            ?? templateParts.OfType<Microsoft.UI.Xaml.Shapes.Ellipse>().FirstOrDefault(e => e.Visibility == Visibility.Visible);
        var knobBounds = templateParts.OfType<Microsoft.UI.Xaml.Shapes.Shape>()
            .FirstOrDefault(s => s.Name.Equals("OuterBorder", StringComparison.OrdinalIgnoreCase) && s.Visibility == Visibility.Visible)
            ?? templateParts.OfType<Microsoft.UI.Xaml.Shapes.Shape>()
                .FirstOrDefault(s => s.Name.Contains("Bounds", StringComparison.OrdinalIgnoreCase) && s.Visibility == Visibility.Visible)
            ?? templateParts.OfType<Microsoft.UI.Xaml.Shapes.Rectangle>().FirstOrDefault(r => r.Visibility == Visibility.Visible);
        var switchKnobBounds = templateParts.OfType<Microsoft.UI.Xaml.Shapes.Shape>()
            .FirstOrDefault(s => s.Name.Equals("SwitchKnobBounds", StringComparison.OrdinalIgnoreCase));
        string partDiag = string.Join(", ", templateParts.Where(p => !string.IsNullOrEmpty(p.Name)).Select(p => $"{p.GetType().Name}:{p.Name}({p.Visibility})"));
        Assert.IsNotNull(knobOff, $"OFF knob shape not found. Template parts: [{partDiag}]");
        Assert.IsNotNull(knobBounds, $"OFF bounds shape not found. Template parts: [{partDiag}]");
        if (knobOff.Fill is SolidColorBrush knobFill)
        {
            Assert.IsTrue(
                knobFill.Color.R < 150 && knobFill.Color.G < 150 && knobFill.Color.B < 150,
                $"ToggleSwitch OFF knob Fill stayed washed-out/white ({knobFill.Color}) after Dark -> Light switch.");
        }
        if (knobBounds.Stroke is SolidColorBrush boundsStroke)
        {
            Assert.IsTrue(
                boundsStroke.Color.R < 150 && boundsStroke.Color.G < 150 && boundsStroke.Color.B < 150,
                $"ToggleSwitch OFF border Stroke stayed washed-out/white ({boundsStroke.Color}) after Dark -> Light switch.");
        }

        AppSettings currentSettings = scope.Store.GetSnapshot().Settings;
        if ((!currentSettings.UseSystemAccentColor
             || SeasonalThemeResolver.Resolve(currentSettings.SeasonalTheme) != SeasonalThemeKind.None)
            && switchKnobBounds?.Fill is SolidColorBrush onBoundsFill)
        {
            AccentRamp expectedRamp = AccentColorService.ResolveRamp(currentSettings);
            Assert.AreEqual(
                expectedRamp.Dark1,
                onBoundsFill.Color,
                $"ToggleSwitch SwitchKnobBounds Fill should refresh to Light-theme accent ({expectedRamp.Dark1}) instead of {onBoundsFill.Color}.");
        }
    }

    [UITestMethod]
    public async Task SettingsAboutExpander_UsesNeutralNativeFeedbackUnderSeasonalTheme()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Light",
            SeasonalTheme = SeasonalThemeResolver.LunarNewYearMode
        });
        using var paths = new TestPathsScope();
        await MountAsync(CreateHermeticShell(scope.Store, paths));
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        Assert.IsNull(TryFindByAutomationId<Button>("AboutExpander_HeaderButton"),
            "FluentExpander must use a single unified full-width toggle button, never a split left-column header button.");

        var expander = FindByAutomationId<Border>("AboutExpander");
        var toggle = FindByAutomationId<Button>("AboutExpander_Toggle");
        Assert.IsTrue(toggle.ActualWidth >= expander.ActualWidth - 4,
            $"AboutExpander_Toggle ({toggle.ActualWidth:F1}) must span the full expander header width ({expander.ActualWidth:F1}).");

        foreach (var (theme, gray, hoverAlpha, pressAlpha) in new[]
                 {
                     (ElementTheme.Light, (byte)0x00, (byte)0x09, (byte)0x06),
                     (ElementTheme.Dark, (byte)0xFF, (byte)0x0F, (byte)0x0A)
                 })
        {
            scope.Store.UpdateSettings(s => s with { Theme = theme.ToString() });
            await WaitForUiAsync(200);

            var button = FindByAutomationId<Button>("AboutExpander_Toggle");
            Assert.AreEqual(theme, button.ActualTheme);
            button.ApplyTemplate();
            var presenter = TreeIncludingCollapsed(button).OfType<ContentPresenter>().First();

            VerifyBackground("PointerOver", hoverAlpha);
            VerifyBackground("Pressed", pressAlpha);
            VerifyBackground("Normal", 0);

            void VerifyBackground(string state, byte alpha)
            {
                Assert.IsTrue(VisualStateManager.GoToState(button, state, false), $"Missing native state {state}.");
                var background = presenter.Background as SolidColorBrush;
                Assert.AreEqual(alpha, background?.Color.A ?? 0, $"AboutExpander_Toggle, {theme}, {state}: {background?.Color}");
                if (alpha != 0)
                {
                    Assert.AreEqual(Windows.UI.Color.FromArgb(alpha, gray, gray, gray), background!.Color,
                        $"AboutExpander_Toggle must not inherit the seasonal navigation tint in {state}.");
                }
            }
        }
    }

    [UITestMethod]
    public async Task SeasonalThemes_SwitchLiveBetweenNewYearLunarNewYearAndOff_UpdatesShellAndAccent()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Dark",
            UseSystemAccentColor = true,
            SeasonalTheme = SeasonalThemeResolver.NoneMode,
            EnableSeasonalEffects = true
        });
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 320);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalBadge"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalAurora"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalSidebarOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalBokehVeil"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("AppTitleBar_LogoCharm"));

        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        Assert.IsNull(TryFindByAutomationId<Button>("Setting_SeasonalPreview_Christmas"),
            "Seasonal theme should use a single right-aligned ComboBox row matching other settings.");

        var effectsToggleInitial = FindByAutomationId<ToggleSwitch>("Setting_SeasonalEffects");
        var effectsCardInitial = FindByAutomationId<Border>("Setting_SeasonalEffects_Card");
        Assert.IsFalse(effectsToggleInitial.IsEnabled, "Seasonal ambient effects toggle must be disabled when Seasonal theme is Off.");
        Assert.IsTrue(effectsCardInitial.Opacity < 0.9, "Seasonal ambient effects card must look dimmed when Seasonal theme is Off.");

        static void AssertTopNavPillAlignedWithContentSurface()
        {
            var navView = FindByAutomationId<NavigationView>("MainNavigation");
            if (navView.DisplayMode == NavigationViewDisplayMode.Minimal)
            {
                return;
            }

            var contentSurface = FindByAutomationId<Border>("Shell_ContentSurface");
            var navMcp = FindByAutomationId<NavigationViewItem>("NavMcp");
            var presenter = Tree(navMcp)
                .OfType<Microsoft.UI.Xaml.Controls.Primitives.NavigationViewItemPresenter>()
                .FirstOrDefault();
            var pillElement = presenter is not null
                ? (Tree(presenter).FirstOrDefault(el => el.Name == "LayoutRoot" && el.ActualHeight > 0) ?? (FrameworkElement)presenter)
                : navMcp;

            var contentGrid = Tree(navView).OfType<Grid>().FirstOrDefault(g => g.Name == "ContentGrid");
            Assert.IsNotNull(contentGrid, "NavigationView internal ContentGrid must be present.");
            Assert.AreEqual(new Thickness(0), contentGrid.BorderThickness,
                "NavigationView internal ContentGrid must have zero border so Shell_ContentSurface draws the single crisp top edge.");
            Assert.IsTrue(contentGrid.Background is null or SolidColorBrush { Color.A: 0 },
                "NavigationView internal ContentGrid Background must remain transparent.");
            Assert.IsTrue(contentGrid.BorderBrush is null or SolidColorBrush { Color.A: 0 },
                "NavigationView internal ContentGrid BorderBrush must remain transparent.");

            double pillTop = pillElement.TransformToVisual(navView).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            double contentTop = contentSurface.TransformToVisual(navView).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            Assert.IsTrue(Math.Abs(pillTop - contentTop) <= 1.0,
                $"Top of NavMcp pill ({pillTop:F1}) and Shell_ContentSurface ({contentTop:F1}) must align on the same horizontal line.");
        }

        // 1. Switch to New Year 1/1 (index 2 in Setting_SeasonalTheme ComboBox: Auto, None, NewYear, LunarNewYear)
        var seasonalCombo = FindByAutomationId<ComboBox>("Setting_SeasonalTheme");
        Assert.AreEqual(4, seasonalCombo.Items.Count, "Seasonal theme ComboBox must expose 4 options (Auto, Off, New Year, Lunar New Year).");
        await SelectComboAsync(seasonalCombo, 2, 240);
        Assert.AreEqual(SeasonalThemeResolver.NewYearMode, scope.Store.GetSnapshot().Settings.SeasonalTheme);
        Assert.IsTrue(FindByAutomationId<ToggleSwitch>("Setting_SeasonalEffects").IsEnabled,
            "Seasonal ambient effects toggle must be enabled when a seasonal theme is active.");
        Assert.IsTrue(FindByAutomationId<Border>("Setting_SeasonalEffects_Card").Opacity > 0.95,
            "Seasonal ambient effects card must be full opacity when a seasonal theme is active.");
        Assert.IsNotNull(await WaitForElementAsync<Button>("Shell_SeasonalBadge"));
        var aurora = await WaitForElementAsync<FrameworkElement>("Shell_SeasonalAurora");
        var overlay = await WaitForElementAsync<FrameworkElement>("Shell_SeasonalOverlay");
        var sidebarOverlay = await WaitForElementAsync<FrameworkElement>("Shell_SeasonalSidebarOverlay");
        var bokehVeil = await WaitForElementAsync<FrameworkElement>("Shell_SeasonalBokehVeil");
        var logoCharm = await WaitForElementAsync<FrameworkElement>("AppTitleBar_LogoCharm");
        Assert.IsFalse(aurora.IsHitTestVisible, "Seasonal aurora wash must never block pointer hit testing.");
        Assert.IsFalse(overlay.IsHitTestVisible, "Seasonal top editorial overlay must never block pointer hit testing.");
        Assert.IsFalse(sidebarOverlay.IsHitTestVisible, "Seasonal sidebar filigree must never block pointer hit testing.");
        Assert.IsFalse(bokehVeil.IsHitTestVisible, "Seasonal full-window bokeh veil must never block pointer hit testing.");
        Assert.IsFalse(logoCharm.IsHitTestVisible, "TitleBar logo seasonal charm must never block pointer hit testing.");
        AssertTopNavPillAlignedWithContentSurface();
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Seasonal_NewYear_ShootingStar"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Seasonal_NewYear_Fireworks"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Seasonal_NewYear_SidebarBloom"));

        // 2. Switch to Lunar New Year (index 3) -> verify Osaurus-style Vietnamese Tết atmosphere
        await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_SeasonalTheme"), 3, 240);
        Assert.AreEqual(SeasonalThemeResolver.LunarNewYearMode, scope.Store.GetSnapshot().Settings.SeasonalTheme);
        Assert.IsNotNull(TryFindByAutomationId<Button>("Shell_SeasonalBadge"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Shell_SeasonalAurora"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Shell_SeasonalBokehVeil"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("AppTitleBar_LogoCharm"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Seasonal_Tet_SilkBranch"));
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Seasonal_Tet_DongSonDrum"));

        // 3. Toggle seasonal effects off & switch seasonal theme to None (index 1)
        var effectsToggle = FindByAutomationId<ToggleSwitch>("Setting_SeasonalEffects");
        await ToggleAsync(effectsToggle, false, 180);
        Assert.IsFalse(scope.Store.GetSnapshot().Settings.EnableSeasonalEffects);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalAurora"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalSidebarOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalBokehVeil"));

        await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_SeasonalTheme"), 1, 240);
        Assert.AreEqual(SeasonalThemeResolver.NoneMode, scope.Store.GetSnapshot().Settings.SeasonalTheme);
        Assert.IsFalse(FindByAutomationId<ToggleSwitch>("Setting_SeasonalEffects").IsEnabled,
            "Seasonal ambient effects toggle must become disabled again when Seasonal theme is Off.");
        Assert.IsTrue(FindByAutomationId<Border>("Setting_SeasonalEffects_Card").Opacity < 0.9,
            "Seasonal ambient effects card must become dimmed again when Seasonal theme is Off.");
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalBadge"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalAurora"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalSidebarOverlay"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_SeasonalBokehVeil"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("AppTitleBar_LogoCharm"));
        AssertTopNavPillAlignedWithContentSurface();
    }

    [UITestMethod]
    public async Task LiveLanguageSwitch_UpdatesCachedSkillsAndMcpHeadersButtonsAndCheckUpdatesFeedback()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Light",
            Language = "en-US",
            UseSystemAccentColor = true
        });
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 360);

        // Cache McpPage + SkillsPage in NavigationHost while English is active
        await WaitForElementAsync<FrameworkElement>("McpPage");
        scope.Store.RequestNavigate(AppRoute.Skills);
        var skillsPage = await WaitForElementAsync<FrameworkElement>("SkillsPage");
        await WaitForRouteVisualSettledAsync(skillsPage);
        Assert.IsTrue(Texts().Contains("Check updates"), "Initial Skills page must render in English.");

        // Navigate to Settings and switch live to Vietnamese
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);
        await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_Language"), 2, 260);
        Assert.AreEqual("vi-VN", scope.Store.GetSnapshot().Settings.Language);

        // Return to cached SkillsPage: buttons & header must IMMEDIATELY be Vietnamese without clicking Check updates
        scope.Store.RequestNavigate(AppRoute.Skills);
        skillsPage = await WaitForElementAsync<FrameworkElement>("SkillsPage");
        await WaitForRouteVisualSettledAsync(skillsPage);
        await WaitForUiAsync(180);

        static string ButtonLabelText(Button button) =>
            Tree(button).OfType<TextBlock>().LastOrDefault()?.Text ?? string.Empty;

        Assert.AreEqual("Kiểm tra cập nhật", ButtonLabelText(FindByAutomationId<Button>("Skills_CheckUpdates")),
            "Skills_CheckUpdates must translate immediately upon returning from Settings.");
        Assert.AreEqual("Thêm từ liên kết", ButtonLabelText(FindByAutomationId<Button>("Skills_AddFromLink")),
            "Skills_AddFromLink must translate immediately upon returning from Settings.");
        Assert.AreEqual("Thêm thư mục", ButtonLabelText(FindByAutomationId<Button>("Skills_ImportLocalFolder")),
            "Skills_ImportLocalFolder must translate immediately upon returning from Settings.");

        static string ToastTitleText(FrameworkElement toastCard) =>
            Tree(toastCard).OfType<TextBlock>()
                .FirstOrDefault(tb => !string.IsNullOrWhiteSpace(tb.Text) && tb.Text[0] < '\uE000')
                ?.Text ?? string.Empty;

        // Clicking Check updates produces Vietnamese stacked toast and switching language translates it live!
        await InvokeAsync(FindByAutomationId<Button>("Skills_CheckUpdates"), 260);
        var skillsToastVi = await WaitForElementAsync<FrameworkElement>("Skills_FeedbackToast");
        Assert.AreEqual("Đã kiểm tra cập nhật skill", ToastTitleText(skillsToastVi));

        // Return to cached McpPage: buttons must ALSO immediately be Vietnamese
        scope.Store.RequestNavigate(AppRoute.Mcp);
        var mcpPage = await WaitForElementAsync<FrameworkElement>("McpPage");
        await WaitForRouteVisualSettledAsync(mcpPage);
        await WaitForUiAsync(180);

        Assert.AreEqual("Kiểm tra cập nhật", ButtonLabelText(FindByAutomationId<Button>("Mcp_CheckUpdates")),
            "Mcp_CheckUpdates must translate immediately upon returning from Settings.");
        Assert.AreEqual("Thêm MCP", ButtonLabelText(FindByAutomationId<Button>("Mcp_AddButton")),
            "Mcp_AddButton must translate immediately upon returning from Settings.");

        // Trigger MCP Check updates while in Vietnamese -> stacked toast appears alongside Skills toast -> switch to English -> both translate live!
        await InvokeAsync(FindByAutomationId<Button>("Mcp_CheckUpdates"), 260);
        var mcpToastVi = await WaitForElementAsync<FrameworkElement>("Mcp_FeedbackToast");
        Assert.AreEqual("Đã kiểm tra xong cập nhật MCP", ToastTitleText(mcpToastVi));

        scope.Store.UpdateSettings(s => s with { Language = "en-US" });
        await WaitForUiAsync(240);

        var mcpToastEn = await WaitForElementAsync<FrameworkElement>("Mcp_FeedbackToast");
        Assert.AreEqual("MCP update check complete", ToastTitleText(mcpToastEn),
            "Open Mcp_FeedbackToast must immediately translate when language switches.");

        var skillsToastEn = TryFindByAutomationId<FrameworkElement>("Skills_FeedbackToast");
        if (skillsToastEn is not null)
        {
            Assert.AreEqual("Skill updates checked", ToastTitleText(skillsToastEn),
                "Open stacked Skills_FeedbackToast must immediately translate when language switches.");
        }

        // Verify stacked toast queue enforces max 3 visible (FIFO eviction) and close button works
        scope.Store.ClearToasts();
        for (int i = 1; i <= 4; i++)
        {
            int idx = i;
            scope.Store.ShowToast(AppToastTone.Info, _ => $"Toast {idx}", durationMs: 30000, automationId: $"StackTest_Toast_{idx}");
        }
        await WaitForUiAsync(180);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("StackTest_Toast_1"), "Oldest toast must be evicted when > 3 toasts stack.");
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("StackTest_Toast_2"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("StackTest_Toast_3"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("StackTest_Toast_4"));
        await InvokeAsync(FindByAutomationId<Button>("StackTest_Toast_4_Close"), 160);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("StackTest_Toast_4"), "Clicking toast close button must dismiss it.");
    }

    [UITestMethod]
    public async Task SeasonalThemes_ApplyAndClearCohesiveInnerSurfaceColors()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Light",
            UseSystemAccentColor = true,
            SeasonalTheme = SeasonalThemeResolver.LunarNewYearMode,
            EnableSeasonalEffects = true
        });
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 280);

        var tetSpec = SeasonalThemePalette.GetSpec(SeasonalThemeKind.LunarNewYear)!;
        var mergedSeasonal = Application.Current.Resources.MergedDictionaries
            .LastOrDefault(d => d.ThemeDictionaries.TryGetValue("Light", out object? lo)
                && lo is ResourceDictionary ld
                && ld.ContainsKey("CardBackgroundFillColorDefaultBrush"));
        Assert.IsNotNull(mergedSeasonal, "Active seasonal theme must inject inner surface brushes into theme dictionaries.");
        var lightDict = (ResourceDictionary)mergedSeasonal.ThemeDictionaries["Light"];
        Assert.AreEqual(tetSpec.CardFillLight, ((SolidColorBrush)lightDict["CardBackgroundFillColorDefaultBrush"]).Color);
        Assert.AreEqual(tetSpec.LayerFillLight, ((SolidColorBrush)lightDict["LayerFillColorDefaultBrush"]).Color);
        Assert.AreEqual(tetSpec.CardStrokeLight, ((SolidColorBrush)lightDict["CardStrokeColorDefaultBrush"]).Color);
        Assert.AreEqual(tetSpec.ControlFillLight, ((SolidColorBrush)lightDict["ButtonBackground"]).Color);
        Assert.AreEqual(tetSpec.ControlFillLight, ((SolidColorBrush)lightDict["ComboBoxBackground"]).Color);
        Assert.AreEqual(tetSpec.ControlFillLight, ((SolidColorBrush)lightDict["TextControlBackground"]).Color);
        Assert.AreEqual(SeasonalThemeKind.LunarNewYear, (Program.TestWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop)?.SeasonalTheme);

        // Switching seasonal theme to None removes seasonal inner surface and backdrop tint cleanly
        scope.Store.UpdateSettings(s => s with { SeasonalTheme = SeasonalThemeResolver.NoneMode });
        await WaitForUiAsync(240);

        Assert.IsFalse(Application.Current.Resources.MergedDictionaries.Contains(mergedSeasonal),
            "Setting SeasonalTheme to None with system accent must restore neutral Fluent inner surface brushes.");
        Assert.AreEqual(SeasonalThemeKind.None, (Program.TestWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop)?.SeasonalTheme);

        // Live Dark mode check (switching SeasonalTheme Off from Settings ComboBox)
        scope.Store.UpdateSettings(s => s with
        {
            Theme = "Dark",
            SeasonalTheme = SeasonalThemeResolver.LunarNewYearMode,
            EnableSeasonalEffects = true
        });
        await WaitForUiAsync(260);
        scope.Store.RequestNavigate(AppRoute.Settings);
        var darkSettingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(darkSettingsPage);

        var contentSurfaceDark = FindByAutomationId<Border>("Shell_ContentSurface");
        var activeSurfaceBg = contentSurfaceDark.Background as SolidColorBrush;
        Assert.IsNotNull(activeSurfaceBg);
        Assert.AreEqual(tetSpec.LayerFillDark, activeSurfaceBg.Color,
            "Lunar New Year Dark mode must apply LunarNewYear LayerFillDark to Shell_ContentSurface.");

        var seasonalComboDark = FindByAutomationId<ComboBox>("Setting_SeasonalTheme");
        var activeComboBg = seasonalComboDark.Background as SolidColorBrush;
        Assert.IsNotNull(activeComboBg);
        Assert.AreEqual(tetSpec.ControlFillDark, activeComboBg.Color,
            "Lunar New Year Dark mode must apply LunarNewYear ControlFillDark to ComboBox controls.");

        var addWorkspaceBtn = FindByAutomationId<Button>("WorkspaceFolders_AddButton");
        var activeAccentBtnColor = (addWorkspaceBtn.Background as SolidColorBrush)?.Color;
        Assert.AreEqual(AccentColorService.ComputeRamp(tetSpec.PrimaryAccent).Light2, activeAccentBtnColor,
            "Lunar New Year Dark mode must apply vermilion accent to AccentButton controls.");

        await SelectComboAsync(seasonalComboDark, 1, 320);
        Assert.AreEqual(SeasonalThemeResolver.NoneMode, scope.Store.GetSnapshot().Settings.SeasonalTheme);

        var clearedSurfaceBg = FindByAutomationId<Border>("Shell_ContentSurface").Background as SolidColorBrush;
        Assert.IsNotNull(clearedSurfaceBg);
        Assert.AreNotEqual(tetSpec.LayerFillDark, clearedSurfaceBg.Color,
            "Turning SeasonalTheme Off in Dark mode must clear LunarNewYear LayerFillDark from Shell_ContentSurface immediately.");

        var clearedComboBg = FindByAutomationId<ComboBox>("Setting_SeasonalTheme").Background as SolidColorBrush;
        Assert.IsNotNull(clearedComboBg);
        Assert.AreNotEqual(tetSpec.ControlFillDark, clearedComboBg.Color,
            "Turning SeasonalTheme Off in Dark mode must clear LunarNewYear ControlFillDark from ComboBox controls immediately.");

        Assert.AreNotEqual(activeAccentBtnColor, (FindByAutomationId<Button>("WorkspaceFolders_AddButton").Background as SolidColorBrush)?.Color,
            "Turning SeasonalTheme Off in Dark mode must clear LunarNewYear accent from live AccentButton controls.");
        Assert.AreEqual(SeasonalThemeKind.None, (Program.TestWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop)?.SeasonalTheme);
    }

    [UITestMethod]
    public async Task DarkToLightRuntimeSwitch_AllSixBackdrops_AppAndWidget_AfterSeasonalOff_UpdateSurfacesCardsAndPopups()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Dark",
            Backdrop = AurequoTokens.BackdropMicaAltLabel,
            WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel,
            Language = "en-US",
            UseSystemAccentColor = true,
            SeasonalTheme = SeasonalThemeResolver.LunarNewYearMode,
            EnableSeasonalEffects = true
        });
        using var paths = new TestPathsScope();
        using var mcpFixture = new HermeticMcpFixtureScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 320);
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        var widget = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Widget Dark->Light After Seasonal Off Probe",
                Width = 420,
                Height = 620,
                Style = WindowStyle.None,
                Backdrop = scope.Store.GetSnapshot().Settings.ToWidgetBackdropChoice(),
                ActivateOnOpen = false
            },
            () => new TrayQuickFlyoutComponent(
                scope.Store,
                () => { },
                () => { },
                () => { },
                scanner: mcpFixture.Scanner,
                sync: mcpFixture.Sync));

        try
        {
            await WaitForUiAsync(350);
            await widget.Host.WaitForIdleAsync();

            // Realize ComboBox popups in Dark + Christmas mode first
            var backdropCombo = FindByAutomationId<ComboBox>("Setting_Backdrop");
            backdropCombo.IsDropDownOpen = true;
            await WaitForUiAsync(160);
            backdropCombo.IsDropDownOpen = false;
            await WaitForUiAsync(100);

            var widgetFilterCombo = Tree(widget.NativeWindow.Content)
                .OfType<ComboBox>()
                .FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "Tray_McpAgentFilter");
            Assert.IsNotNull(widgetFilterCombo, "Tray_McpAgentFilter ComboBox must be mounted in TrayQuickFlyoutComponent.");
            widgetFilterCombo.IsDropDownOpen = true;
            await WaitForUiAsync(160);
            await widget.Host.WaitForIdleAsync();
            widgetFilterCombo.IsDropDownOpen = false;
            await WaitForUiAsync(100);

            // Turn Seasonal theme Off while still in Dark mode (exact user sequence before switching Dark -> Light)
            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_SeasonalTheme"), 1, 280);
            Assert.AreEqual(SeasonalThemeResolver.NoneMode, scope.Store.GetSnapshot().Settings.SeasonalTheme);

            // Switch App theme Dark -> Light
            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_ThemeMode"), 0, 380);
            await widget.Host.WaitForIdleAsync();
            Assert.AreEqual("Light", scope.Store.GetSnapshot().Settings.Theme);

            await AssertAllSixBackdropsThemeParityAsync(scope, widget, expectDark: false, scenario: "AfterSeasonalOff -> Light");

            // Switch back Light -> Dark and verify clean reversal as well
            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_ThemeMode"), 1, 380);
            await widget.Host.WaitForIdleAsync();
            Assert.AreEqual("Dark", scope.Store.GetSnapshot().Settings.Theme);

            await AssertAllSixBackdropsThemeParityAsync(scope, widget, expectDark: true, scenario: "AfterSeasonalOff -> Light -> Dark");
        }
        finally
        {
            widget.Close();
        }
    }

    [UITestMethod]
    public async Task DarkToLightRuntimeSwitch_AllSixBackdrops_AppAndWidget_WithoutSeasonal_AndWithCustomAccent()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Dark",
            Backdrop = AurequoTokens.BackdropMicaAltLabel,
            WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel,
            Language = "en-US",
            UseSystemAccentColor = true,
            SeasonalTheme = SeasonalThemeResolver.NoneMode,
            EnableSeasonalEffects = true
        });
        using var paths = new TestPathsScope();
        using var mcpFixture = new HermeticMcpFixtureScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 320);
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        var widget = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Widget Dark->Light Pure + Custom Accent Probe",
                Width = 420,
                Height = 620,
                Style = WindowStyle.None,
                Backdrop = scope.Store.GetSnapshot().Settings.ToWidgetBackdropChoice(),
                ActivateOnOpen = false
            },
            () => new TrayQuickFlyoutComponent(
                scope.Store,
                () => { },
                () => { },
                () => { },
                scanner: mcpFixture.Scanner,
                sync: mcpFixture.Sync));

        try
        {
            await WaitForUiAsync(350);
            await widget.Host.WaitForIdleAsync();

            // Pure Dark mode Settings ComboBoxes must resolve Dark background (not Light #B3FFFFFF when OS is Light)
            foreach (string comboId in new[]
            {
                "Setting_Language",
                "Setting_ThemeMode",
                "Setting_AccentColor_Mode",
                "Setting_SeasonalTheme",
                "Setting_Backdrop",
                "Setting_WidgetBackdrop"
            })
            {
                var combo = FindByAutomationId<ComboBox>(comboId);
                Assert.AreEqual(ElementTheme.Dark, combo.ActualTheme, $"{comboId} must resolve ActualTheme=Dark.");
                var bg = combo.Background as SolidColorBrush;
                Assert.IsNotNull(bg, $"{comboId}.Background must be a SolidColorBrush.");
                Assert.IsTrue(bg.Color.A <= 0x40,
                    $"{comboId} in Dark mode must not use opaque/bright Light fill (#{bg.Color.A:X2}{bg.Color.R:X2}{bg.Color.G:X2}{bg.Color.B:X2}).");
            }

            // Sub-case A: Pure Dark -> Light (Seasonal never turned on)
            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_ThemeMode"), 0, 380);
            await widget.Host.WaitForIdleAsync();
            Assert.AreEqual("Light", scope.Store.GetSnapshot().Settings.Theme);
            await AssertAllSixBackdropsThemeParityAsync(scope, widget, expectDark: false, scenario: "PureNoSeasonal Dark -> Light");

            // Sub-case B: Custom accent + LunarNewYear -> None in Dark, then Dark -> Light
            scope.Store.UpdateSettings(s => s with
            {
                Theme = "Dark",
                UseSystemAccentColor = false,
                CustomAccentColor = "#7C3AED",
                SeasonalTheme = SeasonalThemeResolver.LunarNewYearMode
            });
            await WaitForUiAsync(300);
            await widget.Host.WaitForIdleAsync();

            scope.Store.UpdateSettings(s => s with
            {
                SeasonalTheme = SeasonalThemeResolver.NoneMode
            });
            await WaitForUiAsync(280);
            await widget.Host.WaitForIdleAsync();

            await SelectComboAsync(FindByAutomationId<ComboBox>("Setting_ThemeMode"), 0, 380);
            await widget.Host.WaitForIdleAsync();
            Assert.AreEqual("Light", scope.Store.GetSnapshot().Settings.Theme);
            await AssertAllSixBackdropsThemeParityAsync(scope, widget, expectDark: false, scenario: "CustomAccent + Seasonal Off Dark -> Light");
        }
        finally
        {
            widget.Close();
        }
    }

    private static async Task AssertAllSixBackdropsThemeParityAsync(
        IsolatedStoreScope scope,
        ReactorWindow widget,
        bool expectDark,
        string scenario)
    {
        var backdropCombo = FindByAutomationId<ComboBox>("Setting_Backdrop");
        var widgetBackdropCombo = FindByAutomationId<ComboBox>("Setting_WidgetBackdrop");
        ElementTheme expectedTheme = expectDark ? ElementTheme.Dark : ElementTheme.Light;

        for (int index = 0; index < 6; index++)
        {
            string expectedLabel = AurequoTokens.BackdropPresets[index];
            BackdropPreset expectedPreset = AurequoTokens.ParseBackdropPreset(expectedLabel);

            await SelectComboAsync(backdropCombo, index, 260);
            await SelectComboAsync(widgetBackdropCombo, index, 220);
            await widget.Host.WaitForIdleAsync();
            (widget.NativeWindow.Content as FrameworkElement)?.UpdateLayout();

            // 1. Main app backdrop & root solid fill (when None)
            var mainBackdrop = Program.TestWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(mainBackdrop, $"[{scenario}/{expectedLabel}] Main SystemBackdrop must remain mounted.");
            Assert.AreEqual(expectedPreset, mainBackdrop.Preset, $"[{scenario}/{expectedLabel}] Main preset mismatch.");
            Assert.AreEqual(expectedTheme, mainBackdrop.ThemeOverride, $"[{scenario}/{expectedLabel}] Main backdrop ThemeOverride mismatch.");

            // 2. Shell_ContentSurface must carry Light or Dark Fluent surface brush
            var contentSurface = FindByAutomationId<Border>("Shell_ContentSurface");
            var contentBg = contentSurface.Background as SolidColorBrush;
            Assert.IsNotNull(contentBg, $"[{scenario}/{expectedLabel}] Shell_ContentSurface.Background must be a SolidColorBrush.");
            AssertSurfaceColorMatchesTheme(contentBg.Color, expectDark, $"[{scenario}/{expectedLabel}] Shell_ContentSurface");

            if (expectedPreset == BackdropPreset.None)
            {
                var shellRootPanel = Tree(Program.TestWindow.NativeWindow.Content)
                    .OfType<Panel>()
                    .FirstOrDefault(p => p.Background is SolidColorBrush scb && scb.Color.A == 0xFF);
                Assert.IsNotNull(shellRootPanel?.Background as SolidColorBrush,
                    $"[{scenario}/{expectedLabel}] Main shell root solid background must be set when Backdrop == None.");
                var rootColor = ((SolidColorBrush)shellRootPanel!.Background!).Color;
                AssertSolidBaseMatchesTheme(rootColor, expectDark, $"[{scenario}/{expectedLabel}] Main shell root solid base");
            }

            // 3. FluentCard must match target Light/Dark theme
            var backdropCard = FindByAutomationId<Border>("Setting_Backdrop_Card");
            var cardBrush = backdropCard.Background as SolidColorBrush
                ?? Tree(backdropCard).OfType<Border>().Select(b => b.Background).OfType<SolidColorBrush>().FirstOrDefault(b => b.Color.A > 0);
            Assert.IsNotNull(cardBrush, $"[{scenario}/{expectedLabel}] Setting_Backdrop_Card must resolve a Background brush.");
            AssertSurfaceColorMatchesTheme(cardBrush.Color, expectDark, $"[{scenario}/{expectedLabel}] Setting_Backdrop_Card");

            // 4. Open Window backdrop ComboBox popup and verify popup background & item ink contrast
            backdropCombo.IsDropDownOpen = true;
            await WaitForUiAsync(180);
            AssertComboBoxPopupContrast(
                Program.TestWindow.NativeWindow.Content?.XamlRoot,
                expectDark,
                $"[{scenario}/{expectedLabel}] Main Setting_Backdrop popup");
            backdropCombo.IsDropDownOpen = false;
            await WaitForUiAsync(100);

            // 5. Widget backdrop, card row, root solid fill (when None), and ComboBox popup
            var widgetBackdrop = widget.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.IsNotNull(widgetBackdrop, $"[{scenario}/{expectedLabel}] Widget SystemBackdrop must remain mounted.");
            Assert.AreEqual(expectedPreset, widgetBackdrop.Preset, $"[{scenario}/{expectedLabel}] Widget preset mismatch.");
            Assert.AreEqual(expectedTheme, widgetBackdrop.ThemeOverride, $"[{scenario}/{expectedLabel}] Widget backdrop ThemeOverride mismatch.");

            var widgetTree = Tree(widget.NativeWindow.Content).ToArray();
            var widgetCard = widgetTree.OfType<Border>()
                .FirstOrDefault(b => AutomationProperties.GetAutomationId(b).StartsWith("Tray_McpRow_", StringComparison.Ordinal));
            Assert.IsNotNull(widgetCard, $"[{scenario}/{expectedLabel}] Widget must contain at least one Tray_McpRow_* card.");
            var widgetCardBg = widgetCard.Background as SolidColorBrush;
            Assert.IsNotNull(widgetCardBg, $"[{scenario}/{expectedLabel}] Widget card must have a SolidColorBrush background.");
            AssertSurfaceColorMatchesTheme(widgetCardBg.Color, expectDark, $"[{scenario}/{expectedLabel}] Widget Tray_McpRow card");

            if (expectedPreset == BackdropPreset.None)
            {
                var widgetRootBorder = widgetTree.OfType<Border>()
                    .FirstOrDefault(b => b.CornerRadius.TopLeft >= 7.5 && b.Background is SolidColorBrush scb && scb.Color.A == 0xFF);
                Assert.IsNotNull(widgetRootBorder?.Background as SolidColorBrush,
                    $"[{scenario}/{expectedLabel}] Widget root solid background must be set when WidgetBackdrop == None.");
                var widgetRootColor = ((SolidColorBrush)widgetRootBorder!.Background!).Color;
                AssertSolidBaseMatchesTheme(widgetRootColor, expectDark, $"[{scenario}/{expectedLabel}] Widget root solid base");
            }

            var widgetFilterCombo = widgetTree.OfType<ComboBox>()
                .FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "Tray_McpAgentFilter");
            Assert.IsNotNull(widgetFilterCombo, $"[{scenario}/{expectedLabel}] Tray_McpAgentFilter ComboBox must be mounted.");
            widgetFilterCombo.IsDropDownOpen = true;
            await WaitForUiAsync(180);
            await widget.Host.WaitForIdleAsync();
            AssertComboBoxPopupContrast(
                widget.NativeWindow.Content?.XamlRoot,
                expectDark,
                $"[{scenario}/{expectedLabel}] Widget Tray_McpAgentFilter popup");
            widgetFilterCombo.IsDropDownOpen = false;
            await WaitForUiAsync(100);
        }
    }

    private static void AssertComboBoxPopupContrast(XamlRoot? xamlRoot, bool expectDark, string context)
    {
        Assert.IsNotNull(xamlRoot, $"{context}: XamlRoot must not be null.");
        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
        Assert.IsTrue(popups.Count > 0, $"{context}: Expected at least 1 open ComboBox popup.");

        var popupBorders = popups
            .SelectMany(p => Tree(p.Child))
            .OfType<Border>()
            .ToArray();
        Border? popupBgBorder = popupBorders.FirstOrDefault(b =>
                string.Equals(b.Name, "PopupBorder", StringComparison.OrdinalIgnoreCase)
                && b.Background is SolidColorBrush or AcrylicBrush)
            ?? popupBorders.FirstOrDefault(b =>
                (b.Background is SolidColorBrush scb && scb.Color.A >= 200)
                || b.Background is AcrylicBrush);
        Assert.IsNotNull(popupBgBorder, $"{context}: PopupBorder with SolidColorBrush or AcrylicBrush background must be present.");

        if (popupBgBorder.Background is AcrylicBrush acrylicBg)
        {
            Windows.UI.Color fallback = acrylicBg.FallbackColor;
            Windows.UI.Color tint = acrylicBg.TintColor;
            if (expectDark)
            {
                Assert.IsTrue(
                    fallback.R < 90 && fallback.G < 90 && fallback.B < 90
                    && tint.R < 90 && tint.G < 90 && tint.B < 90,
                    $"{context}: Expected Dark Acrylic popup background, got Fallback={fallback}, Tint={tint}.");
            }
            else
            {
                Assert.IsTrue(
                    fallback.R >= 225 && fallback.G >= 225 && fallback.B >= 225
                    && tint.R >= 225 && tint.G >= 225 && tint.B >= 225,
                    $"{context}: Expected Light Acrylic popup background, got Fallback={fallback}, Tint={tint}.");
            }
        }
        else
        {
            var popupBgColor = ((SolidColorBrush)popupBgBorder.Background!).Color;
            if (expectDark)
            {
                Assert.IsTrue(
                    popupBgColor.R < 90 && popupBgColor.G < 90 && popupBgColor.B < 90 && popupBgColor.A >= 200,
                    $"{context}: Expected Dark popup background, got {popupBgColor}.");
            }
            else
            {
                Assert.IsTrue(
                    popupBgColor.R >= 235 && popupBgColor.G >= 235 && popupBgColor.B >= 235 && popupBgColor.A >= 200,
                    $"{context}: Expected Light popup background (not dark #2C2C2C), got {popupBgColor}.");
            }
        }

        ComboBoxItem[] items = popups.SelectMany(p => Tree(p.Child)).OfType<ComboBoxItem>().ToArray();
        Assert.IsTrue(items.Length > 0, $"{context}: Expected realized ComboBoxItems inside open popup.");
        foreach (ComboBoxItem item in items)
        {
            TextBlock? tb = Tree(item).OfType<TextBlock>().FirstOrDefault();
            Assert.IsNotNull(tb, $"{context}: ComboBoxItem must contain a TextBlock.");
            if (tb.Foreground is SolidColorBrush fg)
            {
                if (expectDark)
                {
                    Assert.IsTrue(fg.Color.R > 180 && fg.Color.G > 180 && fg.Color.B > 180,
                        $"{context}: Item '{tb.Text}' had non-light foreground {fg.Color} in Dark mode.");
                }
                else
                {
                    Assert.IsTrue(fg.Color.R < 80 && fg.Color.G < 80 && fg.Color.B < 80,
                        $"{context}: Item '{tb.Text}' had non-dark foreground {fg.Color} in Light mode.");
                }
            }
        }
    }

    private static void AssertSurfaceColorMatchesTheme(Windows.UI.Color color, bool expectDark, string surfaceName)
    {
        if (expectDark)
        {
            bool isDarkSurface = (color.R < 90 && color.G < 90 && color.B < 90)
                || (color.R >= 220 && color.G >= 220 && color.B >= 220 && color.A <= 0x20);
            Assert.IsTrue(isDarkSurface, $"{surfaceName}: Expected Dark Fluent surface color, got {color}.");
        }
        else
        {
            bool isLightSurface = color.R >= 230 && color.G >= 230 && color.B >= 230 && color.A >= 0x28;
            Assert.IsTrue(isLightSurface, $"{surfaceName}: Expected bright Light Fluent surface color (never stuck Dark gray), got {color}.");
        }
    }

    private static void AssertSolidBaseMatchesTheme(Windows.UI.Color color, bool expectDark, string surfaceName)
    {
        if (expectDark)
        {
            Assert.IsTrue(color.R < 60 && color.G < 60 && color.B < 60 && color.A == 0xFF,
                $"{surfaceName}: Expected Dark solid base color, got {color}.");
        }
        else
        {
            Assert.IsTrue(color.R >= 235 && color.G >= 235 && color.B >= 235 && color.A == 0xFF,
                $"{surfaceName}: Expected Light solid base color, got {color}.");
        }
    }

    [UITestMethod]
    public async Task CrossFamilyBackdropTransitions_PureReactorVeil_CoversSynchronously_AndSettlesCleanly_OnAppAndWidget()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Theme = "Dark",
            Backdrop = AurequoTokens.BackdropMicaLabel,
            WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel,
            Language = "en-US",
            UseSystemAccentColor = true,
            SeasonalTheme = SeasonalThemeResolver.NoneMode
        });
        using var paths = new TestPathsScope();
        using var mcpFixture = new HermeticMcpFixtureScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 320);
        scope.Store.RequestNavigate(AppRoute.Settings);
        var settingsPage = await WaitForElementAsync<FrameworkElement>("SettingsPage");
        await WaitForRouteVisualSettledAsync(settingsPage);

        var widget = ReactorApp.OpenWindow(
            new WindowSpec
            {
                Title = "Widget Pure-Reactor Veil Probe",
                Width = 420,
                Height = 620,
                Style = WindowStyle.None,
                Backdrop = scope.Store.GetSnapshot().Settings.ToWidgetBackdropChoice(),
                ActivateOnOpen = false
            },
            () => new TrayQuickFlyoutComponent(
                scope.Store,
                () => { },
                () => { },
                () => { },
                scanner: mcpFixture.Scanner,
                sync: mcpFixture.Sync));

        static Border FindVeil(DependencyObject? root, string id) =>
            TreeIncludingCollapsed(root)
                .OfType<Border>()
                .FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == id)
            ?? throw new AssertFailedException(
                $"Veil '{id}' not found in visual tree. Borders=[{string.Join(", ", TreeIncludingCollapsed(root).OfType<Border>().Select(b => $"{AutomationProperties.GetAutomationId(b)}(vis={b.Visibility},op={b.Opacity})").Take(10))}], " +
                $"RootGrids=[{string.Join("; ", TreeIncludingCollapsed(root).OfType<Grid>().Take(3).Select(g => $"Grid({string.Join(",", g.Children.Select(c => c.GetType().Name + ":" + AutomationProperties.GetAutomationId(c)))})"))}]");

        static async Task WaitForVeilSettledAsync(
            ReactorWindow hostWindow,
            DependencyObject? root,
            string veilId,
            BackdropPreset expectedPreset,
            int timeoutMs = 800)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                await hostWindow.Host.WaitForIdleAsync();
                Border veil = FindVeil(root, veilId);
                var backdrop = hostWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
                if (veil.Visibility == Visibility.Collapsed && backdrop?.Preset == expectedPreset)
                {
                    await WaitForUiAsync(40);
                    return;
                }
                await Task.Delay(35);
            }

            Border finalVeil = FindVeil(root, veilId);
            var finalBackdrop = hostWindow.NativeWindow.SystemBackdrop as AurequoSystemBackdrop;
            Assert.AreEqual(expectedPreset, finalBackdrop?.Preset, $"Backdrop '{veilId}' did not converge to {expectedPreset}.");
            Assert.AreEqual(Visibility.Collapsed, finalVeil.Visibility, $"Veil '{veilId}' remained visible after {timeoutMs}ms.");
        }

        try
        {
            await WaitForUiAsync(320);
            await widget.Host.WaitForIdleAsync();

            // 1. Same-family switches never show the veil
            scope.Store.UpdateSettings(s => s with
            {
                Backdrop = AurequoTokens.BackdropMicaAltLabel,
                WidgetBackdrop = AurequoTokens.BackdropAcrylicThinLabel
            });
            await Program.TestWindow.Host.WaitForIdleAsync();
            await widget.Host.WaitForIdleAsync();

            Assert.AreEqual(Visibility.Collapsed, FindVeil(Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil").Visibility,
                "Same-family Mica -> MicaAlt switch must not activate Shell_BackdropTransitionVeil.");
            Assert.AreEqual(Visibility.Collapsed, FindVeil(widget.NativeWindow.Content, "Tray_BackdropTransitionVeil").Visibility,
                "Same-family AcrylicBase -> AcrylicThin switch must not activate Tray_BackdropTransitionVeil.");

            scope.Store.UpdateSettings(s => s with { WidgetBackdrop = AurequoTokens.BackdropGlassLabel });
            await widget.Host.WaitForIdleAsync();
            Assert.AreEqual(Visibility.Collapsed, FindVeil(widget.NativeWindow.Content, "Tray_BackdropTransitionVeil").Visibility,
                "Same-family AcrylicThin -> Glass switch must not activate Tray_BackdropTransitionVeil.");
            Assert.AreEqual(BackdropPreset.Glass, (widget.NativeWindow.SystemBackdrop as AurequoSystemBackdrop)?.Preset);

            // Reset widget back to AcrylicBase cleanly before cross-family verification
            scope.Store.UpdateSettings(s => s with { WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel });
            await widget.Host.WaitForIdleAsync();

            // 2. Cross-family switch covers synchronously on Frame 0 (before 28ms swap timer fires)
            scope.Store.UpdateSettings(s => s with { Backdrop = AurequoTokens.BackdropAcrylicBaseLabel });
            await Program.TestWindow.Host.WaitForIdleAsync();

            Border shellVeilImmediate = FindVeil(Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil");
            Assert.AreEqual(Visibility.Visible, shellVeilImmediate.Visibility,
                "Cross-family switch must show Shell_BackdropTransitionVeil synchronously on Frame 0.");
            Assert.AreEqual(1.0, shellVeilImmediate.Opacity, 0.01,
                "Shell_BackdropTransitionVeil must lock at full Opacity=1.0 on Frame 0.");

            await WaitForVeilSettledAsync(Program.TestWindow, Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil", BackdropPreset.AcrylicBase);
            Border shellVeilSettled = FindVeil(Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil");
            if (shellVeilSettled.Parent is Grid shellGrid)
            {
                Assert.AreEqual(0, shellGrid.Children.IndexOf(shellVeilSettled),
                    "Shell_BackdropTransitionVeil must remain at Grid index 0 behind shellMain.");
            }

            // 3. Full cross-family cycle on both App and Widget
            string[] cycleLabels =
            [
                AurequoTokens.BackdropNoneLabel,
                AurequoTokens.BackdropMicaLabel,
                AurequoTokens.BackdropGlassLabel,
                AurequoTokens.BackdropNoneLabel,
                AurequoTokens.BackdropMicaAltLabel
            ];
            foreach (string label in cycleLabels)
            {
                BackdropPreset expectedPreset = AurequoTokens.ParseBackdropPreset(label);
                scope.Store.UpdateSettings(s => s with { Backdrop = label, WidgetBackdrop = label });
                await WaitForVeilSettledAsync(Program.TestWindow, Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil", expectedPreset);
                await WaitForVeilSettledAsync(widget, widget.NativeWindow.Content, "Tray_BackdropTransitionVeil", expectedPreset);
            }

            // 4. Rapid interruption mid-reveal (None -> AcrylicBase -> mid-fade -> Mica) settles without stuck veil
            scope.Store.UpdateSettings(s => s with
            {
                Backdrop = AurequoTokens.BackdropNoneLabel,
                WidgetBackdrop = AurequoTokens.BackdropNoneLabel
            });
            await WaitForVeilSettledAsync(Program.TestWindow, Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil", BackdropPreset.None);
            await WaitForVeilSettledAsync(widget, widget.NativeWindow.Content, "Tray_BackdropTransitionVeil", BackdropPreset.None);

            scope.Store.UpdateSettings(s => s with
            {
                Backdrop = AurequoTokens.BackdropAcrylicBaseLabel,
                WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel
            });
            await Program.TestWindow.Host.WaitForIdleAsync();
            for (var i = 0; i < 34; i++)
            {
                var veilDuringReveal = FindVeil(Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil");
                if (veilDuringReveal.Visibility == Visibility.Visible && veilDuringReveal.Opacity < 0.99)
                {
                    break;
                }

                await WaitForUiAsync(15);
            }

            scope.Store.UpdateSettings(s => s with
            {
                Backdrop = AurequoTokens.BackdropMicaLabel,
                WidgetBackdrop = AurequoTokens.BackdropMicaLabel
            });

            await WaitForVeilSettledAsync(Program.TestWindow, Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil", BackdropPreset.Mica, timeoutMs: 1200);
            await WaitForVeilSettledAsync(widget, widget.NativeWindow.Content, "Tray_BackdropTransitionVeil", BackdropPreset.Mica, timeoutMs: 1200);

            Border settledShellVeil = FindVeil(Program.TestWindow.NativeWindow.Content, "Shell_BackdropTransitionVeil");
            if (settledShellVeil.Parent is Grid finalShellGrid)
            {
                Assert.AreEqual(0, finalShellGrid.Children.IndexOf(settledShellVeil),
                    "Shell_BackdropTransitionVeil must remain at Grid index 0 behind shellMain after mid-reveal interruption.");
            }
        }
        finally
        {
            widget.Close();
        }
    }

    [UITestMethod]
    public async Task McpPage_InitialScanShowsLivePercentAndSkeleton_AndHydratesInstantlyFromDiskSnapshot()
    {
        using var scope = new IsolatedStoreScope();
        var scanGate = new TaskCompletionSource<McpScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gatedScanner = new GatedProgressMcpScanner(scanGate.Task);
        var stubSync = new NoOpMcpSyncService();

        await MountAsync(new McpPage(
            scope.Store,
            scanner: gatedScanner,
            sync: stubSync), settleMs: 180);

        // 1. While first scan is pending, live progress card + Shimmer Skeleton must be visible (no duplicate header spinner)
        var progressCard = await WaitForElementAsync<FrameworkElement>("Mcp_ProgressCard");
        Assert.IsNotNull(progressCard);
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("Mcp_ShimmerSkeleton"));
        var pctText = await WaitForElementAsync<TextBlock>("Mcp_ProgressPercent");
        Assert.AreEqual("62%", pctText.Text);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_RefreshProgressBar"),
            "Initial scan without prior inventory must use full ProgressCard + ShimmerSkeleton, not compact SWR bar.");

        // 2. Complete scan -> atomic swap to loaded list, progress card & skeleton disappear
        var def = new McpServerDefinition
        {
            Id = "context7",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = new[] { "-y", "@upstash/context7-mcp" }
        };
        var target = new McpTargetInstance
        {
            TargetId = "global:antigravity",
            AgentTarget = McpAgentTarget.Antigravity,
            DisplayName = "Antigravity",
            ConfigPath = @"C:\Users\test\.gemini\config\mcp_config.json",
            AgentKey = AgentCatalog.KeyAntigravity
        };
        var item = new McpInventoryItem
        {
            CanonicalId = "context7",
            DisplayName = "context7",
            PrimaryDefinition = def,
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
                ["global:antigravity"] = def
            }
        };
        scanGate.SetResult(new McpScanResult
        {
            Targets = new[] { target },
            Items = new[] { item },
            ScannedAt = Program.FixtureTime
        });

        await WaitForElementAsync<FrameworkElement>("Mcp_ServerRow_context7");
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_ProgressCard"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Mcp_ShimmerSkeleton"));

        // 3. Wait briefly for background disk snapshot save, then verify a brand-new AppStore hydrates immediately (<10ms)
        await Task.Delay(250);
        using var reopenedStore = new AppStore(new Aurequo.Core.Services.AppSettingsService(scope.SettingsPath));
        Assert.IsNotNull(reopenedStore.GetSnapshot().McpInventory,
            "Reopening AppStore on the same settings path must immediately hydrate McpInventory from disk snapshot.");
        Assert.AreEqual(1, reopenedStore.GetSnapshot().McpInventory!.Items.Count);
    }

    private sealed class GatedProgressMcpScanner(Task<McpScanResult> completion) : IMcpScannerService
    {
        public Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
            IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
            bool includeBuiltInPlugins = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpTargetInstance>>([]);

        public Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
            AppSettings settings,
            bool includeBuiltInPlugins = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpTargetInstance>>([]);

        public Task<McpScanResult> ScanAsync(
            IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
            bool showBuiltInMcps = false,
            CancellationToken cancellationToken = default) =>
            completion;

        public Task<McpScanResult> ScanAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            completion;

        public Task<McpScanResult> ScanAsync(
            AppSettings settings,
            IProgress<ScanProgress>? progress,
            CancellationToken cancellationToken = default)
        {
            progress?.Report(new ScanProgress(62, ScanStage.ScanningLocal, 5, 8, 3, "OpenCode"));
            return completion;
        }
    }

    private sealed class NoOpMcpSyncService : IMcpSyncService
    {
        public Task<McpMutationResult> SetEnabledAsync(McpTargetInstance target, string nativeKey, bool enabled, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpMutationResult { Success = true });
        public Task<McpMutationResult> UpsertServerAsync(McpTargetInstance target, string nativeKey, McpServerDefinition definition, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpMutationResult { Success = true });
        public Task<McpMutationResult> RemoveServerAsync(McpTargetInstance target, string nativeKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpMutationResult { Success = true });
        public Task<McpMutationResult> SyncToTargetAsync(McpServerDefinition definition, McpTargetInstance destinationTarget, string? preferredKey = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpMutationResult { Success = true });
        public Task<McpHealthCheckResult> CheckHealthAsync(McpServerDefinition definition, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpHealthCheckResult { IsHealthy = true, Summary = "OK" });
    }

    private static async Task WaitForRouteVisualSettledAsync(FrameworkElement page, int timeoutMs = 1500)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            var visual = ElementCompositionPreview.GetElementVisual(page);
            if (page.IsHitTestVisible &&
                visual.Opacity >= 0.99f &&
                visual.Offset == System.Numerics.Vector3.Zero)
            {
                await WaitForUiAsync(60);
                return;
            }
            await WaitForUiAsync(40);
        }
    }
}

using System.Text;
using System.Text.Json;
using Aurequo.App.Components;
using Aurequo.App.Components.Tray;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Tests;

/// <summary>Self-hosted, unpackaged WinUI MTP runner. No user credentials or production settings.</summary>
public static class Program
{
    public static ReactorWindow TestWindow { get; private set; } = null!;
    public static AppStore Store { get; private set; } = null!;
    public static DateTimeOffset FixtureTime { get; } = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    [STAThread]
    public static void Main(string[] args)
    {
        ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
        ReactorApp.Run(_ =>
        {
            Application.Current.UnhandledException += (_, error) => File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "ui-error.log"), error.Exception.ToString() + Environment.NewLine);
            AurequoTokens.InitializeResources();
            bool isShowcase = args.Contains("--showcase");
            bool isTrayOnly = isShowcase && args.Contains("--tray-only");
            bool isLightPreview = args.Contains("--light");
            ElementTheme previewTheme = isLightPreview ? ElementTheme.Light : ElementTheme.Dark;
            TestWindow = ReactorApp.OpenWindow(
                isTrayOnly
                    ? new WindowSpec
                    {
                        Title = "Aurequo Tray Quick Switcher",
                        Width = 420,
                        Height = 680,
                        Style = WindowStyle.None,
                        CornerStyle = WindowCornerStyle.Rounded,
                        Backdrop = AurequoTokens.ToBackdropChoice(BackdropPreset.AcrylicBase, keepLit: true, theme: previewTheme),
                        ActivateOnOpen = true
                    }
                    : isShowcase
                        ? new WindowSpec
                        {
                            Title = "Aurequo - MCP & Skills Manager",
                            Width = 1640,
                            Height = 980,
                            CornerStyle = WindowCornerStyle.Rounded,
                            Backdrop = AurequoTokens.ToBackdropChoice(BackdropPreset.Mica, keepLit: true, theme: previewTheme),
                            ActivateOnOpen = true
                        }
                        : new WindowSpec
                        {
                            Title = "Aurequo UI Tests",
                            Width = args.Contains("--wide") ? 1920 : args.Contains("--narrow") ? 480 : 1200,
                            Height = 850,
                            ActivateOnOpen = true
                        },
                ctx => TextBlock("Preparing tests"));
            if (isTrayOnly && TestWindow.AppWindow.Presenter is OverlappedPresenter trayPresenter)
            {
                try { trayPresenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false); } catch { }
            }
            else if (isShowcase)
            {
                string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
                if (File.Exists(iconPath))
                {
                    try { TestWindow.AppWindow.SetIcon(iconPath); } catch { }
                }
            }
            UITestMethodAttribute.DispatcherQueue = TestWindow.NativeWindow.DispatcherQueue;
            TestWindow.NativeWindow.DispatcherQueue.TryEnqueue(async () =>
            {
                string settingsPath = Path.Combine(UiTestHarness.TestTempRoot, Guid.NewGuid().ToString("N"), "settings.json");
                string tempSettingsDir = Path.GetDirectoryName(settingsPath)!;
                var settings = new AppSettingsService(settingsPath);
                var store = new AppStore(settings, new FixtureClock());
                TestPathsScope? layoutPreviewPaths = null;
                Store = store;
                TestWindow.Closed += (_, _) =>
                {
                    store.Dispose();
                    layoutPreviewPaths?.Dispose();
                    if (args.Contains("--preview"))
                    {
                        try
                        {
                            if (Directory.Exists(tempSettingsDir)) Directory.Delete(tempSettingsDir, recursive: true);
                        }
                        catch
                        {
                        }
                        ReactorApp.Exit();
                    }
                };
                if (args.Contains("--preview"))
                {
                    if (isShowcase)
                    {
                        store.UpdateSettings(s => s with
                        {
                            Theme = isLightPreview ? "Light" : "Dark",
                            Language = "en-US",
                            Backdrop = AurequoTokens.BackdropMicaLabel,
                            WidgetBackdrop = AurequoTokens.BackdropAcrylicBaseLabel,
                            UseSystemAccentColor = true,
                            SeasonalTheme = args.Contains("--christmas") ? SeasonalThemeResolver.ChristmasMode : SeasonalThemeResolver.NoneMode,
                            EnableSeasonalEffects = true
                        });
                        SystemTheme.Refresh();
                        AccentColorService.Apply(store.GetSnapshot().Settings, previewTheme);
                        (layoutPreviewPaths, var showcaseRegistry) = CreateShowcaseFixture();
                        if (isTrayOnly)
                        {
                            var mcpStash = new McpStashStore(layoutPreviewPaths.McpStashPath);
                            var mcpScanner = new McpScannerService(
                                stashStore: mcpStash,
                                userProfileOverride: layoutPreviewPaths.UserProfileDir,
                                appDataOverride: layoutPreviewPaths.AppDataDir,
                                stashPathOverride: layoutPreviewPaths.McpStashPath);
                            var mcpSync = new McpSyncService(
                                stashStore: mcpStash,
                                userProfileOverride: layoutPreviewPaths.UserProfileDir,
                                stashPathOverride: layoutPreviewPaths.McpStashPath);
                            var providers = new SkillSourceProviderResolver(new ISkillSourceProvider[]
                            {
                                new GitHubSkillSourceProvider(showcaseRegistry),
                                new GitLabSkillSourceProvider()
                            });
                            var skillsScanner = new SkillsScannerService(showcaseRegistry, layoutPreviewPaths.UserProfileDir, providers);
                            var skillsSync = new SkillsSyncService(skillsScanner, showcaseRegistry, layoutPreviewPaths.UserProfileDir, providers);
                            TestWindow.Host.Mount(new TrayQuickFlyoutComponent(
                                store,
                                () => { },
                                () => { },
                                () => ReactorApp.Exit(),
                                scanner: mcpScanner,
                                sync: mcpSync,
                                skillsScanner: skillsScanner,
                                skillsSync: skillsSync));
                        }
                        else
                        {
                            TestWindow.Host.Mount(UiTestHarness.CreateHermeticShell(store, layoutPreviewPaths, registry: showcaseRegistry));
                        }
                    }
                    else
                    {
                        store.UpdateSettings(s => s with { Theme = args.Contains("--light") ? "Light" : "Dark" });
                        if (args.Contains("--layout-fixture"))
                        {
                            layoutPreviewPaths = CreateLayoutPreviewFixture(store);
                            TestWindow.Host.Mount(UiTestHarness.CreateHermeticShell(store, layoutPreviewPaths));
                        }
                        else
                        {
                            TestWindow.Host.Mount(new AppShellComponent(store));
                        }
                    }
                    await TestWindow.Host.WaitForIdleAsync();
                    if (!isTrayOnly && args.Contains("--settings")) store.RequestNavigate(AppRoute.Settings);
                    if (!isTrayOnly && args.Contains("--skills")) store.RequestNavigate(AppRoute.Skills);
                    if (args.Contains("--tray"))
                    {
                        var trayWin = ReactorApp.OpenWindow(new WindowSpec { Title = "Aurequo Test Tray", Width = 420, Height = 720, Style = WindowStyle.None, Backdrop = store.GetSnapshot().Settings.ToWidgetBackdropChoice(), CornerStyle = WindowCornerStyle.Rounded },
                            () => new TrayQuickFlyoutComponent(store, () => store.RequestNavigate(AppRoute.Mcp), () => store.RequestNavigate(AppRoute.Settings), () => ReactorApp.Exit()));
                        try { if (trayWin.AppWindow.Presenter is OverlappedPresenter tp) tp.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false); } catch { }

                        var menuWin = ReactorApp.OpenWindow(new WindowSpec { Title = "Aurequo Test Context Menu", Width = 196, Height = 194, Style = WindowStyle.None, Backdrop = AurequoTokens.ToBackdropChoice(BackdropPreset.AcrylicThin, keepLit: true), CornerStyle = WindowCornerStyle.Rounded, ResizeMode = WindowResizeMode.NoResize },
                            () => new TrayContextMenuComponent(store, () => store.RequestNavigate(AppRoute.Mcp), () => store.TriggerRescan(), () => store.RequestNavigate(AppRoute.Settings), () => ReactorApp.Exit()));
                        try { if (menuWin.AppWindow.Presenter is OverlappedPresenter mp) { mp.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false); mp.IsResizable = false; } } catch { }
                    }
                    return;
                }
                try { Environment.ExitCode = await MicrosoftTestingPlatformApplication.RunAsync(args); }
                finally
                {
                    TestWindow.Close();
                    try
                    {
                        if (Directory.Exists(tempSettingsDir))
                        {
                            Directory.Delete(tempSettingsDir, recursive: true);
                        }
                    }
                    catch
                    {
                    }
                    ReactorApp.Exit(Environment.ExitCode);
                }
            });
        });
    }

    private static TestPathsScope CreateLayoutPreviewFixture(AppStore store)
    {
        var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("LayoutPreview", ".agents/skills");
        store.UpdateSettings(settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Layout fixture" } }
        });

        TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            "a-layout-skill",
            "---\nname: a-layout-skill\ndescription: A deterministic long description used to review the skill row, responsive filters, and detail pane without reading user data.\n---\n\n" +
            "# Layout fixture\n\nThis **bold text** and `inline code` are intentionally included.\n\n" +
            "- First item\n- Second item\n\n" +
            "A second paragraph gives the source preview enough content to exercise its scroll region.\n");
        TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            "z-compact-skill",
            "---\nname: z-compact-skill\ndescription: Short fixture\n---\n\n# Compact fixture\n");

        string mcpConfigPath = Path.Combine(paths.UserProfileDir, ".gemini", "config", "mcp_config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(mcpConfigPath)!);
        File.WriteAllText(mcpConfigPath,
            """
            {
              "mcpServers": {
                "layout-alpha": { "command": "node", "args": ["server.js", "--mode", "fixture"] },
                "layout-beta": { "command": "python", "args": ["-m", "server"] },
                "layout-http": { "serverUrl": "https://example.test/mcp" },
                "layout-events": { "serverUrl": "https://example.test/sse" }
              }
            }
            """,
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return paths;
    }

    private static (TestPathsScope Paths, IGitHubSkillsRegistryService Registry) CreateShowcaseFixture()
    {
        var paths = new TestPathsScope();
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var upstreamByKey = new Dictionary<string, UpstreamSkillEntry>(StringComparer.OrdinalIgnoreCase);

        static void WriteText(string path, string content, Encoding enc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, enc);
        }

        // Synthetic cross-agent MCP server configs (no personal paths or real secrets)
        WriteText(
            Path.Combine(paths.UserProfileDir, ".gemini", "antigravity", "mcp_config.json"),
            """
            {
              "mcpServers": {
                "context7": {
                  "command": "npx",
                  "args": ["-y", "@upstash/context7-mcp"]
                },
                "microsoft-learn": {
                  "serverUrl": "https://learn.microsoft.com/api/mcp"
                },
                "github": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-github"],
                  "env": {
                    "GITHUB_PERSONAL_ACCESS_TOKEN": "example_demo_showcase_token_9876"
                  }
                },
                "filesystem": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-filesystem", "C:\\Workspaces\\DemoApp"]
                }
              }
            }
            """,
            utf8NoBom);

        WriteText(
            Path.Combine(paths.UserProfileDir, ".codex", "config.toml"),
            """
            [mcp_servers.context7]
            command = "npx"
            args = ["-y", "@upstash/context7-mcp"]
            enabled = true

            [mcp_servers.playwright]
            command = "npx"
            args = ["-y", "@playwright/mcp@latest"]
            enabled = true
            """,
            utf8NoBom);

        WriteText(
            Path.Combine(paths.UserProfileDir, ".copilot", "mcp-config.json"),
            """
            {
              "mcpServers": {
                "microsoft-learn": {
                  "url": "https://learn.microsoft.com/api/mcp"
                },
                "github": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-github"]
                }
              }
            }
            """,
            utf8NoBom);

        WriteText(
            Path.Combine(paths.UserProfileDir, ".claude.json"),
            """
            {
              "mcpServers": {
                "context7": {
                  "command": "npx",
                  "args": ["-y", "@upstash/context7-mcp"]
                },
                "github": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-github"]
                },
                "filesystem": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-filesystem", "C:\\Workspaces\\DemoApp"]
                }
              }
            }
            """,
            utf8NoBom);

        WriteText(
            Path.Combine(paths.AppDataDir, "Code", "User", "mcp.json"),
            """
            {
              "servers": {
                "microsoft-learn": {
                  "type": "http",
                  "url": "https://learn.microsoft.com/api/mcp"
                },
                "playwright": {
                  "type": "stdio",
                  "command": "npx",
                  "args": ["-y", "@playwright/mcp@latest"]
                }
              }
            }
            """,
            utf8NoBom);

        WriteText(
            Path.Combine(paths.UserProfileDir, ".cursor", "mcp.json"),
            """
            {
              "mcpServers": {
                "context7": {
                  "command": "npx",
                  "args": ["-y", "@upstash/context7-mcp"]
                },
                "playwright": {
                  "command": "npx",
                  "args": ["-y", "@playwright/mcp@latest"]
                }
              }
            }
            """,
            utf8NoBom);

        // Synthetic cross-agent SKILL.md library with provenance metadata
        void WriteShowcaseSkill(
            string targetRoot,
            string skillId,
            string sourceRepo,
            string relPath,
            string skillMd,
            string? pluginName = null,
            bool simulateUpstreamUpdate = false)
        {
            string skillDir = TestPathsScope.WriteSkill(targetRoot, skillId, skillMd);
            byte[] bytes = utf8NoBom.GetBytes(skillMd);
            string localSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(bytes);
            string upstreamSha = simulateUpstreamUpdate ? new string('b', 40) : localSha;
            var provenance = new AurequoSkillMetadata
            {
                SourceHost = SkillSourceHost.GitHub,
                SkillId = skillId,
                SourceRepo = sourceRepo,
                SourceUrl = $"https://github.com/{sourceRepo}",
                PluginName = pluginName,
                Branch = "main",
                RelativePath = relPath,
                SkillMdBlobSha = localSha,
                FileBlobShas = new(StringComparer.OrdinalIgnoreCase) { ["SKILL.md"] = localSha },
                InstalledAtUtc = FixtureTime
            };
            WriteText(
                Path.Combine(skillDir, ".aurequo-skill.json"),
                JsonSerializer.Serialize(provenance),
                utf8NoBom);

            string entryKey = $"{sourceRepo}:{skillId}";
            if (!upstreamByKey.ContainsKey(entryKey))
            {
                upstreamByKey[entryKey] = new UpstreamSkillEntry
                {
                    SkillId = skillId,
                    SourceHost = SkillSourceHost.GitHub,
                    SourceUrl = $"https://github.com/{sourceRepo}",
                    PluginName = pluginName,
                    SourceRepo = sourceRepo,
                    Branch = "main",
                    RelativePath = relPath,
                    SkillMdBlobSha = upstreamSha,
                    Files = new[] { new UpstreamSkillFile("SKILL.md", upstreamSha, bytes.Length) }
                };
            }
        }

        string antigravitySkills = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills");
        string codexSkills = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        string copilotSkills = Path.Combine(paths.UserProfileDir, ".copilot", "skills");
        string claudeSkills = Path.Combine(paths.UserProfileDir, ".claude", "skills");
        string cursorSkills = Path.Combine(paths.UserProfileDir, ".cursor", "skills");

        const string winuiDesignMd =
            """
            ---
            name: winui-design
            description: Build Fluent 2 WinUI 3 interfaces with Mica backdrops, theme tokens, and accessible contrast.
            license: MIT
            ---

            # WinUI 3 Fluent 2 Design Guidelines

            Use native `Microsoft.UI.Reactor` primitives and system semantic theme brushes across **Light**, **Dark**, and **High Contrast** modes.

            - Prefer `Theme.CardBackground`, `Theme.LayerFill`, and `Theme.SecondaryText` instead of hardcoded colors.
            - Set meaningful `AutomationName` and `AutomationId` values on every interactive control.
            - Preserve responsive spacing between navigation rail and list-detail panes.

            ```csharp
            Border(
                VStack(8,
                    BodyStrong("MCP Server Readiness"),
                    Caption("Verified via HTTP health probe")
                        .Foreground(Theme.SecondaryText)))
            .Padding(16)
            .CornerRadius(8)
            .Background(Theme.CardBackground);
            ```
            """;

        const string dotnetBestMd =
            """
            ---
            name: dotnet-best-practices
            description: Apply modern .NET 11 patterns, nullable reference types, and cancellation propagation.
            ---

            # .NET Best Practices

            - Propagate `CancellationToken` through all async service and I/O calls.
            - Keep file adapters deterministic and atomic when updating host configurations.
            """;

        const string csharpAsyncMd =
            """
            ---
            name: csharp-async
            description: Avoid sync-over-async deadlocks and marshal UI updates safely back to the DispatcherQueue.
            ---

            # C# Async Guidelines

            - Never block on `Task.Result` or `.Wait()` on the UI thread.
            - Marshal state notifications to `DispatcherQueue` cleanly.
            """;

        const string winuiTestingMd =
            """
            ---
            name: winui-ui-testing
            description: Write reliable WinUI 3 UI automation tests covering layout, themes, and keyboard navigation.
            ---

            # WinUI UI Testing

            - Verify rendered layout alignment with `TransformToVisual`.
            - Assert runtime Light/Dark and localization updates without restarting.
            """;

        const string storePublisherMd =
            """
            ---
            name: microsoft-store-publisher
            description: Prepare MSIX packaging, WACK validation, and Microsoft Partner Center Store submissions.
            ---

            # Microsoft Store Publisher

            - Validate Package Identity, Publisher ID, and `runFullTrust` declaration before submission.
            """;

        foreach (string dir in new[] { antigravitySkills, copilotSkills, cursorSkills })
            WriteShowcaseSkill(dir, "winui-design", "microsoft/winappCli", "skills/winui-design", winuiDesignMd, pluginName: "winapp");

        foreach (string dir in new[] { antigravitySkills, codexSkills, claudeSkills })
            WriteShowcaseSkill(dir, "dotnet-best-practices", "dotnet/skills", "skills/dotnet-best-practices", dotnetBestMd, simulateUpstreamUpdate: true);

        foreach (string dir in new[] { antigravitySkills, copilotSkills })
            WriteShowcaseSkill(dir, "csharp-async", "dotnet/skills", "skills/csharp-async", csharpAsyncMd);

        foreach (string dir in new[] { antigravitySkills, codexSkills })
            WriteShowcaseSkill(dir, "winui-ui-testing", "microsoft/winappCli", "skills/winui-ui-testing", winuiTestingMd, pluginName: "winapp");

        foreach (string dir in new[] { antigravitySkills, claudeSkills })
            WriteShowcaseSkill(dir, "microsoft-store-publisher", "microsoft/winappCli", "skills/microsoft-store-publisher", storePublisherMd);

        return (paths, new StubGitHubSkillsRegistryService(upstreamByKey.Values));
    }

    private sealed class FixtureClock : TimeProvider { public override DateTimeOffset GetUtcNow() => FixtureTime; }
}

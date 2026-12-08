using Aurequo.App.Components;
using Aurequo.App.Components.Tray;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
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
            TestWindow = ReactorApp.OpenWindow(new WindowSpec
            {
                Title = "Aurequo UI Tests", Width = args.Contains("--wide") ? 1920 : args.Contains("--narrow") ? 480 : 1200, Height = 850, ActivateOnOpen = true
            }, ctx => TextBlock("Preparing tests"));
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
                    await TestWindow.Host.WaitForIdleAsync();
                    if (args.Contains("--settings")) store.RequestNavigate(AppRoute.Settings);
                    if (args.Contains("--skills")) store.RequestNavigate(AppRoute.Skills);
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

    private sealed class FixtureClock : TimeProvider { public override DateTimeOffset GetUtcNow() => FixtureTime; }
}

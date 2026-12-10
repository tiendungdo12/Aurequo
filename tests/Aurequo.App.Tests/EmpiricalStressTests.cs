using System.Diagnostics;
using System.Text.Json;
using Aurequo.App;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
public sealed class EmpiricalStressTests
{
    [UITestMethod]
    public async Task SkillsFixture_600Items_MeasuresScanAndRender()
    {
        const int fixtureSkillCount = 600;
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("PerfFixture", ".agents/skills");
        string skillRoot = Path.Combine(workspace, ".agents", "skills");

        for (int index = 0; index < fixtureSkillCount; index++)
        {
            string skillId = $"perf-skill-{index:D3}";
            TestPathsScope.WriteSkill(
                skillRoot,
                skillId,
                $"---\nname: {skillId}\ndescription: Performance fixture skill {index}\n---\n\n# {skillId}\n");
        }

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace } }
        });
        var registry = new StubGitHubSkillsRegistryService([]);
        var scanner = new SkillsScannerService(registry, paths.UserProfileDir);

        var scanTimer = Stopwatch.StartNew();
        var result = await Task.Run(
            () => scanner.ScanAsync(scope.Store.GetSnapshot().Settings, forceRefresh: true),
            CancellationToken.None);
        scanTimer.Stop();
        Assert.AreEqual(fixtureSkillCount, result.InstalledSkillsCount);

        await MountAsync(CreateHermeticShell(scope.Store, paths, registry: registry, scanner: scanner));
        var renderTimer = Stopwatch.StartNew();
        scope.Store.RequestNavigate(AppRoute.Skills);
        await WaitForElementAsync<Microsoft.UI.Xaml.FrameworkElement>("Skills_InstalledList", timeoutMs: 30000);
        renderTimer.Stop();

        string? resultPath = Environment.GetEnvironmentVariable("AUREQUO_PERF_RESULT_PATH");
        if (!string.IsNullOrWhiteSpace(resultPath))
        {
            var metrics = new
            {
                measuredAtUtc = DateTimeOffset.UtcNow,
                fixtureSkillCount,
                scannedSkillCount = result.InstalledSkillsCount,
                scanMilliseconds = scanTimer.Elapsed.TotalMilliseconds,
                renderMilliseconds = renderTimer.Elapsed.TotalMilliseconds
            };
            await File.WriteAllTextAsync(
                Path.GetFullPath(resultPath),
                JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    [TestMethod]
    [DataRow("None (Solid)", BackdropPreset.None)]
    [DataRow("none", BackdropPreset.None)]
    [DataRow("solid", BackdropPreset.None)]
    [DataRow("Mica", BackdropPreset.Mica)]
    [DataRow("mica", BackdropPreset.Mica)]
    [DataRow("MICA", BackdropPreset.Mica)]
    [DataRow("  Mica  ", BackdropPreset.Mica)]
    [DataRow("Mica Alt", BackdropPreset.MicaAlt)]
    [DataRow("mica alt", BackdropPreset.MicaAlt)]
    [DataRow("MICA ALT", BackdropPreset.MicaAlt)]
    [DataRow("  Mica Alt  ", BackdropPreset.MicaAlt)]
    [DataRow("Acrylic (Base)", BackdropPreset.AcrylicBase)]
    [DataRow("acrylic (base)", BackdropPreset.AcrylicBase)]
    [DataRow("ACRYLIC (BASE)", BackdropPreset.AcrylicBase)]
    [DataRow("  Acrylic (Base)  ", BackdropPreset.AcrylicBase)]
    [DataRow("Acrylic (Thin)", BackdropPreset.AcrylicThin)]
    [DataRow("acrylic (thin)", BackdropPreset.AcrylicThin)]
    [DataRow("ACRYLIC (THIN)", BackdropPreset.AcrylicThin)]
    [DataRow("  Acrylic (Thin)  ", BackdropPreset.AcrylicThin)]
    [DataRow("Glass (Clear Acrylic)", BackdropPreset.Glass)]
    [DataRow("glass", BackdropPreset.Glass)]
    [DataRow("clear acrylic", BackdropPreset.Glass)]
    public void ParseBackdropPreset_AllSixPresetsAndVariants_ResolvesCorrectly(string input, BackdropPreset expected)
    {
        Assert.AreEqual(expected, AurequoTokens.ParseBackdropPreset(input));
    }

    [TestMethod]
    [DataRow("MicaAlt", "MicaAlt")]
    [DataRow("micaalt", "MicaAlt")]
    [DataRow("mica-alt", "MicaAlt")]
    [DataRow("MICA-ALT", "MicaAlt")]
    [DataRow("desktopacrylic", "DesktopAcrylic")]
    [DataRow("DesktopAcrylic", "DesktopAcrylic")]
    [DataRow("DESKTOPACRYLIC", "DesktopAcrylic")]
    [DataRow("acrylic", "DesktopAcrylic")]
    [DataRow("Acrylic", "DesktopAcrylic")]
    [DataRow("acrylic(base)", "DesktopAcrylic")]
    [DataRow("acrylicthin", "AcrylicThin")]
    [DataRow("AcrylicThin", "AcrylicThin")]
    [DataRow("acrylic-thin", "AcrylicThin")]
    [DataRow("acrylic(thin)", "AcrylicThin")]
    [DataRow("None (Solid)", "None")]
    public void ToBackdropKind_LegacyValues_ResolvesCorrectlyWithoutCrashing(string legacyInput, string expected)
    {
        var settings = new AppSettings { Backdrop = legacyInput };
        Assert.AreEqual(expected, settings.ToBackdropKind().ToString());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("random")]
    [DataRow("unknown")]
    [DataRow("12345")]
    [DataRow("!@#$%^")]
    public void ToBackdropKind_InvalidStrings_FallsBackToMicaWithoutCrashing(string invalidInput)
    {
        var settings = new AppSettings { Backdrop = invalidInput };
        Assert.AreEqual("Mica", settings.ToBackdropKind().ToString());
    }

    [TestMethod]
    public void ToBackdropKind_NullBackdrop_FallsBackToMicaWithoutCrashing()
    {
        var settings = new AppSettings { Backdrop = null! };
        Assert.AreEqual("Mica", settings.ToBackdropKind().ToString());
    }

    [TestMethod]
    public void ColdStart_WindowSpecReflectsSavedSettings()
    {
        var prop = typeof(WindowSpec).GetProperty("Backdrop");
        Assert.IsNotNull(prop, "WindowSpec must have a Backdrop property");
        Assert.IsTrue(prop.PropertyType.Name.Contains("Backdrop"), $"Property type should be backdrop-related but was {prop.PropertyType.FullName}");

        foreach (var (backdropName, expectedPreset) in new[]
        {
            ("None (Solid)", BackdropPreset.None),
            ("Mica", BackdropPreset.Mica),
            ("Mica Alt", BackdropPreset.MicaAlt),
            ("Acrylic (Base)", BackdropPreset.AcrylicBase),
            ("Acrylic (Thin)", BackdropPreset.AcrylicThin),
            ("Glass (Clear Acrylic)", BackdropPreset.Glass)
        })
        {
            var settings = new AppSettings { Backdrop = backdropName };
            Assert.AreEqual(expectedPreset, AurequoTokens.ParseBackdropPreset(settings.Backdrop));
        }
    }

    [TestMethod]
    public void AppBuildInfo_RuntimeProperties_AreValidAndPopulated()
    {
        Assert.IsFalse(string.IsNullOrWhiteSpace(AppBuildInfo.AppVersion), "AppVersion must not be empty");
        StringAssert.StartsWith(AppBuildInfo.AppVersion, "v");
        Assert.AreEqual("v1.0.1", AppBuildInfo.AppVersion);

        Assert.IsFalse(string.IsNullOrWhiteSpace(AppBuildInfo.ReactorVersion), "ReactorVersion must not be empty");
        Assert.IsFalse(string.IsNullOrWhiteSpace(AppBuildInfo.WindowsAppSdkVersion), "WindowsAppSdkVersion must not be empty");
        Assert.IsFalse(string.IsNullOrWhiteSpace(AppBuildInfo.DotNetVersion), "DotNetVersion must not be empty");
        Assert.IsFalse(string.IsNullOrWhiteSpace(AppBuildInfo.OsVersion), "OsVersion must not be empty");
        Assert.AreEqual("x64", AppBuildInfo.Architecture, "Architecture must resolve to x64 on this x64 build");
    }

    [TestMethod]
    [DataRow(AppBuildInfo.GitHubRepoUrl)]
    [DataRow(AppBuildInfo.ReportIssueUrl)]
    [DataRow(AppBuildInfo.LicenseUrl)]
    public void AppBuildInfo_ActionCardUrls_AreValidHttpsUris(string url)
    {
        Assert.IsTrue(Uri.TryCreate(url, UriKind.Absolute, out var uri), $"URL {url} must be a valid absolute URI");
        Assert.AreEqual(Uri.UriSchemeHttps, uri.Scheme, $"URL {url} must use HTTPS scheme");
        Assert.IsFalse(string.IsNullOrWhiteSpace(uri.Host), $"URL {url} must have a valid host");
    }

    [TestMethod]
    [DataRow("Mica", BackdropPreset.Mica)]
    [DataRow("Mica Alt", BackdropPreset.MicaAlt)]
    [DataRow("Acrylic (Base)", BackdropPreset.AcrylicBase)]
    [DataRow("Acrylic (Thin)", BackdropPreset.AcrylicThin)]
    [DataRow("Glass (Clear Acrylic)", BackdropPreset.Glass)]
    public void ToBackdropChoice_MaterialPresets_UseStaticCachedFactory(string backdrop, BackdropPreset expectedPreset)
    {
        var settings = new AppSettings { Backdrop = backdrop, KeepBackdropLitWhenInactive = true };
        var choice1 = settings.ToBackdropChoice();
        var choice2 = settings.ToBackdropChoice();

        Assert.IsNotNull(choice1.Factory);
        Assert.IsTrue(ReferenceEquals(choice1.Factory, choice2.Factory));
        Assert.AreEqual(choice1, choice2);
        Assert.AreEqual(AurequoTokens.GetBackdropFactory(expectedPreset, keepLit: true), choice1.Factory);
    }

    [TestMethod]
    public void ToBackdropChoice_NonePreset_UsesBackdropKindNoneWithoutFactory()
    {
        var settings = new AppSettings { Backdrop = "None (Solid)" };
        var choice = settings.ToBackdropChoice();
        Assert.AreEqual(BackdropKind.None, choice.Kind);
        Assert.IsNull(choice.Factory);
    }

    [TestMethod]
    public void ToBackdropChoice_NullSettingsOrBackdrop_FallsBackToMica()
    {
        AppSettings? nullSettings = null;
        Assert.AreEqual(AurequoTokens.GetBackdropFactory(BackdropPreset.Mica, keepLit: true), nullSettings.ToBackdropChoice().Factory);

        var settingsWithNullBackdrop = new AppSettings { Backdrop = null! };
        Assert.AreEqual(AurequoTokens.GetBackdropFactory(BackdropPreset.Mica, keepLit: true), settingsWithNullBackdrop.ToBackdropChoice().Factory);
    }

    [TestMethod]
    public void WidgetBackdrop_DefaultsToAcrylicBaseAndIgnoresWindowBackdrop()
    {
        var settings = new AppSettings { Backdrop = "Mica Alt" };
        Assert.AreEqual(BackdropKind.DesktopAcrylic, settings.ToWidgetBackdropKind());
        Assert.AreEqual(AurequoTokens.GetBackdropFactory(BackdropPreset.AcrylicBase, keepLit: true), settings.ToWidgetBackdropChoice().Factory);

        var micaWidget = settings with { WidgetBackdrop = "Mica" };
        Assert.AreEqual(BackdropKind.Mica, micaWidget.ToWidgetBackdropKind());
        Assert.AreEqual(BackdropKind.MicaAlt, micaWidget.ToBackdropKind());

        var unknown = settings with { WidgetBackdrop = "not-a-material" };
        Assert.AreEqual(BackdropKind.DesktopAcrylic, unknown.ToWidgetBackdropKind());
    }
}

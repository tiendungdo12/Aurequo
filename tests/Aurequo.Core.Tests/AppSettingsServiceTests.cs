using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class AppSettingsServiceTests
{
    private string _testConfigDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _testConfigDir = Path.Combine(Path.GetTempPath(), "AurequoTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testConfigDir);
    }

    [TestCleanup]
    public void Teardown()
    {
        try
        {
            if (Directory.Exists(_testConfigDir))
            {
                Directory.Delete(_testConfigDir, true);
            }
        }
        catch
        {
        }
    }

    [TestMethod]
    public void DefaultSettings_HaveExpectedValues()
    {
        var service = new AppSettingsService(_testConfigDir);
        var settings = service.Current;

        Assert.AreEqual("System", settings.Theme);
        Assert.AreEqual("Mica", settings.Backdrop);
        Assert.AreEqual("Acrylic (Base)", settings.WidgetBackdrop);
        Assert.IsTrue(settings.KeepBackdropLitWhenInactive);
        Assert.IsTrue(settings.CloseToTray);
        Assert.IsFalse(settings.StartMinimized);
        Assert.IsFalse(settings.LaunchAtStartup);
        Assert.IsFalse(settings.ShowBuiltInAgentSkills);
        Assert.IsFalse(settings.ShowBuiltInMcps);
        Assert.IsTrue(settings.EnableSkillUpdateNotifications);
    }

    [TestMethod]
    public void Update_PersistsToDiskAndNotifiesEvent()
    {
        var service = new AppSettingsService(_testConfigDir);
        bool eventFired = false;
        AppSettings? updatedSnapshot = null;

        service.SettingsChanged += (sender, s) =>
        {
            eventFired = true;
            updatedSnapshot = s;
        };

        service.Update(s => s with
        {
            Theme = "Dark",
            Backdrop = "Glass (Clear Acrylic)",
            WidgetBackdrop = "Acrylic (Thin)",
            KeepBackdropLitWhenInactive = false,
            ShowBuiltInMcps = true,
            EnableSkillUpdateNotifications = false
        });

        Assert.IsTrue(eventFired);
        Assert.IsNotNull(updatedSnapshot);
        Assert.AreEqual("Dark", updatedSnapshot.Theme);
        Assert.AreEqual("Glass (Clear Acrylic)", updatedSnapshot.Backdrop);
        Assert.AreEqual("Acrylic (Thin)", updatedSnapshot.WidgetBackdrop);
        Assert.IsFalse(updatedSnapshot.KeepBackdropLitWhenInactive);
        Assert.IsTrue(updatedSnapshot.ShowBuiltInMcps);
        Assert.IsFalse(updatedSnapshot.EnableSkillUpdateNotifications);

        // Verify fresh instance loads from disk
        var service2 = new AppSettingsService(_testConfigDir);
        Assert.AreEqual("Dark", service2.Current.Theme);
        Assert.AreEqual("Glass (Clear Acrylic)", service2.Current.Backdrop);
        Assert.AreEqual("Acrylic (Thin)", service2.Current.WidgetBackdrop);
        Assert.IsFalse(service2.Current.KeepBackdropLitWhenInactive);
        Assert.IsTrue(service2.Current.ShowBuiltInMcps);
        Assert.IsFalse(service2.Current.EnableSkillUpdateNotifications);
    }

    [TestMethod]
    public void DefaultSettings_UseUniversalInstallTargetAndNewToggles()
    {
        var service = new AppSettingsService(_testConfigDir);
        var settings = service.Current;

        settings.WorkspaceFolders.Should().BeEmpty();
        settings.DefaultSkillInstallTarget.Should().Be(SkillAgentTarget.UniversalAgentsGlobal);
        settings.ShowBuiltInAgentSkills.Should().BeFalse();
        settings.ShowBuiltInMcps.Should().BeFalse();
        settings.KeepBackdropLitWhenInactive.Should().BeTrue();
        settings.EnableSkillUpdateNotifications.Should().BeTrue();
    }


    [TestMethod]
    public void LegacySettingsJson_WithQuotaKeysAndSkillsManagerPath_MigratesAndOmitsLegacyFieldsOnSave()
    {
        string legacyJson = """
        {
          "Theme": "Dark",
          "Backdrop": "Mica Alt",
          "WidgetBackdrop": "Acrylic (Base)",
          "PollIntervalMinutes": 15,
          "WarningThresholdPercent": 25,
          "DynamicTrayIcon": true,
          "TrayGaugeTarget": "Antigravity",
          "SelectedAccountIds": { "OpenAiCodex": "acc-1" },
          "ManualAccounts": [ { "Id": "m1", "AgentType": "XaiGrokCursor", "DisplayName": "Test" } ],
          "ShowUsedPercentage": true,
          "EnableLowQuotaNotifications": false,
          "ThrottlePollingOnBatterySaver": false,
          "SkillsManagerPath": "D:\\Projects\\SkillsManager",
          "SkillSourceRepos": [ { "OwnerRepo": "microsoft/winappCli", "Branch": "main" } ],
          "SkillSourceReposInitialized": true
        }
        """;
        File.WriteAllText(Path.Combine(_testConfigDir, "settings.json"), legacyJson);

        var service = new AppSettingsService(_testConfigDir);
        service.Current.Theme.Should().Be("Dark");
        service.Current.Backdrop.Should().Be("Mica Alt");
        service.Current.WidgetBackdrop.Should().Be("Acrylic (Base)");
        service.Current.KeepBackdropLitWhenInactive.Should().BeTrue();
        service.Current.ShowBuiltInMcps.Should().BeFalse();
        service.Current.EnableSkillUpdateNotifications.Should().BeTrue();
        service.Current.DefaultSkillInstallTarget.Should().Be(SkillAgentTarget.UniversalAgentsGlobal);

        service.Update(s => s with { DefaultSkillInstallTarget = SkillAgentTarget.OpenAiCodex });

        string savedJson = File.ReadAllText(Path.Combine(_testConfigDir, "settings.json"));
        savedJson.Should().NotContain("SkillsManagerPath");
        savedJson.Should().NotContain("PollIntervalMinutes");
        savedJson.Should().NotContain("WarningThresholdPercent");
        savedJson.Should().NotContain("DynamicTrayIcon");
        savedJson.Should().NotContain("TrayGaugeTarget");
        savedJson.Should().NotContain("SelectedAccountIds");
        savedJson.Should().NotContain("ManualAccounts");
        savedJson.Should().NotContain("ShowUsedPercentage");
        savedJson.Should().NotContain("EnableLowQuotaNotifications");
        savedJson.Should().NotContain("ThrottlePollingOnBatterySaver");
        savedJson.Should().NotContain("SkillSourceRepos");

        var reloaded = new AppSettingsService(_testConfigDir);
        reloaded.Current.DefaultSkillInstallTarget.Should().Be(SkillAgentTarget.OpenAiCodex);
    }

    [TestMethod]
    public void WorkspaceFolders_RoundtripSerialization_PreservesAllFields()
    {
        var entries = new List<WorkspaceFolderEntry>
        {
            new()
            {
                Path = @"D:\Projects\Alpha",
                DisplayName = "Alpha",
                IsEnabled = true,
                PreferredSkillFolder = ".agents/skills"
            },
            new()
            {
                Path = @"D:\Projects\Beta",
                DisplayName = "Beta",
                IsEnabled = false,
                PreferredSkillFolder = ".github/skills"
            }
        };

        var service = new AppSettingsService(_testConfigDir);
        service.Update(s => s with { WorkspaceFolders = entries });

        var reloaded = new AppSettingsService(_testConfigDir);
        reloaded.Current.WorkspaceFolders.Should().Equal(entries);
    }

    [TestMethod]
    public void DefaultSkillInstallTarget_RoundTrips()
    {
        var service = new AppSettingsService(_testConfigDir);
        service.Save(new AppSettings { DefaultSkillInstallTarget = SkillAgentTarget.ClaudeCode });

        var reloaded = new AppSettingsService(_testConfigDir);
        reloaded.Current.DefaultSkillInstallTarget.Should().Be(SkillAgentTarget.ClaudeCode);
    }

    [TestMethod]
    [DataRow("microsoft/winappCli", true, "microsoft/winappCli", null, null)]
    [DataRow("https://github.com/microsoft/winappCli", true, "microsoft/winappCli", null, null)]
    [DataRow("https://github.com/microsoft/winappCli.git", true, "microsoft/winappCli", null, null)]
    [DataRow("https://github.com/microsoft/winappCli/", true, "microsoft/winappCli", null, null)]
    [DataRow("https://github.com/microsoft/winappCli/tree/main/plugins/winui/agent-plugin/skills", true, "microsoft/winappCli", "main", "plugins/winui/agent-plugin/skills")]
    [DataRow("https://github.com/owner/repo.git/tree/main/skills", true, "owner/repo", "main", "skills")]
    [DataRow("https://github.com/owner/repo.git/tree/v2", true, "owner/repo", "v2", null)]
    [DataRow("https://github.com/github/awesome-copilot/tree/v2", true, "github/awesome-copilot", "v2", null)]
    [DataRow("https://gitlab.com/owner/repo", false, "", null, null)]
    [DataRow("not-a-repo", false, "", null, null)]
    [DataRow("", false, "", null, null)]
    [DataRow("../escape", false, "", null, null)]
    public void SkillSourceRepo_TryParseGitHubSource_ParsesValidInputsAndRejectsInvalid(
        string input,
        bool expectedOk,
        string expectedOwnerRepo,
        string? expectedBranch,
        string? expectedSubpath)
    {
        bool ok = SkillSourceRepo.TryParseGitHubSource(
            input,
            out string ownerRepo,
            out string? branch,
            out string? subpath);

        ok.Should().Be(expectedOk);
        ownerRepo.Should().Be(expectedOwnerRepo);
        branch.Should().Be(expectedBranch);
        subpath.Should().Be(expectedSubpath);
    }

    [TestMethod]
    public void LanguageAndAccentColor_RoundTripAndNormalizeInvalidValues()
    {
        var service = new AppSettingsService(_testConfigDir);
        service.Current.Language.Should().Be("system");
        service.Current.UseSystemAccentColor.Should().BeTrue();
        service.Current.CustomAccentColor.Should().Be("#0078D4");
        service.Current.EnableUpdateNotifications.Should().BeTrue();

        service.Update(s => s with
        {
            Language = "vi",
            UseSystemAccentColor = false,
            CustomAccentColor = "#ff4f46e5"
        });

        service.Current.Language.Should().Be("vi-VN");
        service.Current.UseSystemAccentColor.Should().BeFalse();
        service.Current.CustomAccentColor.Should().Be("#4F46E5");

        var reloaded = new AppSettingsService(_testConfigDir);
        reloaded.Current.Language.Should().Be("vi-VN");
        reloaded.Current.UseSystemAccentColor.Should().BeFalse();
        reloaded.Current.CustomAccentColor.Should().Be("#4F46E5");

        reloaded.Update(s => s with
        {
            Language = "bad-lang",
            CustomAccentColor = "not-a-hex",
            SeasonalTheme = "invalid-season",
            EnableSeasonalEffects = false
        });

        reloaded.Current.Language.Should().Be("system");
        reloaded.Current.CustomAccentColor.Should().Be("#0078D4");
        reloaded.Current.SeasonalTheme.Should().Be(SeasonalThemeResolver.AutoMode);
        reloaded.Current.EnableSeasonalEffects.Should().BeFalse();

        reloaded.Update(s => s with { SeasonalTheme = "lunarnewyear" });
        var reloadedSeasonal = new AppSettingsService(_testConfigDir);
        reloadedSeasonal.Current.SeasonalTheme.Should().Be(SeasonalThemeResolver.LunarNewYearMode);
        reloadedSeasonal.Current.EnableSeasonalEffects.Should().BeFalse();
    }
}

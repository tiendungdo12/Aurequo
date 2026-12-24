using Aurequo.App.Components;
using Aurequo.App.Components.Pages;
using Aurequo.App.Shell;
using Aurequo.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class AppUpdateUiTests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public async Task SettingsPage_AppUpdateCheckAndToggle_RespectChannelAndPersist()
    {
        using var scope = new IsolatedStoreScope();
        var openedUrls = new List<string>();
        var availableUpdate = new AppUpdateCheckResult(
            AppUpdateStatus.UpdateAvailable,
            CurrentVersion: "v1.0.0",
            LatestVersion: "v1.0.1",
            ReleaseTitle: "Aurequo v1.0.1",
            ReleaseUrl: "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1",
            CheckedAt: DateTimeOffset.UtcNow);

        var standalonePage = new SettingsPage(
            store: scope.Store,
            setStartup: _ => { },
            getStartup: () => false,
            pickFolderAsync: () => Task.FromResult<string?>(null),
            openFolder: _ => { },
            readGitHubPat: () => null,
            saveGitHubPat: _ => true,
            deleteGitHubPat: () => true,
            readGitLabToken: () => null,
            saveGitLabToken: _ => true,
            deleteGitLabToken: () => true,
            checkAppUpdatesAsync: _ => Task.FromResult(availableUpdate),
            openExternalUrl: url => openedUrls.Add(url),
            distributionChannelOverride: AppDistributionChannel.Standalone);

        await MountAsync(standalonePage);
        await WaitForUiAsync(150);

        // 1. Auto-check toggle persists
        var autoCheckToggle = FindByAutomationId<ToggleSwitch>("Setting_AppUpdateChecks");
        Assert.IsFalse(autoCheckToggle.IsOn);
        await ToggleAsync(autoCheckToggle, true, 150);
        Assert.IsTrue(scope.Store.GetSnapshot().Settings.EnableBackgroundAppUpdateChecks);

        // 2. Check for updates button reveals Download update action for Standalone channel
        await InvokeAsync(FindByAutomationId<Button>("Setting_AppUpdates_CheckButton"), 250);
        var actionBtn = await WaitForElementAsync<Button>("Setting_AppUpdates_Action");
        await InvokeAsync(actionBtn, 150);
        CollectionAssert.Contains(openedUrls, "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1");

        // 3. Microsoft Store channel hides GitHub update card and auto-check toggle (Store manages updates)
        openedUrls.Clear();
        var storePage = new SettingsPage(
            store: scope.Store,
            setStartup: _ => { },
            getStartup: () => false,
            pickFolderAsync: () => Task.FromResult<string?>(null),
            openFolder: _ => { },
            readGitHubPat: () => null,
            saveGitHubPat: _ => true,
            deleteGitHubPat: () => true,
            readGitLabToken: () => null,
            saveGitLabToken: _ => true,
            deleteGitLabToken: () => true,
            checkAppUpdatesAsync: _ => Task.FromResult(availableUpdate),
            openExternalUrl: url => openedUrls.Add(url),
            distributionChannelOverride: AppDistributionChannel.MicrosoftStore);

        await MountAsync(storePage);
        await WaitForUiAsync(150);
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Setting_AppUpdates_Card"));
        Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_AppUpdateChecks"));
    }

    [UITestMethod]
    public async Task AppShell_NotificationBell_ShowsAppUpdateEntryAndNavigatesToSettings()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();
        await MountAsync(CreateHermeticShell(scope.Store, paths));

        scope.Store.SetAppUpdateState(
            isChecking: false,
            new AppUpdateCheckResult(
                AppUpdateStatus.UpdateAvailable,
                CurrentVersion: "v1.0.0",
                LatestVersion: "v1.0.2",
                ReleaseUrl: "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.2",
                CheckedAt: DateTimeOffset.UtcNow));

        await WaitForUiAsync(150);
        await InvokeAsync(FindByAutomationId<Button>("Shell_NotificationsButton"), 200);
        var notifButton = await WaitForElementAsync<Button>("Shell_Notif_AppUpdate", includePopups: true);
        Assert.IsNotNull(notifButton);
        await InvokeAsync(notifButton, 500);
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("SettingsPage"));
    }

    [TestMethod]
    public void EvaluateAppUpdateNotification_DeduplicatesPerVersionAndResetsWhenDisabled()
    {
        var update = new AppUpdateCheckResult(
            AppUpdateStatus.UpdateAvailable,
            CurrentVersion: "v1.0.0",
            LatestVersion: "v1.0.1");

        var (should1, next1) = SkillUpdateNotificationCoordinator.EvaluateAppUpdateNotification(update, null, true);
        Assert.IsTrue(should1);
        Assert.AreEqual("v1.0.1", next1);

        var (should2, next2) = SkillUpdateNotificationCoordinator.EvaluateAppUpdateNotification(update, next1, true);
        Assert.IsFalse(should2);
        Assert.AreEqual("v1.0.1", next2);

        var nextRelease = update with { LatestVersion = "v1.0.2" };
        var (should3, next3) = SkillUpdateNotificationCoordinator.EvaluateAppUpdateNotification(nextRelease, next2, true);
        Assert.IsTrue(should3);
        Assert.AreEqual("v1.0.2", next3);

        var (shouldDisabled, nextDisabled) = SkillUpdateNotificationCoordinator.EvaluateAppUpdateNotification(nextRelease, next3, false);
        Assert.IsFalse(shouldDisabled);
        Assert.IsNull(nextDisabled);
    }
}

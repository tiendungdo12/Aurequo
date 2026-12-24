using Aurequo.App.Services;
using Aurequo.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class AppUpdateCoordinatorTests
{
    [TestMethod]
    public async Task Start_ChecksWithoutOpeningSettings_AndPersistsSuccessfulCheck()
    {
        var clock = new TestClock();
        using var scope = new IsolatedStoreScope(s => s with { EnableBackgroundAppUpdateChecks = true }, clock);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scope.Store.Subscribe(() =>
        {
            if (scope.Store.GetSnapshot().AppUpdateResult is { Status: AppUpdateStatus.UpToDate })
                published.TrySetResult();
        });
        int calls = 0;
        using var coordinator = new AppUpdateCoordinator(scope.Store, _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.UpToDate, "v1.0.2"));
        }, AppDistributionChannel.Standalone, startupDelay: TimeSpan.FromMilliseconds(1));

        coordinator.Start();
        coordinator.Start();
        await published.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(1, calls);
        Assert.AreEqual(clock.GetUtcNow(), new AppSettingsService(scope.SettingsPath).Current.LastSuccessfulAppUpdateCheckUtc);
    }

    [TestMethod]
    public async Task DueCheck_RespectsOptInAndStore_AndRetriesErrorsWithBackoff()
    {
        var clock = new TestClock();
        using var scope = new IsolatedStoreScope(clock: clock);
        int calls = 0;
        Task<AppUpdateCheckResult> Check(CancellationToken _) => ++calls == 1
            ? Task.FromException<AppUpdateCheckResult>(new HttpRequestException("offline"))
            : Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.UpToDate, "v1.0.2"));
        using var standalone = new AppUpdateCoordinator(scope.Store, Check, AppDistributionChannel.Standalone);
        using var store = new AppUpdateCoordinator(scope.Store, Check, AppDistributionChannel.MicrosoftStore);

        await standalone.CheckIfDueAsync();
        scope.Store.UpdateSettings(s => s with { EnableBackgroundAppUpdateChecks = true });
        await store.CheckIfDueAsync();
        await store.CheckManuallyAsync();
        Assert.AreEqual(0, calls);

        await standalone.CheckIfDueAsync();
        Assert.AreEqual(AppUpdateStatus.Error, scope.Store.GetSnapshot().AppUpdateResult?.Status);
        Assert.IsFalse(scope.Store.GetSnapshot().IsCheckingAppUpdate);
        Assert.IsNull(scope.SettingsService.Current.LastSuccessfulAppUpdateCheckUtc);
        clock.Now = clock.Now.AddMinutes(4);
        await standalone.CheckIfDueAsync();
        Assert.AreEqual(1, calls);
        clock.Now = clock.Now.AddMinutes(1);
        await standalone.CheckIfDueAsync();
        Assert.AreEqual(2, calls);
        Assert.AreEqual(clock.Now, scope.SettingsService.Current.LastSuccessfulAppUpdateCheckUtc);

        clock.Now = clock.Now.AddHours(23);
        await standalone.CheckIfDueAsync();
        Assert.AreEqual(2, calls);
        clock.Now = clock.Now.AddHours(1);
        await standalone.CheckIfDueAsync();
        Assert.AreEqual(3, calls);
    }

    [TestMethod]
    public async Task InFlightBackgroundCheck_DeduplicatesManualAndRejectsStaleResultAfterToggle()
    {
        using var scope = new IsolatedStoreScope(s => s with { EnableBackgroundAppUpdateChecks = true });
        var response = new TaskCompletionSource<AppUpdateCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using var coordinator = new AppUpdateCoordinator(scope.Store, _ =>
        {
            calls++;
            return response.Task;
        }, AppDistributionChannel.Standalone);

        Task background = coordinator.CheckIfDueAsync();
        Assert.IsTrue(scope.Store.GetSnapshot().IsCheckingAppUpdate);
        await coordinator.CheckManuallyAsync();
        Assert.AreEqual(1, calls);
        scope.Store.UpdateSettings(s => s with { EnableBackgroundAppUpdateChecks = false });
        scope.Store.UpdateSettings(s => s with { EnableBackgroundAppUpdateChecks = true });
        response.SetResult(new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, "v1.0.2", LatestVersion: "v1.0.3"));
        await background;

        Assert.IsFalse(scope.Store.GetSnapshot().IsCheckingAppUpdate);
        Assert.IsNull(scope.Store.GetSnapshot().AppUpdateResult);
        Assert.IsNull(scope.SettingsService.Current.LastSuccessfulAppUpdateCheckUtc);
        await coordinator.CheckIfDueAsync();
        Assert.AreEqual(2, calls);
        Assert.AreEqual(AppUpdateStatus.UpdateAvailable, scope.Store.GetSnapshot().AppUpdateResult?.Status);
    }

    [TestMethod]
    public async Task LockedSettings_DoNotFaultTheCheckOrImmediatelyRetrySuccessfulRequest()
    {
        using var scope = new IsolatedStoreScope(s => s with { EnableBackgroundAppUpdateChecks = true });
        using var lockedSettings = File.Open(scope.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        int calls = 0;
        using var coordinator = new AppUpdateCoordinator(scope.Store, _ =>
        {
            calls++;
            return Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.UpToDate, "v1.0.2"));
        }, AppDistributionChannel.Standalone);

        await coordinator.CheckIfDueAsync();
        Assert.IsFalse(scope.Store.GetSnapshot().IsCheckingAppUpdate);
        Assert.AreEqual(AppUpdateStatus.UpToDate, scope.Store.GetSnapshot().AppUpdateResult?.Status);
        Assert.IsNull(scope.SettingsService.Current.LastSuccessfulAppUpdateCheckUtc);
        await coordinator.CheckIfDueAsync();
        Assert.AreEqual(1, calls);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

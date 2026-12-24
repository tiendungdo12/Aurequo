using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using Windows.System;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ShellAndTrayE2ETests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public async Task AppShellComponent_NavigationCache_TitleBarBackHistory_AndUpdateBadges()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths));

        var titleBar = FindByAutomationId<TitleBar>("AppTitleBar");
        Assert.IsTrue(titleBar.IsBackButtonVisible);
        Assert.IsFalse(titleBar.IsBackButtonEnabled, "Back button must be disabled on root Mcp route.");

        // Navigate Mcp -> Skills -> Settings (allow 450ms Reactor Entrance transition + cache finalization)
        scope.Store.RequestNavigate(AppRoute.Skills);
        await WaitForUiAsync(600);
        Assert.IsTrue(titleBar.IsBackButtonEnabled);

        scope.Store.RequestNavigate(AppRoute.Settings);
        await WaitForUiAsync(600);
        Assert.IsTrue(titleBar.IsBackButtonEnabled);

        // Expand AboutExpander in Settings to verify NavigationHost CacheMode = Enabled preserves state
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("About_Reactor"), "AboutExpander must lazily omit sub-cards when collapsed.");
        await InvokeAsync(FindByAutomationId<Button>("AboutExpander_Toggle"), 200);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("About_Reactor"));

        // Click TitleBar PART_BackButton -> must go back to Skills (not Mcp!)
        var backButton = Tree(titleBar).OfType<Button>().First(b => b.Name == "PART_BackButton");
        await InvokeAsync(backButton, 600);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("SkillsPage"), "Back from Settings must return to Skills via nav.GoBack().");
        Assert.IsTrue(titleBar.IsBackButtonEnabled);

        // Navigate forward to Settings again -> cached page state preserved
        scope.Store.RequestNavigate(AppRoute.Settings);
        await WaitForUiAsync(600);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("About_Reactor"), "NavigationHost CacheMode=Enabled must preserve SettingsPage expanded state.");

        // Back twice: Settings -> Skills -> Mcp
        await InvokeAsync(backButton, 600);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("SkillsPage"));
        await InvokeAsync(backButton, 600);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("McpPage"));
        Assert.IsFalse(titleBar.IsBackButtonEnabled, "Back button must be disabled again at root Mcp.");

        // Skill update InfoBadges (Header + NavigationViewItem)
        Assert.IsNull(TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge"));
        Assert.IsNull(TryFindByAutomationId<InfoBadge>("NavSkills_UpdateBadge"));

        scope.Store.SetSkillUpdatesAvailableCount(3);
        await WaitForUiAsync(240);

        var headerBadge = FindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge");
        Assert.AreEqual(3, headerBadge.Value);

        var navSkillsItem = FindByAutomationId<NavigationViewItem>("NavSkills");
        Assert.IsNotNull(navSkillsItem.InfoBadge);
        Assert.AreEqual(3, navSkillsItem.InfoBadge.Value);
        Assert.AreEqual("NavSkills_UpdateBadge", AutomationProperties.GetAutomationId(navSkillsItem.InfoBadge));

        scope.Store.SetSkillUpdatesAvailableCount(0);
        await WaitForUiAsync(240);

        Assert.IsNull(TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge"));
        Assert.IsNull(navSkillsItem.InfoBadge);
    }

    [UITestMethod]
    public async Task AppShellComponent_CommandHostAccelerators_Announce_AndDevtoolsBuildFlag()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        // Verify unmounted Ctrl+F pending-focus buffer before any page subscribes
        scope.Store.RequestFocusSearch();
        Assert.IsTrue(scope.Store.ConsumePendingSearchFocus());
        Assert.IsFalse(scope.Store.ConsumePendingSearchFocus());

        await MountAsync(CreateHermeticShell(scope.Store, paths));

        // Verify CommandHost mounts all 5 KeyboardAccelerators on its host Grid
        var commandGrid = Elements().OfType<Grid>().FirstOrDefault(g => g.KeyboardAccelerators.Count == 5);
        Assert.IsNotNull(commandGrid, "CommandHost should register 5 KeyboardAccelerators.");

        var accelPairs = commandGrid.KeyboardAccelerators
            .Select(a => (a.Key, a.Modifiers, a.IsEnabled))
            .ToArray();

        CollectionAssert.Contains(accelPairs, (VirtualKey.R, VirtualKeyModifiers.Control, true));
        CollectionAssert.Contains(accelPairs, (VirtualKey.Number1, VirtualKeyModifiers.Control, true));
        CollectionAssert.Contains(accelPairs, (VirtualKey.Number2, VirtualKeyModifiers.Control, true));
        CollectionAssert.Contains(accelPairs, ((VirtualKey)188, VirtualKeyModifiers.Control, true));
        CollectionAssert.Contains(accelPairs, (VirtualKey.F, VirtualKeyModifiers.Control, true));

        // Verify Ctrl+F SearchFocusRequested event delivery on mounted shell
        int searchFocusEvents = 0;
        void OnSearchFocus() => searchFocusEvents++;
        scope.Store.SearchFocusRequested += OnSearchFocus;
        try
        {
            scope.Store.RequestFocusSearch();
            await WaitForUiAsync(150);
            Assert.AreEqual(1, searchFocusEvents);
        }
        finally
        {
            scope.Store.SearchFocusRequested -= OnSearchFocus;
        }

        scope.Store.RequestNavigate(AppRoute.Skills);
        await WaitForUiAsync(600);
        var search = FindByAutomationId<AutoSuggestBox>("Skills_SearchInput");
        Program.TestWindow.NativeWindow.Activate();
        scope.Store.RequestFocusSearch();
        await WaitForUiAsync(250);
        Assert.IsFalse(scope.Store.ConsumePendingSearchFocus(), "The mounted skills page must handle Ctrl+F.");
        Assert.IsTrue(search.IsTabStop, "The skills search box must be able to take keyboard focus.");
        Assert.IsTrue(search.Focus(FocusState.Programmatic) || search.FocusState != FocusState.Unfocused,
            "The skills search box must accept programmatic focus.");

        // Verify UseAnnounce live region is mounted in the visual tree
        bool hasLiveRegion = Elements().Any(e => AutomationProperties.GetLiveSetting(e) != AutomationLiveSetting.Off);
        Assert.IsTrue(hasLiveRegion, "UseAnnounce live region should be mounted in AppShellComponent.");

        // Verify the build capability and the session-gated DevtoolsMenu state.
        var devtools = TryFindByAutomationId<FrameworkElement>("Shell_DevtoolsMenu");
#if DEBUG
        Assert.IsTrue(
            AppContext.TryGetSwitch("Reactor.DevtoolsSupport", out bool devtoolsSupport) && devtoolsSupport,
            "Debug builds must enable the Reactor.DevtoolsSupport host configuration switch.");
        Assert.AreEqual(
            Microsoft.UI.Reactor.ReactorApp.DevtoolsEnabled,
            devtools is not null,
            "Shell_DevtoolsMenu must be mounted exactly when Reactor devtools are enabled for this session.");
#else
        Assert.IsNull(devtools, "Shell_DevtoolsMenu must be omitted in Release builds.");
#endif
    }

    [UITestMethod]
    public async Task AppShellComponent_ErrorBoundary_CatchesRouteErrorAndRecoversOnRetry()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();
        bool faultActive = true;

        await MountAsync(CreateHermeticShell(
            scope.Store,
            paths,
            testRouteOverride: route =>
            {
                if (faultActive && route == AppRoute.Skills)
                {
                    throw new InvalidOperationException("Simulated route fault");
                }
                return null;
            }));

        scope.Store.RequestNavigate(AppRoute.Skills);
        await WaitForUiAsync(300);

        var fallback = FindByAutomationId<FrameworkElement>("Shell_ErrorBoundaryFallback");
        Assert.IsNotNull(fallback);
        Assert.IsTrue(Texts().Any(t => t.Contains("Simulated route fault", StringComparison.Ordinal)));

        faultActive = false;
        var retryBtn = FindByAutomationId<Button>("Shell_ErrorRetry");
        await InvokeAsync(retryBtn, 320);

        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Shell_ErrorBoundaryFallback"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("SkillsPage"));
    }

    [UITestMethod]
    public async Task AppShell_MissingSourceBadgeCombinesCountsAndDeduplicatesNotifications()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();
        await MountAsync(CreateHermeticShell(
            scope.Store,
            paths,
            testRouteOverride: _ => Microsoft.UI.Reactor.Factories.Border(null)));

        int missingNotificationCount = 0;
        scope.Store.MissingSourceDetected += skills => missingNotificationCount += skills.Count;
        var missingSkill = new SkillItem
        {
            Id = "missing-skill",
            Name = "Missing Skill",
            Description = "No longer upstream",
            Group = "winui",
            SourceRepo = "owner/repo",
            RelativeSourcePath = "plugins/winui/skills/missing-skill",
            PluginName = "winui",
            InstanceStatuses = new Dictionary<string, SkillUpdateStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["global:agents"] = SkillUpdateStatus.MissingSource
            }
        };

        scope.Store.SetSkillUpdatesAvailableCount(1);
        scope.Store.SetMissingSourceSkills(new[] { missingSkill });
        InfoBadge? headerBadge = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 4000)
        {
            headerBadge = TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge");
            if (headerBadge is not null && headerBadge.Value == 2)
            {
                break;
            }
            await WaitForUiAsync(80);
        }
        Assert.IsNotNull(headerBadge);
        Assert.AreEqual(2, headerBadge.Value);
        Assert.IsTrue(AutomationProperties.GetName(headerBadge).Contains("1 skill update", StringComparison.Ordinal));
        Assert.IsTrue(AutomationProperties.GetName(headerBadge).Contains("1 skill missing from source", StringComparison.Ordinal));

        var skillsItem = FindByAutomationId<NavigationViewItem>("NavSkills");
        Assert.AreEqual(2, skillsItem.InfoBadge.Value);
        Assert.IsTrue(AutomationProperties.GetName(skillsItem.InfoBadge).Contains("missing from source", StringComparison.Ordinal));

        scope.Store.SetMissingSourceSkills(new[] { missingSkill });
        await WaitForUiAsync(100);
        Assert.AreEqual(1, missingNotificationCount, "Repeated scans must not toast the same missing skill twice.");

        scope.Store.SetSkillUpdatesAvailableCount(0);
        sw.Restart();
        InfoBadge? updatedBadge = null;
        while (sw.ElapsedMilliseconds < 4000)
        {
            updatedBadge = TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge");
            if (updatedBadge is not null && updatedBadge.Value == 1)
            {
                break;
            }
            await WaitForUiAsync(80);
        }
        Assert.IsNotNull(updatedBadge);
        Assert.AreEqual(1, updatedBadge.Value);
        scope.Store.SetMissingSourceSkills(Array.Empty<SkillItem>());
        await WaitForUiAsync(240);
        Assert.IsNull(TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge"));
    }

    [TestMethod]
    public async Task SingleInstanceIpc_RescanAndSkillUpdateNotifications_WorkEndToEnd()
    {
        using var scope = new IsolatedStoreScope(
            configureSettings: s => s with
            {
                EnableSkillUpdateNotifications = true
            });

        int rescanCount = 0;
        using var rescanSub = new ActionDisposable(scope.Store.SubscribeRescan(() => Interlocked.Increment(ref rescanCount)));

        // 1. Single-Instance Mutex + Named Pipe IPC forwarding into AppStore
        string suffix = Guid.NewGuid().ToString("N");
        string mutexName = $"Local\\Aurequo_Test_Mutex_{suffix}";
        string pipeName = $"Aurequo_Test_Pipe_{suffix}";

        Assert.IsTrue(SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out Mutex? primaryMutex));
        Assert.IsNotNull(primaryMutex);

        try
        {
            var secondThreadTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondThread = new Thread(() =>
            {
                try
                {
                    bool ok = SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out Mutex? duplicateMutex);
                    duplicateMutex?.Dispose();
                    secondThreadTcs.TrySetResult(ok);
                }
                catch (Exception ex)
                {
                    secondThreadTcs.TrySetException(ex);
                }
            })
            {
                IsBackground = true
            };
            secondThread.Start();
            bool acquiredOnSecondThread = await secondThreadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(acquiredOnSecondThread);

            using var ipcCts = new CancellationTokenSource();
            var skillsReceivedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var settingsReceivedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var serverTask = SingleInstanceIpc.StartServerLoopAsync(
                pipeName,
                opts =>
                {
                    if (opts.Route == ShellRouteTarget.Skills)
                    {
                        scope.Store.RequestNavigate(AppRoute.Skills);
                        if (opts.RescanNow)
                        {
                            scope.Store.TriggerRescan();
                        }
                        skillsReceivedTcs.TrySetResult(true);
                    }
                    else if (opts.Route == ShellRouteTarget.Settings)
                    {
                        scope.Store.RequestNavigate(AppRoute.Settings);
                        settingsReceivedTcs.TrySetResult(true);
                    }
                    return Task.CompletedTask;
                },
                ipcCts.Token);

            var launchArgs = ShellLaunchOptions.Parse(new[] { "--route", "skills", "--rescan" });
            Assert.IsTrue(await SingleInstanceIpc.TrySendToPrimaryAsync(pipeName, launchArgs, TimeSpan.FromSeconds(3)));
            await skillsReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.AreEqual(AppRoute.Skills, scope.Store.ConsumePendingNavigation());

            var deadline = Environment.TickCount64 + 3000;
            while (Volatile.Read(ref rescanCount) == 0 && Environment.TickCount64 < deadline)
            {
                await Task.Delay(50);
            }
            Assert.IsTrue(Volatile.Read(ref rescanCount) >= 1, "IPC --rescan should raise AppStore.RescanRequested.");

            // Verify malformed route does not crash and subsequent valid payload succeeds
            var badArgs = ShellLaunchOptions.Parse(new[] { "--route", "subscriptions" });
            Assert.IsNull(badArgs.Route);
            Assert.IsTrue(await SingleInstanceIpc.TrySendToPrimaryAsync(pipeName, ShellLaunchOptions.Parse(new[] { "--route=SETTINGS" }), TimeSpan.FromSeconds(3)));
            await settingsReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.AreEqual(AppRoute.Settings, scope.Store.ConsumePendingNavigation());

            ipcCts.Cancel();
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
        finally
        {
            primaryMutex.Dispose();
        }

        // 2. SkillUpdateNotificationCoordinator deduplication, re-arming, and elevation guard
        _ = SkillUpdateNotificationCoordinator.IsRunningElevated();

        var (notify1, wm1) = SkillUpdateNotificationCoordinator.EvaluateNotification(2, 0, notificationsEnabled: true);
        Assert.IsTrue(notify1);
        Assert.AreEqual(2, wm1);

        var (notifyDup, wmDup) = SkillUpdateNotificationCoordinator.EvaluateNotification(2, wm1, notificationsEnabled: true);
        Assert.IsFalse(notifyDup, "Duplicate update count must not re-fire toast.");
        Assert.AreEqual(2, wmDup);

        var (notifyMore, wmMore) = SkillUpdateNotificationCoordinator.EvaluateNotification(4, wmDup, notificationsEnabled: true);
        Assert.IsTrue(notifyMore, "Increasing update count should notify.");
        Assert.AreEqual(4, wmMore);

        var (notifyZero, wmZero) = SkillUpdateNotificationCoordinator.EvaluateNotification(0, wmMore, notificationsEnabled: true);
        Assert.IsFalse(notifyZero);
        Assert.AreEqual(0, wmZero);

        var (notifyRearmed, wmRearmed) = SkillUpdateNotificationCoordinator.EvaluateNotification(1, wmZero, notificationsEnabled: true);
        Assert.IsTrue(notifyRearmed, "Clearing back to 0 must re-arm future updates.");
        Assert.AreEqual(1, wmRearmed);

        var (notifyDisabled, wmDisabled) = SkillUpdateNotificationCoordinator.EvaluateNotification(3, 0, notificationsEnabled: false);
        Assert.IsFalse(notifyDisabled);
        Assert.AreEqual(0, wmDisabled);
    }

    [UITestMethod]
    public async Task AppShellComponent_NotificationsBell_ShowsSystemSkillAndMcpUpdates_AndNavigatesOnClick()
    {
        using var scope = new IsolatedStoreScope();
        using var paths = new TestPathsScope();

        await MountAsync(CreateHermeticShell(scope.Store, paths), settleMs: 280);

        var bellButton = await WaitForElementAsync<Button>("Shell_NotificationsButton");
        Assert.IsNull(TryFindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge"));

        scope.Store.SetSkillUpdatesAvailableCount(2);
        scope.Store.SetMcpUpdateResults(new Dictionary<string, Aurequo.Core.Mcp.McpUpdateCheckResult>(StringComparer.OrdinalIgnoreCase)
        {
            ["context7"] = new(
                "context7",
                Aurequo.Core.Mcp.McpUpdateStatus.UpdateAvailable,
                Aurequo.Core.Mcp.McpPackageEcosystem.Npm,
                "@upstash/context7-mcp",
                "1.0.0",
                "1.2.0",
                "Update v1.2.0",
                "Newer npm release available.",
                DateTimeOffset.UtcNow)
        });
        await WaitForUiAsync(220);

        var bellBadge = FindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge");
        Assert.AreEqual(3, bellBadge.Value, "Bell InfoBadge must aggregate Skills + MCP updates.");

        await InvokeAsync(bellButton, 260);
        var flyout = await WaitForElementAsync<FrameworkElement>("Shell_NotificationsFlyout", includePopups: true);
        Assert.IsNotNull(TryFindByAutomationId<Button>("Shell_NotificationsCheckUpdates", includePopups: true));

        var mcpNotifRow = await WaitForElementAsync<Button>("Shell_Notif_McpUpdate_context7", includePopups: true);
        var skillSummaryRow = await WaitForElementAsync<Button>("Shell_Notif_SkillUpdatesSummary", includePopups: true);
        Assert.IsNotNull(mcpNotifRow);
        Assert.IsNotNull(skillSummaryRow);
        Assert.IsInstanceOfType<MenuFlyout>(mcpNotifRow.ContextFlyout, "Each notification row must attach a right-click ContextFlyout.");

        // Selection mode: mark MCP notification read -> decrements unread Bell InfoBadge from 3 to 2
        await InvokeAsync(FindByAutomationId<Button>("Shell_NotificationsSelect", includePopups: true), 180);
        var mcpCheck = await WaitForElementAsync<CheckBox>("Shell_NotifCheck_mcp-update_context7", includePopups: true);
        mcpCheck.IsChecked = true;
        await WaitForUiAsync(160);
        await InvokeAsync(FindByAutomationId<Button>("Shell_NotificationsMarkRead", includePopups: true), 200);
        Assert.AreEqual(2, FindByAutomationId<InfoBadge>("Shell_SkillsUpdateBadge").Value,
            "Marking MCP notification read must exclude it from unread Bell badge count.");

        // Selection mode: delete MCP notification row -> removes row from flyout list
        await InvokeAsync(FindByAutomationId<Button>("Shell_NotificationsSelect", includePopups: true), 180);
        var mcpCheck2 = await WaitForElementAsync<CheckBox>("Shell_NotifCheck_mcp-update_context7", includePopups: true);
        mcpCheck2.IsChecked = true;
        await WaitForUiAsync(160);
        await InvokeAsync(FindByAutomationId<Button>("Shell_NotificationsDelete", includePopups: true), 200);
        Assert.IsNull(TryFindByAutomationId<Button>("Shell_Notif_McpUpdate_context7", includePopups: true),
            "Deleting notification must dismiss it from the list.");

        await InvokeAsync(FindByAutomationId<Button>("Shell_Notif_SkillUpdatesSummary", includePopups: true), 280);
        Assert.IsNotNull(await WaitForElementAsync<FrameworkElement>("SkillsPage"),
            "Clicking a skill notification row must navigate to SkillsPage.");
    }

    private sealed class ActionDisposable(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

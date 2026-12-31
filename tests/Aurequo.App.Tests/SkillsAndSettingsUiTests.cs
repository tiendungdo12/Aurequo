using System.Text.Json;
using System.Text;
using Aurequo.App.Components;
using Aurequo.App.Components.Pages;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SkillsAndSettingsUiTests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public async Task SettingsPage_WorkspaceFolders_AddCancelToggleOpenRemoveAndExcludeDisabledFromSkills()
    {
        using var paths = new TestPathsScope();
        string wsA = paths.CreateWorkspace("ProjectAlpha", ".github/skills", ".grok/skills", ".cursor/skills", ".codex/skills", ".claude/skills", ".agents/skills");
        string wsB = paths.CreateWorkspace("ProjectBeta", ".vscode", ".cursor");
        File.WriteAllText(Path.Combine(wsB, ".mcp.json"), "{}");
        File.WriteAllText(Path.Combine(wsB, ".vscode", "mcp.json"), "{}");
        File.WriteAllText(Path.Combine(wsB, ".cursor", "mcp.json"), "{}");

        TestPathsScope.WriteSkill(
            Path.Combine(wsA, ".github", "skills"),
            "alpha-ws-skill",
            "---\nname: alpha-ws-skill\ndescription: Workspace A skill\n---\n\n# Alpha WS\n");
        TestPathsScope.WriteSkill(
            Path.Combine(wsB, ".agents", "skills"),
            "beta-ws-skill",
            "---\nname: beta-ws-skill\ndescription: Workspace B skill\n---\n\n# Beta WS\n");

        var pickerQueue = new Queue<string?>(new[] { null, wsA, wsA, wsB });
        var openedFolders = new List<string>();

        using var scope = new IsolatedStoreScope();

        await MountAsync(CreateHermeticSettingsPage(
            scope.Store,
            pickFolderAsync: () => Task.FromResult(pickerQueue.Count > 0 ? pickerQueue.Dequeue() : null),
            openFolder: p => openedFolders.Add(p)));

        var addBtn = FindByAutomationId<Button>("WorkspaceFolders_AddButton");

        // 1. Cancel picker (null) -> no-op; expanding Workspace folders reveals empty state card
        await InvokeAsync(addBtn, 200);
        if (TryFindByAutomationId<FrameworkElement>("WorkspaceFolders_EmptyCard") is null)
        {
            await InvokeAsync(FindByAutomationId<Button>("WorkspaceFolders_Section_Toggle"), 180);
        }
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolders_EmptyCard"));
        Assert.AreEqual(0, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);

        // 2. Add wsA -> row shows detected skill paths and the normal install destination.
        await InvokeAsync(addBtn, 240);
        Assert.IsNotNull(TryFindByAutomationId<Grid>("WorkspaceFolder_Row_0"));
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual(".agents/skills", scope.Store.GetSnapshot().Settings.WorkspaceFolders[0].PreferredSkillFolder);
        var alphaDetected = await WaitForElementAsync<TextBlock>("WorkspaceFolder_Detected_0");
        Assert.AreEqual("Detected: .github/skills, .grok/skills, .cursor/skills, .codex/skills, .claude/skills", alphaDetected.Text);
        Assert.AreEqual("Installs to .agents/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_0").Text);
        Assert.IsNull(TryFindByAutomationId<TextBlock>("WorkspaceFolder_Status_0"));

        // 3. Duplicate wsA -> feedback error, still 1 folder
        await InvokeAsync(addBtn, 220);
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual("Workspace already added", FindByAutomationId<InfoBar>("WorkspaceFolders_Feedback").Title);

        // 4. Commands live in the native overflow, not in a card footer.
        var overflow = FindByAutomationId<Button>("WorkspaceFolder_Overflow_0");
        Assert.AreEqual("Actions for ProjectAlpha", AutomationProperties.GetName(overflow));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolder_Open_0"));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("WorkspaceFolder_Remove_0"));
        var menu = (MenuFlyout)overflow.Flyout;
        var commands = menu.Items.OfType<MenuFlyoutItem>().ToArray();
        CollectionAssert.AreEqual(new[] { "Open in Explorer", "Copy path", "Remove workspace" }, commands.Select(i => i.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "WorkspaceFolder_Open_0", "WorkspaceFolder_CopyPath_0", "WorkspaceFolder_Remove_0" },
            commands.Select(AutomationProperties.GetAutomationId).ToArray());
        await OpenFlyoutAndClickMenuItemAsync(overflow, "Open in Explorer");
        CollectionAssert.Contains(openedFolders, SkillSafetyGuard.NormalizePath(wsA));

        // 5. Add wsB, toggle wsB disabled
        await InvokeAsync(addBtn, 220);
        Assert.IsNotNull(TryFindByAutomationId<Grid>("WorkspaceFolder_Row_1"));
        var scan = FindByAutomationId<ToggleSwitch>("WorkspaceFolder_Toggle_1");
        Assert.AreEqual("Scan", scan.OnContent);
        Assert.AreEqual("Scan", scan.OffContent);
        Assert.AreEqual("Scan ProjectBeta for MCP configs and skills", AutomationProperties.GetName(scan));
        await ToggleAsync(scan, false, 200);
        Assert.IsFalse(scope.Store.GetSnapshot().Settings.WorkspaceFolders[1].IsEnabled);
        CollectionAssert.Contains(Texts(), "Enabled for scanning: 1 of 2");
        Assert.AreEqual("Scan disabled", FindByAutomationId<TextBlock>("WorkspaceFolder_Status_1").Text);
        var betaDetected = await WaitForElementAsync<TextBlock>("WorkspaceFolder_Detected_1");
        Assert.AreEqual("Detected: MCP: .mcp.json, MCP: .vscode/mcp.json, MCP: .cursor/mcp.json", betaDetected.Text);
        Assert.AreEqual("Installs to .agents/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_1").Text);
        var firstRow = FindByAutomationId<Grid>("WorkspaceFolder_Row_0");
        var secondRow = FindByAutomationId<Grid>("WorkspaceFolder_Row_1");
        Assert.IsNull(firstRow.Background, "Rows must use the shared expander surface, not their own cards.");
        var rowGroup = (Panel)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(firstRow);
        int firstIndex = rowGroup.Children.IndexOf(firstRow);
        Assert.IsInstanceOfType<Border>(rowGroup.Children[firstIndex + 1]);
        Assert.AreEqual(1d, ((Border)rowGroup.Children[firstIndex + 1]).Height);
        Assert.AreSame(secondRow, rowGroup.Children[firstIndex + 2]);
        Assert.IsTrue(BoundsRelativeTo(addBtn, RootElement).Bottom <= BoundsRelativeTo(firstRow, RootElement).Top + 1);

        // Collapse drops native workspace content; reopen keeps the header and animates only the body.
        var section = FindByAutomationId<Border>("WorkspaceFolders_Section");
        var transitionHost = Tree(section).OfType<Panel>().Single(panel =>
            panel.ChildrenTransitions?.Any(t => t is Microsoft.UI.Xaml.Media.Animation.EntranceThemeTransition) == true);
        var expanderToggle = FindByAutomationId<Button>("WorkspaceFolders_Section_Toggle");
        Assert.IsTrue(expanderToggle.ActualWidth >= section.ActualWidth - 4,
            $"WorkspaceFolders_Section_Toggle ({expanderToggle.ActualWidth:F1}) must span the full expander header ({section.ActualWidth:F1}).");
        Assert.IsTrue(addBtn.IsHitTestVisible, "Interactive Add folder button must remain hit-testable above the full-width expander toggle.");
        await InvokeAsync(expanderToggle, 180);
        Assert.AreEqual(0, transitionHost.Children.Count);
        Assert.IsNull(TryFindByAutomationId<Grid>("WorkspaceFolder_Row_0"));
        await InvokeAsync(expanderToggle, 240);
        Assert.AreSame(expanderToggle, FindByAutomationId<Button>("WorkspaceFolders_Section_Toggle"));
        Assert.AreEqual(1, transitionHost.Children.Count);
        Assert.IsNotNull(TryFindByAutomationId<Grid>("WorkspaceFolder_Row_0"));

        // 6. Verify SkillsPage includes enabled wsA and excludes disabled wsB
        var registry = new StubGitHubSkillsRegistryService(Array.Empty<UpstreamSkillEntry>());
        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: registry));
        await WaitForUiAsync(250);
        await ResetSkillsPageFiltersAsync();

        var targetFilter = FindByAutomationId<ComboBox>("Skills_TargetFilter");
        var targetLabels = targetFilter.Items.Select(GetComboItemLabel).ToArray();
        Assert.IsTrue(targetLabels.Any(l => l.Contains("ProjectAlpha", StringComparison.OrdinalIgnoreCase)), $"Expected ProjectAlpha in [{string.Join(", ", targetLabels)}]");
        Assert.IsFalse(targetLabels.Any(l => l.Contains("ProjectBeta", StringComparison.OrdinalIgnoreCase)), $"Disabled ProjectBeta must not appear in [{string.Join(", ", targetLabels)}]");
        Assert.IsTrue(Texts().Contains("alpha-ws-skill"));
        Assert.IsFalse(Texts().Contains("beta-ws-skill"));

        // 7. Remove wsA in SettingsPage
        await MountAsync(CreateHermeticSettingsPage(scope.Store));
        overflow = FindByAutomationId<Button>("WorkspaceFolder_Overflow_0");
        await OpenFlyoutAndClickMenuItemAsync(overflow, "Remove workspace");
        var removeWorkspace = await WaitForElementAsync<ContentDialog>("RemoveWorkspace_Dialog", includePopups: true);
        await ClickDialogButtonAsync(removeWorkspace, "Cancel");
        Assert.AreEqual(2, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);

        await OpenFlyoutAndClickMenuItemAsync(overflow, "Remove workspace");
        removeWorkspace = await WaitForElementAsync<ContentDialog>("RemoveWorkspace_Dialog", includePopups: true);
        await ClickDialogButtonAsync(removeWorkspace, "Remove");
        Assert.AreEqual(1, scope.Store.GetSnapshot().Settings.WorkspaceFolders.Count);
        Assert.AreEqual(SkillSafetyGuard.NormalizePath(wsB), SkillSafetyGuard.NormalizePath(scope.Store.GetSnapshot().Settings.WorkspaceFolders[0].Path));
        Assert.IsTrue(File.Exists(Path.Combine(wsA, ".github", "skills", "alpha-ws-skill", "SKILL.md")), "Removing a workspace must leave files on disk intact.");
    }

    [UITestMethod]
    public async Task SettingsPage_WorkspaceFolders_RowsAlignWideNarrowAndBack()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("LongName_" + new string('W', 50), ".github/skills", ".cursor/skills");
        File.WriteAllText(Path.Combine(workspace, ".mcp.json"), "{}");
        string empty = paths.CreateWorkspace("EmptyWorkspace");
        string unavailable = Path.Combine(workspace, "UnavailableWorkspace");
        using var scope = new IsolatedStoreScope();
        scope.Store.UpdateSettings(s => s with
        {
            WorkspaceFolders = new WorkspaceFolderEntry[]
            {
                new() { Path = workspace, PreferredSkillFolder = @".custom\skills" },
                new() { Path = empty, PreferredSkillFolder = "../invalid" },
                new() { Path = unavailable }
            }
        });

        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;
        double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;
        async Task ResizeAsync(int width)
        {
            appWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(width * scale), (int)Math.Round(800 * scale)));
            await WaitForUiAsync(250);
        }

        void AssertRowLayout(string installText, string detectedText, string unavailableText)
        {
            var row = FindByAutomationId<Grid>("WorkspaceFolder_Row_0");
            var icon = Tree(FindByAutomationId<Border>("WorkspaceFolder_Icon_0")).OfType<FontIcon>().Single();
            var nearby = FindByAutomationId<Border>("Setting_DefaultSkillInstallTarget_Card");
            var nearbyIcon = Tree(nearby).OfType<FontIcon>().First();
            var name = FindByAutomationId<TextBlock>("WorkspaceFolder_Name_0");
            var path = FindByAutomationId<TextBlock>("WorkspaceFolder_Path_0");
            var install = FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_0");
            var detected = FindByAutomationId<TextBlock>("WorkspaceFolder_Detected_0");
            var scan = FindByAutomationId<ToggleSwitch>("WorkspaceFolder_Toggle_0");
            var overflow = FindByAutomationId<Button>("WorkspaceFolder_Overflow_0");
            foreach (var element in new FrameworkElement[] { icon, name, path, install, detected, scan, overflow })
            {
                AssertVisibleBoundsInside(element, row, AutomationProperties.GetAutomationId(element));
            }

            Assert.AreEqual(BoundsRelativeTo(nearbyIcon, RootElement).Left, BoundsRelativeTo(icon, RootElement).Left, 1d);
            var nameBounds = BoundsRelativeTo(name, row);
            var pathBounds = BoundsRelativeTo(path, row);
            var installBounds = BoundsRelativeTo(install, row);
            var detectedBounds = BoundsRelativeTo(detected, row);
            var scanBounds = BoundsRelativeTo(scan, row);
            var overflowBounds = BoundsRelativeTo(overflow, row);
            foreach (var (upper, lower) in new[] { (nameBounds, pathBounds), (pathBounds, installBounds), (installBounds, detectedBounds) })
            {
                Assert.AreEqual(upper.Left, lower.Left, 1d, "Metadata must stay in one left-aligned column.");
                Assert.IsTrue(upper.Bottom <= lower.Top + 1);
                Assert.IsTrue(upper.Right <= scanBounds.Left + 1 && lower.Right <= scanBounds.Left + 1);
            }
            var moreIcon = Tree(overflow).OfType<FontIcon>().Single();
            Assert.AreEqual("\uE712", moreIcon.Glyph);
            var moreBounds = BoundsRelativeTo(moreIcon, row);
            Assert.AreEqual(overflowBounds.Left + overflowBounds.Width / 2, moreBounds.Left + moreBounds.Width / 2, 1d);
            Assert.AreEqual(overflowBounds.Top + overflowBounds.Height / 2, moreBounds.Top + moreBounds.Height / 2, 1d);
            Assert.IsTrue(scanBounds.Right <= overflowBounds.Left + 1);
            Assert.AreEqual(scanBounds.Top + scanBounds.Height / 2, overflowBounds.Top + overflowBounds.Height / 2, 1d);
            Assert.AreEqual(TextTrimming.CharacterEllipsis, name.TextTrimming);
            Assert.AreEqual(TextTrimming.CharacterEllipsis, path.TextTrimming);
            Assert.AreEqual(SkillSafetyGuard.NormalizePath(workspace), path.Text);
            Assert.AreEqual(path.Text, ToolTipService.GetToolTip(path));
            Assert.AreEqual(installText, install.Text);
            Assert.AreEqual(Path.Combine(workspace, ".custom", "skills"), ToolTipService.GetToolTip(install));
            Assert.AreEqual(detectedText, detected.Text);
            Assert.IsNull(TryFindByAutomationId<TextBlock>("WorkspaceFolder_Status_0"));
            Assert.IsNull(TryFindByAutomationId<TextBlock>("WorkspaceFolder_Detected_1"));
            Assert.IsNull(TryFindByAutomationId<TextBlock>("WorkspaceFolder_Status_1"));
            Assert.IsNull(TryFindByAutomationId<TextBlock>("WorkspaceFolder_Detected_2"));
            Assert.AreEqual(unavailableText, FindByAutomationId<TextBlock>("WorkspaceFolder_Status_2").Text);
        }

        try
        {
            await ResizeAsync(1000);
            await MountAsync(CreateHermeticSettingsPage(scope.Store));
            await WaitForElementAsync<TextBlock>("WorkspaceFolder_Status_2");
            const string details = ".github/skills, .cursor/skills, MCP: .mcp.json";
            void AssertEnglish() => AssertRowLayout("Installs to .custom/skills", $"Detected: {details}", "Folder unavailable");
            void AssertVietnamese() => AssertRowLayout("Cài vào .custom/skills", $"Phát hiện: {details}", "Không thể truy cập thư mục");
            AssertEnglish();
            Assert.AreEqual("Installs to .agents/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_1").Text);
            Assert.AreEqual("Installs to .agents/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_2").Text);

            var scan = FindByAutomationId<ToggleSwitch>("WorkspaceFolder_Toggle_0");
            double wideRowWidth = FindByAutomationId<Grid>("WorkspaceFolder_Row_0").ActualWidth;
            await ResizeAsync(480);
            AssertEnglish();
            Assert.IsTrue(FindByAutomationId<Grid>("WorkspaceFolder_Row_0").ActualWidth < wideRowWidth - 200);
            Assert.AreSame(scan, FindByAutomationId<ToggleSwitch>("WorkspaceFolder_Toggle_0"));

            scope.Store.UpdateSettings(s => s with { Language = "vi-VN" });
            await WaitForUiAsync(250);
            AssertVietnamese();
            Assert.AreEqual("Quét", scan.OnContent);
            Assert.AreEqual("Cài vào .agents/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_1").Text);
            var menu = (MenuFlyout)FindByAutomationId<Button>("WorkspaceFolder_Overflow_0").Flyout;
            CollectionAssert.AreEqual(new[] { "Mở trong Explorer", "Sao chép đường dẫn", "Gỡ thư mục dự án" },
                menu.Items.OfType<MenuFlyoutItem>().Select(i => i.Text).ToArray());

            await ResizeAsync(1000);
            AssertVietnamese();
            await ToggleAsync(scan, false, 200);
            Assert.AreEqual("Đã tắt quét", FindByAutomationId<TextBlock>("WorkspaceFolder_Status_0").Text);
            Assert.AreEqual("Cài vào .custom/skills", FindByAutomationId<TextBlock>("WorkspaceFolder_InstallLocation_0").Text);
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
        }
    }

    [UITestMethod]
    public async Task SettingsPage_DefaultInstallTargetAndGitHubGitLabTokens_ArePersistedSecurely()
    {
        using var scope = new IsolatedStoreScope();
        var patStore = new InMemoryPatStore();
        string? gitLabToken = null;
        int gitLabSaves = 0;
        int gitLabDeletes = 0;

        try
        {
            var page = new SettingsPage(
                store: scope.Store,
                readGitHubPat: patStore.Read,
                saveGitHubPat: patStore.Save,
                deleteGitHubPat: patStore.Delete,
                readGitLabToken: () => gitLabToken,
                saveGitLabToken: token => { gitLabToken = token; gitLabSaves++; return true; },
                deleteGitLabToken: () => { gitLabToken = null; gitLabDeletes++; return true; });
            await MountAsync(page);

            var installTarget = FindByAutomationId<ComboBox>("Setting_DefaultSkillInstallTarget");
            Assert.IsTrue(installTarget.Items.Count >= 7, "Default skill install target dropdown must list all agent targets.");
            Assert.IsTrue(
                installTarget.Items[0] is FrameworkElement firstOption && Tree(firstOption).OfType<Image>().Any(),
                "Default skill install target dropdown options must render official agent brand SVG icons.");
            await SelectComboAsync(installTarget, 1, 180);
            Assert.AreEqual(SkillAgentTarget.OpenAiCodex, scope.Store.GetSnapshot().Settings.DefaultSkillInstallTarget);

            // Expand collapsed Source Access Tokens expander before interacting with token inputs
            Assert.IsNull(TryFindByAutomationId<PasswordBox>("Setting_GitHubSkillsPat_Input"), "Source access tokens expander must lazily hide token inputs when collapsed.");
            await InvokeAsync(FindByAutomationId<Button>("Setting_SourceTokens_Expander_Toggle"), 200);
            Assert.IsNotNull(TryFindByAutomationId<PasswordBox>("Setting_GitHubSkillsPat_Input"));

            // GitHub PAT save/preview/reveal/copy/clear uses isolated in-memory delegates.
            await SetPasswordAsync(FindByAutomationId<PasswordBox>("Setting_GitHubSkillsPat_Input"), "pat_hermetic_sample_123");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Save"), 200);
            Assert.AreEqual("pat_hermetic_sample_123", patStore.Pat);
            Assert.AreEqual(1, patStore.SaveCount);
            Assert.IsNull(TryFindByAutomationId<InfoBar>("Setting_GitHubSkillsPat_Feedback"),
                "Successful PAT save should route to the stacked toast overlay instead of pushing an inline InfoBar.");
            var patToast = scope.Store.GetSnapshot().Toasts?.LastOrDefault(t => t.AutomationId == "Settings_PatToast");
            Assert.IsNotNull(patToast);
            Assert.AreEqual("GitHub token saved", patToast.ResolveTitle("en-US"));

            var patValueText = await WaitForElementAsync<TextBlock>("Setting_GitHubSkillsPat_Value");
            Assert.IsTrue(patValueText.Text.Contains("pat_", StringComparison.Ordinal) && patValueText.Text.Contains("_123", StringComparison.Ordinal) && patValueText.Text.Contains("••••", StringComparison.Ordinal),
                $"Expected masked PAT preview, got '{patValueText.Text}'.");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Reveal"), 140);
            Assert.AreEqual("pat_hermetic_sample_123", FindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value").Text);
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Reveal"), 140);
            Assert.IsTrue(FindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value").Text.Contains("••••", StringComparison.Ordinal));
            var copyPatBtn = FindByAutomationId<Button>("Setting_GitHubSkillsPat_Copy");
            await InvokeAsync(copyPatBtn, 140);

            await InvokeAsync(FindByAutomationId<Button>("Setting_GitHubSkillsPat_Clear"), 200);
            Assert.IsNull(patStore.Pat);
            Assert.AreEqual(1, patStore.DeleteCount);
            Assert.IsNull(TryFindByAutomationId<TextBlock>("Setting_GitHubSkillsPat_Value"));

            // GitLab token save/clear is independently routed through the credential delegates.
            await SetPasswordAsync(FindByAutomationId<PasswordBox>("Setting_GitLabSkillsToken_Input"), "example_gitlab_123");
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitLabSkillsToken_Save"), 200);
            Assert.AreEqual("example_gitlab_123", gitLabToken);
            Assert.AreEqual(1, gitLabSaves);
            await InvokeAsync(FindByAutomationId<Button>("Setting_GitLabSkillsToken_Clear"), 200);
            Assert.IsNull(gitLabToken);
            Assert.AreEqual(1, gitLabDeletes);

            // Show built-in switches were intentionally removed from Settings UI (stay hidden by default)
            Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInSkills"));
            Assert.IsNull(TryFindByAutomationId<ToggleSwitch>("Setting_ShowBuiltInMcps"));
            await ToggleAsync(FindByAutomationId<ToggleSwitch>("Setting_SkillUpdateNotifications"), false, 160);

            var finalSettings = scope.Store.GetSnapshot().Settings;
            Assert.IsFalse(finalSettings.ShowBuiltInAgentSkills);
            Assert.IsFalse(finalSettings.ShowBuiltInMcps);
            Assert.IsFalse(finalSettings.EnableSkillUpdateNotifications);
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task SkillsPage_ConcurrentRefreshClicks_AreSerializedSafely()
    {
        using var paths = new TestPathsScope();
        const string skillContent = "---\nname: refresh-skill\ndescription: Refresh fixture\n---\n";
        string skillHash = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(Encoding.UTF8.GetBytes(skillContent));
        string skillDirectory = Path.Combine(paths.UserProfileDir, ".agents", "skills", "refresh-skill");
        Directory.CreateDirectory(skillDirectory);
        File.WriteAllText(Path.Combine(skillDirectory, "SKILL.md"), skillContent);
        File.WriteAllText(Path.Combine(skillDirectory, ".aurequo-skill.json"), JsonSerializer.Serialize(new AurequoSkillMetadata
        {
            SkillId = "refresh-skill",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "skills/refresh-skill",
            FileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SKILL.md"] = skillHash }
        }));
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int refreshCount = 0;

        var slowRegistry = new GatedRegistryService(
            onRefresh: async (forceRefresh, ct) =>
            {
                if (forceRefresh)
                {
                    Interlocked.Increment(ref refreshCount);
                }
                await gate.Task.WaitAsync(ct);
            });

        using var scope = new IsolatedStoreScope();

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: slowRegistry));
        await ResetSkillsPageFiltersAsync();

        // Release initial mount scan
        gate.TrySetResult(true);
        await WaitForUiAsync(250);

        // Set a fresh gate for concurrent global rescan check
        gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int beforeRefresh = refreshCount;

        scope.Store.TriggerRescan();
        await WaitForUiAsync(60);
        // Second global rescan while busy must be blocked by isMutating / semaphore gate
        scope.Store.TriggerRescan();
        await WaitForUiAsync(60);

        gate.TrySetResult(true);
        await WaitForUiAsync(280);

        Assert.AreEqual(beforeRefresh + 1, refreshCount);
    }

    [UITestMethod]
    public async Task SettingsPage_SwitchTracksAlignWithDropdownRightEdge_InBothStates()
    {
        using var scope = new IsolatedStoreScope();
        await MountAsync(CreateHermeticSettingsPage(scope.Store));

        foreach (string id in new[]
        {
            "Setting_SeasonalEffects", "Setting_KeepBackdropLit", "Setting_CloseToTray",
            "Setting_LaunchAtStartup", "Setting_StartMinimized", "Setting_SkillUpdateNotifications"
        })
        {
            AssertTrackAlignment(id);
        }

        const string notificationId = "Setting_SkillUpdateNotifications";
        var notifications = FindByAutomationId<ToggleSwitch>(notificationId);
        await ToggleAsync(notifications, !notifications.IsOn, 160);
        AssertTrackAlignment(notificationId);

        static void AssertTrackAlignment(string id)
        {
            var dropdown = FindByAutomationId<ComboBox>("Setting_ThemeMode");
            var toggle = FindByAutomationId<ToggleSwitch>(id);
            string trackName = toggle.IsOn ? "SwitchKnobBounds" : "OuterBorder";
            var track = Tree(toggle).Single(element => element.Name == trackName);
            var trackBounds = BoundsRelativeTo(track, RootElement);
            var dropdownBounds = BoundsRelativeTo(dropdown, RootElement);
            Assert.IsTrue(trackBounds.Width > 0, $"{id}: native track must be laid out.");
            Assert.AreEqual(dropdownBounds.Right, trackBounds.Right, 1.0,
                $"{id}: right edge of the track (IsOn={toggle.IsOn}) must align with the dropdown.");
        }
    }

    [UITestMethod]
    public async Task SettingsPage_WideViewport_UsesScrollViewerAndCentersOnPhysicalPixelGrid()
    {
        using var scope = new IsolatedStoreScope();
        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;

        try
        {
            await MountAsync(CreateHermeticSettingsPage(scope.Store));
            double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1600 * scale),
                (int)Math.Round(850 * scale)));
            await WaitForUiAsync(280);

            var page = FindByAutomationId<ScrollViewer>("SettingsPage");
            var header = FindByAutomationId<FrameworkElement>("SettingsHeader");
            var content = FindByAutomationId<FrameworkElement>("SettingsContent");
            var bounds = BoundsRelativeTo(content, page);
            var headerBounds = BoundsRelativeTo(header, RootElement);
            var pageBounds = BoundsRelativeTo(page, RootElement);
            double leftGap = bounds.Left;
            double rightGap = page.ActualWidth - bounds.Right;
            double physicalLeft = leftGap * scale;

            Assert.IsTrue(headerBounds.Bottom <= pageBounds.Top + 1.0,
                $"Pinned PowerToys-style SettingsHeader ({headerBounds.Bottom:F1}) must sit above ScrollViewer ({pageBounds.Top:F1}).");
            Assert.IsTrue(Math.Abs((headerBounds.Left - pageBounds.Left) - leftGap) <= 1.5,
                $"SettingsHeader left ({headerBounds.Left - pageBounds.Left:F1}) must align with SettingsContent left ({leftGap:F1}).");

            Assert.IsTrue(content.ActualWidth >= 960,
                $"SettingsContent should expand to configured MaxWidth (1160), but was {content.ActualWidth:F1} DIP.");
            Assert.IsTrue(Math.Abs(leftGap - rightGap) <= 2.5,
                $"SettingsContent should be symmetrically centered on wide windows, got leftGap={leftGap:F1}, rightGap={rightGap:F1}.");
            Assert.IsTrue(Math.Abs(physicalLeft - Math.Round(physicalLeft)) < 0.05,
                $"SettingsContent left offset should snap to whole physical pixels to avoid blur, got leftGap={leftGap:F3} DIP ({physicalLeft:F3} px at scale={scale:F2}).");

            Assert.IsTrue(page.ScrollableHeight > 100);
            Assert.IsTrue(page.ChangeView(null, 100, null, disableAnimation: true));
            await WaitForUiAsync(150);
            double offsetBeforeUpdate = page.VerticalOffset;
            Assert.AreEqual(100, offsetBeforeUpdate, 1.0);

            // A release check may finish while the user is reading Settings.
            scope.Store.SetAppUpdateState(true);
            await WaitForUiAsync(150);
            scope.Store.SetAppUpdateState(false);
            await WaitForUiAsync(150);

            Assert.AreSame(page, FindByAutomationId<ScrollViewer>("SettingsPage"));
            var updatedBounds = BoundsRelativeTo(FindByAutomationId<FrameworkElement>("SettingsContent"), page);
            Assert.AreEqual(leftGap, updatedBounds.Left, 0.5, "A state update must not reset the snapped margin.");
            Assert.AreEqual(bounds.Right, updatedBounds.Right, 0.5);
            Assert.AreEqual(offsetBeforeUpdate, page.VerticalOffset, 1.0, "A state update must not jump the viewport.");
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
        }
    }

#if DEBUG
    [UITestMethod]
    public async Task DevDependenciesCard_DebugMode_ChecksUpdatesAppliesPairedNuGetAndRollsBackOnFailure()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"aurequo-devdeps-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempRepo, "tests", "Aurequo.Core.Tests"));
        string slnPath = Path.Combine(tempRepo, "Aurequo.sln");
        string propsPath = Path.Combine(tempRepo, "Directory.Packages.props");
        string coreTestsPath = Path.Combine(tempRepo, "tests", "Aurequo.Core.Tests", "Aurequo.Core.Tests.csproj");
        File.WriteAllText(slnPath, "# dummy sln\n");
        File.WriteAllText(coreTestsPath, "<Project />\n");
        const string initialProps = """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Microsoft.WindowsAppSDK.WinUI" Version="2.7.1" />
                <PackageVersion Include="Microsoft.WindowsAppSDK.Runtime" Version="2.7.1" />
                <PackageVersion Include="Tomlyn" Version="2.11.2" />
              </ItemGroup>
            </Project>
            """;
        File.WriteAllText(propsPath, initialProps);

        int buildExitCode = 0;
        var service = new Aurequo.App.Services.DevDependenciesService(
            repoRootOverride: tempRepo,
            cliRunner: (_, args, _, _) =>
            {
                string joined = string.Join(' ', args);
                if (joined.Contains("package --format json", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"path":"Aurequo.App.csproj","frameworks":[{"topLevelPackages":[
                          {"id":"Microsoft.WindowsAppSDK.WinUI","resolvedVersion":"2.7.1"},
                          {"id":"Microsoft.WindowsAppSDK.Runtime","resolvedVersion":"2.7.1"},
                          {"id":"Tomlyn","resolvedVersion":"2.11.2"}
                        ]}]}]}
                        """));
                }
                if (joined.Contains("--outdated --include-prerelease", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"frameworks":[{"topLevelPackages":[
                          {"id":"Microsoft.WindowsAppSDK.WinUI","latestVersion":"2.7.2"},
                          {"id":"Microsoft.WindowsAppSDK.Runtime","latestVersion":"2.7.1"}
                        ]}]}]}
                        """));
                }
                if (joined.Contains("--outdated", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"frameworks":[{"topLevelPackages":[
                          {"id":"Microsoft.WindowsAppSDK.WinUI","latestVersion":"2.7.2"},
                          {"id":"Microsoft.WindowsAppSDK.Runtime","latestVersion":"2.7.1"}
                        ]}]}]}
                        """));
                }
                if (joined.Contains("new uninstall", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "   Microsoft.UI.Reactor.ProjectTemplates\n      Version: 0.1.0-preview.18\n"));
                }
                if (joined.Contains("new update --check-only", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "An update for template packages is available:\nMicrosoft.UI.Reactor.ProjectTemplates  0.1.0-preview.18  0.1.0-preview.19\n"));
                }
                if (joined.Contains("--version", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "11.0.100\n"));
                }
                if (joined.Contains("sdk check", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, ".NET SDKs:\n11.0.100  Up to date.\n.NET Runtimes:\n"));
                }
                if (joined.StartsWith("restore ", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "Restore succeeded."));
                }
                if (joined.StartsWith("build ", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(buildExitCode, buildExitCode == 0 ? "Build succeeded." : "CS0103 error"));
                }
                if (joined.StartsWith("test ", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "Passed!"));
                }
                return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, string.Empty));
            });

        try
        {
            await MountAsync(new Aurequo.App.Components.Pages.DevDependenciesCard(service, languageOverride: "en-US"), settleMs: 160);

            // 1. Check expands card and shows outdated paired WinAppSDK + template update
            await InvokeAsync(FindByAutomationId<Button>("Setting_DevDeps_CheckButton"), 260);
            Assert.IsNotNull(await WaitForElementAsync<Button>("Setting_DevDeps_UpdateNuGetButton"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Setting_DevDeps_UpdateTemplatesButton"));
            Assert.IsNotNull(TryFindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_Microsoft_WindowsAppSDK_WinUI"));

            // 2. Failing Release build must roll back Directory.Packages.props cleanly
            buildExitCode = 1;
            await InvokeAsync(FindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_Microsoft_WindowsAppSDK_WinUI"), 280);
            var failInfo = await WaitForElementAsync<InfoBar>("Setting_DevDeps_Feedback");
            Assert.IsTrue(failInfo.Title.Contains("rolled back", StringComparison.OrdinalIgnoreCase), $"Expected rollback message, got '{failInfo.Title}'.");
            string rolledBackProps = File.ReadAllText(propsPath);
            Assert.IsTrue(rolledBackProps.Contains("Include=\"Microsoft.WindowsAppSDK.WinUI\" Version=\"2.7.1\"", StringComparison.Ordinal));
            Assert.IsTrue(rolledBackProps.Contains("Include=\"Microsoft.WindowsAppSDK.Runtime\" Version=\"2.7.1\"", StringComparison.Ordinal));

            // 3. Succeeding Release build updates BOTH paired WinAppSDK WinUI + Runtime versions together
            buildExitCode = 0;
            await InvokeAsync(FindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_Microsoft_WindowsAppSDK_WinUI"), 280);
            Assert.IsNull(TryFindByAutomationId<InfoBar>("Setting_DevDeps_Feedback"),
                "Successful update should route to the stacked toast overlay instead of a sticky inline InfoBar.");
            var okToast = Aurequo.App.State.AppStore.Current.GetSnapshot().Toasts?.LastOrDefault(t => t.AutomationId == "DevDeps_FeedbackToast");
            Assert.IsNotNull(okToast, "Successful update must emit DevDeps_FeedbackToast.");
            Assert.AreEqual(Aurequo.App.State.AppToastTone.Success, okToast.Tone);
            string updatedProps = File.ReadAllText(propsPath);
            Assert.IsTrue(updatedProps.Contains("Include=\"Microsoft.WindowsAppSDK.WinUI\" Version=\"2.7.2\"", StringComparison.Ordinal));
            Assert.IsTrue(updatedProps.Contains("Include=\"Microsoft.WindowsAppSDK.Runtime\" Version=\"2.7.2\"", StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(tempRepo, recursive: true); } catch { }
        }
    }

    [UITestMethod]
    public async Task DevDependenciesCard_StableVsPrerelease_ChannelToggleAndBadgeAlignment()
    {
        // SemVer & prerelease detection edge cases
        Assert.IsFalse(Aurequo.App.Services.DevDependenciesService.IsPrereleaseVersion("1.0.0"));
        Assert.IsFalse(Aurequo.App.Services.DevDependenciesService.IsPrereleaseVersion("1.0.0+build-123"));
        Assert.IsTrue(Aurequo.App.Services.DevDependenciesService.IsPrereleaseVersion("1.0.0-preview.1"));
        Assert.IsTrue(Aurequo.App.Services.DevDependenciesService.IsPrereleaseVersion("1.0.0-preview.1+build.42"));
        Assert.IsTrue(Aurequo.App.Services.DevDependenciesService.ComparePackageVersions("0.1.0-preview.10", "0.1.0-preview.2") > 0);
        Assert.IsTrue(Aurequo.App.Services.DevDependenciesService.ComparePackageVersions("1.0.0", "1.0.0-rc.1") > 0);
        Assert.AreEqual(0, Aurequo.App.Services.DevDependenciesService.ComparePackageVersions("1.2.3", "1.2.3.0"));
        Assert.AreEqual(0, Aurequo.App.Services.DevDependenciesService.ComparePackageVersions("1.0.0+a", "1.0.0+b"));

        string tempRepo = Path.Combine(Path.GetTempPath(), $"aurequo-devdeps-pre-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        File.WriteAllText(Path.Combine(tempRepo, "Aurequo.sln"), "# dummy sln\n");
        string propsPath = Path.Combine(tempRepo, "Directory.Packages.props");
        File.WriteAllText(propsPath, """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Tomlyn" Version="2.11.2" />
                <PackageVersion Include="DualTrackPkg" Version="1.0.0" />
                <PackageVersion Include="PreOnlyPkg" Version="1.0.0" />
                <PackageVersion Include="GraduatingPkg" Version="1.0.0-rc.1" />
              </ItemGroup>
            </Project>
            """);

        var service = new Aurequo.App.Services.DevDependenciesService(
            repoRootOverride: tempRepo,
            cliRunner: (_, args, _, _) =>
            {
                string joined = string.Join(' ', args);
                if (joined.Contains("package --format json", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"path":"Aurequo.Core.csproj","frameworks":[{"topLevelPackages":[
                          {"id":"Tomlyn","resolvedVersion":"2.11.2"},
                          {"id":"DualTrackPkg","resolvedVersion":"1.0.0"},
                          {"id":"PreOnlyPkg","resolvedVersion":"1.0.0"},
                          {"id":"GraduatingPkg","resolvedVersion":"1.0.0-rc.1"}
                        ]}]}]}
                        """));
                }
                if (joined.Contains("--outdated --include-prerelease", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"frameworks":[{"topLevelPackages":[
                          {"id":"Tomlyn","latestVersion":"2.11.6"},
                          {"id":"DualTrackPkg","latestVersion":"1.2.0-preview.1"},
                          {"id":"PreOnlyPkg","latestVersion":"2.0.0-alpha.1"},
                          {"id":"GraduatingPkg","latestVersion":"1.1.0-alpha.1"}
                        ]}]}]}
                        MSBUILD : warning MSB0000: trailing stderr line after JSON
                        """));
                }
                if (joined.Contains("--outdated", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, """
                        {"projects":[{"frameworks":[{"topLevelPackages":[
                          {"id":"Tomlyn","latestVersion":"2.11.6"},
                          {"id":"DualTrackPkg","latestVersion":"1.1.0"},
                          {"id":"GraduatingPkg","latestVersion":"1.0.0"}
                        ]}]}]}
                        """));
                }
                if (joined.Contains("new uninstall", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, string.Empty));
                }
                if (joined.Contains("new update --check-only", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "All template packages are up-to-date."));
                }
                if (joined.Contains("--version", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, "11.0.100\n"));
                }
                if (joined.Contains("sdk check", StringComparison.Ordinal))
                {
                    return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, ".NET SDKs:\n11.0.100  Up to date.\n.NET Runtimes:\n"));
                }
                return Task.FromResult(new Aurequo.App.Services.DevCliResult(0, string.Empty));
            });

        try
        {
            // Verify service channel logic (Stable mode) and zero parse warnings despite trailing stderr line
            var stableSnap = await service.CheckAllAsync(includePrerelease: false);
            Assert.AreEqual(0, stableSnap.Warnings.Count, $"Expected zero warnings, got: {string.Join(" | ", stableSnap.Warnings)}");
            var tomlynStable = stableSnap.Packages.Single(p => p.PackageId == "Tomlyn");
            Assert.AreEqual("2.11.6", tomlynStable.LatestVersion);
            Assert.AreEqual("Stable", tomlynStable.Channel);
            var dualStable = stableSnap.Packages.Single(p => p.PackageId == "DualTrackPkg");
            Assert.AreEqual("1.1.0", dualStable.LatestVersion);
            Assert.AreEqual("Stable", dualStable.Channel);
            var preOnlyStable = stableSnap.Packages.Single(p => p.PackageId == "PreOnlyPkg");
            Assert.IsFalse(preOnlyStable.IsOutdated);
            Assert.AreEqual("Stable", preOnlyStable.Channel);
            var gradStable = stableSnap.Packages.Single(p => p.PackageId == "GraduatingPkg");
            Assert.AreEqual("1.0.0", gradStable.LatestVersion);
            Assert.AreEqual("Prerelease -> Stable", gradStable.Channel);

            // Switch instantaneously to Prerelease mode via ApplyChannel
            var preSnap = service.ApplyChannel(stableSnap, includePrerelease: true);
            Assert.AreEqual("Stable", preSnap.Packages.Single(p => p.PackageId == "Tomlyn").Channel, "Stable-only update must stay labeled Stable even when Include prerelease is enabled.");
            Assert.AreEqual("1.2.0-preview.1", preSnap.Packages.Single(p => p.PackageId == "DualTrackPkg").LatestVersion);
            Assert.AreEqual("Stable -> Prerelease", preSnap.Packages.Single(p => p.PackageId == "DualTrackPkg").Channel);
            Assert.IsTrue(preSnap.Packages.Single(p => p.PackageId == "PreOnlyPkg").IsOutdated);
            Assert.AreEqual("Stable -> Prerelease", preSnap.Packages.Single(p => p.PackageId == "PreOnlyPkg").Channel);
            Assert.AreEqual("1.1.0-alpha.1", preSnap.Packages.Single(p => p.PackageId == "GraduatingPkg").LatestVersion);
            Assert.AreEqual("Prerelease", preSnap.Packages.Single(p => p.PackageId == "GraduatingPkg").Channel);

            // Defense in depth: UpdateNuGetPackagesAsync must block a prerelease update on a stable package when IncludePrerelease is false
            var sneakySnapshot = stableSnap with
            {
                IncludePrerelease = false,
                Packages = (Aurequo.App.Services.DevNuGetPackageItem[])[new Aurequo.App.Services.DevNuGetPackageItem("PreOnlyPkg", "1.0.0", "2.0.0-alpha.1", "Stable -> Prerelease", "Core", true, false, null)]
            };
            var blockedRes = await service.UpdateNuGetPackagesAsync(sneakySnapshot, (string[])["PreOnlyPkg"], verifyBuildAndTests: false);
            Assert.IsTrue(blockedRes.UpdatedItems.Count == 0, "Must never apply prerelease update to stable package when IncludePrerelease is false.");
            Assert.IsTrue(File.ReadAllText(propsPath).Contains("Include=\"PreOnlyPkg\" Version=\"1.0.0\"", StringComparison.Ordinal));

            // Mount UI and verify badge alignment + live checkbox switching
            await MountAsync(new Aurequo.App.Components.Pages.DevDependenciesCard(service, languageOverride: "en-US"), settleMs: 160);
            await InvokeAsync(FindByAutomationId<Button>("Setting_DevDeps_CheckButton"), 260);
            await WaitForElementAsync<Button>("Setting_DevDeps_UpdatePkg_Tomlyn");

            var badge = FindByAutomationId<Border>("Setting_DevDeps_PkgBadge_Tomlyn");
            var updateBtn = FindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_Tomlyn");
            Assert.AreEqual(VerticalAlignment.Center, badge.VerticalAlignment, "Update badge must be vertically centered instead of stretching to Button height.");
            Assert.IsTrue(badge.ActualHeight > 0 && badge.ActualHeight < updateBtn.ActualHeight,
                $"Expected compact badge height < button height ({updateBtn.ActualHeight:F1}px), got {badge.ActualHeight:F1}px.");
            var badgeTop = badge.TransformToVisual(updateBtn).TransformPoint(new Windows.Foundation.Point(0, 0));
            double badgeCenterY = badgeTop.Y + badge.ActualHeight / 2.0;
            double btnCenterY = updateBtn.ActualHeight / 2.0;
            Assert.IsTrue(Math.Abs(badgeCenterY - btnCenterY) <= 2.0,
                $"Badge vertical center ({badgeCenterY:F1}) must align with Update button center ({btnCenterY:F1}).");

            // Before enabling prerelease, PreOnlyPkg has no Update button or Prerelease pill
            Assert.IsNull(TryFindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_PreOnlyPkg"));
            Assert.IsNull(TryFindByAutomationId<Border>("Setting_DevDeps_PkgPreBadge_DualTrackPkg"));

            // Toggling Include prerelease immediately updates rows without re-clicking Check
            var preCheckBox = FindByAutomationId<CheckBox>("Setting_DevDeps_IncludePrerelease");
            var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(preCheckBox);
            ((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle)).Toggle();
            await WaitForUiAsync(180);

            Assert.IsNotNull(await WaitForElementAsync<Button>("Setting_DevDeps_UpdatePkg_PreOnlyPkg"));
            Assert.IsNotNull(TryFindByAutomationId<Border>("Setting_DevDeps_PkgPreBadge_DualTrackPkg"));
            Assert.IsNull(TryFindByAutomationId<Border>("Setting_DevDeps_PkgPreBadge_Tomlyn"), "Tomlyn only has a stable update so it must not show a Prerelease badge.");

            // Unchecking Include prerelease immediately restores stable-only targets
            ((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle)).Toggle();
            await WaitForUiAsync(180);
            Assert.IsNull(TryFindByAutomationId<Button>("Setting_DevDeps_UpdatePkg_PreOnlyPkg"));
            Assert.IsNull(TryFindByAutomationId<Border>("Setting_DevDeps_PkgPreBadge_DualTrackPkg"));
        }
        finally
        {
            try { Directory.Delete(tempRepo, recursive: true); } catch { }
        }
    }
#endif

    [UITestMethod]
    public async Task SkillsPage_MultiSelect_BulkInstall_BulkSync_AndBulkDelete()
    {
        using var paths = new TestPathsScope();
        string agSkills = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills");
        string codexSkills = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        Directory.CreateDirectory(codexSkills);

        TestPathsScope.WriteSkill(agSkills, "alpha-skill", "---\nname: alpha-skill\ndescription: Alpha v2\n---\n# Alpha v2\n");
        TestPathsScope.WriteSkill(agSkills, "beta-skill", "---\nname: beta-skill\ndescription: Beta v2\n---\n# Beta v2\n");
        TestPathsScope.WriteSkill(codexSkills, "beta-skill", "---\nname: beta-skill\ndescription: Beta v1\n---\n# Beta v1\n");

        using var scope = new IsolatedStoreScope();
        var registry = new StubGitHubSkillsRegistryService([]);

        try
        {
            await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: registry), settleMs: 360);
            await ResetSkillsPageFiltersAsync();

            // 1. Select all -> Install to Codex (only alpha-skill installed; beta-skill v1 NOT overwritten)
            await EnterSelectModeAsync("Skills");
            await InvokeAsync(FindByAutomationId<Button>("Skills_SelectAll"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkInstall"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_codex", true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            Assert.IsTrue(Directory.Exists(Path.Combine(codexSkills, "alpha-skill")), "Bulk Install to… must install missing alpha-skill to Codex.");
            string betaOnCodexAfterInstall = File.ReadAllText(Path.Combine(codexSkills, "beta-skill", "SKILL.md"));
            Assert.IsTrue(betaOnCodexAfterInstall.Contains("Beta v1", StringComparison.Ordinal), "Bulk Install to… must NOT overwrite existing beta-skill on Codex.");

            // 2. Select beta-skill -> Bulk Sync to Codex (overwrites Beta v1 with primary Beta v2)
            await EnterSelectModeAsync("Skills");
            var betaCheckBox = Tree(FindByAutomationId<FrameworkElement>("Skills_InstalledList"))
                .OfType<CheckBox>()
                .FirstOrDefault(cb => string.Equals(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(cb), "beta-skill", StringComparison.Ordinal));
            Assert.IsNotNull(betaCheckBox, "Expected CheckBox for beta-skill in Skills_InstalledList during select mode.");
            await ToggleCheckBoxElementAsync(betaCheckBox, true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkSync"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_codex", true);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            string betaOnCodexAfterSync = File.ReadAllText(Path.Combine(codexSkills, "beta-skill", "SKILL.md"));
            Assert.IsTrue(betaOnCodexAfterSync.Contains("Beta v2", StringComparison.Ordinal), "Bulk Sync must overwrite beta-skill on Codex with primary Beta v2.");

            // 3. Select all -> Bulk Delete from Codex only (uncheck Antigravity)
            await EnterSelectModeAsync("Skills");
            await InvokeAsync(FindByAutomationId<Button>("Skills_SelectAll"), 160);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkDelete"), 220);

            await WaitForElementAsync<ContentDialog>("Skills_BulkDialog", includePopups: true);
            await ToggleBulkTargetAsync("Skills_BulkTarget_global_antigravity", false);
            await InvokeAsync(FindByAutomationId<Button>("Skills_BulkConfirmButton", includePopups: true), 360);

            Assert.IsFalse(Directory.Exists(Path.Combine(codexSkills, "alpha-skill")));
            Assert.IsFalse(Directory.Exists(Path.Combine(codexSkills, "beta-skill")));
            Assert.IsTrue(Directory.Exists(Path.Combine(agSkills, "alpha-skill")));
            Assert.IsTrue(Directory.Exists(Path.Combine(agSkills, "beta-skill")));
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }

        static async Task EnterSelectModeAsync(string prefix)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                if (TryFindByAutomationId<Button>($"{prefix}_SelectMode") is { IsEnabled: true } btn)
                {
                    await InvokeAsync(btn, 180);
                    if (TryFindByAutomationId<Button>($"{prefix}_SelectAll") is not null)
                    {
                        return;
                    }
                }
                await WaitForUiAsync(80);
            }
            Assert.Fail($"Timed out waiting for {prefix}_SelectMode to become enabled and enter select mode.");
        }

        static async Task ToggleBulkTargetAsync(string automationId, bool desired)
        {
            var box = await WaitForElementAsync<CheckBox>(automationId, includePopups: true);
            await ToggleCheckBoxElementAsync(box, desired);
        }

        static async Task ToggleCheckBoxElementAsync(CheckBox box, bool desired)
        {
            if (box.IsChecked == desired) return;
            var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(box);
            if (peer?.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle) is Microsoft.UI.Xaml.Automation.Provider.IToggleProvider toggle)
            {
                toggle.Toggle();
            }
            else
            {
                box.IsChecked = desired;
            }
            await WaitForUiAsync(140);
        }
    }

    [UITestMethod]
    public async Task SettingsPage_AgentsExpander_TogglesVisibilityAndPersistsToStore()
    {
        using var scope = new IsolatedStoreScope();
        string tempRoot = Path.Combine(UiTestHarness.TestTempRoot, "agents-ui-" + Guid.NewGuid().ToString("N"));
        string profile = Path.Combine(tempRoot, "profile");
        string roaming = Path.Combine(tempRoot, "roaming");
        string local = Path.Combine(tempRoot, "local");
        Directory.CreateDirectory(Path.Combine(roaming, "Zed"));
        Directory.CreateDirectory(Path.Combine(roaming, "Code - Insiders"));

        try
        {
            var page = new SettingsPage(
                scope.Store,
                detectAgents: s => AgentCatalog.DetectAll(s, profile, roaming, local));

            await MountAsync(page, settleMs: 220);

            var expander = await WaitForElementAsync<Border>("Setting_Agents_Expander");
            var expanderToggle = await WaitForElementAsync<Button>("Setting_Agents_Expander_Toggle");
            Assert.IsTrue(expanderToggle.ActualWidth >= expander.ActualWidth - 4,
                $"Setting_Agents_Expander_Toggle ({expanderToggle.ActualWidth:F1}) must span the full expander header ({expander.ActualWidth:F1}).");
            Assert.IsNull(TryFindByAutomationId<Button>("Setting_Agents_Expander_HeaderButton"));
            await InvokeAsync(expanderToggle, 260);

            var zedCombo = await WaitForElementAsync<ComboBox>("Setting_AgentVisibility_zed");
            Assert.AreEqual(0, zedCombo.SelectedIndex, "Detected agent should start in Auto mode.");

            // Switch Zed to Hidden (index 2)
            zedCombo.SelectedIndex = 2;
            await WaitForUiAsync(180);
            Assert.AreEqual(AgentVisibilityMode.Hidden, scope.Store.GetSnapshot().Settings.GetAgentVisibility(AgentCatalog.KeyZed));

            // Switch Visual Studio (not detected) to AlwaysShow (index 1)
            var vsCombo = await WaitForElementAsync<ComboBox>("Setting_AgentVisibility_visual-studio");
            vsCombo.SelectedIndex = 1;
            await WaitForUiAsync(180);
            Assert.AreEqual(AgentVisibilityMode.AlwaysShow, scope.Store.GetSnapshot().Settings.GetAgentVisibility(AgentCatalog.KeyVisualStudio));

            // Switch Zed back to Auto (index 0) -> override removed
            zedCombo = await WaitForElementAsync<ComboBox>("Setting_AgentVisibility_zed");
            zedCombo.SelectedIndex = 0;
            await WaitForUiAsync(180);
            Assert.AreEqual(AgentVisibilityMode.Auto, scope.Store.GetSnapshot().Settings.GetAgentVisibility(AgentCatalog.KeyZed));
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private sealed class GatedRegistryService(Func<bool, CancellationToken, Task> onRefresh) : IGitHubSkillsRegistryService
    {
        public Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default) =>
            Task.FromResult("main");

        public async Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            await onRefresh(forceRefresh, cancellationToken).ConfigureAwait(false);
            return [];
        }

        public Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UpstreamSkillEntry>>([]);

        public Task<SkillManifest?> FetchSkillManifestAsync(UpstreamSkillEntry skill, CancellationToken cancellationToken = default) =>
            Task.FromResult<SkillManifest?>(null);

        public Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }
}

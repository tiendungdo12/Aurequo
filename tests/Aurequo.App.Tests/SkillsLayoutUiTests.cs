using Aurequo.App.Components.Common;
using Aurequo.App.Components.Pages;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;

namespace Aurequo.App.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SkillsLayoutUiTests
{
    [UITestMethod]
    public async Task SkillsPage_RowsDetailsFiltersAndMarkdownHaveVisibleBounds()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("SkillsLayout", ".agents/skills");
        const string skillName = "reactor-layout-fixture";
        const string description = "A long, deterministic description used to verify that the skill summary wraps inside its row instead of being clipped or squeezed away.";
        const string markdownBody = "# Layout fixture heading\n\nThis **bold** text and `inline code` make the Markdown source rendering measurable.\n\n" +
            "A second paragraph keeps enough content in the detail view to exercise its scrollable region.\n";
        TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            skillName,
            $"---\nname: {skillName}\ndescription: {description}\n---\n\n{markdownBody}");
        TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            "short-layout-fixture",
            "---\nname: short-layout-fixture\ndescription: Short fixture\n---\n\n# Short\n");

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Skills Layout Fixture" } }
        });

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 360);
        await ResetSkillsPageFiltersAsync();

        var page = FindByAutomationId<FrameworkElement>("SkillsPage");
        var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);
        var listDetail = FindByAutomationId<FrameworkElement>("Skills_ListDetail");
        var search = FindByAutomationId<AutoSuggestBox>("Skills_SearchInput");
        var target = FindByAutomationId<ComboBox>("Skills_TargetFilter");
        var category = FindByAutomationId<ComboBox>("Skills_CategoryFilter");
        var status = FindByAutomationId<ComboBox>("Skills_StatusFilter");

        var rowButton = Tree(list).OfType<Button>().FirstOrDefault(button =>
            Tree(button).OfType<TextBlock>().Any(text => text.Text == skillName));
        Assert.IsNotNull(rowButton, "The deterministic skill fixture must have a realized list row.");
        AssertVisibleBoundsInside(list, listDetail, "Skills list pane");
        Assert.IsTrue(listDetail.ActualHeight >= page.ActualHeight * 0.3,
            $"Skills list/detail layout used only {listDetail.ActualHeight:F1} of {page.ActualHeight:F1} DIP page height.");
        AssertVisibleBoundsInside(search, page, "Skills search");
        AssertVisibleBoundsInside(target, page, "Skills target filter");
        AssertVisibleBoundsInside(category, page, "Skills category filter");
        AssertVisibleBoundsInside(status, page, "Skills status filter");
        AssertControlsDoNotOverlap(
            new FrameworkElement[] { search, target, category, status },
            "Skills search and filter controls");
        foreach (var filter in new[] { category, status })
        {
            filter.IsDropDownOpen = true;
            await WaitForUiAsync(140);
            var popup = OpenPopups().FirstOrDefault(candidate => candidate.IsOpen);
            Assert.IsNotNull(popup, $"The {AutomationProperties.GetAutomationId(filter)} popup should open.");
            Assert.IsInstanceOfType(popup.Child, typeof(FrameworkElement));
            var popupContent = (FrameworkElement)popup.Child;
            AssertVisibleBoundsInside(popupContent, RootElement,
                $"{AutomationProperties.GetAutomationId(filter)} popup");
            var popupBounds = BoundsRelativeTo(popupContent, RootElement);
            var filterBounds = BoundsRelativeTo(filter, RootElement);
            Assert.IsTrue(popupBounds.Left < filterBounds.Right && filterBounds.Left < popupBounds.Right,
                $"{AutomationProperties.GetAutomationId(filter)} popup is not horizontally anchored to its filter: {popupBounds} vs {filterBounds}.");
            filter.IsDropDownOpen = false;
            await WaitForUiAsync(80);
        }

        await InvokeAsync(rowButton, 200);
        var detail = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
        AssertVisibleBoundsInside(detail, listDetail, "Skills detail pane");
        Assert.IsTrue(Tree(detail).OfType<TextBlock>().Any(text => text.Text == skillName),
            "Selecting a skill must show its title in the detail pane.");
        Assert.AreEqual(1, Tree(detail).OfType<RichTextBlock>().Count(),
            "SkillDetail Preview must mount exactly 1 unified RichTextBlock for full-document selection.");

        // Selecting another skill moves the visual selection indicator cleanly
        var firstRowId = AutomationProperties.GetAutomationId(rowButton);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>($"{firstRowId}_AgentsCell"));
        Assert.IsNull(TryFindByAutomationId<ComboBox>("Skills_SortMode"),
            "Redundant Skills_SortMode ComboBox must be removed from Skills table header.");
        Assert.IsNull(TryFindByAutomationId<ComboBox>("Skills_GroupMode"),
            "Redundant Skills_GroupMode ComboBox must be removed from Skills table header.");

        var secondRowButton = Tree(list).OfType<Button>().FirstOrDefault(button =>
            Tree(button).OfType<TextBlock>().Any(text => text.Text == "short-layout-fixture"));
        Assert.IsNotNull(secondRowButton);
        var firstContainer = FindByAutomationId<Border>($"{firstRowId}_Container");
        var secondContainer = FindByAutomationId<Border>($"{AutomationProperties.GetAutomationId(secondRowButton)}_Container");
        Assert.AreEqual(0, Tree(rowButton).OfType<FontIcon>().Count(),
            "Skill rows must not show repetitive leading source/folder icons.");
        var selectedBackground = firstContainer.Background;
        var unselectedBackground = secondContainer.Background;
        Assert.AreNotEqual(selectedBackground, unselectedBackground, "Selected and unselected list rows must differ visually.");
        await InvokeAsync(secondRowButton, 180);
        Assert.AreEqual(unselectedBackground, firstContainer.Background);
        Assert.AreEqual(selectedBackground, secondContainer.Background);
        await InvokeAsync(rowButton, 180);

        var markdown = FindByAutomationId<FrameworkElement>("Skills_DetailMarkdown");
        var markdownScrollView = FindByAutomationId<ScrollView>("Skills_DetailMarkdownScrollView");
        var previewRoot = FindByAutomationId<FrameworkElement>("Skills_DetailMarkdownPreview");
        Assert.IsNotNull(previewRoot, "Formatted Markdown preview must be the default SKILL.md view.");
        Assert.IsTrue(Tree(markdown).OfType<TextBlock>().Any(text => text.Text == "SKILL.md · Preview"),
            "The default view must identify itself as formatted Preview.");

        // Switch to Raw Markdown mode and verify full selectable raw source
        var modeSelector = FindByAutomationId<FrameworkElement>("Skills_DetailModeSelector");
        await SelectTabAsync(modeSelector, 1, 180);
        var markdownText = FindByAutomationId<TextBlock>("Skills_DetailMarkdownText");
        Assert.IsNotNull(markdownText, "The full local SKILL.md content must remain available in Raw mode.");
        Assert.IsTrue(Tree(markdown).OfType<TextBlock>().Any(text => text.Text == "SKILL.md · Raw Markdown"),
            "Raw mode must identify Markdown syntax as raw source.");
        Assert.AreEqual("SKILL.md Markdown source", AutomationProperties.GetName(markdownText));
        Assert.IsTrue(markdownText.Text.Contains("**bold**", StringComparison.Ordinal));
        Assert.IsTrue(markdownText.Text.Contains("`inline code`", StringComparison.Ordinal));
        Assert.IsTrue(markdownText.IsTextSelectionEnabled, "The full source text must remain selectable.");

        // Switch back to Preview mode
        await SelectTabAsync(FindByAutomationId<FrameworkElement>("Skills_DetailModeSelector"), 0, 160);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Skills_DetailMarkdownPreview"),
            "Switching back to Preview mode must restore formatted rendering.");

        Assert.IsTrue(markdown.ActualWidth > 0 && markdown.ActualHeight >= detail.ActualHeight * 0.2,
            $"The Markdown region used only {markdown.ActualHeight:F1} of {detail.ActualHeight:F1} DIP detail-pane height.");

        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;
        double scale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;
        var rowLayoutFailures = new List<string>();
        try
        {
            foreach (int dipWidth in new[] { 1200, 1920, 480 })
            {
                appWindow.Resize(new Windows.Graphics.SizeInt32(
                    (int)Math.Round(dipWidth * scale),
                    (int)Math.Round(850 * scale)));
                await WaitForUiAsync(280);

                var resizedList = FindByAutomationId<FrameworkElement>("Skills_InstalledList");
                var resizedDetail = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
                var resizedRowButton = Tree(resizedList).OfType<Button>().FirstOrDefault(button =>
                    Tree(button).OfType<TextBlock>().Any(text => text.Text == skillName));
                if (resizedRowButton is null)
                {
                    rowLayoutFailures.Add($"width={dipWidth}: skill row was not realized.");
                    continue;
                }

                var resizedRow = FindByAutomationId<FrameworkElement>(
                    $"{AutomationProperties.GetAutomationId(resizedRowButton)}_Container");
                var resizedTitle = Tree(resizedRowButton).OfType<TextBlock>().First(text => text.Text == skillName);
                var resizedSubtitle = Tree(resizedRowButton).OfType<TextBlock>().First(text => text.Text == description);
                if (resizedRow.ActualWidth <= 0 || resizedRowButton.ActualWidth <= 0 ||
                    resizedTitle.ActualWidth <= 40 || resizedSubtitle.ActualWidth <= 40)
                {
                    rowLayoutFailures.Add(
                        $"width={dipWidth}: list={resizedList.ActualWidth:F1}, detail={resizedDetail.ActualWidth:F1}, row={resizedRow.ActualWidth:F1}, button={resizedRowButton.ActualWidth:F1}, title={resizedTitle.ActualWidth:F1}, subtitle={resizedSubtitle.ActualWidth:F1} DIP.");
                }

                AssertVisibleBoundsInside(resizedList, listDetail, $"width={dipWidth}: Skills list pane");
                AssertVisibleBoundsInside(resizedDetail, listDetail, $"width={dipWidth}: Skills detail pane");
                Assert.IsTrue(listDetail.ActualHeight >= page.ActualHeight * 0.3,
                    $"width={dipWidth}: list/detail height was {listDetail.ActualHeight:F1} of {page.ActualHeight:F1} DIP.");
                var resizedListBounds = BoundsRelativeTo(resizedList, listDetail);
                var resizedDetailBounds = BoundsRelativeTo(resizedDetail, listDetail);
                if (dipWidth >= 1000)
                {
                    AssertNoHorizontalOverlap(resizedListBounds, resizedDetailBounds,
                        $"width={dipWidth}: Skills list and detail panes");
                    if (dipWidth == 1920)
                    {
                        Assert.IsNotNull(TryFindByAutomationId<Button>("Skills_Sort_name"),
                            "Wide Skills table must render sortable Skills column header.");
                        Assert.IsNotNull(TryFindByAutomationId<Button>("Skills_Sort_source"),
                            "Wide Skills table must render sortable Source column header.");
                        Assert.IsNotNull(TryFindByAutomationId<Button>("Skills_Sort_targets"),
                            "Wide Skills table must render sortable Agents column header.");
                        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>($"{firstRowId}_SourceCell"),
                            "Wide Skills row must render Source column cell.");
                        Assert.IsTrue(page.ActualWidth > 1480,
                            $"width={dipWidth}: Expanded WorkspaceMaxWidth should allow SkillsPage > 1480 DIP on 1920 DIP window, got {page.ActualWidth:F1}.");
                        Assert.IsTrue(resizedList.ActualWidth >= 400,
                            $"width={dipWidth}: Skills list pane width should be >= 400 DIP, got {resizedList.ActualWidth:F1}.");
                        var searchWidget = FindByAutomationId<AutoSuggestBox>("Skills_SearchInput");
                        var searchPageBounds = BoundsRelativeTo(searchWidget, page);
                        var listPageBounds = BoundsRelativeTo(resizedList, page);
                        double rightDelta = Math.Abs(searchPageBounds.Right - listPageBounds.Right);
                        Assert.IsTrue(rightDelta <= 10.0,
                            $"width={dipWidth}: Skills search right ({searchPageBounds.Right:F1}) misaligned with list right ({listPageBounds.Right:F1}) by {rightDelta:F1} DIP.");
                    }
                }
                else
                {
                    bool panesOverlapVertically = resizedListBounds.Top < resizedDetailBounds.Bottom - 1 &&
                                                  resizedDetailBounds.Top < resizedListBounds.Bottom - 1;
                    Assert.IsFalse(panesOverlapVertically,
                        $"width={dipWidth}: stacked Skills panes overlap ({resizedListBounds}, {resizedDetailBounds}).");
                    Assert.IsTrue(resizedDetail.ActualHeight >= resizedList.ActualHeight * 1.5,
                        $"width={dipWidth}: Skills detail pane ({resizedDetail.ActualHeight:F1} DIP) did not receive enough height relative to the list ({resizedList.ActualHeight:F1} DIP).");
                    if (dipWidth == 480)
                    {
                        var resizedMarkdown = FindByAutomationId<FrameworkElement>("Skills_DetailMarkdown");
                        var resizedMarkdownScrollView = FindByAutomationId<ScrollView>("Skills_DetailMarkdownScrollView");
                        Assert.IsTrue(resizedMarkdown.ActualHeight >= 48,
                            $"Narrow Skills Markdown source region was only {resizedMarkdown.ActualHeight:F1} DIP high.");
                        Assert.IsTrue(resizedMarkdownScrollView.ScrollableHeight > 0,
                            "Narrow Skills Markdown source must remain scrollable when its content exceeds the viewport.");

                        var listScrollView = resizedList as ScrollViewer;
                        Assert.IsNotNull(listScrollView, "The narrow Skills virtual list must expose its native ScrollViewer.");
                        Assert.IsTrue(listScrollView.ScrollableHeight > 0,
                            "The narrow Skills list must allow scrolling to rows below the first item.");
                        await ScrollVirtualListAsync(resizedList, listScrollView.ScrollableHeight);
                        Assert.IsTrue(Tree(resizedList).OfType<Button>().Any(button =>
                                Tree(button).OfType<TextBlock>().Any(text => text.Text == "short-layout-fixture")),
                            "Scrolling the narrow Skills list must reveal the second fixture row.");
                        await ScrollVirtualListAsync(resizedList, 0);
                    }
                }
                var resizedSearch = FindByAutomationId<AutoSuggestBox>("Skills_SearchInput");
                var resizedTarget = FindByAutomationId<ComboBox>("Skills_TargetFilter");
                var resizedCategory = FindByAutomationId<ComboBox>("Skills_CategoryFilter");
                var resizedStatus = FindByAutomationId<ComboBox>("Skills_StatusFilter");
                AssertVisibleBoundsInside(resizedSearch, page, $"width={dipWidth}: Skills search");
                AssertVisibleBoundsInside(resizedTarget, page, $"width={dipWidth}: Skills target filter");
                AssertVisibleBoundsInside(resizedCategory, page, $"width={dipWidth}: Skills category filter");
                AssertVisibleBoundsInside(resizedStatus, page, $"width={dipWidth}: Skills status filter");
                AssertControlsDoNotOverlap(
                    new FrameworkElement[] { resizedSearch, resizedTarget, resizedCategory, resizedStatus },
                    $"width={dipWidth}: Skills search and filter controls");
            }
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
        }

        Assert.IsFalse(rowLayoutFailures.Count > 0,
            $"Skills row layout failures across supported widths:{Environment.NewLine}{string.Join(Environment.NewLine, rowLayoutFailures)}");
    }

    [UITestMethod]
    public async Task SkillsPage_RapidlySwitchingAcrossManyLargeMarkdownSkills_NeverCrashesAndUpdatesPreview()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("SkillsStress", ".agents/skills");
        string skillsRoot = Path.Combine(workspace, ".agents", "skills");

        var largeMd = new System.Text.StringBuilder();
        largeMd.AppendLine("# Top Level Guide");
        largeMd.AppendLine();
        largeMd.AppendLine("## Section Two");
        largeMd.AppendLine();
        largeMd.AppendLine("### Subsection Three");
        largeMd.AppendLine();
        largeMd.AppendLine("#### Detail Four");
        largeMd.AppendLine();
        largeMd.AppendLine("Paragraph with **bold**, *italic*, `inline code`, and [Microsoft Docs](https://learn.microsoft.com).");
        largeMd.AppendLine();
        largeMd.AppendLine("> Important rule with `quoted code` and **strong text**.");
        largeMd.AppendLine();
        largeMd.AppendLine("---");
        largeMd.AppendLine();
        largeMd.AppendLine("```csharp");
        largeMd.AppendLine("public async Task RunAsync() => await Task.CompletedTask;");
        largeMd.AppendLine("```");
        largeMd.AppendLine();
        for (int line = 0; line < 260; line++)
        {
            largeMd.AppendLine($"- Bullet entry **{line}** with `symbol_{line}` and *note*.");
            largeMd.AppendLine($"{line + 1}. Ordered step {line + 1} referencing [docs](https://example.test/{line}).");
            largeMd.AppendLine();
        }

        string largeBody = largeMd.ToString();
        for (int idx = 0; idx < 12; idx++)
        {
            string name = $"skill-{idx:D2}-fixture";
            string body = idx % 3 == 0 ? largeBody : $"# {name}\n\nSummary with **bold**, *italic*, and `code_{idx}`.\n";
            TestPathsScope.WriteSkill(skillsRoot, name, $"---\nname: {name}\ndescription: Deterministic fixture {idx}\n---\n\n{body}");
        }

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Stress Workspace" } }
        });

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 360);
        await ResetSkillsPageFiltersAsync();

        var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);
        var listScrollView = list as ScrollViewer;

        for (int idx = 0; idx < 12; idx++)
        {
            string targetName = $"skill-{idx:D2}-fixture";
            if (listScrollView is not null && listScrollView.ScrollableHeight > 0 && idx > 0)
            {
                double fraction = (double)idx / 11d;
                await ScrollVirtualListAsync(list, listScrollView.ScrollableHeight * fraction);
            }

            var btn = Tree(list).OfType<Button>().FirstOrDefault(button =>
                Tree(button).OfType<TextBlock>().Any(text => text.Text == targetName));
            Assert.IsNotNull(btn, $"Skill row '{targetName}' should be realized.");
            await InvokeAsync(btn, 60);

            var detail = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
            Assert.IsTrue(Tree(detail).OfType<TextBlock>().Any(t => t.Text == targetName),
                $"Detail pane should display '{targetName}'.");
            Assert.AreEqual(1, Tree(detail).OfType<RichTextBlock>().Count(),
                $"Detail pane for '{targetName}' must reuse a single RichTextBlock without leaking instances.");
        }
    }

    [UITestMethod]
    public async Task SkillsPage_TargetSyncMatrix_OneClickSyncToAnotherTarget_InstallsSkill()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("SyncSource", ".agents/skills");
        string codexSkillsDir = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        Directory.CreateDirectory(codexSkillsDir);

        const string skillName = "sync-matrix-fixture";
        TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            skillName,
            "---\nname: sync-matrix-fixture\ndescription: Sync matrix test fixture\n---\n\n# Sync Matrix\n");

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Sync Source" } }
        });

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 380);
        await ResetSkillsPageFiltersAsync();

        var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);
        var rowButton = Tree(list).OfType<Button>().FirstOrDefault(button =>
            Tree(button).OfType<TextBlock>().Any(text => text.Text == skillName));
        Assert.IsNotNull(rowButton, $"Expected '{skillName}' in Skills list.");
        await InvokeAsync(rowButton, 220);

        var syncCard = await WaitForElementAsync<FrameworkElement>("Skills_AgentSyncCard");
        var codexSyncBtn = Tree(syncCard).OfType<Button>().FirstOrDefault(btn =>
            (AutomationProperties.GetAutomationId(btn) ?? string.Empty).StartsWith("Skill_SyncTarget_", StringComparison.OrdinalIgnoreCase)
            && (AutomationProperties.GetName(btn) ?? string.Empty).Contains("Codex", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(codexSyncBtn, "Skills_AgentSyncCard should offer a 1-click Sync button for OpenAI Codex.");

        await InvokeAsync(codexSyncBtn, 420);
        string copiedSkillMd = Path.Combine(codexSkillsDir, skillName, "SKILL.md");
        Assert.IsTrue(File.Exists(copiedSkillMd), $"Expected 1-click Sync to copy skill into '{copiedSkillMd}'.");
    }

    [UITestMethod]
    public async Task SkillsPage_UpgradedUx_RowCountRichMarkdownFilesInfoByAgentSyncAllAndLocalFolderImport()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("RichSkillWs", ".agents/skills");
        string antigravitySkills = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills");
        string codexSkills = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        Directory.CreateDirectory(antigravitySkills);
        Directory.CreateDirectory(codexSkills);

        const string skillName = "rich-ux-fixture";
        string skillDir = TestPathsScope.WriteSkill(
            Path.Combine(workspace, ".agents", "skills"),
            skillName,
            """
            ---
            name: rich-ux-fixture
            description: Rich Markdown, Files & Info, Sync All, and By Agent fixture
            license: MIT
            compatibility: WinUI 3
            ---

            # Rich UX Fixture

            Paragraph with **bold text including `nested_code` inside** and [Microsoft Docs](https://learn.microsoft.com).

            | Feature | Status |
            | --- | --- |
            | Table | Verified |
            """);
        File.WriteAllText(Path.Combine(skillDir, "notes.txt"), "Bundled auxiliary note file.");

        string localImportSource = Path.Combine(paths.RootDir, "LocalDrop");
        TestPathsScope.WriteSkill(
            localImportSource,
            "local-folder-fixture",
            "---\nname: local-folder-fixture\ndescription: Imported from local folder picker\n---\n\n# Local Folder\n");

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Rich UX Workspace" } },
            DefaultSkillInstallTarget = Aurequo.Core.Skills.SkillAgentTarget.AntigravityGlobal
        });

        await MountAsync(
            CreateHermeticSkillsPage(
                scope.Store,
                paths,
                pickLocalFolder: () => Task.FromResult<string?>(Path.Combine(localImportSource, "local-folder-fixture"))),
            settleMs: 380);
        await ResetSkillsPageFiltersAsync();

        // Legacy Skills_TabSelector must remain absent
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_TabSelector"));

        var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);
        var rowButton = Tree(list).OfType<Button>().FirstOrDefault(button =>
            Tree(button).OfType<TextBlock>().Any(text => text.Text == skillName));
        Assert.IsNotNull(rowButton);

        // 1. SkillRow Agents column reflects installed count (1 target icon + tooltip), not total writable TargetInstances count
        string rowAutoId = AutomationProperties.GetAutomationId(rowButton);
        var agentsCell = FindByAutomationId<FrameworkElement>($"{rowAutoId}_AgentsCell");
        Assert.AreEqual(1, Tree(agentsCell).OfType<Image>().Count(),
            "Single-target installed skill must display 1 agent brand icon instead of available target matrix count.");
        string? agentsTip = ToolTipService.GetToolTip(agentsCell)?.ToString();
        Assert.IsTrue(agentsTip?.Contains("1 target", StringComparison.Ordinal) == true,
            $"Single-target installed skill Agents tooltip must reflect '1 target', got '{agentsTip}'.");
        Assert.IsFalse(Tree(rowButton).OfType<TextBlock>().Any(t => t.Text.EndsWith("targets", StringComparison.OrdinalIgnoreCase)));

        await InvokeAsync(rowButton, 200);
        var detail = FindByAutomationId<FrameworkElement>("Skills_DetailPane");

        // 2. Recursive inline Markdown strips backticks inside bold + renders GFM table
        var previewRoot = FindByAutomationId<FrameworkElement>("Skills_DetailMarkdownPreview");
        Assert.IsFalse(Tree(previewRoot).OfType<TextBlock>().Any(tb => tb.Text.Contains('`', StringComparison.Ordinal)),
            "Recursive inline Markdown must never leave raw backtick literals inside bold spans.");
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Skills_MarkdownTable"),
            "Markdown preview must render GFM pipe tables.");

        // 3. Files & Info tab displays metadata & bundled package files
        await SelectTabAsync(FindByAutomationId<FrameworkElement>("Skills_DetailModeSelector"), 2, 200);
        var filesInfo = await WaitForElementAsync<FrameworkElement>("Skills_DetailFilesInfo");
        Assert.IsTrue(Tree(filesInfo).OfType<TextBlock>().Any(t => t.Text == "MIT"));
        Assert.IsTrue(Tree(filesInfo).OfType<TextBlock>().Any(t => t.Text == "notes.txt"));
        await SelectTabAsync(FindByAutomationId<FrameworkElement>("Skills_DetailModeSelector"), 0, 140);

        // 4. Unified single view: no Skills_ViewSelector; Target filter remains active directly
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_ViewSelector"),
            "Agent Skills must render unified single view without By Skill / By Agent tabs.");
        Assert.IsNotNull(TryFindByAutomationId<ComboBox>("Skills_TargetFilter"));

        // 5. Sync to all installs across remaining writable targets (Antigravity + Codex)
        var syncAllBtn = await WaitForElementAsync<Button>("Skills_SyncAllTargets");
        await InvokeAsync(syncAllBtn, 520);
        Assert.IsTrue(File.Exists(Path.Combine(antigravitySkills, skillName, "SKILL.md")));
        Assert.IsTrue(File.Exists(Path.Combine(codexSkills, skillName, "SKILL.md")));

        // 6. Import local folder installs local-folder-fixture into default writable target
        await InvokeAsync(FindByAutomationId<Button>("Skills_ImportLocalFolder"), 520);
        Assert.IsTrue(File.Exists(Path.Combine(antigravitySkills, "local-folder-fixture", "SKILL.md")),
            "Import folder action must install local-folder-fixture to the default writable target.");
        Assert.AreEqual(1, Tree(detail).OfType<RichTextBlock>().Count(),
            "Single unified RichTextBlock invariant must remain intact.");
    }

    [UITestMethod]
    public async Task SkillsPage_SelectiveTargetRemoval_AndSingleSelectionIndicator()
    {
        using var paths = new TestPathsScope();
        string agyDir = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills");
        string codexDir = Path.Combine(paths.UserProfileDir, ".codex", "skills");
        TestPathsScope.WriteSkill(agyDir, "multi-remove-skill", "---\nname: multi-remove-skill\ndescription: Remove fixture\n---\n# Multi\n");
        TestPathsScope.WriteSkill(codexDir, "multi-remove-skill", "---\nname: multi-remove-skill\ndescription: Remove fixture\n---\n# Multi\n");
        TestPathsScope.WriteSkill(agyDir, "second-skill", "---\nname: second-skill\ndescription: Second fixture\n---\n# Second\n");

        using var scope = new IsolatedStoreScope();
        try
        {
            await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 360);
            await ResetSkillsPageFiltersAsync();

            var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList", timeoutMs: 5000);
            var firstBtn = Tree(list).OfType<Button>().First(b => Tree(b).OfType<TextBlock>().Any(t => t.Text == "multi-remove-skill"));
            var secondBtn = Tree(list).OfType<Button>().First(b => Tree(b).OfType<TextBlock>().Any(t => t.Text == "second-skill"));

            await InvokeAsync(firstBtn, 160);
            await InvokeAsync(secondBtn, 160);
            string firstRowId = Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(firstBtn);
            string secondRowId = Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(secondBtn);
            var firstContainer = FindByAutomationId<Border>($"{firstRowId}_Container");
            var secondContainer = FindByAutomationId<Border>($"{secondRowId}_Container");
            Assert.AreNotEqual(firstContainer.Background, secondContainer.Background,
                "Only the active skill row must display selected background highlight.");

            await InvokeAsync(firstBtn, 180);
            string removeBtnId = firstRowId.Replace("Skill_Row_", "Skill_Remove_", StringComparison.Ordinal);
            var removeBtn = await WaitForElementAsync<Button>(removeBtnId);
            await InvokeAsync(removeBtn, 220);

            var dialog = await WaitForElementAsync<ContentDialog>("SkillRemove_Dialog", includePopups: true);
            var codexCheck = await WaitForElementAsync<CheckBox>("SkillRemove_Target_global_codex", includePopups: true);
            var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(codexCheck);
            if (codexCheck.IsChecked == true && peer?.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle) is Microsoft.UI.Xaml.Automation.Provider.IToggleProvider toggle)
            {
                toggle.Toggle();
                await WaitForUiAsync(140);
            }

            await ClickDialogButtonAsync(dialog, "Remove", settleMs: 360);

            Assert.IsFalse(Directory.Exists(Path.Combine(agyDir, "multi-remove-skill")),
                "Checked skill target (Antigravity) must be deleted.");
            Assert.IsTrue(Directory.Exists(Path.Combine(codexDir, "multi-remove-skill")),
                "Unchecked skill target (Codex) must remain intact.");
        }
        finally
        {
            await DismissAllOpenDialogsAsync();
        }
    }

    [UITestMethod]
    public async Task SkillsPage_FirstScan_ShowsLoadingUntilInventoryIsReady()
    {
        using var paths = new TestPathsScope();
        using var scope = new IsolatedStoreScope();
        var scanner = new PendingSkillsScanner();

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, scanner: scanner));
        var loading = await WaitForElementAsync<FrameworkElement>("Skills_Loading");
        Assert.IsTrue(Tree(loading).OfType<ProgressRing>().Any(ring => ring.IsActive));
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("SkillsPage"));

        scanner.Result.SetResult(new SkillsScanResult { Skills = [], ScannedAt = DateTimeOffset.UtcNow });
        await WaitForElementAsync<FrameworkElement>("SkillsPage");
        Assert.IsNull(TryFindByAutomationId<FrameworkElement>("Skills_Loading"));
    }

    private sealed class PendingSkillsScanner : ISkillsScannerService
    {
        public TaskCompletionSource<SkillsScanResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<SkillsScanResult> ScanAsync(AppSettings settings, CancellationToken cancellationToken) =>
            Result.Task.WaitAsync(cancellationToken);

        public Task<SkillsScanResult> ScanAsync(AppSettings settings, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
            ScanAsync(settings, cancellationToken);

        public IReadOnlyList<SkillTargetInstance> ResolveTargetInstances(AppSettings settings) => [];

        public string ResolveTargetDirectory(SkillAgentTarget target, string? customWorkspacePath = null) =>
            throw new NotSupportedException();
    }

    [UITestMethod]
    public async Task SkillsPage_EightySkills_UsesNativeScrollViewerWithVirtualizedItemsRepeater()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("VirtWorkspace", ".agents/skills");
        string skillsRoot = Path.Combine(workspace, ".agents", "skills");

        for (int i = 0; i < 80; i++)
        {
            string name = $"virt-skill-{i:D2}";
            TestPathsScope.WriteSkill(
                skillsRoot,
                name,
                $"---\nname: {name}\ndescription: Virtualization fixture row {i}\n---\n# {name}\n");
        }

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Virt Workspace" } }
        });

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 420);
        await ResetSkillsPageFiltersAsync();

        var list = await WaitForElementAsync<ScrollViewer>("Skills_InstalledList", timeoutMs: 5000);
        Assert.IsTrue(list.IsScrollInertiaEnabled, "Use native scroll inertia like Settings.");
        var repeater = Tree(list).OfType<ItemsRepeater>().FirstOrDefault();
        Assert.IsNotNull(repeater, "Skills_InstalledList must host a virtualized ItemsRepeater inside ScrollViewer.");

        int realizedRowsTop = Tree(repeater).OfType<Button>().Count();
        Assert.IsTrue(realizedRowsTop > 0 && realizedRowsTop < 50,
            $"Expected ItemsRepeater to virtualize 80 skills (< 50 realized row buttons), found {realizedRowsTop}.");

        // Ensure rows do not eagerly allocate MenuFlyout objects before ContextRequested.
        var firstRow = Tree(repeater).OfType<Button>().First();
        Assert.IsNull(firstRow.ContextFlyout, "Skill rows must build their context menu lazily on ContextRequested.");

        Assert.IsTrue(list.ScrollableHeight > 0, "80-skill list must be scrollable.");
        await ScrollVirtualListAsync(list, list.ScrollableHeight, settleMs: 260);

        Assert.IsTrue(Tree(repeater).OfType<Button>().Any(btn =>
                Tree(btn).OfType<TextBlock>().Any(text => text.Text == "virt-skill-79")),
            "Scrolling to the bottom must realize the last skill row (virt-skill-79).");
    }

    [UITestMethod]
    public async Task SkillsPage_ResizeAcross1320And1520_PreservesFilterControlsAndUpdatesLayoutInPlace()
    {
        using var paths = new TestPathsScope();
        string workspace = paths.CreateWorkspace("ResizeInPlaceWorkspace", ".agents/skills");
        string skillsRoot = Path.Combine(workspace, ".agents", "skills");

        for (int i = 0; i < 3; i++)
        {
            string name = $"resize-skill-{i:D2}";
            TestPathsScope.WriteSkill(
                skillsRoot,
                name,
                $"---\nname: {name}\ndescription: Resize in-place fixture skill {i}\n---\n# {name}\n");
        }

        using var scope = new IsolatedStoreScope(configureSettings: settings => settings with
        {
            WorkspaceFolders = new[] { new WorkspaceFolderEntry { Path = workspace, DisplayName = "Resize Workspace" } }
        });

        var appWindow = Program.TestWindow.NativeWindow.AppWindow;
        var originalSize = appWindow.Size;
        try
        {
            double initialScale = RootElement.XamlRoot?.RasterizationScale ?? 1.0;
            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1080 * initialScale),
                (int)Math.Round(820 * initialScale)));
            await WaitForUiAsync(150);

            await MountAsync(CreateHermeticSkillsPage(scope.Store, paths), settleMs: 360);
            double scale = RootElement.XamlRoot?.RasterizationScale ?? initialScale;
            if (Math.Abs(scale - initialScale) > 0.001)
            {
                appWindow.Resize(new Windows.Graphics.SizeInt32(
                    (int)Math.Round(1080 * scale),
                    (int)Math.Round(820 * scale)));
                await WaitForUiAsync(220);
            }

            await ResetSkillsPageFiltersAsync();

            static int CountVisibleSelectModeButtons(DependencyObject root) =>
                Tree(root).OfType<Button>().Count(b =>
                    b.Visibility == Visibility.Visible &&
                    AutomationProperties.GetAutomationId(b) == "Skills_SelectMode");

            Button FindOpenFileButton()
            {
                var detailPane = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
                var button = Tree(detailPane).OfType<Button>().FirstOrDefault(b =>
                    AutomationProperties.GetAutomationId(b)?.StartsWith("Skill_OpenFile_", StringComparison.Ordinal) == true);
                Assert.IsNotNull(button, "Expected a Skill_OpenFile_* button inside Skills_DetailPane.");
                return button;
            }

            var targetBefore = FindByAutomationId<ComboBox>("Skills_TargetFilter");
            var sourceBefore = FindByAutomationId<ComboBox>("Skills_CategoryFilter");
            var statusBefore = FindByAutomationId<ComboBox>("Skills_StatusFilter");
            var openFileBefore = FindOpenFileButton();

            Assert.AreEqual(1, CountVisibleSelectModeButtons(RootElement),
                "Expected exactly 1 visible Skills_SelectMode button at 1080x820 DIP.");

            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1680 * scale),
                (int)Math.Round(960 * scale)));
            await WaitForUiAsync(220);

            Assert.AreSame(targetBefore, FindByAutomationId<ComboBox>("Skills_TargetFilter"));
            Assert.AreSame(sourceBefore, FindByAutomationId<ComboBox>("Skills_CategoryFilter"));
            Assert.AreSame(statusBefore, FindByAutomationId<ComboBox>("Skills_StatusFilter"));

            var sortName = TryFindByAutomationId<Button>("Skills_Sort_name");
            Assert.IsNotNull(sortName, "Wide layout (1680x960) must render Skills_Sort_name.");
            Assert.IsTrue(sortName.Visibility == Visibility.Visible && sortName.ActualWidth > 0,
                $"Expected Skills_Sort_name to be visible with ActualWidth > 0, got Visibility={sortName.Visibility}, ActualWidth={sortName.ActualWidth:F1}.");

            var skillsPage = FindByAutomationId<FrameworkElement>("SkillsPage");
            var detailPaneWide = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
            var targetBounds = BoundsRelativeTo(FindByAutomationId<ComboBox>("Skills_TargetFilter"), skillsPage);
            var detailBounds = BoundsRelativeTo(detailPaneWide, skillsPage);
            double leftDelta = Math.Abs(targetBounds.Left - detailBounds.Left);
            Assert.IsTrue(leftDelta <= 4.0,
                $"Expected Skills_TargetFilter left ({targetBounds.Left:F1}) to align with Skills_DetailPane left ({detailBounds.Left:F1}) within 4.0 DIP, delta={leftDelta:F1}.");

            var openFileAfter = FindOpenFileButton();
            Assert.AreSame(openFileBefore, openFileAfter,
                "Expected Skill_OpenFile_* button to be preserved across the 1520px breakpoint.");
            var wideOpenFileBounds = BoundsRelativeTo(openFileAfter, detailPaneWide);

            Assert.AreEqual(1, CountVisibleSelectModeButtons(RootElement),
                "Expected exactly 1 visible Skills_SelectMode button at 1680x960 DIP.");

            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1080 * scale),
                (int)Math.Round(820 * scale)));
            await WaitForUiAsync(220);

            Assert.AreSame(targetBefore, FindByAutomationId<ComboBox>("Skills_TargetFilter"));
            Assert.AreSame(sourceBefore, FindByAutomationId<ComboBox>("Skills_CategoryFilter"));
            Assert.AreSame(statusBefore, FindByAutomationId<ComboBox>("Skills_StatusFilter"));
            var detailPaneRestored = FindByAutomationId<FrameworkElement>("Skills_DetailPane");
            var openFileRestored = FindOpenFileButton();
            Assert.AreSame(openFileBefore, openFileRestored,
                "Expected Skill_OpenFile_* button to be preserved after resizing back to 1080x820 DIP.");
            var restoredOpenFileBounds = BoundsRelativeTo(openFileRestored, detailPaneRestored);
            Assert.IsTrue(
                wideOpenFileBounds.Top < restoredOpenFileBounds.Top || wideOpenFileBounds.Left > restoredOpenFileBounds.Left + 200,
                $"Expected Skill_OpenFile_* button to shift top/right relative to Skills_DetailPane at >=1520px: wide={wideOpenFileBounds}, restored={restoredOpenFileBounds}.");
            Assert.AreEqual(1, CountVisibleSelectModeButtons(RootElement),
                "Expected exactly 1 visible Skills_SelectMode button after resizing back to 1080x820 DIP.");

            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(680 * scale),
                (int)Math.Round(820 * scale)));
            await WaitForUiAsync(220);

            var filterBarNarrow = FindByAutomationId<FrameworkElement>("Common_FilterBar");
            var targetNarrow = FindByAutomationId<ComboBox>("Skills_TargetFilter");
            Assert.AreSame(targetBefore, targetNarrow,
                "Expected Skills_TargetFilter to be preserved when resizing down to 680x820 DIP.");
            Assert.AreSame(sourceBefore, FindByAutomationId<ComboBox>("Skills_CategoryFilter"));
            Assert.AreSame(statusBefore, FindByAutomationId<ComboBox>("Skills_StatusFilter"));
            Assert.IsTrue(targetNarrow.ActualWidth > 0,
                $"Expected Skills_TargetFilter ActualWidth > 0 at 680x820 DIP, got {targetNarrow.ActualWidth:F1}.");
            var narrowTargetBounds = BoundsRelativeTo(targetNarrow, filterBarNarrow);
            Assert.IsTrue(
                narrowTargetBounds.Left >= -1.0 &&
                narrowTargetBounds.Top >= -1.0 &&
                narrowTargetBounds.Right <= filterBarNarrow.ActualWidth + 1.0 &&
                narrowTargetBounds.Bottom <= filterBarNarrow.ActualHeight + 1.0,
                $"Expected Skills_TargetFilter ({narrowTargetBounds}) to stay inside Common_FilterBar ({filterBarNarrow.ActualWidth:F1}x{filterBarNarrow.ActualHeight:F1}) at 680x820 DIP.");

            appWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(1680 * scale),
                (int)Math.Round(960 * scale)));
            await WaitForUiAsync(220);

            Assert.AreSame(targetBefore, FindByAutomationId<ComboBox>("Skills_TargetFilter"));
            Assert.AreSame(sourceBefore, FindByAutomationId<ComboBox>("Skills_CategoryFilter"));
            Assert.AreSame(statusBefore, FindByAutomationId<ComboBox>("Skills_StatusFilter"));
            var sortNameRestoredWide = TryFindByAutomationId<Button>("Skills_Sort_name");
            Assert.IsNotNull(sortNameRestoredWide, "Wide layout (1680x960) after narrow resize must restore Skills_Sort_name.");
            Assert.IsTrue(sortNameRestoredWide.Visibility == Visibility.Visible && sortNameRestoredWide.ActualWidth > 0,
                $"Expected restored Skills_Sort_name to be visible with ActualWidth > 0, got Visibility={sortNameRestoredWide.Visibility}, ActualWidth={sortNameRestoredWide.ActualWidth:F1}.");
            var restoredWideSkillsPage = FindByAutomationId<FrameworkElement>("SkillsPage");
            var restoredWideTargetBounds = BoundsRelativeTo(FindByAutomationId<ComboBox>("Skills_TargetFilter"), restoredWideSkillsPage);
            var restoredWideDetailBounds = BoundsRelativeTo(FindByAutomationId<FrameworkElement>("Skills_DetailPane"), restoredWideSkillsPage);
            double restoredWideLeftDelta = Math.Abs(restoredWideTargetBounds.Left - restoredWideDetailBounds.Left);
            Assert.IsTrue(restoredWideLeftDelta <= 4.0,
                $"Expected Skills_TargetFilter left ({restoredWideTargetBounds.Left:F1}) to align with Skills_DetailPane left ({restoredWideDetailBounds.Left:F1}) within 4.0 DIP after narrow->wide resize, delta={restoredWideLeftDelta:F1}.");
            Assert.AreEqual(1, CountVisibleSelectModeButtons(RootElement),
                "Expected exactly 1 visible Skills_SelectMode button after resizing back to 1680x960 DIP.");
        }
        finally
        {
            appWindow.Resize(originalSize);
            await WaitForUiAsync(150);
        }
    }

    [UITestMethod]
    public async Task SkillDetail_PreviewRichTextBlock_SelectAllSpansEntireDocument_AndUsesWinUi11MenuFlyout()
    {
        using var scope = new IsolatedStoreScope(configureSettings: s => s with
        {
            Language = "en-US",
            Theme = "Dark"
        });
        using var paths = new TestPathsScope();

        string skillDir = Path.Combine(paths.UserProfileDir, ".gemini", "config", "skills", "rich-preview-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), """
            ---
            name: rich-preview-skill
            description: Verifies full-document Select All and WinUI 11 MenuFlyout context menu.
            ---
            # Workflow Guide

            First intro paragraph with **bold** and `inline-cmd`.

            ## Steps
            1. First numbered step for verification.
            2. Second numbered step at the bottom.

            ```bash
            echo "select-all-includes-code"
            ```
            """);

        await MountAsync(CreateHermeticSkillsPage(scope.Store, paths, registry: new StubGitHubSkillsRegistryService([])), settleMs: 360);
        var list = await WaitForElementAsync<FrameworkElement>("Skills_InstalledList");
        var rowBtn = Tree(list).OfType<Button>().FirstOrDefault(button =>
            Tree(button).OfType<TextBlock>().Any(text => text.Text == "rich-preview-skill"));
        Assert.IsNotNull(rowBtn, "Skill row 'rich-preview-skill' must be rendered in Skills_InstalledList.");
        await InvokeAsync(rowBtn, 220);

        // 1. Preview tab uses a single RichTextBlock with native WinUI 11 MenuFlyout (no flat TextCommandBarFlyout)
        var rtb = await WaitForElementAsync<RichTextBlock>("Skills_DetailMarkdownRichText");
        Assert.IsTrue(rtb.IsTextSelectionEnabled, "Preview RichTextBlock must support continuous text selection.");
        Assert.IsNull(rtb.ContextFlyout, "Built-in TextCommandBarFlyout must be cleared in favor of ContextRequested WinUI 11 MenuFlyout.");
        Assert.IsNull(rtb.SelectionFlyout, "Built-in SelectionFlyout must be cleared so WinUI 11 MenuFlyout is used consistently.");

        // 2. Context menu before selection exposes Select all + Copy full SKILL.md (no Copy when empty)
        MenuFlyout? menuBefore = Aurequo.App.Components.Common.TextContextMenuHelper.TryBuildFlyout(rtb);
        Assert.IsNotNull(menuBefore, "Preview RichTextBlock must have TextContextMenuHelper attached.");
        var itemsBefore = menuBefore.Items.OfType<MenuFlyoutItem>().ToArray();
        Assert.IsFalse(itemsBefore.Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_Copy"),
            "Copy item should be omitted when no text is selected.");
        Assert.IsTrue(itemsBefore.Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_SelectAll"),
            "Select all item must always be present.");
        Assert.IsTrue(itemsBefore.Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_CopyFull"),
            "Copy full SKILL.md item must be present.");

        // 3. SelectAll spans across heading + intro paragraph + numbered list + fenced code block!
        rtb.SelectAll();
        await WaitForUiAsync(100);
        string selected = rtb.SelectedText;
        Assert.IsTrue(selected.Contains("Workflow Guide", StringComparison.Ordinal), $"SelectAll must include top heading. Got: '{selected}'");
        Assert.IsTrue(selected.Contains("First intro paragraph", StringComparison.Ordinal), $"SelectAll must include intro paragraph. Got: '{selected}'");
        Assert.IsTrue(selected.Contains("Second numbered step", StringComparison.Ordinal), $"SelectAll must include list items. Got: '{selected}'");
        Assert.IsTrue(selected.Contains("select-all-includes-code", StringComparison.Ordinal), $"SelectAll must include fenced code block text. Got: '{selected}'");

        // 4. Context menu with active selection exposes Copy (Ctrl+C) + Select all (Ctrl+A) + Copy full SKILL.md
        MenuFlyout? menuSelected = Aurequo.App.Components.Common.TextContextMenuHelper.TryBuildFlyout(rtb);
        Assert.IsNotNull(menuSelected);
        var itemsSelected = menuSelected.Items.OfType<MenuFlyoutItem>().ToArray();
        Assert.IsTrue(itemsSelected.Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_Copy" && i.KeyboardAcceleratorTextOverride == "Ctrl+C"));
        Assert.IsTrue(itemsSelected.Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_SelectAll" && i.KeyboardAcceleratorTextOverride == "Ctrl+A"));

        // 5. Raw tab also uses unified WinUI 11 MenuFlyout
        await SelectTabAsync(FindByAutomationId<FrameworkElement>("Skills_DetailModeSelector"), 1, 180);
        var rawTb = FindByAutomationId<TextBlock>("Skills_DetailMarkdownText");
        Assert.IsNull(rawTb.ContextFlyout);
        Assert.IsNull(rawTb.SelectionFlyout);
        MenuFlyout? rawMenu = Aurequo.App.Components.Common.TextContextMenuHelper.TryBuildFlyout(rawTb);
        Assert.IsNotNull(rawMenu);
        Assert.IsTrue(rawMenu.Items.OfType<MenuFlyoutItem>().Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_SelectAll"));
        Assert.IsTrue(rawMenu.Items.OfType<MenuFlyoutItem>().Any(i => AutomationProperties.GetAutomationId(i) == "TextCtx_CopyFull"));
    }

    private static void AssertControlsDoNotOverlap(IReadOnlyList<FrameworkElement> controls, string context)
    {
        for (int firstIndex = 0; firstIndex < controls.Count; firstIndex++)
        {
            var first = BoundsRelativeTo(controls[firstIndex], FindByAutomationId<FrameworkElement>("SkillsPage"));
            for (int secondIndex = firstIndex + 1; secondIndex < controls.Count; secondIndex++)
            {
                var second = BoundsRelativeTo(controls[secondIndex], FindByAutomationId<FrameworkElement>("SkillsPage"));
                bool overlapsHorizontally = first.Left < second.Right - 1 && second.Left < first.Right - 1;
                bool overlapsVertically = first.Top < second.Bottom - 1 && second.Top < first.Bottom - 1;
                Assert.IsFalse(overlapsHorizontally && overlapsVertically,
                    $"{context}: bounds overlap ({first} and {second}).");
            }
        }
    }
}
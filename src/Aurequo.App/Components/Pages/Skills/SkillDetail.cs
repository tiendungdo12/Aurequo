using System.Diagnostics;
using System.IO;
using System.Text;
using Aurequo.App;
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Skills;

/// <summary>Represents one target slot inside the Skill multi-agent deployment matrix.</summary>
public sealed record SkillTargetSyncItem(
    SkillTargetInstance Target,
    bool IsInstalled,
    SkillUpdateStatus Status,
    string? InstalledPath,
    Action? OnOpenFolder,
    Action? OnSyncInstall,
    Action? OnUpdate,
    Action? OnRemove);

/// <summary>Inputs for the selected installed skill detail panel.</summary>
public sealed record SkillDetailProps(
    SkillItem Skill,
    SkillUpdateStatus Status,
    IReadOnlyList<string> InstalledTargets,
    IReadOnlyList<Element> Actions,
    string AutomationId = "Skills_DetailPane",
    IReadOnlyList<SkillTargetSyncItem>? TargetMatrix = null,
    string? PrimaryDirectory = null,
    Action? OnSyncAll = null,
    Action? OnOpenSkillFile = null,
    bool IsMutating = false,
    string? Language = null);

/// <summary>
/// Renders the selected skill across 3 independent Fluent 2 Cards:
/// 1) Horizontal overview, provenance &amp; actions,
/// 2) Uniform 3-column Agents &amp; sync grid with 1-click Sync all and target open/remove actions,
/// 3) Native 3-tab SelectorBar viewer (Preview | Raw | Files &amp; Info) using safe TextBlock Inlines, never RichTextBlock.
/// </summary>
public static class SkillDetail
{
    private const int MaxPreviewBlocks = 250;
    private const int MaxBundledFiles = 60;
    private const int MaxFilePreviewBytes = 64 * 1024;

    /// <summary>Creates a modular 3-card detail view without fetching upstream preview content.</summary>
    public static Element Render(SkillDetailProps props)
    {
        ArgumentNullException.ThrowIfNull(props);
        return Component<SkillDetailView, SkillDetailProps>(props);
    }

    private sealed class SkillDetailView : Component<SkillDetailProps>
    {
        public override Element Render()
        {
            var props = Props;
            string? lang = props.Language;
            var (detailTab, setDetailTab) = UseState(0);
            var (copiedKey, setCopiedKey) = UseState<string?>(null);
            var (selectedRelFile, setSelectedRelFile) = UseState<string?>(null);
            var scrollViewRef = this.UseElementRef<Microsoft.UI.Xaml.Controls.ScrollView>();
            var window = UseWindow();
            bool isCompact = !UseExternalStore(
                WindowBreakpoints.GetSubscribe(window),
                () => WindowBreakpoints.Matches(window, 760));
            bool isWide = WindowBreakpoints.Matches(window, 1520);
            string safeKey = SafeAutomationId(props.Skill.CatalogKey);

            UseEffect(() =>
            {
                scrollViewRef.Current?.ScrollTo(0, 0);
            }, props.Skill.CatalogKey, detailTab);

            var badges = new List<Element>
            {
                AurequoTokens.FluentBadge(FormatStatus(props.Status, lang), GetTone(props.Status)),
                AurequoTokens.FluentBadge(props.Skill.PluginName ?? (string.IsNullOrWhiteSpace(props.Skill.SourceRepo) ? AppStrings.Get(lang, "Common.Local") : props.Skill.SourceRepo), BadgeTone.Neutral)
            };
            if (!string.IsNullOrWhiteSpace(props.Skill.Branch))
            {
                badges.Add(AurequoTokens.FluentBadge($"{AppStrings.Get(lang, "Skills.Detail.Branch")}: {props.Skill.Branch}", BadgeTone.Neutral));
            }
            if (props.Skill.UpstreamFiles.Count > 0)
            {
                int fileCount = props.Skill.UpstreamFiles.Count;
                badges.Add(AurequoTokens.FluentBadge(fileCount == 1 ? "1 file" : $"{fileCount} files", BadgeTone.Neutral));
            }

            string rawBody = string.IsNullOrWhiteSpace(props.Skill.MarkdownBody)
                ? "No local SKILL.md content is available."
                : props.Skill.MarkdownBody;
            bool isCopied = string.Equals(copiedKey, $"skill:{props.Skill.CatalogKey}", StringComparison.OrdinalIgnoreCase);
            string? codeCopiedKey = copiedKey is not null && copiedKey.StartsWith("code:", StringComparison.OrdinalIgnoreCase)
                ? copiedKey
                : null;

            string? previewKey = detailTab == 0 ? props.Skill.CatalogKey : null;
            Element? previewElement = UseMemo(
                () => previewKey is not null
                    ? RenderMarkdownPreview(rawBody, codeCopiedKey, key => setCopiedKey(key))
                        .AutomationName("SKILL.md formatted preview")
                        .AutomationId("Skills_DetailMarkdownPreview")
                        .WithKey("tab:preview")
                    : null,
                previewKey, rawBody, codeCopiedKey);

            string? activeDir = !string.IsNullOrWhiteSpace(props.PrimaryDirectory) && Directory.Exists(props.PrimaryDirectory)
                ? props.PrimaryDirectory
                : props.Skill.InstalledPaths.Values.FirstOrDefault(Directory.Exists);
            string? activeFilesDir = detailTab == 2 ? activeDir : null;
            string[] bundledFiles = UseMemo(
                () => !string.IsNullOrWhiteSpace(activeFilesDir)
                    ? EnumerateBundledFiles(activeFilesDir)
                    : Array.Empty<string>(),
                activeFilesDir);
            string? activeBundledFile = bundledFiles.Length == 0
                ? null
                : (selectedRelFile is not null && bundledFiles.Contains(selectedRelFile, StringComparer.OrdinalIgnoreCase)
                    ? bundledFiles.First(f => string.Equals(f, selectedRelFile, StringComparison.OrdinalIgnoreCase))
                    : bundledFiles.FirstOrDefault(f => string.Equals(f, "SKILL.md", StringComparison.OrdinalIgnoreCase)) ?? bundledFiles[0]);
            string? activePreviewFile = detailTab == 2 ? activeBundledFile : null;
            (string Content, bool Truncated, bool IsBinary) bundledPreview = UseMemo(
                () => !string.IsNullOrWhiteSpace(activeFilesDir) && !string.IsNullOrWhiteSpace(activePreviewFile)
                    ? ReadBundledFilePreview(Path.Combine(activeFilesDir, activePreviewFile))
                    : default,
                activeFilesDir, activePreviewFile);

            var allActions = new List<Element>(props.Actions);
            if (props.OnOpenSkillFile is not null)
            {
                allActions.Add(Button(
                        HStack(6, Icon(FontIcon(FluentIcons.Document, 12)), Caption(AppStrings.Get(lang, "Skills.Detail.OpenSkillMd"))),
                        props.OnOpenSkillFile)
                    .AutomationId($"Skill_OpenFile_{safeKey}")
                    .AutomationName($"Open SKILL.md for {props.Skill.Name}"));
            }

            Element leftOverview = VStack(6,
                VStack(3,
                    Subtitle(props.Skill.Name)
                        .HeadingLevel(AutomationHeadingLevel.Level2)
                        .TextWrapping(TextWrapping.Wrap),
                    ifThen(!string.IsNullOrWhiteSpace(props.Skill.Description), () =>
                        Caption(props.Skill.Description)
                            .MaxLines(isCompact ? 2 : 3)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .TextWrapping(TextWrapping.Wrap)
                            .ToolTip(props.Skill.Description)
                            .Foreground(Theme.SecondaryText))),
                FlexRow(badges.ToArray()) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 6,
                    RowGap = 4,
                    AlignItems = FlexAlign.Center
                })
                .HAlign(HorizontalAlignment.Stretch);

            // Card 1: Persistent Grid across the 1520px breakpoint so overview text, badges, and action buttons never unmount
            bool horizontalOverview = isWide && allActions.Count > 0;
            Element? actionsPanel = allActions.Count > 0
                ? (FlexRow(allActions.ToArray()) with
                {
                    Wrap = horizontalOverview ? FlexWrap.NoWrap : FlexWrap.Wrap,
                    ColumnGap = 8,
                    RowGap = 8,
                    AlignItems = FlexAlign.Center
                })
                    .HAlign(horizontalOverview ? HorizontalAlignment.Right : HorizontalAlignment.Left)
                    .VAlign(VerticalAlignment.Top)
                    .Grid(horizontalOverview ? 0 : 1, horizontalOverview ? 1 : 0)
                : null;

            Element[] overviewChildren = actionsPanel is not null
                ? [leftOverview.Grid(0, 0), actionsPanel]
                : [leftOverview.Grid(0, 0)];

            bool hasActions = allActions.Count > 0;
            Element overviewContent = (Grid(
                horizontalOverview ? [GridSize.Star(), GridSize.Auto] : [GridSize.Star()],
                horizontalOverview || actionsPanel is null ? [GridSize.Auto] : [GridSize.Auto, GridSize.Auto],
                overviewChildren) with
            {
                ColumnSpacing = horizontalOverview ? 12 : 0,
                RowSpacing = horizontalOverview ? 0 : 8
            })
                .HAlign(HorizontalAlignment.Stretch)
                .Set(grid => WindowBreakpoints.BindResponsive(grid, window, (g, width) => ApplyOverviewLayout(g, width, hasActions)));

            Element overviewCard = Card(overviewContent)
                .Padding(isCompact ? 12 : 16, isCompact ? 10 : 12)
                .HAlign(HorizontalAlignment.Stretch);

            // Card 2: Uniform 3-Column (wide) / 2-Column (medium/compact) Agent Deployment & Sync Matrix
            Element? agentSyncCard = BuildAgentSyncCard(props, safeKey, isCompact, isWide, window);

            // Card 3: Native WinUI Segmented Button Tabs (Preview | Raw | Files & Info)
            Element modeSelector = SelectorBarHelper.SegmentedButtons(
                [
                    (AppStrings.Get(lang, "Skills.Detail.Preview"), FluentIcons.Document),
                    (AppStrings.Get(lang, "Skills.Detail.Raw"), FluentIcons.Code),
                    (AppStrings.Get(lang, "Skills.Detail.FilesInfo"), FluentIcons.Folder)
                ],
                selectedIndex: Math.Clamp(detailTab, 0, 2),
                onSelectedIndexChanged: idx =>
                {
                    if (idx is >= 0 and <= 2)
                    {
                        setDetailTab(idx);
                    }
                },
                automationId: "Skills_DetailModeSelector",
                automationName: "Skill detail view mode");

            Element copyButton = Button(
                    HStack(6,
                        Icon(FontIcon(isCopied ? FluentIcons.CheckMark : FluentIcons.Copy, 12)),
                        Caption(isCopied ? AppStrings.Get(lang, "Common.Copied") : AppStrings.Get(lang, "Common.Copy"))),
                    () =>
                    {
                        TryCopyToClipboard(rawBody);
                        setCopiedKey($"skill:{props.Skill.CatalogKey}");
                    })
                .SubtleButton()
                .Padding(8, 4)
                .AutomationId("Skills_CopyMarkdown")
                .AutomationName($"Copy SKILL.md source for {props.Skill.Name}");

            string headerLabel = detailTab switch
            {
                1 => AppStrings.Get(lang, "Skills.Detail.MarkdownRawHeader"),
                2 => AppStrings.Get(lang, "Skills.Detail.PackageHeader"),
                _ => AppStrings.Get(lang, "Skills.Detail.MarkdownPreviewHeader")
            };

            Element markdownHeader = (Grid(
                [GridSize.Star(), GridSize.Auto, GridSize.Auto],
                [GridSize.Auto],
                Caption(headerLabel)
                    .SemiBold()
                    .Foreground(Theme.SecondaryText)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 0),
                copyButton.IsVisible(detailTab != 2).VAlign(VerticalAlignment.Center).Grid(0, 1),
                modeSelector.VAlign(VerticalAlignment.Center).Grid(0, 2)) with
            {
                ColumnSpacing = 8
            }).HAlign(HorizontalAlignment.Stretch);

            Element scrollBody = detailTab switch
            {
                1 => TextBlock(rawBody)
                    .FontFamily("Cascadia Code, Consolas")
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true)
                    .AutomationName("SKILL.md Markdown source")
                    .AutomationId("Skills_DetailMarkdownText")
                    .WithKey("tab:raw"),
                2 => BuildFilesAndInfoContent(
                    props,
                    activeDir,
                    bundledFiles,
                    activeBundledFile,
                    bundledPreview,
                    setSelectedRelFile,
                    copiedKey,
                    key => setCopiedKey(key),
                    isCompact)
                    .WithKey("tab:files"),
                _ => previewElement!
            };

            string scrollAutomationName = detailTab switch
            {
                1 => "Scrollable SKILL.md Markdown source",
                2 => "Scrollable package files and metadata",
                _ => "Scrollable SKILL.md preview"
            };

            Element markdownCard = Card(
                (Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
                    markdownHeader.Grid(0, 0),
                    ScrollView(scrollBody.Margin(0, 0, 8, 0))
                        .Ref(scrollViewRef)
                        .AutomationName(scrollAutomationName)
                        .AutomationId("Skills_DetailMarkdownScrollView")
                        .Grid(1, 0)) with
                {
                    RowSpacing = 8
                }))
                .Padding(isCompact ? 12 : 16)
                .AutomationId("Skills_DetailMarkdown")
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

            if (isCompact)
            {
                var compactStack = new List<Element> { overviewCard };
                if (agentSyncCard is not null)
                {
                    compactStack.Add(agentSyncCard);
                }
                compactStack.Add(markdownCard.Height(112));

                return ScrollView(
                    VStack(8, compactStack.ToArray())
                        .HAlign(HorizontalAlignment.Stretch)
                        .Margin(0, 0, 8, 0))
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .AutomationId(props.AutomationId);
            }

            var rows = new List<GridSize> { GridSize.Auto };
            var cells = new List<Element> { overviewCard.Grid(0, 0) };

            if (agentSyncCard is not null)
            {
                rows.Add(GridSize.Auto);
                cells.Add(agentSyncCard.Grid(rows.Count - 1, 0));
            }

            rows.Add(GridSize.Star());
            cells.Add(markdownCard.Grid(rows.Count - 1, 0));

            return (Grid([GridSize.Star()], rows.ToArray(), cells.ToArray()) with
                {
                    RowSpacing = 12
                })
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
                .AutomationId(props.AutomationId);
        }
    }

    private static void ApplyOverviewLayout(Microsoft.UI.Xaml.Controls.Grid grid, double width, bool hasActions)
    {
        bool horizontal = width >= 1520 && hasActions;
        bool currentlyHorizontal = grid.ColumnDefinitions.Count == 2;
        int targetRowCount = horizontal || !hasActions ? 1 : 2;
        if (currentlyHorizontal == horizontal && grid.RowDefinitions.Count == targetRowCount)
        {
            return;
        }

        grid.ColumnDefinitions.Clear();
        grid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (horizontal)
        {
            grid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = GridLength.Auto });
        }

        grid.RowDefinitions.Clear();
        for (int i = 0; i < targetRowCount; i++)
        {
            grid.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition { Height = GridLength.Auto });
        }

        grid.ColumnSpacing = horizontal ? 12 : 0;
        grid.RowSpacing = horizontal ? 0 : 8;

        if (hasActions && grid.Children.Count > 1 && grid.Children[1] is FrameworkElement actionsEl)
        {
            Microsoft.UI.Xaml.Controls.Grid.SetRow(actionsEl, horizontal ? 0 : 1);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(actionsEl, horizontal ? 1 : 0);
            actionsEl.HorizontalAlignment = horizontal ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            if (actionsEl is FlexPanel fp)
            {
                fp.Wrap = horizontal ? FlexWrap.NoWrap : FlexWrap.Wrap;
            }
        }
    }

    private static void ApplyAgentSyncMatrixLayout(Microsoft.UI.Xaml.Controls.Grid grid, double width)
    {
        bool wide = width >= 1520;
        int cols = wide ? 3 : 2;
        int count = grid.Children.Count;
        int rows = Math.Max(1, (count + cols - 1) / cols);
        if (grid.ColumnDefinitions.Count == cols && grid.RowDefinitions.Count == rows)
        {
            return;
        }

        grid.ColumnDefinitions.Clear();
        for (int c = 0; c < cols; c++)
        {
            grid.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        grid.RowDefinitions.Clear();
        for (int r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new Microsoft.UI.Xaml.Controls.RowDefinition { Height = GridLength.Auto });
        }

        grid.ColumnSpacing = 8;
        grid.RowSpacing = 6;

        for (int i = 0; i < count; i++)
        {
            if (grid.Children[i] is FrameworkElement child)
            {
                Microsoft.UI.Xaml.Controls.Grid.SetRow(child, i / cols);
                Microsoft.UI.Xaml.Controls.Grid.SetColumn(child, i % cols);
            }
        }
    }

    private static Element? BuildAgentSyncCard(SkillDetailProps props, string safeSkillKey, bool isCompact, bool isWide, ReactorWindow? window)
    {
        string? lang = props.Language;
        if (props.TargetMatrix is { Count: > 0 } matrix)
        {
            int installedCount = matrix.Count(item => item.IsInstalled);
            bool canSyncAll = props.OnSyncAll is not null
                && matrix.Any(item => !item.IsInstalled && item.OnSyncInstall is not null);

            int cols = isWide ? 3 : 2;
            int rowsCount = Math.Max(1, (matrix.Count + cols - 1) / cols);
            var tileElements = new Element[matrix.Count];

            for (int i = 0; i < matrix.Count; i++)
            {
                SkillTargetSyncItem entry = matrix[i];
                int row = i / cols;
                int col = i % cols;
                string safeTargetId = SafeAutomationId(entry.Target.TargetId);
                string shortName = ShortTargetName(entry.Target);

                Element trailingControl;
                if (entry.IsInstalled)
                {
                    var inlineBtns = new List<Element>();
                    if (entry.Status == SkillUpdateStatus.UpdateAvailable && entry.OnUpdate is not null)
                    {
                        inlineBtns.Add(Button(
                                HStack(4, Icon(FontIcon(FluentIcons.Download, 11)), Caption(AppStrings.Get(lang, "Common.Update")).SemiBold()),
                                entry.OnUpdate)
                            .AccentButton()
                            .IsEnabled(!props.IsMutating)
                            .Padding(8, 3)
                            .AutomationId($"Skill_MatrixUpdate_{safeSkillKey}_{safeTargetId}")
                            .AutomationName($"Update {props.Skill.Name} on {entry.Target.DisplayName}"));
                    }
                    else if (entry.Target.IsReadOnly)
                    {
                        inlineBtns.Add(AurequoTokens.FluentBadge(AppStrings.Get(lang, "Common.ReadOnly"), BadgeTone.Neutral));
                    }
                    else
                    {
                        inlineBtns.Add(AurequoTokens.FluentBadge(AppStrings.Get(lang, "Common.Installed"), BadgeTone.Success));
                    }

                    if (entry.OnOpenFolder is not null)
                    {
                        inlineBtns.Add(Button(
                                RenderConditionals.FluentGlyph(FluentIcons.Folder, 12)
                                    .HAlign(HorizontalAlignment.Center)
                                    .VAlign(VerticalAlignment.Center),
                                entry.OnOpenFolder)
                            .SubtleButton()
                            .BorderThickness(0)
                            .Padding(0)
                            .Width(24)
                            .Height(24)
                            .ToolTip($"{AppStrings.Get(lang, "Skills.Detail.OpenFolderTip")} ({entry.Target.DisplayName})")
                            .AutomationId($"Skill_MatrixOpen_{safeSkillKey}_{safeTargetId}")
                            .AutomationName($"Open folder for {props.Skill.Name} on {entry.Target.DisplayName}"));
                    }

                    if (entry.OnRemove is not null)
                    {
                        inlineBtns.Add(Button(
                                RenderConditionals.FluentGlyph(FluentIcons.Delete, 12)
                                    .HAlign(HorizontalAlignment.Center)
                                    .VAlign(VerticalAlignment.Center),
                                entry.OnRemove)
                            .SubtleButton()
                            .BorderThickness(0)
                            .Padding(0)
                            .Width(24)
                            .Height(24)
                            .IsEnabled(!props.IsMutating)
                            .ToolTip($"{AppStrings.Get(lang, "Skills.Detail.RemoveTip")} ({entry.Target.DisplayName})")
                            .AutomationId($"Skill_TargetRemove_{safeSkillKey}_{safeTargetId}")
                            .AutomationName($"Remove {props.Skill.Name} from {entry.Target.DisplayName}"));
                    }

                    trailingControl = HStack(4, inlineBtns.ToArray()).VAlign(VerticalAlignment.Center);
                }
                else
                {
                    trailingControl = entry.OnSyncInstall is not null
                        ? Button(
                                HStack(4, Icon(FontIcon(FluentIcons.Add, 11)), Caption(AppStrings.Get(lang, "Common.Sync"))),
                                entry.OnSyncInstall)
                            .SubtleButton()
                            .IsEnabled(!props.IsMutating)
                            .Padding(8, 3)
                            .AutomationId($"Skill_SyncTarget_{safeSkillKey}_{safeTargetId}")
                            .AutomationName($"Sync {props.Skill.Name} to {entry.Target.DisplayName}")
                        : AurequoTokens.FluentBadge(AppStrings.Get(lang, "Common.Locked"), BadgeTone.Neutral);
                }

                Element tile = Border(
                        (Grid(
                            [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                            [GridSize.Auto],
                            AgentBrandIcon.Render(entry.Target.TargetId, 22, 11)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 0),
                            Caption(shortName)
                                .SemiBold()
                                .TextTrimming(TextTrimming.CharacterEllipsis)
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 1),
                            trailingControl
                                .VAlign(VerticalAlignment.Center)
                                .Grid(0, 2)) with
                        {
                            ColumnSpacing = isWide ? 8 : 6
                        }).VAlign(VerticalAlignment.Center))
                    .Padding(isWide ? 10 : 8, 6)
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(entry.IsInstalled ? Theme.CardStroke : Theme.ControlStroke)
                    .BorderThickness(1)
                    .ToolTip(entry.Target.DisplayName)
                    .Grid(row, col)
                    .WithKey($"agent-sync:{entry.Target.TargetId}");

                tileElements[i] = tile;
            }

            Element matrixGrid = (Grid(
                Enumerable.Repeat(GridSize.Star(), cols).ToArray(),
                Enumerable.Repeat(GridSize.Auto, rowsCount).ToArray(),
                tileElements) with
            {
                ColumnSpacing = 8,
                RowSpacing = 6
            })
                .HAlign(HorizontalAlignment.Stretch)
                .Set(grid => WindowBreakpoints.BindResponsive(grid, window, static (g, width) => ApplyAgentSyncMatrixLayout(g, width)));

            var headerTrailing = new List<Element>();
            if (canSyncAll)
            {
                headerTrailing.Add(Button(
                        HStack(6, Icon(FontIcon(FluentIcons.Sync, 12)), Caption(AppStrings.Get(lang, "Skills.Detail.SyncAll"))),
                        props.OnSyncAll!)
                    .SubtleButton()
                    .Padding(10, 4)
                    .IsEnabled(!props.IsMutating)
                    .AutomationId("Skills_SyncAllTargets")
                    .AutomationName($"Sync {props.Skill.Name} to all writable agents"));
            }
            headerTrailing.Add(AurequoTokens.FluentBadge(AppStrings.Format(lang, "Skills.Detail.TargetsCount", installedCount, matrix.Count), BadgeTone.Neutral));

            return Card(VStack(8,
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    BodyStrong(AppStrings.Get(lang, "Skills.Detail.AgentsSync")).VAlign(VerticalAlignment.Center).Grid(0, 0),
                    HStack(8, headerTrailing.ToArray()).VAlign(VerticalAlignment.Center).Grid(0, 1)),
                matrixGrid)
                .HAlign(HorizontalAlignment.Stretch))
                .Padding(isCompact ? 12 : 16, isCompact ? 10 : 12)
                .HAlign(HorizontalAlignment.Stretch)
                .AutomationId("Skills_AgentSyncCard");
        }

        if (props.InstalledTargets.Count > 0)
        {
            return Card(
                    Caption($"Installed in: {string.Join(", ", props.InstalledTargets)}")
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText))
                .Padding(16, 12)
                .HAlign(HorizontalAlignment.Stretch);
        }

        return null;
    }

    private static Element BuildFilesAndInfoContent(
        SkillDetailProps props,
        string? activeDir,
        string[] relFiles,
        string? activeFile,
        (string Content, bool Truncated, bool IsBinary) filePreview,
        Action<string?> onSelectRelFile,
        string? copiedKey,
        Action<string?> onCopied,
        bool isCompact)
    {
        string? lang = props.Language;
        SkillItem skill = props.Skill;
        var metadataRows = new List<(string Label, string Value, bool IsUrl)>
        {
            (AppStrings.Get(lang, "Skills.Detail.SkillId"), skill.Id, false)
        };

        if (!string.IsNullOrWhiteSpace(skill.SourceUrl))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.Source"), skill.SourceUrl, IsHttpUri(skill.SourceUrl)));
        }
        else if (!string.IsNullOrWhiteSpace(skill.SourceRepo))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.Source"), skill.SourceRepo, false));
        }

        if (!string.IsNullOrWhiteSpace(skill.Branch))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.Branch"), skill.Branch, false));
        }
        if (!string.IsNullOrWhiteSpace(skill.PluginName))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.Plugin"), skill.PluginName, false));
        }
        if (!string.IsNullOrWhiteSpace(skill.License))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.License"), skill.License, false));
        }
        if (!string.IsNullOrWhiteSpace(skill.Compatibility))
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.Compatibility"), skill.Compatibility, false));
        }
        if (skill.AllowedTools.Count > 0)
        {
            metadataRows.Add((AppStrings.Get(lang, "Skills.Detail.AllowedTools"), string.Join(", ", skill.AllowedTools), false));
        }
        foreach (var kvp in skill.Metadata.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(kvp.Value))
            {
                metadataRows.Add((kvp.Key, kvp.Value, IsHttpUri(kvp.Value)));
            }
        }

        var infoItems = new List<Element>
        {
            BodyStrong(AppStrings.Get(lang, "Skills.Detail.Frontmatter"))
        };

        foreach (var row in metadataRows)
        {
            Element valueElement = row.IsUrl && Uri.TryCreate(row.Value, UriKind.Absolute, out Uri? uri)
                ? Button(
                        HStack(4,
                            Icon(FontIcon(FluentIcons.OpenWindow, 11)),
                            Caption(row.Value).TextTrimming(TextTrimming.CharacterEllipsis)),
                        () => TryOpenUri(uri))
                    .SubtleButton()
                    .AutomationName($"Open {row.Label}: {row.Value}")
                    .BorderThickness(0)
                    .Padding(4, 2)
                    .ToolTip(row.Value)
                : Caption(row.Value)
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true);

            infoItems.Add((Grid(
                [GridSize.Auto, GridSize.Star()],
                [GridSize.Auto],
                Caption(row.Label)
                    .SemiBold()
                    .Foreground(Theme.SecondaryText)
                    .Width(128)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 0),
                valueElement.VAlign(VerticalAlignment.Center).Grid(0, 1)) with
            {
                ColumnSpacing = 10
            }).HAlign(HorizontalAlignment.Stretch));
        }

        if (skill.InstalledPaths.Count > 0)
        {
            infoItems.Add(Border(Empty()).Height(1).Background(Theme.DividerStroke).Margin(0, 4, 0, 4));
            infoItems.Add(Caption(AppStrings.Get(lang, "Skills.Detail.InstalledLocations")).SemiBold().Foreground(Theme.SecondaryText));
            foreach (var pathEntry in skill.InstalledPaths.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                string copyTag = $"path:{skill.CatalogKey}:{pathEntry.Key}";
                bool isPathCopied = string.Equals(copiedKey, copyTag, StringComparison.OrdinalIgnoreCase);
                string path = pathEntry.Value;

                infoItems.Add((Grid(
                    [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    [GridSize.Auto],
                    Caption(pathEntry.Key)
                        .SemiBold()
                        .Foreground(Theme.SecondaryText)
                        .Width(128)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    Caption(path)
                        .FontFamily("Cascadia Code, Consolas")
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .IsTextSelectionEnabled(true)
                        .ToolTip(path)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1),
                    Button(
                            RenderConditionals.FluentGlyph(isPathCopied ? FluentIcons.CheckMark : FluentIcons.Copy, 11)
                                .HAlign(HorizontalAlignment.Center)
                                .VAlign(VerticalAlignment.Center),
                            () =>
                            {
                                TryCopyToClipboard(path);
                                onCopied(copyTag);
                            })
                        .SubtleButton()
                        .AutomationName($"Copy path for {pathEntry.Key}")
                        .BorderThickness(0)
                        .Padding(0)
                        .Width(24)
                        .Height(24)
                        .ToolTip(AppStrings.Get(lang, "Skills.Detail.CopyPath"))
                        .Grid(0, 2)) with
                {
                    ColumnSpacing = 8
                }).HAlign(HorizontalAlignment.Stretch));
            }
        }

        Element metadataSection = Border(VStack(6, infoItems.ToArray()).HAlign(HorizontalAlignment.Stretch))
            .Padding(12, 10)
            .CornerRadius(6)
            .Background(Theme.LayerFill)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch);

        // Bundled package files explorer
        Element filesSection;
        if (string.IsNullOrWhiteSpace(activeDir))
        {
            filesSection = Border(
                    Caption(AppStrings.Get(lang, "Skills.Detail.NoLocalDir"))
                        .Foreground(Theme.SecondaryText))
                .Padding(12, 10)
                .CornerRadius(6)
                .Background(Theme.LayerFill)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1);
        }
        else
        {
            if (relFiles.Length == 0)
            {
                filesSection = Border(
                        Caption(AppStrings.Get(lang, "Skills.Detail.EmptyDir"))
                            .Foreground(Theme.SecondaryText))
                    .Padding(12, 10)
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1);
            }
            else
            {
                string currentFile = activeFile ?? relFiles[0];

                Element[] fileButtons = relFiles.Select(relPath =>
                {
                    bool isSelectedFile = string.Equals(relPath, currentFile, StringComparison.OrdinalIgnoreCase);
                    return (isSelectedFile
                        ? Button(
                                Caption(relPath).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis),
                                () => onSelectRelFile(relPath))
                            .AccentButton()
                        : Button(
                                Caption(relPath).TextTrimming(TextTrimming.CharacterEllipsis),
                                () => onSelectRelFile(relPath))
                            .SubtleButton()
                            .BorderThickness(0))
                        .Padding(8, 4)
                        .HAlign(HorizontalAlignment.Stretch)
                        .HorizontalContentAlignment(HorizontalAlignment.Left)
                        .ToolTip(relPath)
                        .AutomationName($"Preview bundled file {relPath}");
                }).ToArray();

                (string previewText, bool isTruncated, bool isBinary) = filePreview;
                Element previewArea = Border(
                        VStack(6,
                            HStack(6,
                                Icon(FontIcon(FluentIcons.Document, 12)),
                                Caption(isTruncated ? AppStrings.Format(lang, "Skills.Detail.TruncatedFile", currentFile) : currentFile).SemiBold()),
                            isBinary
                                ? Caption(AppStrings.Get(lang, "Skills.Detail.BinaryFile")).Foreground(Theme.SecondaryText)
                                : TextBlock(previewText)
                                    .FontFamily("Cascadia Code, Consolas")
                                    .FontSize(12)
                                    .TextWrapping(TextWrapping.Wrap)
                                    .IsTextSelectionEnabled(true))
                        .HAlign(HorizontalAlignment.Stretch))
                    .Padding(10, 8)
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .HAlign(HorizontalAlignment.Stretch);

                Element browserBody = isCompact
                    ? VStack(8,
                        VStack(4, fileButtons).HAlign(HorizontalAlignment.Stretch),
                        previewArea)
                    : (Grid(
                        [GridSize.Auto, GridSize.Star()],
                        [GridSize.Auto],
                        Border(VStack(3, fileButtons).HAlign(HorizontalAlignment.Stretch))
                            .Width(210)
                            .Padding(4)
                            .CornerRadius(6)
                            .Background(Theme.LayerFill)
                            .BorderBrush(Theme.CardStroke)
                            .BorderThickness(1)
                            .VAlign(VerticalAlignment.Top)
                            .Grid(0, 0),
                        previewArea.VAlign(VerticalAlignment.Top).Grid(0, 1)) with
                    {
                        ColumnSpacing = 10
                    }).HAlign(HorizontalAlignment.Stretch);

                filesSection = VStack(6,
                    BodyStrong(AppStrings.Format(lang, "Skills.Detail.BundledFiles", relFiles.Length)),
                    browserBody)
                    .HAlign(HorizontalAlignment.Stretch);
            }
        }

        return VStack(12, metadataSection, filesSection)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("Skills_DetailFilesInfo");
    }

    private static string[] EnumerateBundledFiles(string rootDir)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            return Directory.EnumerateFiles(rootDir, "*", options)
                .Select(fullPath => Path.GetRelativePath(rootDir, fullPath).Replace('\\', '/'))
                .Where(rel =>
                    !rel.Equals(".aurequo-skill.json", StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
                .OrderBy(rel => rel.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(rel => rel, StringComparer.OrdinalIgnoreCase)
                .Take(MaxBundledFiles)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static (string Content, bool Truncated, bool IsBinary) ReadBundledFilePreview(string fullPath)
    {
        try
        {
            using var stream = File.OpenRead(fullPath);
            byte[] buffer = new byte[MaxFilePreviewBytes + 1];
            int bytesRead = stream.Read(buffer, 0, buffer.Length);
            bool truncated = bytesRead > MaxFilePreviewBytes;
            int count = truncated ? MaxFilePreviewBytes : bytesRead;

            for (int i = 0; i < count; i++)
            {
                if (buffer[i] == 0)
                {
                    return (string.Empty, false, true);
                }
            }

            string text = Encoding.UTF8.GetString(buffer, 0, count);
            return (text, truncated, false);
        }
        catch (Exception ex)
        {
            return ($"Unable to read file: {ex.Message}", false, false);
        }
    }

    private static Element RenderMarkdownPreview(string markdown, string? copiedKey, Action<string?> onCopied)
    {
        var blocks = new List<Element>();
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int i = 0;
        int codeBlockIndex = 0;

        while (i < lines.Length && blocks.Count < MaxPreviewBlocks)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                i++;
                continue;
            }

            // Fenced code block (``` or ~~~)
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                string fence = trimmed.StartsWith("```", StringComparison.Ordinal) ? "```" : "~~~";
                string lang = trimmed[3..].Trim();
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length && !lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length)
                {
                    i++;
                }

                string codeText = string.Join('\n', codeLines);
                string codeCopyId = $"code:{codeBlockIndex++}";
                bool isCodeCopied = string.Equals(copiedKey, codeCopyId, StringComparison.OrdinalIgnoreCase);

                blocks.Add(Border(
                        VStack(0,
                            Border(
                                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                                    Caption(string.IsNullOrWhiteSpace(lang) ? "code" : lang)
                                        .Foreground(Theme.SecondaryText)
                                        .VAlign(VerticalAlignment.Center)
                                        .Grid(0, 0),
                                    Button(
                                            HStack(4,
                                                Icon(FontIcon(isCodeCopied ? FluentIcons.CheckMark : FluentIcons.Copy, 11)),
                                                Caption(isCodeCopied ? "Copied" : "Copy")),
                                            () =>
                                            {
                                                TryCopyToClipboard(codeText);
                                                onCopied(codeCopyId);
                                            })
                                        .SubtleButton()
                                        .BorderThickness(0)
                                        .Padding(6, 2)
                                        .AutomationName("Copy code block")
                                        .Grid(0, 1)))
                                .Padding(10, 4)
                                .Background(Theme.SubtleFill)
                                .BorderBrush(Theme.DividerStroke)
                                .BorderThickness(0, 0, 0, 1),
                            TextBlock(codeText)
                                .FontFamily("Cascadia Code, Consolas")
                                .FontSize(12)
                                .TextWrapping(TextWrapping.Wrap)
                                .IsTextSelectionEnabled(true)
                                .Margin(12, 8)))
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .HAlign(HorizontalAlignment.Stretch));
                continue;
            }

            // Markdown table (| col | col | followed by | --- | --- |)
            if (i + 1 < lines.Length && trimmed.Contains('|', StringComparison.Ordinal) && IsTableSeparator(lines[i + 1]))
            {
                string[] headerCells = ParseTableRow(trimmed);
                if (headerCells.Length is >= 1 and <= 6)
                {
                    i += 2;
                    var dataRows = new List<string[]>();
                    while (i < lines.Length && lines[i].Trim().Contains('|', StringComparison.Ordinal))
                    {
                        dataRows.Add(ParseTableRow(lines[i].Trim()));
                        i++;
                    }
                    blocks.Add(BuildMarkdownTable(headerCells, dataRows));
                    continue;
                }
            }

            // Horizontal rule
            if (IsHorizontalRule(trimmed))
            {
                blocks.Add(Border(Empty())
                    .Height(1)
                    .Background(Theme.DividerStroke)
                    .Margin(0, 4, 0, 4)
                    .HAlign(HorizontalAlignment.Stretch));
                i++;
                continue;
            }

            // Headings
            if (trimmed.StartsWith("#### ", StringComparison.Ordinal))
            {
                blocks.Add(BodyStrong(StripInlineMarkdown(trimmed[5..].Trim()))
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true)
                    .Margin(0, 4, 0, 0));
                i++;
                continue;
            }
            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                blocks.Add(BodyStrong(StripInlineMarkdown(trimmed[4..].Trim()))
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true)
                    .Margin(0, 4, 0, 0));
                i++;
                continue;
            }
            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                blocks.Add(BodyStrong(StripInlineMarkdown(trimmed[3..].Trim()))
                    .FontSize(16)
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true)
                    .Margin(0, 8, 0, 0));
                i++;
                continue;
            }
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                blocks.Add(Subtitle(StripInlineMarkdown(trimmed[2..].Trim()))
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true)
                    .Margin(0, 4, 0, 0));
                i++;
                continue;
            }

            // Blockquote
            if (trimmed.StartsWith('>'))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    string q = lines[i].TrimStart();
                    q = q.Length > 1 && q[1] == ' ' ? q[2..] : q[1..];
                    quoteLines.Add(q.Trim());
                    i++;
                }

                blocks.Add(Border(BuildFormattedParagraph(string.Join(" ", quoteLines)))
                    .Padding(12, 8)
                    .CornerRadius(0, 4, 4, 0)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.Accent)
                    .BorderThickness(2, 0, 0, 0)
                    .HAlign(HorizontalAlignment.Stretch));
                continue;
            }

            // Bullet or ordered list item
            if (TryParseListItem(trimmed, out string marker, out string itemBody))
            {
                blocks.Add((Grid(
                    [GridSize.Auto, GridSize.Star()],
                    [GridSize.Auto],
                    Body(marker).Foreground(Theme.SecondaryText).Grid(0, 0),
                    BuildFormattedParagraph(itemBody).Grid(0, 1)) with
                {
                    ColumnSpacing = 8
                }).HAlign(HorizontalAlignment.Stretch));
                i++;
                continue;
            }

            // Regular paragraph (coalesce consecutive plain lines)
            var paraLines = new List<string> { trimmed };
            i++;
            while (i < lines.Length)
            {
                string nextTrim = lines[i].Trim();
                if (string.IsNullOrEmpty(nextTrim)
                    || nextTrim.StartsWith('#')
                    || nextTrim.StartsWith('>')
                    || nextTrim.StartsWith("```", StringComparison.Ordinal)
                    || nextTrim.StartsWith("~~~", StringComparison.Ordinal)
                    || IsHorizontalRule(nextTrim)
                    || TryParseListItem(nextTrim, out _, out _)
                    || (i + 1 < lines.Length && nextTrim.Contains('|', StringComparison.Ordinal) && IsTableSeparator(lines[i + 1])))
                {
                    break;
                }
                paraLines.Add(nextTrim);
                i++;
            }

            blocks.Add(BuildFormattedParagraph(string.Join(" ", paraLines)));
        }

        if (i < lines.Length)
        {
            string remaining = string.Join('\n', lines[i..]).Trim();
            if (!string.IsNullOrEmpty(remaining))
            {
                blocks.Add(TextBlock(remaining)
                    .TextWrapping(TextWrapping.Wrap)
                    .IsTextSelectionEnabled(true));
            }
        }

        return VStack(8, blocks.ToArray())
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static Element BuildMarkdownTable(string[] headerCells, List<string[]> dataRows)
    {
        int colCount = headerCells.Length;
        var tableChildren = new List<Element>();

        var headerElements = new Element[colCount];
        for (int c = 0; c < colCount; c++)
        {
            headerElements[c] = Caption(StripInlineMarkdown(headerCells[c]))
                .SemiBold()
                .TextWrapping(TextWrapping.Wrap)
                .Grid(0, c);
        }

        tableChildren.Add(Border(
                (Grid(Enumerable.Repeat(GridSize.Star(), colCount).ToArray(), [GridSize.Auto], headerElements) with
                {
                    ColumnSpacing = 12
                }))
            .Padding(10, 7)
            .Background(Theme.SubtleFill)
            .BorderBrush(Theme.DividerStroke)
            .BorderThickness(0, 0, 0, 1));

        for (int r = 0; r < dataRows.Count; r++)
        {
            string[] row = dataRows[r];
            var cellElements = new Element[colCount];
            for (int c = 0; c < colCount; c++)
            {
                string cellText = c < row.Length ? row[c] : string.Empty;
                cellElements[c] = BuildFormattedParagraph(cellText).Grid(0, c);
            }

            tableChildren.Add(Border(
                    (Grid(Enumerable.Repeat(GridSize.Star(), colCount).ToArray(), [GridSize.Auto], cellElements) with
                    {
                        ColumnSpacing = 12
                    }))
                .Padding(10, 6)
                .BorderBrush(Theme.DividerStroke)
                .BorderThickness(0, 0, 0, r < dataRows.Count - 1 ? 1 : 0));
        }

        return Border(VStack(0, tableChildren.ToArray()).HAlign(HorizontalAlignment.Stretch))
            .CornerRadius(6)
            .Background(Theme.LayerFill)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("Skills_MarkdownTable");
    }

    private static bool IsTableSeparator(string line)
    {
        string trimmed = line.Trim();
        if (!trimmed.Contains('|', StringComparison.Ordinal))
        {
            return false;
        }

        string[] cells = ParseTableRow(trimmed);
        if (cells.Length == 0)
        {
            return false;
        }

        foreach (string cell in cells)
        {
            string c = cell.Trim();
            int dashCount = 0;
            foreach (char ch in c)
            {
                if (ch == '-') dashCount++;
                else if (ch is not (':' or ' ')) return false;
            }
            if (dashCount < 3)
            {
                return false;
            }
        }
        return true;
    }

    private static string[] ParseTableRow(string line)
    {
        string working = line.Trim();
        if (working.StartsWith('|')) working = working[1..];
        if (working.EndsWith('|')) working = working[..^1];
        return working.Split('|').Select(c => c.Trim()).ToArray();
    }

    private static Element BuildFormattedParagraph(string text)
    {
        return TextBlock(string.Empty)
            .TextWrapping(TextWrapping.Wrap)
            .IsTextSelectionEnabled(true)
            .Set(tb => ApplyMarkdownInlines(tb, text));
    }

    private static void ApplyMarkdownInlines(Microsoft.UI.Xaml.Controls.TextBlock tb, string text)
    {
        if (tb.Tag is string prev && string.Equals(prev, text, StringComparison.Ordinal))
        {
            return;
        }

        tb.Tag = text;
        tb.Inlines.Clear();

        var inlines = ParseInlines(text, isBold: false, isItalic: false, allowLinks: true);
        if (inlines.Count == 0)
        {
            tb.Inlines.Add(new Run { Text = text });
            return;
        }

        foreach (var inline in inlines)
        {
            tb.Inlines.Add(inline);
        }
    }

    private static List<Inline> ParseInlines(
        string text,
        bool isBold,
        bool isItalic,
        bool allowLinks,
        FontFamily? monoFont = null)
    {
        var inlines = new List<Inline>();
        int idx = 0;
        var buffer = new StringBuilder();

        Run CreateStyledRun(string content, bool mono = false)
        {
            var run = new Run { Text = content };
            if (isBold) run.FontWeight = FontWeights.SemiBold;
            if (isItalic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
            if (mono)
            {
                monoFont ??= new FontFamily("Cascadia Code, Consolas");
                run.FontFamily = monoFont;
            }
            return run;
        }

        void FlushBuffer()
        {
            if (buffer.Length > 0)
            {
                inlines.Add(CreateStyledRun(buffer.ToString()));
                buffer.Clear();
            }
        }

        while (idx < text.Length)
        {
            if (idx + 1 < text.Length && text[idx] == '*' && text[idx + 1] == '*')
            {
                int close = text.IndexOf("**", idx + 2, StringComparison.Ordinal);
                if (close > idx + 2)
                {
                    FlushBuffer();
                    inlines.AddRange(ParseInlines(
                        text[(idx + 2)..close],
                        isBold: true,
                        isItalic: isItalic,
                        allowLinks: allowLinks,
                        monoFont: monoFont));
                    idx = close + 2;
                    continue;
                }
            }

            if (text[idx] == '*')
            {
                int close = text.IndexOf('*', idx + 1);
                if (close > idx + 1 && text[close - 1] != ' ' && text[idx + 1] != ' ')
                {
                    FlushBuffer();
                    inlines.AddRange(ParseInlines(
                        text[(idx + 1)..close],
                        isBold: isBold,
                        isItalic: true,
                        allowLinks: allowLinks,
                        monoFont: monoFont));
                    idx = close + 1;
                    continue;
                }
            }

            if (text[idx] == '`')
            {
                int close = text.IndexOf('`', idx + 1);
                if (close > idx + 1)
                {
                    FlushBuffer();
                    inlines.Add(CreateStyledRun(text[(idx + 1)..close], mono: true));
                    idx = close + 1;
                    continue;
                }
            }

            if (text[idx] == '[')
            {
                int closeBracket = text.IndexOf("](", idx + 1, StringComparison.Ordinal);
                if (closeBracket > idx + 1)
                {
                    int closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        string label = text[(idx + 1)..closeBracket];
                        string url = text[(closeBracket + 2)..closeParen].Trim();
                        if (!string.IsNullOrWhiteSpace(label) && !url.Contains(' ', StringComparison.Ordinal))
                        {
                            FlushBuffer();
                            if (allowLinks && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && IsHttpScheme(uri))
                            {
                                var link = new Hyperlink();
                                foreach (Inline child in ParseInlines(label, isBold, isItalic, allowLinks: false, monoFont))
                                {
                                    link.Inlines.Add(child);
                                }
                                link.Click += (_, _) => TryOpenUri(uri);
                                inlines.Add(link);
                            }
                            else
                            {
                                var styledLabel = new Run
                                {
                                    Text = label,
                                    FontWeight = FontWeights.SemiBold
                                };
                                if (isItalic) styledLabel.FontStyle = Windows.UI.Text.FontStyle.Italic;
                                inlines.Add(styledLabel);
                            }
                            idx = closeParen + 1;
                            continue;
                        }
                    }
                }
            }

            buffer.Append(text[idx]);
            idx++;
        }

        FlushBuffer();
        if (inlines.Count == 0 && !string.IsNullOrEmpty(text))
        {
            inlines.Add(CreateStyledRun(text));
        }
        return inlines;
    }

    private static string StripInlineMarkdown(string value) =>
        value.Replace("**", string.Empty, StringComparison.Ordinal)
             .Replace("`", string.Empty, StringComparison.Ordinal);

    private static bool IsHorizontalRule(string trimmed)
    {
        if (trimmed.Length < 3) return false;
        char first = trimmed[0];
        if (first is not ('-' or '*' or '_')) return false;
        int count = 0;
        foreach (char c in trimmed)
        {
            if (c == first) count++;
            else if (!char.IsWhiteSpace(c)) return false;
        }
        return count >= 3;
    }

    private static bool TryParseListItem(string trimmed, out string marker, out string body)
    {
        if (trimmed.Length > 2 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ')
        {
            marker = "•";
            body = trimmed[2..].Trim();
            return true;
        }

        int dot = trimmed.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0 && dot <= 3 && trimmed[..dot].All(char.IsDigit))
        {
            marker = trimmed[..(dot + 1)];
            body = trimmed[(dot + 2)..].Trim();
            return true;
        }

        marker = string.Empty;
        body = string.Empty;
        return false;
    }

    private static string ShortTargetName(SkillTargetInstance target) => target.AgentTarget switch
    {
        SkillAgentTarget.AntigravityGlobal => "Antigravity",
        SkillAgentTarget.OpenAiCodex => "Codex",
        SkillAgentTarget.ClaudeCode => "Claude Code",
        SkillAgentTarget.GitHubCopilot => "Copilot",
        SkillAgentTarget.Cursor => "Grok Build",
        SkillAgentTarget.UniversalAgentsGlobal => "Universal (.agents)",
        _ => target.DisplayName
    };

    private static string SafeAutomationId(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    private static bool IsHttpUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && IsHttpScheme(uri);

    private static bool IsHttpScheme(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
        || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static void TryOpenUri(Uri uri)
    {
        if (!IsHttpScheme(uri)) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static void TryCopyToClipboard(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch
        {
        }
    }

    private static BadgeTone GetTone(SkillUpdateStatus status) => status switch
    {
        SkillUpdateStatus.UpToDate => BadgeTone.Success,
        SkillUpdateStatus.MissingSource => BadgeTone.Critical,
        SkillUpdateStatus.UpdateAvailable or SkillUpdateStatus.ModifiedLocally => BadgeTone.Caution,
        SkillUpdateStatus.BuiltInReadOnly => BadgeTone.Neutral,
        _ => BadgeTone.Accent
    };

    private static string FormatStatus(SkillUpdateStatus status, string? lang) => status switch
    {
        SkillUpdateStatus.UpToDate => AppStrings.Get(lang, "Skills.Status.UpToDate"),
        SkillUpdateStatus.UpdateAvailable => AppStrings.Get(lang, "Skills.Status.UpdateAvailable"),
        SkillUpdateStatus.ModifiedLocally => AppStrings.Get(lang, "Skills.Status.ModifiedLocally"),
        SkillUpdateStatus.MissingSource => AppStrings.Get(lang, "Skills.Status.MissingSource"),
        SkillUpdateStatus.BuiltInReadOnly => AppStrings.Get(lang, "Skills.Status.BuiltIn"),
        SkillUpdateStatus.ProjectCustomProtected => AppStrings.Get(lang, "Skills.Status.CustomLocal"),
        _ => status.ToString()
    };
}

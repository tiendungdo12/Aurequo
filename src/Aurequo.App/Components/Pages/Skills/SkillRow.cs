using Aurequo.App;
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Skills;

/// <summary>Inputs for a native Fluent table Agent Skill master-list row.</summary>
public sealed record SkillRowProps(
    string AutomationId,
    SkillItem Skill,
    bool IsSelected,
    Action OnSelect,
    bool TabularColumns = true,
    Action? OnUpdate = null,
    Action? OnOpenFolder = null,
    Action? OnOpenSkillFile = null,
    Action? OnSyncAll = null,
    Action? OnRemove = null,
    bool CanRemove = false,
    bool IsBusy = false,
    string? Language = null);

/// <summary>
/// Renders a seamless native WinUI 3 Fluent table row matching the sticky table header
/// (<c>Skills | Source | Agents</c>), without repetitive folder icons, featuring mini agent
/// brand icon stacks, hairline row dividers, and right-click context actions.
/// </summary>
public static class SkillRow
{
    public const double SourceColumnWidth = 148;
    public const double AgentsColumnWidth = 132;

    /// <summary>Creates a virtual-list-friendly skill table row with aligned columns and context menu.</summary>
    public static Element Render(SkillRowProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        SkillItem skill = props.Skill;
        string? lang = props.Language;
        SkillUpdateStatus status = GetPrimaryStatus(skill);

        var nameChildren = new List<Element>
        {
            BodyStrong(skill.Name)
                .MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
        };

        string shortDesc = ShortDescription(skill.Description);
        if (!string.IsNullOrWhiteSpace(shortDesc))
        {
            nameChildren.Add(Caption(shortDesc)
                .MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .ToolTip(skill.Description)
                .Foreground(Theme.SecondaryText));
        }

        if (status is SkillUpdateStatus.UpdateAvailable
            or SkillUpdateStatus.MissingSource
            or SkillUpdateStatus.ModifiedLocally
            or SkillUpdateStatus.BuiltInReadOnly)
        {
            nameChildren.Add(AurequoTokens.FluentBadge(FormatStatus(status, lang), GetTone(status))
                .HAlign(HorizontalAlignment.Left)
                .Margin(0, 2, 0, 0));
        }

        Element skillCell = VStack(1, nameChildren.ToArray())
            .VAlign(VerticalAlignment.Center)
            .AutomationId($"{props.AutomationId}_SkillCell");

        string sourceText = FormatSourceLabel(skill, lang);
        Element sourceCell = Caption(sourceText)
            .Foreground(Theme.SecondaryText)
            .MaxLines(1)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .ToolTip(sourceText)
            .VAlign(VerticalAlignment.Center)
            .AutomationId($"{props.AutomationId}_SourceCell");

        string[] installedTargetIds = skill.TargetInstances
            .Where(t => skill.InstalledPaths.ContainsKey(t.TargetId))
            .Select(t => t.TargetId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Element agentsCell = BuildAgentsCell(installedTargetIds, lang)
            .AutomationId($"{props.AutomationId}_AgentsCell");

        Element rowBody = props.TabularColumns
            ? (Grid(
                [GridSize.Star(), GridSize.Px(SourceColumnWidth), GridSize.Px(AgentsColumnWidth)],
                [GridSize.Auto],
                skillCell.Grid(0, 0),
                sourceCell.Grid(0, 1),
                agentsCell.Grid(0, 2)) with
            {
                ColumnSpacing = 12
            }).HAlign(HorizontalAlignment.Stretch)
            : (Grid(
                [GridSize.Star(), GridSize.Auto],
                [GridSize.Auto],
                skillCell.Grid(0, 0),
                HStack(6,
                    AurequoTokens.FluentBadge(sourceText, BadgeTone.Neutral),
                    agentsCell)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 1)) with
            {
                ColumnSpacing = 8
            }).HAlign(HorizontalAlignment.Stretch);

        Element decorated = Grid([GridSize.Star()], [GridSize.Auto],
            rowBody.Margin(10, 0, 0, 0).Grid(0, 0),
            props.IsSelected
                ? Border(Empty())
                    .Width(3)
                    .Height(20)
                    .CornerRadius(2)
                    .Background(Theme.Accent)
                    .HAlign(HorizontalAlignment.Left)
                    .VAlign(VerticalAlignment.Center)
                    .IsHitTestVisible(false)
                    .Grid(0, 0)
                : null);

        Element selectButton = Button(decorated, props.OnSelect)
            .SubtleButton()
            .Padding(6, 9, 12, 9)
            .CornerRadius(0)
            .BorderThickness(0)
            .AutomationId(props.AutomationId)
            .AutomationName(skill.Name)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .SelectOnRightClick(props.OnSelect);

        var contextItems = BuildContextMenuItems(props);
        if (contextItems.Count > 0)
        {
            selectButton = selectButton.WithContextFlyout(MenuItems(contextItems.ToArray()));
        }

        return Border(selectButton)
            .Background(props.IsSelected
                ? Theme.Ref("SubtleFillColorSecondaryBrush")
                : Theme.Ref("SystemControlTransparentBrush"))
            .BorderBrush(Theme.DividerStroke)
            .BorderThickness(0, 0, 0, 1)
            .CornerRadius(0)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId($"{props.AutomationId}_Container");
    }

    public static string FormatSourceLabel(SkillItem skill, string? language)
    {
        if (!string.IsNullOrWhiteSpace(skill.PluginName))
        {
            return skill.PluginName!;
        }

        if (!string.IsNullOrWhiteSpace(skill.SourceRepo)
            && !string.Equals(skill.SourceRepo, "Local Agent", StringComparison.OrdinalIgnoreCase))
        {
            return skill.SourceRepo;
        }

        return skill.IsBuiltIn
            ? AppStrings.Get(language, "Skills.Source.BuiltIn")
            : AppStrings.Get(language, "Skills.Source.Local");
    }

    private static Element BuildAgentsCell(IReadOnlyList<string> targetIds, string? language)
    {
        int totalCount = targetIds.Count;
        if (totalCount == 0)
        {
            return Caption("—")
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center);
        }

        const int maxVisibleIcons = 4;
        var items = new List<Element>();
        int shown = Math.Min(maxVisibleIcons, totalCount);
        for (int i = 0; i < shown; i++)
        {
            string targetId = targetIds[i];
            if (AgentBrandIcon.HasBrandSvg(targetId))
            {
                items.Add(AgentBrandIcon.RenderMini(targetId, 16)
                    .ToolTip(AgentBrandIcon.FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
            else
            {
                items.Add(AurequoTokens.FluentBadge("WS", BadgeTone.Neutral)
                    .ToolTip(AgentBrandIcon.FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
        }

        if (totalCount > maxVisibleIcons)
        {
            items.Add(Caption($"+{totalCount - maxVisibleIcons}")
                .SemiBold()
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center));
        }

        string tooltipNames = string.Join(", ", targetIds.Select(AgentBrandIcon.FormatShortTargetName).Distinct(StringComparer.Ordinal));
        string countLabel = totalCount == 1
            ? AppStrings.Get(language, "Skills.Row.OneTarget")
            : AppStrings.Format(language, "Skills.Row.ManyTargets", totalCount);

        return HStack(5, items.ToArray())
            .VAlign(VerticalAlignment.Center)
            .ToolTip($"{countLabel}: {tooltipNames}");
    }

    private static IReadOnlyList<MenuFlyoutItemBase> BuildContextMenuItems(SkillRowProps props)
    {
        string? lang = props.Language;
        var items = new List<MenuFlyoutItemBase>();
        if (props.OnUpdate is { } onUpdate)
        {
            items.Add(MenuItem(AppStrings.Get(lang, "Common.Update"), onUpdate, FluentIcons.Download) with
            {
                IsEnabled = !props.IsBusy
            });
        }
        if (props.OnOpenFolder is { } onOpenFolder)
        {
            items.Add(MenuItem(AppStrings.Get(lang, "Skills.Context.OpenFolder"), onOpenFolder, FluentIcons.Folder));
        }
        if (props.OnOpenSkillFile is { } onOpenSkillFile)
        {
            items.Add(MenuItem(AppStrings.Get(lang, "Skills.Context.OpenSkillFile"), onOpenSkillFile, FluentIcons.Document));
        }
        if (props.OnSyncAll is { } onSyncAll)
        {
            items.Add(MenuItem(AppStrings.Get(lang, "Skills.Context.SyncAll"), onSyncAll, FluentIcons.Sync) with
            {
                IsEnabled = !props.IsBusy
            });
        }
        if (props.OnRemove is { } onRemove)
        {
            items.Add(MenuItem(AppStrings.Get(lang, "Common.Remove"), onRemove, FluentIcons.Delete) with
            {
                IsEnabled = props.CanRemove && !props.IsBusy
            });
        }
        return items;
    }

    private static SkillUpdateStatus GetPrimaryStatus(SkillItem skill)
    {
        SkillUpdateStatus[] statuses = skill.InstanceStatuses.Values.ToArray();
        if (statuses.Contains(SkillUpdateStatus.MissingSource)) return SkillUpdateStatus.MissingSource;
        if (statuses.Contains(SkillUpdateStatus.UpdateAvailable)) return SkillUpdateStatus.UpdateAvailable;
        if (statuses.Contains(SkillUpdateStatus.ModifiedLocally)) return SkillUpdateStatus.ModifiedLocally;
        if (statuses.Contains(SkillUpdateStatus.BuiltInReadOnly)) return SkillUpdateStatus.BuiltInReadOnly;
        if (statuses.Contains(SkillUpdateStatus.ProjectCustomProtected)) return SkillUpdateStatus.ProjectCustomProtected;
        return SkillUpdateStatus.UpToDate;
    }

    private static BadgeTone GetTone(SkillUpdateStatus status) => status switch
    {
        SkillUpdateStatus.MissingSource => BadgeTone.Critical,
        SkillUpdateStatus.UpdateAvailable or SkillUpdateStatus.ModifiedLocally => BadgeTone.Caution,
        SkillUpdateStatus.BuiltInReadOnly => BadgeTone.Neutral,
        _ => BadgeTone.Success
    };

    private static string FormatStatus(SkillUpdateStatus status, string? language) => status switch
    {
        SkillUpdateStatus.UpdateAvailable => AppStrings.Get(language, "Skills.Status.UpdateAvailable"),
        SkillUpdateStatus.ModifiedLocally => AppStrings.Get(language, "Skills.Status.ModifiedLocally"),
        SkillUpdateStatus.MissingSource   => AppStrings.Get(language, "Skills.Status.MissingSource"),
        SkillUpdateStatus.BuiltInReadOnly => AppStrings.Get(language, "Skills.Status.BuiltIn"),
        _ => status.ToString()
    };

    private static string ShortDescription(string value)
    {
        const int maxLength = 140;
        string normalized = value.Trim();
        return normalized.Length <= maxLength ? normalized : normalized[..(maxLength - 1)].TrimEnd() + "…";
    }
}
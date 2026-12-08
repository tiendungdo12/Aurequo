using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Mcp;

/// <summary>Inputs for a native Fluent table MCP server master-list row.</summary>
public sealed record McpServerRowProps(
    string AutomationId,
    string DisplayName,
    string? Subtitle,
    string Transport,
    McpTransportKind TransportKind,
    IReadOnlyList<string> InstalledTargetIds,
    int DisabledCount,
    bool IsSelected,
    Action OnSelect,
    bool TabularColumns = true,
    Action? OnEdit = null,
    Action? OnTest = null,
    Action? OnCopyEndpoint = null,
    Action? OnRemove = null,
    bool CanModify = true,
    string? UpdateBadgeLabel = null,
    BadgeTone UpdateBadgeTone = BadgeTone.Neutral,
    string? Language = null,
    string? UpdateBadgeToolTip = null);

/// <summary>
/// Renders a seamless native WinUI 3 Fluent table row matching the sticky table header
/// (`Server | Transport | Agents`), featuring leading transport iconography, mini agent
/// brand icon stacks with disabled-state indicators, hairline row dividers, and right-click actions.
/// </summary>
public static class McpServerRow
{
    public const double TransportColumnWidth = 132;
    public const double AgentsColumnWidth = 148;

    /// <summary>Creates a virtual-list-friendly server table row with aligned columns and context menu.</summary>
    public static Element Render(McpServerRowProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        string transportGlyph = props.TransportKind == McpTransportKind.Stdio
            ? FluentIcons.Terminal
            : FluentIcons.Globe;

        Element leadingIcon = Border(FluentGlyph(transportGlyph, 13, Theme.SecondaryText)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center))
            .Size(26, 26)
            .CornerRadius(4)
            .Background(Theme.ControlFillSecondary)
            .VAlign(VerticalAlignment.Center)
            .AccessibilityHidden();

        var nameChildren = new List<Element>
        {
            BodyStrong(props.DisplayName)
                .MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
        };
        if (!string.IsNullOrWhiteSpace(props.Subtitle))
        {
            nameChildren.Add(Caption(props.Subtitle)
                .MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .ToolTip(props.Subtitle)
                .Foreground(Theme.SecondaryText));
        }

        if (!string.IsNullOrWhiteSpace(props.UpdateBadgeLabel))
        {
            Element statusPill = AurequoTokens.FluentBadge(props.UpdateBadgeLabel, props.UpdateBadgeTone)
                .HAlign(HorizontalAlignment.Left)
                .AutomationId($"{props.AutomationId}_CheckBadge");
            if (!string.IsNullOrWhiteSpace(props.UpdateBadgeToolTip))
            {
                statusPill = statusPill.ToolTip(props.UpdateBadgeToolTip);
            }
            nameChildren.Add(statusPill.Margin(0, 2, 0, 0));
        }

        Element serverCell = (Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
            leadingIcon.Grid(0, 0),
            VStack(1, nameChildren.ToArray()).VAlign(VerticalAlignment.Center).Grid(0, 1)) with
        {
            ColumnSpacing = 10
        })
            .VAlign(VerticalAlignment.Center)
            .AutomationId($"{props.AutomationId}_ServerCell");

        Element transportCell = Caption(props.Transport)
            .Foreground(Theme.SecondaryText)
            .MaxLines(1)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .VAlign(VerticalAlignment.Center)
            .AutomationId($"{props.AutomationId}_TransportCell");

        Element agentsCell = BuildAgentsCell(props.InstalledTargetIds, props.DisabledCount, props.Language)
            .AutomationId($"{props.AutomationId}_AgentsCell");

        Element rowBody = props.TabularColumns
            ? (Grid(
                [GridSize.Star(), GridSize.Px(TransportColumnWidth), GridSize.Px(AgentsColumnWidth)],
                [GridSize.Auto],
                serverCell.Grid(0, 0),
                transportCell.Grid(0, 1),
                agentsCell.Grid(0, 2)) with
            {
                ColumnSpacing = 12
            }).HAlign(HorizontalAlignment.Stretch)
            : (Grid(
                [GridSize.Star(), GridSize.Auto],
                [GridSize.Auto],
                serverCell.Grid(0, 0),
                HStack(6,
                    AurequoTokens.FluentBadge(props.Transport, BadgeTone.Neutral),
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
            .AutomationName($"Select {props.DisplayName}")
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .SelectOnRightClick(props.OnSelect);

        var contextItems = BuildContextMenuItems(props);
        if (contextItems.Length > 0)
        {
            selectButton = selectButton.WithContextFlyout(MenuItems(contextItems));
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

    private static Element BuildAgentsCell(
        IReadOnlyList<string> targetIds,
        int disabledCount,
        string? language = null)
    {
        int totalCount = targetIds.Count;
        if (totalCount == 0)
        {
            return Caption(AppStrings.Get(language, "Mcp.Row.NotLinked"))
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center);
        }

        const int maxVisibleIcons = 4;
        var items = new List<Element>();
        int shown = Math.Min(maxVisibleIcons, totalCount);
        for (int i = 0; i < shown; i++)
        {
            string targetId = targetIds[i];
            items.Add(AgentBrandIcon.RenderMini(targetId, 16)
                .ToolTip(AgentBrandIcon.FormatShortTargetName(targetId))
                .VAlign(VerticalAlignment.Center));
        }

        if (totalCount > maxVisibleIcons)
        {
            items.Add(Caption($"+{totalCount - maxVisibleIcons}")
                .SemiBold()
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center));
        }

        if (disabledCount > 0)
        {
            items.Add(AurequoTokens.FluentBadge(AppStrings.Format(language, "Mcp.Row.OffCount", disabledCount), BadgeTone.Caution)
                .ToolTip($"{disabledCount} of {totalCount} agent bindings currently disabled"));
        }

        string bindingLabel = totalCount == 1 ? "1 binding" : $"{totalCount} bindings";
        return HStack(5, items.ToArray())
            .VAlign(VerticalAlignment.Center)
            .ToolTip(disabledCount > 0
                ? $"{bindingLabel} ({disabledCount} disabled)"
                : bindingLabel);
    }

    private static MenuFlyoutItemBase[] BuildContextMenuItems(McpServerRowProps props)
    {
        string? lang = props.Language;
        var list = new List<MenuFlyoutItemBase>();
        if (props.OnEdit is { } onEdit)
        {
            list.Add(MenuItem(AppStrings.Get(lang, "Common.Edit"), onEdit, FluentIcons.Edit) with { IsEnabled = props.CanModify });
        }
        if (props.OnTest is { } onTest)
        {
            list.Add(MenuItem(AppStrings.Get(lang, "Mcp.Row.ContextTest"), onTest, FluentIcons.Play));
        }
        if (props.OnCopyEndpoint is { } onCopy)
        {
            list.Add(MenuItem(AppStrings.Get(lang, "Mcp.Row.ContextCopy"), onCopy, FluentIcons.Copy));
        }
        if (props.OnRemove is { } onRemove)
        {
            list.Add(MenuItem(AppStrings.Get(lang, "Common.Remove"), onRemove, FluentIcons.Delete) with { IsEnabled = props.CanModify });
        }
        return list.ToArray();
    }
}

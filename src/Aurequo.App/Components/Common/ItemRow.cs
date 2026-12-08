using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a compact, accessible selectable list row.</summary>
/// <param name="AutomationId">Stable automation identifier for the selection button.</param>
/// <param name="Icon">Optional leading icon.</param>
/// <param name="Title">The primary item label.</param>
/// <param name="Subtitle">Optional supporting text.</param>
/// <param name="Badges">Optional semantic badges displayed after the item label.</param>
/// <param name="Actions">Optional independent commands displayed beside the selection button.</param>
/// <param name="IsSelected">Whether the row is currently selected.</param>
/// <param name="OnSelect">Called when the selection button is invoked.</param>
/// <param name="SingleLineSubtitle">Trims supporting text to 1 line with ellipsis and full-text tooltip.</param>
public sealed record ItemRowProps(
    string AutomationId,
    Element? Icon,
    string Title,
    string? Subtitle,
    IReadOnlyList<Element> Badges,
    IReadOnlyList<Element> Actions,
    bool IsSelected,
    Action OnSelect,
    bool SingleLineSubtitle = false,
    IReadOnlyList<MenuFlyoutItemBase>? ContextMenuItems = null);

/// <summary>Renders an item row with a distinct selection target and sibling action controls.</summary>
public static class ItemRow
{
    /// <summary>Creates a virtual-list-friendly row whose selection and action controls are separate.</summary>
    public static Element Render(ItemRowProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        var textChildren = new List<Element>
        {
            BodyStrong(props.Title)
                .MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
        };

        if (!string.IsNullOrWhiteSpace(props.Subtitle))
        {
            var subtitleEl = Caption(props.Subtitle)
                .MaxLines(props.SingleLineSubtitle ? 1 : 2)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .TextWrapping(props.SingleLineSubtitle ? TextWrapping.NoWrap : TextWrapping.Wrap)
                .Foreground(Theme.SecondaryText);
            if (props.SingleLineSubtitle)
            {
                subtitleEl = subtitleEl.ToolTip(props.Subtitle);
            }
            textChildren.Add(subtitleEl);
        }

        Element itemText = VStack(4, textChildren.ToArray()).VAlign(VerticalAlignment.Center);

        Element primaryContent = props.Icon is null
            ? itemText
            : (Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                props.Icon.VAlign(VerticalAlignment.Center).Grid(0, 0),
                itemText.Grid(0, 1)) with { ColumnSpacing = 12 })
                .HAlign(HorizontalAlignment.Stretch);

        Element selectionContent = props.Badges.Count == 0
            ? primaryContent
            : (Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                primaryContent.VAlign(VerticalAlignment.Center).Grid(0, 0),
                (FlexRow(props.Badges.ToArray()) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 4,
                    RowGap = 4,
                    AlignItems = FlexAlign.Center
                }).VAlign(VerticalAlignment.Center).Grid(0, 1)) with { ColumnSpacing = 8 });

        selectionContent = Grid([GridSize.Star()], [GridSize.Auto],
            selectionContent.Margin(10, 0, 0, 0).Grid(0, 0),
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

        Element selectButton = Button(selectionContent, props.OnSelect)
            .SubtleButton()
            .Padding(6, 8, 10, 8)
            .CornerRadius(4)
            .BorderThickness(0)
            .AutomationId(props.AutomationId)
            .AutomationName($"Select {props.Title}")
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .SelectOnRightClick(props.OnSelect)
            .Grid(0, 0);

        if (props.ContextMenuItems is { Count: > 0 } contextMenuItems)
        {
            selectButton = selectButton.WithContextFlyout(MenuItems(contextMenuItems.ToArray()));
        }

        var rowChildren = new List<Element> { selectButton };
        if (props.Actions.Count > 0)
        {
            rowChildren.Add((FlexRow(props.Actions.ToArray()) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 4,
                RowGap = 4,
                AlignItems = FlexAlign.Center
            }).VAlign(VerticalAlignment.Center).Grid(0, 1));
        }

        return Border(
            (Grid(props.Actions.Count == 0
                    ? [GridSize.Star()]
                    : [GridSize.Star(), GridSize.Auto],
                [GridSize.Auto],
                rowChildren.ToArray()) with { ColumnSpacing = 8 })
            .HAlign(HorizontalAlignment.Stretch))
        .Background(props.IsSelected
            ? Theme.Ref("SubtleFillColorSecondaryBrush")
            : Theme.LayerFill)
        .BorderBrush(Theme.CardStroke)
        .BorderThickness(1)
        .CornerRadius(4)
        .HAlign(HorizontalAlignment.Stretch)
        .AutomationId($"{props.AutomationId}_Container");
    }
}

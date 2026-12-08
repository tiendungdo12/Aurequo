using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a selected item's detail surface.</summary>
/// <param name="Title">The selected item's title.</param>
/// <param name="Subtitle">Optional supporting text.</param>
/// <param name="Content">The item's detail content.</param>
/// <param name="Actions">Optional commands for the selected item.</param>
/// <param name="AutomationId">Stable automation identifier for the pane.</param>
public sealed record DetailPaneProps(
    string Title,
    string? Subtitle,
    Element Content,
    IReadOnlyList<Element>? Actions = null,
    string AutomationId = "Common_DetailPane");

/// <summary>Renders a theme-aware, rounded Fluent Card detail surface for master-detail pages.</summary>
public static class DetailPane
{
    /// <summary>Creates a detail pane with a consistent Subtitle heading, action bar, divider, and content slot.</summary>
    public static Element Render(DetailPaneProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        var headerChildren = new List<Element>
        {
            Subtitle(props.Title)
                .HeadingLevel(AutomationHeadingLevel.Level2)
                .TextWrapping(TextWrapping.Wrap)
        };

        if (!string.IsNullOrWhiteSpace(props.Subtitle))
        {
            headerChildren.Add(Caption(props.Subtitle)
                .TextWrapping(TextWrapping.Wrap)
                .Foreground(Theme.SecondaryText));
        }

        if (props.Actions is { Count: > 0 })
        {
            headerChildren.Add((FlexRow(props.Actions.ToArray()) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 8,
                RowGap = 8,
                AlignItems = FlexAlign.Center
            }).Margin(0, 4, 0, 0));
        }

        Element divider = Border(Empty())
            .Height(1)
            .Background(Theme.DividerStroke)
            .HAlign(HorizontalAlignment.Stretch);

        Element content = (Grid(
            [GridSize.Star()],
            [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            VStack(8, headerChildren.ToArray()).Grid(0, 0),
            divider.Grid(1, 0),
            props.Content.Grid(2, 0)) with
        {
            RowSpacing = 12
        })
        .HAlign(HorizontalAlignment.Stretch)
        .VAlign(VerticalAlignment.Stretch);

        return Card(content)
            .Padding(16)
            .AutomationId(props.AutomationId)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
    }
}

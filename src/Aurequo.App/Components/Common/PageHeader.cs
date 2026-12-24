using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a shared page title and action row.</summary>
/// <param name="Title">The visible page title.</param>
/// <param name="Subtitle">Optional supporting text beneath the title.</param>
/// <param name="PrimaryAction">Optional primary command, rendered after secondary actions.</param>
/// <param name="SecondaryActions">Optional lower-priority commands.</param>
/// <param name="Language">Optional active UI language for deterministic cache invalidation on live switch.</param>
public sealed record PageHeaderProps(
    string Title,
    string? Subtitle,
    Element? PrimaryAction,
    IReadOnlyList<Element>? SecondaryActions = null,
    string? Language = null);

/// <summary>Renders a shared Fluent page heading with a consistent right-aligned action slot.</summary>
public static class PageHeader
{
    /// <summary>Creates a responsive, left-aligned page heading.</summary>
    public static Element Render(PageHeaderProps props)
    {
        ArgumentNullException.ThrowIfNull(props);
        return Component<PageHeaderView, PageHeaderProps>(props);
    }

    private sealed class PageHeaderView : Component<PageHeaderProps>
    {
        public override Element Render()
        {
            var props = Props;
            var window = UseWindow();
            bool isWide = UseExternalStore(
                WindowBreakpoints.GetSubscribe(window),
                () => WindowBreakpoints.Matches(window, 640));

            Element titleText = Title(props.Title)
                .HeadingLevel(AutomationHeadingLevel.Level1)
                .TextWrapping(TextWrapping.Wrap);

            Element titleBlock = props.Subtitle is null
                ? titleText
                : VStack(4,
                    titleText,
                    Caption(props.Subtitle)
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText));

            var actions = new List<Element>();
            if (props.SecondaryActions is { Count: > 0 })
            {
                actions.AddRange(props.SecondaryActions);
            }
            if (props.PrimaryAction is not null)
            {
                actions.Add(props.PrimaryAction);
            }

            if (actions.Count == 0)
            {
                return titleBlock
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId("Common_PageHeader");
            }

            Element actionRow = HStack(8, actions.ToArray())
                .VAlign(VerticalAlignment.Center)
                .WithKey($"pageheader-actions:{props.Language ?? "default"}");

            if (isWide)
            {
                return (Grid(
                        [GridSize.Star(), GridSize.Auto],
                        [GridSize.Auto],
                        titleBlock.VAlign(VerticalAlignment.Center).Grid(0, 0),
                        actionRow.HAlign(HorizontalAlignment.Right).Grid(0, 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId("Common_PageHeader");
            }

            return VStack(12,
                    titleBlock,
                    (FlexRow(actions.ToArray()) with
                    {
                        Wrap = FlexWrap.Wrap,
                        ColumnGap = 8,
                        RowGap = 8,
                        AlignItems = FlexAlign.Center
                    }))
                .HAlign(HorizontalAlignment.Stretch)
                .AutomationId("Common_PageHeader");
        }
    }
}

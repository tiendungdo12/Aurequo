using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a virtualized list and responsive selected-item detail layout.</summary>
/// <typeparam name="T">The reference type represented by each list row.</typeparam>
public sealed record ListDetailLayoutProps<T>(
    IReadOnlyList<T> Items,
    Func<T, string> Key,
    Func<T, Element> Row,
    T? Selected,
    Func<T, Element> Detail,
    Element Empty,
    string ListAutomationId = "Common_ListDetail_Items",
    string DetailAutomationId = "Common_ListDetail_Detail",
    string AutomationId = "Common_ListDetailLayout",
    int StackedListGrow = 2,
    int StackedDetailGrow = 3,
    Element? ListHeader = null,
    double? WideListStarWeight = null,
    double? WideDetailStarWeight = null,
    bool UnifiedTableCard = false,
    bool FitTableToContent = false) where T : class;

/// <summary>
/// Renders a virtualized list (fixed structural column ~420px on wide screens / ~376px at medium,
/// or unified Fluent table card with weighted split) beside a detail pane, stacking cleanly across
/// breakpoint transitions.
/// </summary>
/// <typeparam name="T">The reference type represented by each list row.</typeparam>
public sealed class ListDetailLayout<T> : Component<ListDetailLayoutProps<T>> where T : class
{
    /// <inheritdoc />
    public override Element Render()
    {
        bool isWide = UseBreakpoint(AurequoTokens.ListDetailBreakpointWidth);
        bool isExtraWide = UseBreakpoint(1320);
        var props = Props;

        Element itemListCore;
        if (props.Items.Count == 0)
        {
            itemListCore = props.Empty
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Top);
        }
        else
        {
            double rowSpacing = props.UnifiedTableCard ? 0 : 4;
            Element itemListView;
            if (props.Items.Count <= 250)
            {
                var rowElements = new Element[props.Items.Count];
                for (int i = 0; i < props.Items.Count; i++)
                {
                    T item = props.Items[i];
                    Element rowEl = props.Row(item);
                    Element wrapped = props.UnifiedTableCard ? rowEl : rowEl.Margin(0, 0, 8, 0);
                    rowElements[i] = wrapped.WithKey(props.Key(item));
                }

                itemListView = ScrollViewer(VStack(rowSpacing, rowElements).HAlign(HorizontalAlignment.Stretch))
                    .Set(sv =>
                    {
                        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                        sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                        sv.HorizontalScrollMode = ScrollMode.Disabled;
                    })
                    .AutomationId(props.ListAutomationId)
                    .AutomationName("Items");
            }
            else
            {
                itemListView = VirtualList(
                    itemCount: props.Items.Count,
                    renderItem: index =>
                    {
                        Element rowEl = props.Row(props.Items[index]);
                        return props.UnifiedTableCard ? rowEl : rowEl.Margin(0, 0, 8, 0);
                    },
                    getItemKey: index => props.Key(props.Items[index]),
                    itemHeight: props.UnifiedTableCard ? 54 : 74,
                    spacing: rowSpacing)
                    .AutomationId(props.ListAutomationId)
                    .AutomationName("Items");
            }

            if (props.UnifiedTableCard)
            {
                itemListCore = Border(
                    props.ListHeader is null
                        ? itemListView
                        : Grid(
                            [GridSize.Star()],
                            [GridSize.Auto, GridSize.Auto, GridSize.Star()],
                            props.ListHeader.Grid(0, 0),
                            Border().Height(1).Background(Theme.DividerStroke).HAlign(HorizontalAlignment.Stretch).Grid(1, 0),
                            itemListView.Grid(2, 0)))
                    .Background(Theme.CardBackground)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)
                    .CornerRadius(8)
                    .Margin(0, 0, 8, 0)
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(props.FitTableToContent ? VerticalAlignment.Top : VerticalAlignment.Stretch);
            }
            else
            {
                itemListCore = props.ListHeader is null
                    ? itemListView
                    : (Grid(
                        [GridSize.Star()],
                        [GridSize.Auto, GridSize.Star()],
                        props.ListHeader.Margin(0, 0, 8, 0).Grid(0, 0),
                        itemListView.Grid(1, 0)) with
                    {
                        RowSpacing = 6
                    });
            }
        }

        Element detailCore = props.Selected is { } selected
            ? Border(props.Detail(selected))
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
                .AutomationId(props.DetailAutomationId)
            : Card(VStack(8,
                    Subtitle("Select an item")
                        .HeadingLevel(AutomationHeadingLevel.Level2),
                    Caption("Choose an item from the list to view its details.")
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText)))
                .AutomationId(props.DetailAutomationId)
                .AutomationName("No item selected")
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

        GridSize[] wideColumns = props.WideListStarWeight is { } lw && props.WideDetailStarWeight is { } dw
            ? [GridSize.Star(lw), GridSize.Star(dw)]
            : [GridSize.Px(isExtraWide ? AurequoTokens.ListPaneWidth : AurequoTokens.MediumListPaneWidth), GridSize.Star()];

        Element layoutGrid = isWide
            ? (Grid(
                wideColumns,
                [GridSize.Star()],
                itemListCore.Grid(0, 0),
                detailCore.Grid(0, 1)) with
            {
                ColumnSpacing = 16
            })
            : (Grid(
                [GridSize.Star()],
                [GridSize.Star(props.StackedListGrow), GridSize.Star(props.StackedDetailGrow)],
                itemListCore.Grid(0, 0),
                detailCore.Grid(1, 0)) with
            {
                RowSpacing = 12
            });

        return layoutGrid
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .AutomationId(props.AutomationId);
    }
}

using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a shared search and filter row.</summary>
/// <param name="Query">The current search query.</param>
/// <param name="OnQuery">Called when the query changes or is submitted.</param>
/// <param name="Placeholder">Short hint shown in the search control.</param>
/// <param name="Filters">Filter controls rendered beside search.</param>
/// <param name="Summary">Optional summary of the current result set.</param>
/// <param name="SearchControl">Optional preconfigured search control for suggestion or focus behavior.</param>
public sealed record FilterBarProps(
    string Query,
    Action<string> OnQuery,
    string Placeholder,
    IReadOnlyList<Element> Filters,
    string? Summary,
    Element? SearchControl = null,
    double? SearchStarWeight = null,
    double? FiltersStarWeight = null,
    double? SearchFixedWidth = null,
    string? Language = null);

/// <summary>
/// Renders a shared Fluent search field and deterministic breakpoint-based filter controls
/// inside a single persistent Grid so resizing across the 760px breakpoint never detaches
/// the search control or overlaps the list below.
/// </summary>
public static class FilterBar
{
    /// <summary>Creates a filter row with a labelled search control and responsive filters.</summary>
    public static Element Render(FilterBarProps props)
    {
        ArgumentNullException.ThrowIfNull(props);
        return Component<FilterBarView, FilterBarProps>(props);
    }

    private sealed class FilterBarView : Component<FilterBarProps>
    {
        public override Element Render()
        {
            var props = Props;
            bool isWide = UseBreakpoint(760);
            bool alignWithListPane = UseBreakpoint(1320);

            Element search = (props.SearchControl ?? (AutoSuggestBox(
                    text: props.Query,
                    onTextChanged: props.OnQuery,
                    onQuerySubmitted: props.OnQuery) with
                {
                    Header = AppStrings.Get(props.Language, "Shell.Command.Search"),
                    PlaceholderText = props.Placeholder,
                    QueryIcon = FontIcon(FluentIcons.Search)
                })
                .AutomationId("Common_FilterBar_Query")
                .AutomationName(AppStrings.Get(props.Language, "Shell.Command.Search")))
                .HAlign(HorizontalAlignment.Stretch);

            bool hasSummary = !string.IsNullOrWhiteSpace(props.Summary);

            if (isWide && alignWithListPane && (props.SearchFixedWidth is not null || (props.SearchStarWeight is not null && props.FiltersStarWeight is not null)))
            {
                GridSize[] outerCols = props.SearchStarWeight is { } sw && props.FiltersStarWeight is { } fw
                    ? [GridSize.Star(sw), GridSize.Star(fw)]
                    : [GridSize.Px(props.SearchFixedWidth!.Value), GridSize.Star()];

                var filterCols = new List<GridSize>();
                var filterCells = new List<Element>();
                for (int i = 0; i < props.Filters.Count; i++)
                {
                    filterCols.Add(GridSize.Auto);
                    filterCells.Add(props.Filters[i].VAlign(VerticalAlignment.Bottom).Grid(0, i));
                }

                if (hasSummary)
                {
                    filterCols.Add(GridSize.Star());
                    filterCells.Add(Caption(props.Summary!)
                        .Foreground(Theme.SecondaryText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Bottom)
                        .Margin(4, 0, 0, 8)
                        .Grid(0, props.Filters.Count));
                }

                Element filtersCluster = filterCells.Count > 0
                    ? (Grid(filterCols.ToArray(), [GridSize.Auto], filterCells.ToArray()) with
                    {
                        ColumnSpacing = 12
                    }).HAlign(HorizontalAlignment.Stretch).VAlign(VerticalAlignment.Bottom)
                    : Empty();

                return (Grid(
                        outerCols,
                        [GridSize.Auto],
                        search.Margin(0, 0, 8, 0).VAlign(VerticalAlignment.Bottom).Grid(0, 0),
                        filtersCluster.Grid(0, 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .Landmark(AutomationLandmarkType.Search)
                    .AutomationId("Common_FilterBar");
            }

            if (isWide && alignWithListPane)
            {
                var columns = new List<GridSize> { GridSize.Star() };
                var cells = new List<Element> { search.MinWidth(AurequoTokens.ListPaneWidth).VAlign(VerticalAlignment.Bottom).Grid(0, 0) };

                for (int i = 0; i < props.Filters.Count; i++)
                {
                    columns.Add(GridSize.Auto);
                    cells.Add(props.Filters[i].VAlign(VerticalAlignment.Bottom).Grid(0, i + 1));
                }

                if (hasSummary)
                {
                    columns.Add(GridSize.Auto);
                    cells.Add(Caption(props.Summary!)
                        .Foreground(Theme.SecondaryText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Bottom)
                        .Margin(4, 0, 0, 8)
                        .Grid(0, props.Filters.Count + 1));
                }

                return (Grid(columns.ToArray(), [GridSize.Auto], cells.ToArray()) with
                    {
                        ColumnSpacing = 16
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .Landmark(AutomationLandmarkType.Search)
                    .AutomationId("Common_FilterBar");
            }

            if (isWide)
            {
                var columns = new List<GridSize> { GridSize.Star() };
                var cells = new List<Element> { search.MinWidth(180).VAlign(VerticalAlignment.Bottom).Grid(0, 0) };

                for (int i = 0; i < props.Filters.Count; i++)
                {
                    columns.Add(GridSize.Auto);
                    cells.Add(props.Filters[i].MinWidth(132).VAlign(VerticalAlignment.Bottom).Grid(0, i + 1));
                }

                if (hasSummary)
                {
                    columns.Add(GridSize.Auto);
                    cells.Add(Caption(props.Summary!)
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Bottom)
                        .Margin(4, 0, 0, 8)
                        .Grid(0, props.Filters.Count + 1));
                }

                return (Grid(columns.ToArray(), [GridSize.Auto], cells.ToArray()) with
                    {
                        ColumnSpacing = 12
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .Landmark(AutomationLandmarkType.Search)
                    .AutomationId("Common_FilterBar");
            }

            // Narrow viewport (< 760px): same persistent Grid root with deterministic stacked rows
            var rowDefs = new List<GridSize> { GridSize.Auto };
            var stackedCells = new List<Element> { search.Grid(0, 0) };

            if (props.Filters.Count > 0)
            {
                int filterRow = rowDefs.Count;
                rowDefs.Add(GridSize.Auto);
                var filterCols = Enumerable.Repeat(GridSize.Star(), props.Filters.Count).ToArray();
                var filterCells = new Element[props.Filters.Count];
                for (int i = 0; i < props.Filters.Count; i++)
                {
                    filterCells[i] = props.Filters[i]
                        .MinWidth(0)
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Bottom)
                        .Grid(0, i);
                }

                stackedCells.Add((Grid(filterCols, [GridSize.Auto], filterCells) with
                {
                    ColumnSpacing = 8
                }).HAlign(HorizontalAlignment.Stretch).Grid(filterRow, 0));
            }

            if (hasSummary)
            {
                int summaryRow = rowDefs.Count;
                rowDefs.Add(GridSize.Auto);
                stackedCells.Add(Caption(props.Summary!)
                    .Foreground(Theme.SecondaryText)
                    .Grid(summaryRow, 0));
            }

            return (Grid([GridSize.Star()], rowDefs.ToArray(), stackedCells.ToArray()) with
                {
                    RowSpacing = 8
                })
                .HAlign(HorizontalAlignment.Stretch)
                .Landmark(AutomationLandmarkType.Search)
                .AutomationId("Common_FilterBar");
        }
    }
}

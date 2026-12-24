using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using static Microsoft.UI.Reactor.Factories;
using WinColumnDefinition = Microsoft.UI.Xaml.Controls.ColumnDefinition;
using WinGrid = Microsoft.UI.Xaml.Controls.Grid;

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
/// inside a single persistent Grid so resizing across the 760px / 1320px breakpoints never detaches
/// the search control, filter ComboBoxes, or overlaps the list below.
/// </summary>
public static class FilterBar
{
    private readonly record struct WideLayoutConfig(
        double? SearchStarWeight,
        double? FiltersStarWeight,
        double? SearchFixedWidth,
        int FilterCount,
        bool HasSummary);

    private sealed class WideLayoutState
    {
        public bool NeedsReconcile;
        public bool? LastAlign;
        public bool? LastAlignWithSplit;
        public double? LastSearchStarWeight;
        public double? LastFiltersStarWeight;
        public double? LastSearchFixedWidth;
        public int LastFilterCount = -1;
        public bool LastHasSummary;
    }

    private sealed class FilterMinWidthState
    {
        public bool Captured;
        public bool AppliedCompactMinWidth;
        public double OriginalMinWidth;
    }

    private static readonly DependencyProperty WideLayoutStateProperty = DependencyProperty.RegisterAttached(
        "WideLayoutState",
        typeof(WideLayoutState),
        typeof(FilterBar),
        new PropertyMetadata(null));

    private static readonly DependencyProperty FilterMinWidthStateProperty = DependencyProperty.RegisterAttached(
        "FilterMinWidthState",
        typeof(FilterMinWidthState),
        typeof(FilterBar),
        new PropertyMetadata(null));

    private static WideLayoutState GetOrCreateWideLayoutState(WinGrid grid)
    {
        if (grid.GetValue(WideLayoutStateProperty) is WideLayoutState existing)
        {
            return existing;
        }

        var created = new WideLayoutState();
        grid.SetValue(WideLayoutStateProperty, created);
        return created;
    }

    private static FilterMinWidthState GetOrCreateFilterMinWidthState(FrameworkElement element)
    {
        if (element.GetValue(FilterMinWidthStateProperty) is FilterMinWidthState existing)
        {
            return existing;
        }

        var created = new FilterMinWidthState();
        element.SetValue(FilterMinWidthStateProperty, created);
        return created;
    }

    /// <summary>Creates a filter row with a labelled search control and responsive filters.</summary>
    public static Element Render(FilterBarProps props)
    {
        ArgumentNullException.ThrowIfNull(props);
        return Component<FilterBarView, FilterBarProps>(props);
    }

    private static void ApplyWideLayout(WinGrid outerGrid, double width, WideLayoutConfig config)
    {
        bool align = width >= 1320;
        bool alignWithSplit = align && (config.SearchFixedWidth is not null
            || (config.SearchStarWeight is not null && config.FiltersStarWeight is not null));

        WideLayoutState state = GetOrCreateWideLayoutState(outerGrid);
        if (!state.NeedsReconcile
            && state.LastAlign == align
            && state.LastAlignWithSplit == alignWithSplit
            && state.LastSearchStarWeight == config.SearchStarWeight
            && state.LastFiltersStarWeight == config.FiltersStarWeight
            && state.LastSearchFixedWidth == config.SearchFixedWidth
            && state.LastFilterCount == config.FilterCount
            && state.LastHasSummary == config.HasSummary)
        {
            return;
        }

        state.NeedsReconcile = false;
        state.LastAlign = align;
        state.LastAlignWithSplit = alignWithSplit;
        state.LastSearchStarWeight = config.SearchStarWeight;
        state.LastFiltersStarWeight = config.FiltersStarWeight;
        state.LastSearchFixedWidth = config.SearchFixedWidth;
        state.LastFilterCount = config.FilterCount;
        state.LastHasSummary = config.HasSummary;

        GridLength col0 = alignWithSplit
            ? (config.SearchStarWeight is { } sw && config.FiltersStarWeight is not null
                ? new GridLength(sw, GridUnitType.Star)
                : new GridLength(config.SearchFixedWidth!.Value, GridUnitType.Pixel))
            : new GridLength(1, GridUnitType.Star);
        GridLength col1 = alignWithSplit
            ? (config.SearchStarWeight is not null && config.FiltersStarWeight is { } fw
                ? new GridLength(fw, GridUnitType.Star)
                : new GridLength(1, GridUnitType.Star))
            : GridLength.Auto;

        if (outerGrid.ColumnDefinitions.Count >= 2)
        {
            if (!GridLengthEquals(outerGrid.ColumnDefinitions[0].Width, col0))
            {
                outerGrid.ColumnDefinitions[0].Width = col0;
            }

            if (!GridLengthEquals(outerGrid.ColumnDefinitions[1].Width, col1))
            {
                outerGrid.ColumnDefinitions[1].Width = col1;
            }
        }

        double targetSpacing = align ? 16 : 12;
        if (Math.Abs(outerGrid.ColumnSpacing - targetSpacing) > 0.001)
        {
            outerGrid.ColumnSpacing = targetSpacing;
        }

        if (outerGrid.Children.Count > 0 && outerGrid.Children[0] is FrameworkElement searchEl)
        {
            Thickness targetMargin = alignWithSplit ? new Thickness(0, 0, 8, 0) : new Thickness(0);
            if (searchEl.Margin != targetMargin)
            {
                searchEl.Margin = targetMargin;
            }

            double targetSearchMinWidth = alignWithSplit ? 0 : (align ? AurequoTokens.ListPaneWidth : 180);
            if (Math.Abs(searchEl.MinWidth - targetSearchMinWidth) > 0.001)
            {
                searchEl.MinWidth = targetSearchMinWidth;
            }
        }

        if (outerGrid.Children.Count > 1 && outerGrid.Children[1] is WinGrid filtersRow)
        {
            HorizontalAlignment targetFiltersHAlign = alignWithSplit ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            if (filtersRow.HorizontalAlignment != targetFiltersHAlign)
            {
                filtersRow.HorizontalAlignment = targetFiltersHAlign;
            }

            int filterCount = Math.Min(config.FilterCount, filtersRow.Children.Count);
            for (int i = 0; i < filterCount; i++)
            {
                if (filtersRow.Children[i] is FrameworkElement filterEl)
                {
                    FilterMinWidthState minState = GetOrCreateFilterMinWidthState(filterEl);
                    if (!minState.Captured)
                    {
                        minState.OriginalMinWidth = filterEl.MinWidth;
                        minState.Captured = true;
                    }
                    else if (!minState.AppliedCompactMinWidth)
                    {
                        minState.OriginalMinWidth = filterEl.MinWidth;
                    }
                    else if (Math.Abs(filterEl.MinWidth - 132) > 0.001)
                    {
                        minState.OriginalMinWidth = filterEl.MinWidth;
                    }

                    if (!align)
                    {
                        minState.AppliedCompactMinWidth = true;
                        if (Math.Abs(filterEl.MinWidth - 132) > 0.001)
                        {
                            filterEl.MinWidth = 132;
                        }
                    }
                    else if (minState.AppliedCompactMinWidth)
                    {
                        minState.AppliedCompactMinWidth = false;
                        double restoreMinWidth = minState.OriginalMinWidth;
                        if (Math.Abs(filterEl.MinWidth - restoreMinWidth) > 0.001)
                        {
                            filterEl.MinWidth = restoreMinWidth;
                        }
                    }
                }
            }

            if (config.HasSummary && filtersRow.ColumnDefinitions.Count > config.FilterCount)
            {
                GridLength summaryColWidth = alignWithSplit ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
                WinColumnDefinition summaryCol = filtersRow.ColumnDefinitions[config.FilterCount];
                if (!GridLengthEquals(summaryCol.Width, summaryColWidth))
                {
                    summaryCol.Width = summaryColWidth;
                }
            }
        }
    }

    private static bool GridLengthEquals(GridLength a, GridLength b) =>
        a.GridUnitType == b.GridUnitType && Math.Abs(a.Value - b.Value) <= 0.001;

    private sealed class FilterBarView : Component<FilterBarProps>
    {
        public override Element Render()
        {
            var props = Props;
            var window = UseWindow();
            bool isWide = UseExternalStore(
                WindowBreakpoints.GetSubscribe(window),
                () => WindowBreakpoints.Matches(window, 760));
            bool alignWithListPane = WindowBreakpoints.Matches(window, 1320);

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

            if (isWide)
            {
                bool alignWithSplit = alignWithListPane && (props.SearchFixedWidth is not null || (props.SearchStarWeight is not null && props.FiltersStarWeight is not null));

                GridSize[] outerCols = alignWithSplit
                    ? (props.SearchStarWeight is { } sw && props.FiltersStarWeight is { } fw
                        ? [GridSize.Star(sw), GridSize.Star(fw)]
                        : [GridSize.Px(props.SearchFixedWidth!.Value), GridSize.Star()])
                    : [GridSize.Star(), GridSize.Auto];

                var filterCols = new List<GridSize>();
                var filterCells = new List<Element>();
                for (int i = 0; i < props.Filters.Count; i++)
                {
                    filterCols.Add(GridSize.Auto);
                    // Preserve caller-configured MinWidth (e.g. 172/184/152) on the mounted control;
                    // ApplyWideLayout captures it and applies 132 below 1320px synchronously.
                    Element filterCell = props.Filters[i].VAlign(VerticalAlignment.Bottom).Grid(0, i);
                    filterCells.Add(filterCell);
                }

                if (hasSummary)
                {
                    filterCols.Add(alignWithSplit ? GridSize.Star() : GridSize.Auto);
                    filterCells.Add(Caption(props.Summary!)
                        .Foreground(Theme.SecondaryText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Bottom)
                        .Margin(4, 0, 0, 8)
                        .Grid(0, props.Filters.Count));
                }

                Element filtersRow = filterCells.Count > 0
                    ? (Grid(filterCols.ToArray(), [GridSize.Auto], filterCells.ToArray()) with
                    {
                        ColumnSpacing = 12
                    })
                        .HAlign(alignWithSplit ? HorizontalAlignment.Stretch : HorizontalAlignment.Left)
                        .VAlign(VerticalAlignment.Bottom)
                    : Empty();

                Element searchCell = alignWithSplit
                    ? search.Margin(0, 0, 8, 0).MinWidth(0).VAlign(VerticalAlignment.Bottom).Grid(0, 0)
                    : search.Margin(0).MinWidth(alignWithListPane ? AurequoTokens.ListPaneWidth : 180).VAlign(VerticalAlignment.Bottom).Grid(0, 0);

                return (Grid(
                        outerCols,
                        [GridSize.Auto],
                        searchCell,
                        filtersRow.Grid(0, 1)) with
                    {
                        ColumnSpacing = alignWithListPane ? 16 : 12
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .Set(grid =>
                    {
                        WideLayoutConfig config = new(props.SearchStarWeight, props.FiltersStarWeight, props.SearchFixedWidth, props.Filters.Count, hasSummary);
                        GetOrCreateWideLayoutState(grid).NeedsReconcile = true;
                        WindowBreakpoints.BindResponsive(grid, window, (g, width) => ApplyWideLayout(g, width, config));
                    })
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
                .Set(static grid =>
                {
                    WindowBreakpoints.UnbindResponsive(grid);
                    grid.ClearValue(WideLayoutStateProperty);
                })
                .Landmark(AutomationLandmarkType.Search)
                .AutomationId("Common_FilterBar");
        }
    }
}

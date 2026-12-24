using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using WinGrid = Microsoft.UI.Xaml.Controls.Grid;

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
    string? UpdateBadgeToolTip = null,
    bool IsSelectMode = false,
    bool IsChecked = false,
    Action<bool>? OnCheckedChanged = null,
    ReactorWindow? Window = null,
    McpInventoryItem? CallbackItem = null);

/// <summary>
/// Renders a seamless native WinUI 3 Fluent table row matching the sticky table header
/// (`Server | Transport | Agents`), featuring leading transport iconography, mini agent
/// brand icon stacks with disabled-state indicators, hairline row dividers, and right-click actions.
/// </summary>
public static class McpServerRow
{
    public const double TransportColumnWidth = 132;
    public const double AgentsColumnWidth = 148;

    /// <summary>Creates a virtual-list-friendly, keyed-memoized server table row with aligned columns and lazy context menu.</summary>
    public static Element Render(McpServerRowProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        var memoKey = (
            props.AutomationId,
            props.CallbackItem,
            props.DisplayName,
            props.Subtitle ?? string.Empty,
            props.Transport,
            props.TransportKind,
            string.Join('|', props.InstalledTargetIds),
            props.DisabledCount,
            props.IsSelected,
            props.Window is null && props.TabularColumns,
            props.CanModify,
            props.UpdateBadgeLabel ?? string.Empty,
            props.UpdateBadgeTone,
            props.Language ?? string.Empty,
            props.UpdateBadgeToolTip ?? string.Empty,
            props.IsSelectMode,
            props.IsChecked,
            props.OnEdit is not null,
            props.OnTest is not null,
            props.OnCopyEndpoint is not null,
            props.OnRemove is not null);

        return Memo(memoKey, () =>
        {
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

            bool initialTabular = props.Window is not null
                ? WindowBreakpoints.Matches(props.Window, 1320)
                : props.TabularColumns;

            Element rowBody = (Grid(
                initialTabular
                    ? [GridSize.Star(), GridSize.Px(TransportColumnWidth), GridSize.Px(AgentsColumnWidth)]
                    : [GridSize.Star(), GridSize.Auto, GridSize.Auto],
                [GridSize.Auto],
                serverCell.Grid(0, 0),
                transportCell.Grid(0, 1),
                agentsCell.Grid(0, 2)) with
            {
                ColumnSpacing = initialTabular ? 12 : 8
            })
            .HAlign(HorizontalAlignment.Stretch)
            .Set(grid =>
            {
                if (props.Window is { } window)
                {
                    WindowBreakpoints.BindResponsive(grid, window, static (g, width) => ApplyTabularColumns(g, width >= 1320));
                }
            });

            return BulkSelectionBar.WrapTableRow(
                rowBody,
                props.AutomationId,
                props.DisplayName,
                props.IsSelected,
                props.IsSelectMode,
                props.IsChecked,
                props.OnSelect,
                props.OnCheckedChanged,
                () => BuildContextMenuItems(props),
                buttonAutomationName: $"Select {props.DisplayName}");
        });
    }

    private static void ApplyTabularColumns(WinGrid grid, bool tabular)
    {
        if (grid.ColumnDefinitions.Count != 3)
        {
            return;
        }

        GridLength transportWidth = tabular ? new GridLength(TransportColumnWidth) : GridLength.Auto;
        GridLength agentsWidth = tabular ? new GridLength(AgentsColumnWidth) : GridLength.Auto;
        double spacing = tabular ? 12 : 8;

        if (!GridLengthEquals(grid.ColumnDefinitions[1].Width, transportWidth))
        {
            grid.ColumnDefinitions[1].Width = transportWidth;
        }

        if (!GridLengthEquals(grid.ColumnDefinitions[2].Width, agentsWidth))
        {
            grid.ColumnDefinitions[2].Width = agentsWidth;
        }

        if (Math.Abs(grid.ColumnSpacing - spacing) > 0.01)
        {
            grid.ColumnSpacing = spacing;
        }
    }

    private static bool GridLengthEquals(GridLength a, GridLength b) =>
        a.GridUnitType == b.GridUnitType && Math.Abs(a.Value - b.Value) < 0.01;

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

    private static IReadOnlyList<LazyContextMenuItem> BuildContextMenuItems(McpServerRowProps props)
    {
        string? lang = props.Language;
        var list = new List<LazyContextMenuItem>();
        if (props.OnEdit is { } onEdit)
        {
            list.Add(new LazyContextMenuItem(AppStrings.Get(lang, "Common.Edit"), onEdit, FluentIcons.Edit, IsEnabled: props.CanModify));
        }
        if (props.OnTest is { } onTest)
        {
            list.Add(new LazyContextMenuItem(AppStrings.Get(lang, "Mcp.Row.ContextTest"), onTest, FluentIcons.Play));
        }
        if (props.OnCopyEndpoint is { } onCopy)
        {
            list.Add(new LazyContextMenuItem(AppStrings.Get(lang, "Mcp.Row.ContextCopy"), onCopy, FluentIcons.Copy));
        }
        if (props.OnRemove is { } onRemove)
        {
            list.Add(new LazyContextMenuItem(AppStrings.Get(lang, "Common.Remove"), onRemove, FluentIcons.Delete, IsEnabled: props.CanModify));
        }
        return list;
    }
}

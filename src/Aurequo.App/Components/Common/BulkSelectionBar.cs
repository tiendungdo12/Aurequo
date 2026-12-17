using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for the shared table-top selection toggle and bulk action bar.</summary>
public sealed record BulkSelectionBarProps(
    string AutomationPrefix,
    int TotalVisibleCount,
    bool IsSelectMode,
    int SelectedCount,
    bool AllSelected,
    bool IsBusy,
    Action OnEnterSelectMode,
    Action OnCancelSelectMode,
    Action OnToggleSelectAll,
    Action OnBulkInstall,
    Action OnBulkSync,
    Action OnBulkDelete,
    string? Language = null);

/// <summary>
/// Shared pure-Reactor helpers for multi-select table headers, bulk action bars,
/// and selectable master-list rows across MCP Servers and Agent Skills.
/// </summary>
public static class BulkSelectionBar
{
    /// <summary>Renders the subtle <c>Select</c> toggle button used in table headers or compact bars.</summary>
    public static Element RenderSelectButton(
        string automationPrefix,
        int totalVisibleCount,
        bool isBusy,
        Action onEnterSelectMode,
        string? language = null,
        bool compact = false)
    {
        string selectText = AppStrings.Get(language, "Common.Select");
        return Button(
            HStack(compact ? 4 : 6,
                FluentGlyph(FluentIcons.CheckMark, compact ? 11 : 12, Theme.SecondaryText),
                Caption(selectText).SemiBold().Foreground(Theme.SecondaryText)),
            onEnterSelectMode)
            .SubtleButton()
            .BorderThickness(0)
            .CornerRadius(4)
            .Padding(compact ? new Thickness(6, 3, 6, 3) : new Thickness(8, 4, 8, 4))
            .IsEnabled(totalVisibleCount > 0 && !isBusy)
            .AutomationId($"{automationPrefix}_SelectMode")
            .AutomationName(selectText);
    }

    /// <summary>
    /// Renders the bulk action bar when in select mode, or a minimal right-aligned <c>Select</c> strip
    /// when not in tabular column mode.
    /// </summary>
    public static Element Render(BulkSelectionBarProps props)
    {
        ArgumentNullException.ThrowIfNull(props);
        string? lang = props.Language;
        string prefix = props.AutomationPrefix;

        if (!props.IsSelectMode)
        {
            return Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Empty().Grid(0, 0),
                    RenderSelectButton(
                        prefix,
                        props.TotalVisibleCount,
                        props.IsBusy,
                        props.OnEnterSelectMode,
                        lang,
                        compact: false).Grid(0, 1))
                .HAlign(HorizontalAlignment.Stretch))
                .Padding(12, 4)
                .Background(Theme.Ref("CardBackgroundFillColorSecondaryBrush"))
                .HAlign(HorizontalAlignment.Stretch)
                .AutomationId($"{prefix}_SelectionBar");
        }

        bool hasSelection = props.SelectedCount > 0;
        bool canAct = hasSelection && !props.IsBusy;
        string selectAllLabel = props.AllSelected
            ? AppStrings.Get(lang, "Common.UnselectAll")
            : AppStrings.Get(lang, "Common.SelectAll");
        string selectedCountText = AppStrings.Format(lang, "Common.SelectedCount", props.SelectedCount);
        string installLabel = AppStrings.Get(lang, "Common.InstallTo");
        string syncLabel = AppStrings.Get(lang, "Common.Sync");
        string deleteLabel = AppStrings.Get(lang, "Common.Delete");
        string cancelLabel = AppStrings.Get(lang, "Common.Cancel");

        Element selectionSummaryGroup = (FlexRow(
            Button(Caption(selectAllLabel).SemiBold(), props.OnToggleSelectAll)
                .SubtleButton()
                .Padding(8, 4)
                .IsEnabled(props.TotalVisibleCount > 0 && !props.IsBusy)
                .AutomationId($"{prefix}_SelectAll")
                .AutomationName(selectAllLabel),
            AurequoTokens.FluentBadge(selectedCountText, hasSelection ? BadgeTone.Accent : BadgeTone.Neutral)
                .VAlign(VerticalAlignment.Center)
                .AutomationId($"{prefix}_SelectedCount")) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 6,
            RowGap = 4,
            AlignItems = FlexAlign.Center
        })
        .Flex(grow: 1, basis: 150);

        Element deleteContent = canAct
            ? HStack(5,
                FluentGlyph(FluentIcons.Delete, 12, Theme.SystemCritical),
                Caption(deleteLabel).SemiBold().Foreground(Theme.SystemCritical))
            : HStack(5,
                Icon(FontIcon(FluentIcons.Delete, 12)),
                Caption(deleteLabel).SemiBold());

        Element actionsGroup = FlexRow(
            Button(
                HStack(5,
                    Icon(FontIcon(FluentIcons.Add, 12)),
                    Caption(installLabel).SemiBold()),
                props.OnBulkInstall)
                .Padding(8, 4)
                .IsEnabled(canAct)
                .AutomationId($"{prefix}_BulkInstall")
                .AutomationName(installLabel),
            Button(
                HStack(5,
                    Icon(FontIcon(FluentIcons.Sync, 12)),
                    Caption(syncLabel).SemiBold()),
                props.OnBulkSync)
                .Padding(8, 4)
                .IsEnabled(canAct)
                .AutomationId($"{prefix}_BulkSync")
                .AutomationName(syncLabel),
            Button(deleteContent, props.OnBulkDelete)
                .Padding(8, 4)
                .IsEnabled(canAct)
                .AutomationId($"{prefix}_BulkDelete")
                .AutomationName(deleteLabel),
            Button(Caption(cancelLabel).Foreground(Theme.SecondaryText), props.OnCancelSelectMode)
                .SubtleButton()
                .Padding(8, 4)
                .AutomationId($"{prefix}_CancelSelect")
                .AutomationName(cancelLabel)) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 6,
            RowGap = 6,
            AlignItems = FlexAlign.Center
        };

        return Border(
            FlexRow(selectionSummaryGroup, actionsGroup) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 8,
                RowGap = 6,
                AlignItems = FlexAlign.Center
            })
            .Padding(10, 6)
            .Background(Theme.Ref("CardBackgroundFillColorSecondaryBrush"))
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId($"{prefix}_SelectionBar");
    }

    /// <summary>
    /// Wraps a master-list row body with native selection chrome: detail accent indicator (hidden in select mode),
    /// left checkbox column when selecting, row click toggling, conditional right-click context menu, and hairline divider.
    /// </summary>
    public static Element WrapTableRow(
        Element rowBody,
        string automationId,
        string itemDisplayName,
        bool isSelected,
        bool isSelectMode,
        bool isChecked,
        Action onSelect,
        Action<bool>? onCheckedChanged,
        IReadOnlyList<MenuFlyoutItemBase> contextMenuItems,
        string? buttonAutomationName = null)
    {
        ArgumentNullException.ThrowIfNull(rowBody);
        ArgumentNullException.ThrowIfNull(onSelect);

        Element decorated = Grid([GridSize.Star()], [GridSize.Auto],
            rowBody.Margin(10, 0, 0, 0).Grid(0, 0),
            !isSelectMode && isSelected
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

        var rowButton = Button(decorated, () =>
            {
                if (isSelectMode)
                {
                    onCheckedChanged?.Invoke(!isChecked);
                }
                else
                {
                    onSelect();
                }
            })
            .SubtleButton()
            .Padding(isSelectMode ? new Thickness(4, 9, 12, 9) : new Thickness(6, 9, 12, 9))
            .CornerRadius(0)
            .BorderThickness(0)
            .AutomationId(automationId)
            .AutomationName(buttonAutomationName ?? itemDisplayName)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch);

        Element finalRowButton = rowButton;
        if (!isSelectMode)
        {
            var selectableButton = rowButton.SelectOnRightClick(onSelect);
            finalRowButton = contextMenuItems.Count > 0
                ? selectableButton.WithContextFlyout(MenuItems(contextMenuItems as MenuFlyoutItemBase[] ?? [.. contextMenuItems]))
                : selectableButton;
        }

        Element rowContent = isSelectMode
            ? Grid([GridSize.Px(34), GridSize.Star()], [GridSize.Auto],
                CheckBox(isChecked, nextChecked => onCheckedChanged?.Invoke(nextChecked))
                    .MinWidth(0)
                    .Padding(0)
                    .Margin(10, 0, 0, 0)
                    .VAlign(VerticalAlignment.Center)
                    .AutomationId($"{automationId}_Check")
                    .AutomationName(itemDisplayName)
                    .Grid(0, 0),
                finalRowButton.Grid(0, 1))
                .HAlign(HorizontalAlignment.Stretch)
            : finalRowButton;

        bool highlightSelected = isSelectMode ? isChecked : isSelected;

        return Border(rowContent)
            .Background(highlightSelected
                ? Theme.Ref("SubtleFillColorSecondaryBrush")
                : Theme.Ref("SystemControlTransparentBrush"))
            .BorderBrush(Theme.DividerStroke)
            .BorderThickness(0, 0, 0, 1)
            .CornerRadius(0)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId($"{automationId}_Container");
    }
}

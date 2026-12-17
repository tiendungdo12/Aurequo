using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

public enum BulkTargetOperation
{
    InstallTo,
    Sync,
    Delete
}

public sealed record BulkTargetOption(
    string TargetId,
    string DisplayName,
    string? SecondaryText,
    int EligibleItemCount,
    int TotalSelectedCount);

public sealed record BulkTargetActionDialogState(
    BulkTargetOperation Operation,
    int SelectedCount,
    int EligibleItemCount,
    int SkippedReadOnlyCount,
    IReadOnlyList<string> PreviewItemNames,
    IReadOnlyList<BulkTargetOption> TargetOptions,
    int Sequence);

public sealed record BulkTargetActionDialogProps(
    string AutomationPrefix,
    string DomainKey,
    BulkTargetActionDialogState? State,
    bool IsBusy,
    Action<BulkTargetOperation, IReadOnlyList<string>> OnConfirm,
    Action OnClose,
    string? Language = null);

/// <summary>
/// Shared target-picker confirmation dialog for bulk <c>Install to…</c>, <c>Sync</c>, and <c>Delete</c>
/// across both MCP Servers and Agent Skills.
/// </summary>
public sealed class BulkTargetActionDialog : Component<BulkTargetActionDialogProps>
{
    private static readonly IReadOnlySet<string> EmptyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public override Element Render()
    {
        var (selectedTargetIds, setSelectedTargetIds) = UseState(EmptyIds);

        BulkTargetActionDialogState? state = Props.State;
        string syncKey = state is { } st
            ? $"open:{st.Sequence}:{st.Operation}:{st.TargetOptions.Count}"
            : "closed";

        UseEffect(() =>
        {
            if (Props.State is not { } openState)
            {
                return;
            }

            if (openState.Operation == BulkTargetOperation.Delete)
            {
                setSelectedTargetIds(openState.TargetOptions
                    .Select(t => t.TargetId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));
            }
            else
            {
                setSelectedTargetIds(EmptyIds);
            }
        }, syncKey);

        IReadOnlyList<BulkTargetOption> options = state?.TargetOptions ?? [];
        string[] chosenIds = options
            .Where(o => selectedTargetIds.Contains(o.TargetId))
            .Select(o => o.TargetId)
            .ToArray();

        void ToggleTarget(string targetId, bool isChecked)
        {
            var next = new HashSet<string>(selectedTargetIds, StringComparer.OrdinalIgnoreCase);
            if (isChecked)
            {
                next.Add(targetId);
            }
            else
            {
                next.Remove(targetId);
            }
            setSelectedTargetIds(next);
        }

        void SelectAll() => setSelectedTargetIds(options.Select(o => o.TargetId).ToHashSet(StringComparer.OrdinalIgnoreCase));
        void ClearAll() => setSelectedTargetIds(EmptyIds);

        void HandlePrimaryClick(ContentDialogButtonClickEventArgs args)
        {
            if (state is null || state.EligibleItemCount == 0 || chosenIds.Length == 0)
            {
                args.Cancel = true;
                return;
            }

            Props.OnConfirm(state.Operation, chosenIds);
        }

        string? lang = Props.Language;
        string prefix = Props.AutomationPrefix;
        string opKey = state?.Operation switch
        {
            BulkTargetOperation.InstallTo => "Install",
            BulkTargetOperation.Sync => "Sync",
            _ => "Delete"
        };
        string keyPrefix = $"Bulk.{Props.DomainKey}.{opKey}";

        string title = AppStrings.Get(lang, $"{keyPrefix}.Title");
        string description = AppStrings.Format(lang, $"{keyPrefix}.Desc", state?.EligibleItemCount ?? 0);
        string confirmLabel = AppStrings.Get(lang, $"{keyPrefix}.Confirm");

        string previewText = state is { PreviewItemNames.Count: > 0 }
            ? (state.SelectedCount > state.PreviewItemNames.Count
                ? $"{string.Join(", ", state.PreviewItemNames)} (+{state.SelectedCount - state.PreviewItemNames.Count})"
                : string.Join(", ", state.PreviewItemNames))
            : string.Empty;

        Element targetRows = options.Count == 0
            ? Caption(AppStrings.Get(lang, "Bulk.NoWritableTargets"))
                .Foreground(Theme.SecondaryText)
                .TextWrapping(TextWrapping.Wrap)
            : ScrollView(
                VStack(6, options.Select(opt =>
                {
                    string safeTarget = SafeAutomationId(opt.TargetId);
                    Element labelRow = HStack(8,
                        AgentBrandIcon.RenderMini(opt.TargetId, 16).VAlign(VerticalAlignment.Center),
                        VStack(1,
                            BodyStrong(opt.DisplayName),
                            ifNotNull(opt.SecondaryText, sec => Caption(sec).Foreground(Theme.SecondaryText))),
                        AurequoTokens.FluentBadge($"{opt.EligibleItemCount}/{opt.TotalSelectedCount}", BadgeTone.Neutral)
                            .VAlign(VerticalAlignment.Center));

                    return CheckBox(
                        selectedTargetIds.Contains(opt.TargetId),
                        checkedVal => ToggleTarget(opt.TargetId, checkedVal),
                        labelRow)
                        .AutomationId($"{prefix}_BulkTarget_{safeTarget}")
                        .AutomationName(opt.DisplayName)
                        .WithKey($"bulk-target:{opt.TargetId}");
                }).ToArray())
                .HAlign(HorizontalAlignment.Stretch))
                .MaxHeight(280);

        Element body = VStack(10,
            TextBlock(description)
                .TextWrapping(TextWrapping.Wrap)
                .AutomationId($"{prefix}_BulkDialogDesc"),
            ifThen(!string.IsNullOrWhiteSpace(previewText), () =>
                Border(
                    Caption(AppStrings.Format(lang, "Bulk.ItemsSelectedSummary", state!.SelectedCount, previewText))
                        .TextWrapping(TextWrapping.Wrap)
                        .Foreground(Theme.SecondaryText))
                    .Padding(10, 6)
                    .CornerRadius(6)
                    .Background(Theme.LayerFill)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1)),
            ifThen((state?.SkippedReadOnlyCount ?? 0) > 0, () =>
                Caption(AppStrings.Format(lang, "Bulk.ReadOnlySkippedNote", state!.SkippedReadOnlyCount))
                    .Foreground(Theme.SystemCaution)
                    .TextWrapping(TextWrapping.Wrap)),
            ifThen(options.Count > 1, () =>
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Caption(AppStrings.Format(lang, "Bulk.SelectedTargetsCount", chosenIds.Length, options.Count))
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    HStack(4,
                        Button(Caption(AppStrings.Get(lang, "Common.SelectAll")), SelectAll)
                            .SubtleButton()
                            .Padding(8, 2)
                            .AutomationId($"{prefix}_BulkSelectAllTargets")
                            .AutomationName(AppStrings.Get(lang, "Common.SelectAll")),
                        Button(Caption(AppStrings.Get(lang, "Common.Clear")), ClearAll)
                            .SubtleButton()
                            .Padding(8, 2)
                            .AutomationId($"{prefix}_BulkClearTargets")
                            .AutomationName(AppStrings.Get(lang, "Common.Clear")))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1))
                    .HAlign(HorizontalAlignment.Stretch)),
            ifThen(options.Count > 0, () =>
                BodyStrong(AppStrings.Get(lang, "Bulk.SelectTargetsPrompt"))),
            targetRows
        ).HAlign(HorizontalAlignment.Stretch);

        bool canConfirm = state is not null
            && state.EligibleItemCount > 0
            && chosenIds.Length > 0
            && !Props.IsBusy;

        return (ContentDialog(
            title,
            body,
            primaryButtonText: confirmLabel) with
        {
            IsOpen = state is not null,
            CloseButtonText = AppStrings.Get(lang, "Common.Cancel"),
            DefaultButton = state?.Operation == BulkTargetOperation.Delete
                ? ContentDialogButton.None
                : ContentDialogButton.Primary,
            OnClosed = _ => Props.OnClose()
        })
        .IsPrimaryButtonEnabled(canConfirm)
        .ConfigureNativeFooter(
            HandlePrimaryClick,
            primaryButtonAutomationId: $"{prefix}_BulkConfirmButton",
            maxWidth: 560,
            maxHeight: 780)
        .AutomationId($"{prefix}_BulkDialog");
    }

    private static string SafeAutomationId(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
}

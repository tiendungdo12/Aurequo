using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Skills;

/// <summary>Inputs and callbacks for the GitHub/GitLab skill import dialog.</summary>
public sealed record ImportSkillsDialogProps(
    bool IsOpen,
    string Link,
    IReadOnlyList<SkillImportCandidate> Candidates,
    IReadOnlyList<string> SelectedCandidateIds,
    IReadOnlyList<SkillTargetInstance> Targets,
    string? SelectedTargetId,
    bool IsScanning,
    bool IsInstalling,
    string? Error,
    Action<string> OnLinkChanged,
    Action OnScan,
    Action OnCancelScan,
    Action<string, bool> OnToggleCandidate,
    Action<string?, bool> OnToggleGroup,
    Action<string> OnTargetChanged,
    Action OnInstall,
    Action OnClose,
    string? Language = null);

/// <summary>Groups scan results by plugin and exposes native checkbox, target, progress, and error controls.</summary>
public static class ImportSkillsDialog
{
    private sealed record DialogRow(string Key, string GroupName, bool IsGroupHeader, SkillImportCandidate? Candidate);

    /// <summary>Creates the link scan and selected-skill installation dialog.</summary>
    public static Element Render(ImportSkillsDialogProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        string? lang = props.Language;
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        var selectedIds = props.SelectedCandidateIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] groups = props.Candidates
            .Select(candidate => candidate.PluginName ?? L("Skills.Import.OtherSkills"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var rows = new List<DialogRow>();
        foreach (string group in groups)
        {
            string? pluginName = group == L("Skills.Import.OtherSkills") ? null : group;
            SkillImportCandidate[] groupCandidates = props.Candidates
                .Where(candidate => string.Equals(candidate.PluginName, pluginName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            rows.Add(new DialogRow($"group:{group}", group, IsGroupHeader: true, Candidate: null));
            rows.AddRange(groupCandidates.Select(candidate =>
                new DialogRow($"candidate:{candidate.Key}", group, IsGroupHeader: false, candidate)));
        }

        Element linkBox = TextBox(props.Link, props.OnLinkChanged,
                placeholderText: L("Skills.Import.Placeholder"))
            .Header(L("Skills.Import.RepoLink"))
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("ImportSkills_LinkInput")
            .AutomationName(L("Skills.Import.RepoLink"));

        Element scanCommand = props.IsScanning
            ? HStack(8,
                ProgressRing().IsActive(true).Size(18, 18),
                Button(L("Skills.Import.CancelScan"), props.OnCancelScan)
                    .SubtleButton()
                    .AutomationId("ImportSkills_CancelScan"))
            : Button(L("Skills.Import.Scan"), props.OnScan)
                .AccentButton()
                .IsEnabled(!string.IsNullOrWhiteSpace(props.Link) && !props.IsInstalling)
                .AutomationId("ImportSkills_Scan");

        Element scanArea = FlexRow(linkBox.Flex(grow: 1, basis: 0), scanCommand) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 8,
            AlignItems = FlexAlign.End
        };

        Element resultList = rows.Count == 0
            ? Border(Caption(props.IsScanning
                    ? L("Skills.Import.ScanningHint")
                    : L("Skills.Import.EmptyHint"))
                .TextWrapping(TextWrapping.Wrap)
                .Foreground(Theme.SecondaryText))
                .Padding(12)
                .AutomationId("ImportSkills_EmptyResults")
            : VirtualList(
                itemCount: rows.Count,
                renderItem: index => RenderRow(rows[index], props, selectedIds),
                getItemKey: index => rows[index].Key,
                itemHeight: null,
                estimatedItemHeight: 66,
                spacing: 4)
                .AutomationId("ImportSkills_CandidateList")
                .AutomationName(L("Skills.Import.Title"))
                .MaxHeight(420);

        int selectedCount = props.Candidates.Count(candidate =>
            !IsInstalledOnSelectedTarget(candidate, props.SelectedTargetId) && selectedIds.Contains(candidate.Key));
        int installedOnTargetCount = props.Candidates.Count(candidate =>
            IsInstalledOnSelectedTarget(candidate, props.SelectedTargetId));
        int targetIndex = Math.Max(0, props.Targets.ToList().FindIndex(target =>
            string.Equals(target.TargetId, props.SelectedTargetId, StringComparison.OrdinalIgnoreCase)));
        Element[] targetOptions = props.Targets
            .Select(target => AgentBrandIcon.RenderComboOption(target.DisplayName, target.TargetId))
            .ToArray();
        Element targetSelect = ComboBox(targetOptions, targetIndex, index =>
        {
            if (index >= 0 && index < props.Targets.Count)
            {
                props.OnTargetChanged(props.Targets[index].TargetId);
            }
        })
            .Header(L("Skills.Import.InstallTarget"))
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId("ImportSkills_TargetSelect")
            .AutomationName(L("Skills.Import.InstallTarget"));

        string summaryText = installedOnTargetCount > 0
            ? Lf("Skills.Import.SelectedAndInstalledCount", selectedCount, installedOnTargetCount)
            : Lf("Skills.Import.SelectedCount", selectedCount);

        var content = VStack(12,
            scanArea,
            ifNotNull(props.Error, message =>
                (InfoBar(L("Skills.Import.ErrorTitle"), message).Error() with { IsOpen = true })
                    .IsClosable(false)
                    .AutomationId("ImportSkills_Error")),
            ifThen(props.IsInstalling, () =>
                HStack(8,
                    ProgressRing().IsActive(true).Size(16, 16).VAlign(VerticalAlignment.Center),
                    Caption(L("Skills.Import.InstallingHint")).Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center))
                    .AutomationId("ImportSkills_InstallingBar")),
            ifThen(rows.Count > 0, () => resultList),
            ifThen(props.Candidates.Count > 0, () =>
                VStack(8,
                    targetSelect,
                    Caption(summaryText).Foreground(Theme.SecondaryText))));

        bool canInstall = selectedCount > 0 && !props.IsScanning && !props.IsInstalling && props.Targets.Count > 0;

        return (ContentDialog(
            L("Skills.Import.Title"),
            content,
            primaryButtonText: Lf("Skills.Import.InstallSelected", selectedCount)) with
        {
            IsOpen = props.IsOpen,
            CloseButtonText = L("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            OnClosed = _ => props.OnClose()
        })
        .IsPrimaryButtonEnabled(canInstall)
        .ConfigureNativeFooter(
            args =>
            {
                args.Cancel = true;
                if (!canInstall)
                {
                    return;
                }
                props.OnInstall();
            },
            primaryButtonAutomationId: "ImportSkills_Install",
            maxWidth: 660)
        .AutomationId("ImportSkills_Dialog");
    }

    private static Element RenderRow(
        DialogRow row,
        ImportSkillsDialogProps props,
        IReadOnlySet<string> selectedIds)
    {
        if (row.IsGroupHeader)
        {
            string? pluginName = row.GroupName == AppStrings.Get(props.Language, "Skills.Import.OtherSkills") ? null : row.GroupName;
            SkillImportCandidate[] group = props.Candidates
                .Where(candidate => string.Equals(candidate.PluginName, pluginName, StringComparison.OrdinalIgnoreCase)
                    && !IsInstalledOnSelectedTarget(candidate, props.SelectedTargetId))
                .ToArray();
            bool isSelected = group.Length > 0 && group.All(candidate => selectedIds.Contains(candidate.Key));
            return (FlexRow(
                BodyStrong(row.GroupName).Flex(grow: 1, basis: 0),
                CheckBox(isSelected, value => props.OnToggleGroup(pluginName, value), AppStrings.Get(props.Language, "Common.SelectAll"))
                    .IsEnabled(group.Length > 0)
                    .AutomationId($"ImportSkills_SelectAll_{SafeAutomationId(row.GroupName)}")
                    .AutomationName($"Select all skills in {row.GroupName}")) with
            {
                ColumnGap = 8,
                AlignItems = FlexAlign.Center
            })
            .FlexPadding(8, 4, 8, 4)
            .AutomationId($"ImportSkills_Group_{SafeAutomationId(row.GroupName)}");
        }

        SkillImportCandidate candidate = row.Candidate!;
        string key = SafeAutomationId(candidate.Key);
        bool installedOnSelectedTarget = IsInstalledOnSelectedTarget(candidate, props.SelectedTargetId);
        var installedTargets = candidate.EffectiveInstalledTargets;
        var labels = new List<Element>
        {
            BodyStrong(candidate.Entry.SkillId).TextWrapping(TextWrapping.Wrap),
            Caption(candidate.Description).TextWrapping(TextWrapping.Wrap).Foreground(Theme.SecondaryText)
        };
        if (installedTargets.Count > 0)
        {
            var agentChips = new List<Element>
            {
                Caption(AppStrings.Get(props.Language, "Skills.Import.InstalledIn"))
                    .Foreground(Theme.SecondaryText)
                    .VAlign(VerticalAlignment.Center)
            };
            foreach (SkillImportInstalledTarget installedTarget in installedTargets)
            {
                bool matchesSelected = string.Equals(installedTarget.TargetId, props.SelectedTargetId, StringComparison.OrdinalIgnoreCase);
                ThemeRef fg = matchesSelected ? Theme.SystemSuccess : Theme.SecondaryText;
                ThemeRef bg = matchesSelected ? Theme.SystemSuccessBackground : Theme.ControlFillSecondary;
                string chipLabel = installedTarget.IsReadOnly
                    ? $"{installedTarget.DisplayName} ({AppStrings.Get(props.Language, "Common.ReadOnly")})"
                    : installedTarget.DisplayName;

                agentChips.Add(
                    Border(
                        HStack(4,
                            AgentBrandIcon.RenderMini(installedTarget.TargetId, 12).VAlign(VerticalAlignment.Center),
                            Caption(chipLabel).SemiBold().Foreground(fg).VAlign(VerticalAlignment.Center)))
                    .Padding(6, 2)
                    .CornerRadius(4)
                    .Background(bg)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1));
            }

            labels.Add((FlexRow(agentChips.ToArray()) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 6,
                RowGap = 4,
                AlignItems = FlexAlign.Center
            }).AutomationId($"ImportSkills_InstalledAgents_{key}"));
        }
        else if (installedOnSelectedTarget)
        {
            labels.Add(AurequoTokens.FluentBadge(AppStrings.Get(props.Language, "Common.Installed"), BadgeTone.Success));
        }

        return Border(FlexRow(
                CheckBox(selectedIds.Contains(candidate.Key) && !installedOnSelectedTarget, value => props.OnToggleCandidate(candidate.Key, value))
                    .IsEnabled(!installedOnSelectedTarget && !props.IsInstalling)
                    .AutomationId($"ImportSkills_Select_{key}")
                    .AutomationName($"Select {candidate.Entry.SkillId}"),
                VStack(4, labels.ToArray()).Flex(grow: 1, basis: 0)) with
            {
                ColumnGap = 8,
                AlignItems = FlexAlign.Center
            })
            .Padding(8, 8)
            .CornerRadius(4)
            .Background(Theme.LayerFill)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .AutomationId($"ImportSkills_Row_{key}");
    }

    private static bool IsInstalledOnSelectedTarget(SkillImportCandidate candidate, string? targetId) =>
        candidate.EffectiveInstalledTargets.Count > 0
            ? candidate.IsInstalledOnTarget(targetId)
            : candidate.AlreadyInstalled;

    private static string SafeAutomationId(string value) =>
        new(value.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray());

}

using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

internal sealed record QuickSetupDialogProps(
    AppStore Store,
    Action OnClose,
    Func<Task<string?>>? PickFolderAsync = null,
    Func<AppSettings, IReadOnlyList<AgentDetectionStatus>>? DetectAgents = null);

/// <summary>
/// Pure-Reactor 1-step first-run Quick Setup Dialog replacing the old MCP onboarding InfoBar.
/// Lets new users review auto-detected IDEs/agents and optionally add a workspace folder in one screen.
/// Mount conditionally when open so draft state initializes cleanly on each launch.
/// </summary>
internal sealed class QuickSetupDialog : Component<QuickSetupDialogProps>
{
    public override Element Render()
    {
        AppSettings settings = UseExternalStore(Props.Store.Subscribe, () => Props.Store.GetSnapshot().Settings);
        string lang = settings.Language;
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        var handledRef = UseRef(false);
        var initialVisibility = UseMemo(() =>
            new Dictionary<string, AgentVisibilityMode>(
                settings.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>(),
                StringComparer.OrdinalIgnoreCase), []);
        var (draftVisibility, setDraftVisibility) = UseState(initialVisibility);
        var (addedWorkspaces, setAddedWorkspaces) = UseState(Array.Empty<string>());

        var detectFunc = Props.DetectAgents ?? (s => AgentCatalog.DetectAll(s));
        var agentsProbe = UseResource(
            ct => Task.Run(() => detectFunc(settings), ct),
            [settings.Language]);

        IReadOnlyList<AgentDetectionStatus> statuses = agentsProbe is AsyncValue<IReadOnlyList<AgentDetectionStatus>>.Data loaded
            ? loaded.Value
            : [];
        int detectedCount = statuses.Count(s => s.IsDetected);

        AgentVisibilityMode GetDraftMode(string agentKey) =>
            draftVisibility.TryGetValue(agentKey, out var mode) ? mode : AgentVisibilityMode.Auto;

        void SetDraftMode(string agentKey, AgentVisibilityMode mode)
        {
            var next = new Dictionary<string, AgentVisibilityMode>(draftVisibility, StringComparer.OrdinalIgnoreCase);
            if (mode == AgentVisibilityMode.Auto)
            {
                next.Remove(agentKey);
            }
            else
            {
                next[agentKey] = mode;
            }
            setDraftVisibility(next);
        }

        async Task PickWorkspaceAsync()
        {
            string? picked = Props.PickFolderAsync is not null
                ? await Props.PickFolderAsync()
                : (await PickFolderAsync(new FolderPickerOptions
                {
                    Title = L("Setup.AddWorkspace"),
                    SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.ComputerFolder
                }))?.Path;

            if (string.IsNullOrWhiteSpace(picked))
            {
                return;
            }

            string normalized = SkillSafetyGuard.NormalizePath(picked);
            if (addedWorkspaces.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            setAddedWorkspaces([.. addedWorkspaces, normalized]);
        }

        void CompleteSetup(bool applyDraft)
        {
            if (handledRef.Current)
            {
                return;
            }
            handledRef.Current = true;
            Props.Store.UpdateSettings(s =>
            {
                IReadOnlyDictionary<string, AgentVisibilityMode> nextVisibility = applyDraft
                    ? new Dictionary<string, AgentVisibilityMode>(draftVisibility, StringComparer.OrdinalIgnoreCase)
                    : (s.AgentVisibility ?? new Dictionary<string, AgentVisibilityMode>());

                var nextFolders = new List<WorkspaceFolderEntry>(s.WorkspaceFolders ?? []);
                if (applyDraft)
                {
                    foreach (string folderPath in addedWorkspaces)
                    {
                        if (!nextFolders.Any(f => string.Equals(
                            SkillSafetyGuard.NormalizePath(f.Path),
                            folderPath,
                            StringComparison.OrdinalIgnoreCase)))
                        {
                            nextFolders.Add(new WorkspaceFolderEntry { Path = folderPath, IsEnabled = true });
                        }
                    }
                }

                return s with
                {
                    AgentVisibility = nextVisibility,
                    WorkspaceFolders = nextFolders.ToArray(),
                    HasCompletedInitialSetup = true,
                    HasDismissedOnboardingBanner = true
                };
            });

            Props.Store.TriggerRescan();
            Props.OnClose();
        }

        string[] modeLabels =
        [
            L("Settings.Agents.ModeAuto"),
            L("Settings.Agents.ModeAlwaysShow"),
            L("Settings.Agents.ModeHidden")
        ];

        List<Element> agentRows = [];
        foreach (AgentDetectionStatus st in statuses)
        {
            string key = st.Entry.Key;
            AgentVisibilityMode currentMode = GetDraftMode(key);
            int modeIndex = currentMode switch
            {
                AgentVisibilityMode.AlwaysShow => 1,
                AgentVisibilityMode.Hidden => 2,
                _ => 0
            };

            string capLabel = (st.Entry.McpTargetId is not null, st.Entry.SkillTargetId is not null) switch
            {
                (true, true) => L("Settings.Agents.CapMcpSkills"),
                (true, false) => L("Settings.Agents.CapMcpOnly"),
                _ => L("Settings.Agents.CapSkillsOnly")
            };

            Element row = Border(
                Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    AgentBrandIcon.RenderMini(st.Entry.McpTargetId ?? st.Entry.SkillTargetId ?? st.Entry.Key, 18)
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 10, 0)
                        .Grid(0, 0),
                    VStack(1,
                        HStack(6,
                            Caption(st.Entry.DisplayName).SemiBold().Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center),
                            AurequoTokens.FluentBadge(
                                st.IsDetected ? L("Settings.Agents.DetectedBadge") : L("Settings.Agents.NotFoundBadge"),
                                st.IsDetected ? BadgeTone.Success : BadgeTone.Neutral))
                            .VAlign(VerticalAlignment.Center),
                        Caption(capLabel).Foreground(Theme.SecondaryText))
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 8, 0)
                        .Grid(0, 1),
                    ComboBox(modeLabels, modeIndex, idx =>
                        {
                            AgentVisibilityMode nextMode = idx switch
                            {
                                1 => AgentVisibilityMode.AlwaysShow,
                                2 => AgentVisibilityMode.Hidden,
                                _ => AgentVisibilityMode.Auto
                            };
                            SetDraftMode(key, nextMode);
                        })
                        .MinWidth(164)
                        .VAlign(VerticalAlignment.Center)
                        .AutomationName(st.Entry.DisplayName)
                        .AutomationId($"QuickSetup_AgentMode_{key}")
                        .Grid(0, 2)))
                .Padding(10, 8)
                .CornerRadius(6)
                .Background(Theme.CardBackground)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch);

            agentRows.Add(row);
        }

        string subtitle = detectedCount > 0
            ? Lf("Setup.SubtitleDetected", detectedCount)
            : L("Setup.SubtitleEmpty");

        Element body = VStack(14,
            Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                AgentBrandIcon.RenderAppLogo(32)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(0, 0, 12, 0)
                    .Grid(0, 0),
                VStack(2,
                    Subtitle(L("Setup.Title")),
                    Caption(subtitle).Foreground(Theme.SecondaryText).TextWrapping(TextWrapping.Wrap))
                    .VAlign(VerticalAlignment.Center)
                    .Grid(0, 1)),

            VStack(6,
                Caption(L("Setup.AgentsSection")).SemiBold().Foreground(Theme.SecondaryText),
                ScrollViewer(
                    VStack(6, agentRows.ToArray())
                        .Padding(0, 0, 6, 0)
                        .HAlign(HorizontalAlignment.Stretch))
                    .MaxHeight(260)
                    .HAlign(HorizontalAlignment.Stretch)),

            Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    VStack(2,
                        Caption(L("Setup.WorkspaceSection")).SemiBold().Foreground(Theme.PrimaryText),
                        Caption(addedWorkspaces.Length > 0
                            ? Lf("Setup.WorkspaceAdded", addedWorkspaces.Length)
                            : L("Setup.WorkspaceDesc"))
                            .Foreground(Theme.SecondaryText)
                            .TextWrapping(TextWrapping.Wrap))
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 12, 0)
                        .Grid(0, 0),
                    Button(
                            HStack(6, Icon(FontIcon(FluentIcons.Add, 12)), Caption(L("Setup.AddWorkspace")).SemiBold()),
                            () => { _ = PickWorkspaceAsync(); })
                        .VAlign(VerticalAlignment.Center)
                        .AutomationName(L("Setup.AddWorkspace"))
                        .AutomationId("QuickSetup_AddWorkspace")
                        .Grid(0, 1)))
                .Padding(12, 10)
                .CornerRadius(6)
                .Background(Theme.CardBackground)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch))
            .MinWidth(480)
            .MaxWidth(540)
            .HAlign(HorizontalAlignment.Stretch);

        return (ContentDialog(
            L("Setup.Title"),
            body,
            primaryButtonText: L("Setup.Done")) with
        {
            IsOpen = true,
            CloseButtonText = L("Setup.Skip"),
            DefaultButton = ContentDialogButton.Primary,
            OnClosed = _ => CompleteSetup(applyDraft: false)
        })
        .ConfigureNativeFooter(
            _ => CompleteSetup(applyDraft: true),
            primaryButtonAutomationId: "QuickSetup_DoneButton",
            maxWidth: 560,
            maxHeight: 760)
        .AutomationId("QuickSetup_Dialog");
    }
}

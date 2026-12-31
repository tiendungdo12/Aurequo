using System.Globalization;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Pure-Reactor loading and live scan-progress surfaces:
/// 1) Initial full loading view with determinate % progress bar, stage pills, live item count, and 6-row GPU shimmer skeleton.
/// 2) Compact SWR refresh bar displayed above existing cached lists when background revalidation runs &gt;250 ms or checks upstream repos.
/// </summary>
public static class ScanProgressViews
{
    private static readonly (double TitleW, double SubW, double Chip1W, double Chip2W)[] SkeletonRowWidths =
    [
        (168, 250, 62, 104),
        (134, 215, 74, 88),
        (192, 268, 56, 118),
        (148, 204, 68, 92),
        (176, 240, 60, 100),
        (126, 190, 72, 84)
    ];

    /// <summary>
    /// Renders the initial-scan view (determinate progress banner + 6-row Shimmer Skeleton)
    /// used only when no cached or previously scanned inventory is available yet.
    /// </summary>
    public static Element RenderInitialLoadingView(
        bool isSkills,
        ScanProgress? progress,
        string lang,
        string automationPrefix)
    {
        int pct = Math.Clamp(progress?.Percent ?? 8, 0, 100);
        ScanStage stage = progress?.Stage ?? ScanStage.ResolvingTargets;
        string statusText = ResolveHeadlineStatus(isSkills, progress, lang);
        string? foundText = ResolveFoundCountText(isSkills, progress, lang);
        bool animate = AreAnimationsEnabled();

        Element stagePills = BuildStagePills(isSkills, progress, stage, lang);

        Element progressCard = Border(
                VStack(10,
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        HStack(8,
                            ProgressRing().IsActive(true).Size(16, 16).VAlign(VerticalAlignment.Center),
                            BodyStrong(statusText)
                                .TextTrimming(TextTrimming.CharacterEllipsis)
                                .VAlign(VerticalAlignment.Center)
                                .AutomationId($"{automationPrefix}_ProgressStatus"))
                            .Grid(0, 0),
                        BodyStrong($"{pct.ToString(CultureInfo.InvariantCulture)}%")
                            .Foreground(Theme.AccentText)
                            .VAlign(VerticalAlignment.Center)
                            .AutomationId($"{automationPrefix}_ProgressPercent")
                            .Grid(0, 1)),
                    RenderProgressBarTrack(pct, height: 6),
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        stagePills.Grid(0, 0),
                        (!string.IsNullOrEmpty(foundText)
                            ? Caption(foundText)
                                .SemiBold()
                                .Foreground(Theme.SecondaryText)
                                .Margin(10, 0, 0, 0)
                                .VAlign(VerticalAlignment.Center)
                                .AutomationId($"{automationPrefix}_ProgressCount")
                            : Empty())
                            .Grid(0, 1))))
            .Padding(14, 12)
            .CornerRadius(8)
            .Background(Theme.LayerFill)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId($"{automationPrefix}_ProgressCard");

        var skeletonRows = new Element[SkeletonRowWidths.Length];
        for (int i = 0; i < SkeletonRowWidths.Length; i++)
        {
            var (titleW, subW, chip1W, chip2W) = SkeletonRowWidths[i];
            skeletonRows[i] = RenderSkeletonRow(titleW, subW, chip1W, chip2W, rowIndex: i, animate);
        }

        return VStack(12,
                progressCard,
                VStack(6, skeletonRows)
                    .HAlign(HorizontalAlignment.Stretch)
                    .AutomationId($"{automationPrefix}_ShimmerSkeleton"))
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Top)
            .Flex(grow: 1, basis: 0)
            .AutomationId($"{automationPrefix}_InitialLoading");
    }

    /// <summary>
    /// Renders a compact, non-intrusive live progress bar above an already-visible inventory list
    /// during SWR background refreshes or Skills upstream GitHub/GitLab checks.
    /// </summary>
    public static Element RenderCompactRefreshBar(
        bool isSkills,
        ScanProgress? progress,
        string? customBusyText,
        string lang,
        string automationPrefix)
    {
        int pct = Math.Clamp(progress?.Percent ?? 20, 0, 100);
        string statusText = !string.IsNullOrWhiteSpace(customBusyText)
            ? customBusyText
            : ResolveCompactStatus(isSkills, progress, lang);

        return Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    HStack(8,
                        ProgressRing().IsActive(true).Size(14, 14).VAlign(VerticalAlignment.Center),
                        Caption(statusText)
                            .SemiBold()
                            .Foreground(Theme.PrimaryText)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .VAlign(VerticalAlignment.Center))
                        .Grid(0, 0),
                    HStack(8,
                        RenderProgressBarTrack(pct, height: 5).Width(116).VAlign(VerticalAlignment.Center),
                        Caption($"{pct.ToString(CultureInfo.InvariantCulture)}%")
                            .SemiBold()
                            .Foreground(Theme.AccentText)
                            .MinWidth(32)
                            .TextAlignment(TextAlignment.Right)
                            .VAlign(VerticalAlignment.Center))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1)))
            .Padding(12, 8)
            .CornerRadius(6)
            .Background(Theme.LayerFill)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationId($"{automationPrefix}_RefreshProgressBar");
    }

    private static Element RenderProgressBarTrack(int percent, double height)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        Element fill;
        if (clamped <= 0)
        {
            fill = Empty();
        }
        else if (clamped >= 100)
        {
            fill = Border(Empty())
                .Height(height)
                .CornerRadius(height / 2.0)
                .Background(Theme.Accent)
                .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            fill = Grid([GridSize.Star(clamped), GridSize.Star(100 - clamped)], [GridSize.Px(height)],
                Border(Empty())
                    .Height(height)
                    .CornerRadius(height / 2.0)
                    .Background(Theme.Accent)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Grid(0, 0),
                Empty().Grid(0, 1));
        }

        return Border(fill)
            .Height(height)
            .CornerRadius(height / 2.0)
            .Background(Theme.ControlFillSecondary)
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static Element BuildStagePills(bool isSkills, ScanProgress? progress, ScanStage stage, string lang)
    {
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        BadgeTone localTone = stage > ScanStage.ScanningLocal
            ? BadgeTone.Success
            : (stage is ScanStage.ResolvingTargets or ScanStage.ScanningLocal ? BadgeTone.Accent : BadgeTone.Neutral);
        string localLabel = stage == ScanStage.ScanningLocal && progress is { TotalSteps: > 0 }
            ? Lf("ScanProgress.StageLocalCount", progress.CompletedSteps, progress.TotalSteps)
            : L("ScanProgress.StageLocal");

        BadgeTone indexTone = stage == ScanStage.Completed
            ? BadgeTone.Success
            : (stage == ScanStage.Indexing ? BadgeTone.Accent : BadgeTone.Neutral);

        if (!isSkills)
        {
            return FlexRow(
                AurequoTokens.FluentBadge(localLabel, localTone),
                AurequoTokens.FluentBadge(L("ScanProgress.StageIndexing"), indexTone)) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 6,
                RowGap = 4,
                AlignItems = FlexAlign.Center
            };
        }

        BadgeTone upstreamTone = stage > ScanStage.CheckingUpstream
            ? BadgeTone.Success
            : (stage == ScanStage.CheckingUpstream ? BadgeTone.Accent : BadgeTone.Neutral);
        string upstreamLabel = stage == ScanStage.CheckingUpstream && progress is { TotalSteps: > 0 }
            ? Lf("ScanProgress.StageUpstreamCount", progress.CompletedSteps, progress.TotalSteps)
            : L("ScanProgress.StageUpstream");

        return FlexRow(
            AurequoTokens.FluentBadge(localLabel, localTone),
            AurequoTokens.FluentBadge(upstreamLabel, upstreamTone),
            AurequoTokens.FluentBadge(L("ScanProgress.StageIndexing"), indexTone)) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 6,
            RowGap = 4,
            AlignItems = FlexAlign.Center
        };
    }

    private static Element RenderSkeletonRow(
        double titleWidth,
        double subtitleWidth,
        double chip1Width,
        double chip2Width,
        int rowIndex,
        bool animate)
    {
        Element ShimmerBar(double width, double height, double radius) =>
            Border(Empty())
                .Size(width, height)
                .CornerRadius(radius)
                .Background(Theme.ControlFillSecondary);

        return Border(
                Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto], [GridSize.Auto],
                    ShimmerBar(24, 24, 6)
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 12, 0)
                        .Grid(0, 0),
                    VStack(6,
                        ShimmerBar(titleWidth, 11, 4).HAlign(HorizontalAlignment.Left),
                        ShimmerBar(subtitleWidth, 8, 4).Opacity(0.72).HAlign(HorizontalAlignment.Left))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 1),
                    ShimmerBar(chip1Width, 18, 9)
                        .Margin(12, 0, 8, 0)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 2),
                    ShimmerBar(chip2Width, 18, 9)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 3)))
            .Padding(12, 11)
            .CornerRadius(6)
            .Background(Theme.CardBackground)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false)
            .WithKey($"skel-row:{rowIndex}:{animate}")
            .OnMount(el => AttachPulseAnimation(el, rowIndex, animate));
    }

    private static void AttachPulseAnimation(FrameworkElement element, int rowIndex, bool animate)
    {
        if (!animate) return;

        void Start()
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
                anim.InsertKeyFrame(0.0f, 0.96f);
                anim.InsertKeyFrame(0.5f, 0.46f);
                anim.InsertKeyFrame(1.0f, 0.96f);
                anim.Duration = TimeSpan.FromSeconds(1.45);
                anim.DelayTime = TimeSpan.FromMilliseconds(rowIndex * 110);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", anim);
            }
            catch
            {
            }
        }

        void Stop()
        {
            try
            {
                ElementCompositionPreview.GetElementVisual(element).StopAnimation("Opacity");
            }
            catch
            {
            }
        }

        element.Loaded += (_, _) => Start();
        element.Unloaded += (_, _) => Stop();
    }

    private static string ResolveHeadlineStatus(bool isSkills, ScanProgress? progress, string lang)
    {
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        if (progress is null)
        {
            return isSkills ? L("Skills.Scanning") : L("Mcp.Scanning");
        }

        return progress.Stage switch
        {
            ScanStage.ResolvingTargets => L("ScanProgress.ResolvingTargets"),
            ScanStage.ScanningLocal when !string.IsNullOrWhiteSpace(progress.CurrentTargetName) && progress.TotalSteps > 0 =>
                Lf("ScanProgress.ScanningLocal", progress.CurrentTargetName, progress.CompletedSteps, progress.TotalSteps),
            ScanStage.ScanningLocal => L("ScanProgress.ScanningLocalGeneric"),
            ScanStage.CheckingUpstream when progress.TotalSteps > 0 =>
                Lf("ScanProgress.CheckingUpstream", progress.CompletedSteps, progress.TotalSteps),
            ScanStage.Indexing => L("ScanProgress.Indexing"),
            _ => isSkills ? L("Skills.Scanning") : L("Mcp.Scanning")
        };
    }

    private static string ResolveCompactStatus(bool isSkills, ScanProgress? progress, string lang)
    {
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        if (progress is null)
        {
            return isSkills ? L("Skills.Scanning") : L("Mcp.Scanning");
        }

        if (progress.Stage == ScanStage.CheckingUpstream && progress.TotalSteps > 0)
        {
            return Lf("ScanProgress.CheckingUpstreamBar", progress.CompletedSteps, progress.TotalSteps);
        }

        if (progress.Stage == ScanStage.ScanningLocal
            && !string.IsNullOrWhiteSpace(progress.CurrentTargetName)
            && progress.TotalSteps > 0)
        {
            string baseText = Lf(
                isSkills ? "ScanProgress.RefreshingSkills" : "ScanProgress.RefreshingMcp",
                progress.CurrentTargetName,
                progress.CompletedSteps,
                progress.TotalSteps);
            string? countPart = ResolveFoundCountText(isSkills, progress, lang);
            return string.IsNullOrEmpty(countPart) ? baseText : $"{baseText} · {countPart}";
        }

        return ResolveHeadlineStatus(isSkills, progress, lang);
    }

    private static string? ResolveFoundCountText(bool isSkills, ScanProgress? progress, string lang)
    {
        if (progress is null || progress.ItemsFound <= 0)
        {
            return null;
        }

        return AppStrings.Format(
            lang,
            isSkills ? "ScanProgress.FoundSkills" : "ScanProgress.FoundServers",
            progress.ItemsFound);
    }

    private static bool AreAnimationsEnabled()
    {
        try
        {
            return new UISettings().AnimationsEnabled;
        }
        catch
        {
            return true;
        }
    }
}

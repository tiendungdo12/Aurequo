#if DEBUG
using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.Services;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Aurequo.App.Components.Common.FluentSettingsControls;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages;

/// <summary>
/// Debug-only pure-Reactor dependency and toolchain checker/updater card powered natively
/// by <see cref="DevDependenciesService"/> (zero PowerShell wrapper). Supports checking and
/// updating Aurequo NuGet packages (paired-version safe with Release build + Core test verification
/// and automatic rollback) and shared .NET Templates, plus viewing .NET SDK status.
/// Excluded from Release and Microsoft Store builds.
/// </summary>
internal sealed class DevDependenciesCard : Component
{
    private sealed record OpFeedback(bool IsSuccess, string Title, string Message);

    private readonly DevDependenciesService _service;
    private readonly string? _languageOverride;

    public DevDependenciesCard() : this(null, null)
    {
    }

    public DevDependenciesCard(DevDependenciesService? service, string? languageOverride = null)
    {
        _service = service ?? new DevDependenciesService();
        _languageOverride = languageOverride;
    }

    private static string SafeId(string value) =>
        new(value.Select(static c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    private string ReadCurrentLanguage() =>
        _languageOverride ?? AppStore.Current.GetSnapshot().Settings.Language;

    public override Element Render()
    {
        string storeLang = UseExternalStore(AppStore.Current.Subscribe, ReadCurrentLanguage);
        string lang = _languageOverride ?? storeLang;
        string L(string key) => AppStrings.Get(lang, key);
        string Lf(string key, params object?[] args) => AppStrings.Format(lang, key, args);

        var (isBusy, setIsBusy) = UseState(false);
        var (busyText, setBusyText) = UseState(string.Empty);
        var (snapshot, setSnapshot) = UseState<DevDepsCheckSnapshot?>(null);
        var (isExpanded, setIsExpanded) = UseState(false);
        var (includePrerelease, setIncludePrerelease) = UseState(false);
        var (verifyBuildAndTests, setVerifyBuildAndTests) = UseState(true);
        var (feedback, setInlineFeedback) = UseState<OpFeedback?>(null);
        void setFeedback(OpFeedback? next)
        {
            if (next is { IsSuccess: true })
            {
                setInlineFeedback(null);
                AppStore.Current.ShowToast(
                    AppToastTone.Success,
                    next.Title,
                    next.Message,
                    automationId: "DevDeps_FeedbackToast");
                return;
            }

            setInlineFeedback(next);
        }
        var ctsRef = UseRef<CancellationTokenSource?>(null);

        UseEffect(() => () =>
        {
            try
            {
                ctsRef.Current?.Cancel();
                ctsRef.Current?.Dispose();
            }
            catch
            {
            }
        }, []);

        string? repoRoot = _service.TryFindRepoRoot();

        async Task RunCheckAsync(bool keepFeedback = false)
        {
            if (isBusy)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(repoRoot))
            {
                setSnapshot(new DevDepsCheckSnapshot(
                    Success: false,
                    RepoRoot: string.Empty,
                    Summary: L("Settings.DevDeps.RepoNotFound"),
                    ActivePackages: 0,
                    ExcludedPackages: 0,
                    OutdatedPackages: 0,
                    Packages: [],
                    HasTemplateUpdate: false,
                    Templates: [],
                    Warnings: [],
                    Sdk: new DevSdkStatus(false, "?", null, false, 0, "Unknown"),
                    ErrorMessage: "Repo root missing"));
                setIsExpanded(true);
                return;
            }

            ctsRef.Current?.Cancel();
            ctsRef.Current?.Dispose();
            var cts = new CancellationTokenSource();
            ctsRef.Current = cts;

            if (!keepFeedback)
            {
                setFeedback(null);
            }

            setIsBusy(true);
            setBusyText(L("Settings.DevDeps.CheckingDesc"));
            try
            {
                DevDepsCheckSnapshot result = await _service.CheckAllAsync(includePrerelease, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    setSnapshot(result);
                    if (result.OutdatedPackages > 0 || result.HasTemplateUpdate || result.Sdk.ActiveNeedsUpdate || result.Sdk.OutdatedBandCount > 0 || !result.Success)
                    {
                        setIsExpanded(true);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                {
                    setFeedback(new OpFeedback(false, L("Settings.DevDeps.CheckFailedTitle"), ex.Message));
                    setIsExpanded(true);
                }
            }
            finally
            {
                if (!cts.IsCancellationRequested)
                {
                    setBusyText(string.Empty);
                    setIsBusy(false);
                }
            }
        }

        async Task RunUpdateOperationAsync(Func<IProgress<string>, CancellationToken, Task<DevUpdateOperationResult>> op, string initialStep)
        {
            if (isBusy || snapshot is null)
            {
                return;
            }

            ctsRef.Current?.Cancel();
            ctsRef.Current?.Dispose();
            var cts = new CancellationTokenSource();
            ctsRef.Current = cts;

            setIsBusy(true);
            setIsExpanded(true);
            setBusyText(initialStep);
            setFeedback(null);
            var progress = new Progress<string>(msg =>
            {
                if (!cts.IsCancellationRequested)
                {
                    setBusyText(msg);
                }
            });

            try
            {
                DevUpdateOperationResult result = await op(progress, cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                setFeedback(new OpFeedback(result.Success, result.Title, result.Message));

                // Refresh status immediately after update so versions match disk.
                setBusyText(L("Settings.DevDeps.RefreshingDesc"));
                DevDepsCheckSnapshot refreshed = await _service.CheckAllAsync(includePrerelease, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    setSnapshot(refreshed);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                {
                    setFeedback(new OpFeedback(false, L("Settings.DevDeps.UpdateFailedTitle"), ex.Message));
                }
            }
            finally
            {
                if (!cts.IsCancellationRequested)
                {
                    setBusyText(string.Empty);
                    setIsBusy(false);
                }
            }
        }

        bool hasAnyUpdate = snapshot is { } snap && (snap.OutdatedPackages > 0 || snap.HasTemplateUpdate);

        string description = isBusy
            ? (string.IsNullOrWhiteSpace(busyText) ? L("Settings.DevDeps.CheckingDesc") : busyText)
            : snapshot is not null
                ? snapshot.Summary
                : string.IsNullOrWhiteSpace(repoRoot)
                    ? L("Settings.DevDeps.RepoNotFound")
                    : L("Settings.DevDeps.DefaultDesc");

        Element headerActions = HStack(8,
            hasAnyUpdate
                ? Button(
                        L("Settings.DevDeps.UpdateAll"),
                        () => { _ = RunUpdateOperationAsync((p, ct) => _service.UpdateAllAsync(snapshot!, verifyBuildAndTests, p, ct), L("Settings.DevDeps.UpdatingAllDesc")); })
                    .AccentButton()
                    .IsEnabled(!isBusy)
                    .AutomationId("Setting_DevDeps_UpdateAllButton")
                    .AutomationName(L("Settings.DevDeps.UpdateAll"))
                : null,
            Button(
                    isBusy ? L("Settings.DevDeps.Busy") : L("Settings.DevDeps.Check"),
                    () => { _ = RunCheckAsync(); })
                .IsEnabled(!isBusy && !string.IsNullOrWhiteSpace(repoRoot))
                .AutomationId("Setting_DevDeps_CheckButton")
                .AutomationName(L("Settings.DevDeps.Check")))
            .VAlign(VerticalAlignment.Center);

        var items = new List<Element>();

        if (isBusy)
        {
            items.Add(Border(
                HStack(10,
                    ProgressRing().IsActive(true).Size(16, 16).VAlign(VerticalAlignment.Center),
                    Caption(string.IsNullOrWhiteSpace(busyText) ? L("Settings.DevDeps.CheckingDesc") : busyText)
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.Wrap)
                        .VAlign(VerticalAlignment.Center)))
                .Padding(16, 10)
                .HAlign(HorizontalAlignment.Stretch));
        }

        if (feedback is { } fb)
        {
            items.Add(Border(
                ((fb.IsSuccess
                    ? InfoBar(fb.Title, fb.Message).Success()
                    : InfoBar(fb.Title, fb.Message).Error())
                with
                {
                    IsOpen = true,
                    OnClosed = () => setFeedback(null)
                })
                .IsClosable(true)
                .AutomationId("Setting_DevDeps_Feedback"))
                .Padding(12, 8)
                .HAlign(HorizontalAlignment.Stretch));
        }

        // Options row (prerelease channel + safe Release build & Core test verification)
        items.Add(Border(
            FlexRow(
                CheckBox(includePrerelease, val =>
                    {
                        bool next = val == true;
                        setIncludePrerelease(next);
                        if (snapshot is not null)
                        {
                            setSnapshot(_service.ApplyChannel(snapshot, next));
                        }
                    }, L("Settings.DevDeps.IncludePrerelease"))
                    .IsEnabled(!isBusy)
                    .AutomationId("Setting_DevDeps_IncludePrerelease"),
                CheckBox(verifyBuildAndTests, val => setVerifyBuildAndTests(val == true), L("Settings.DevDeps.VerifyBuild"))
                    .IsEnabled(!isBusy)
                    .AutomationId("Setting_DevDeps_VerifyBuild")) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 16,
                RowGap = 6,
                AlignItems = FlexAlign.Center
            })
            .Padding(16, 8)
            .HAlign(HorizontalAlignment.Stretch));

        if (snapshot is not null)
        {
            // Section 1: Project Dependencies - Aurequo NuGet (CPM)
            items.Add(Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    VStack(1,
                        Caption(L("Settings.DevDeps.GroupNuGet")).SemiBold().Foreground(Theme.PrimaryText),
                        Caption(Lf("Settings.DevDeps.NuGetStats", snapshot.OutdatedPackages, snapshot.ActivePackages, snapshot.ExcludedPackages))
                            .Foreground(Theme.SecondaryText))
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    snapshot.OutdatedPackages > 0
                        ? Button(
                                L("Settings.DevDeps.UpdateNuGet"),
                                () => { _ = RunUpdateOperationAsync((p, ct) => _service.UpdateNuGetPackagesAsync(snapshot, null, verifyBuildAndTests, p, ct), L("Settings.DevDeps.UpdatingNuGetDesc")); })
                            .IsEnabled(!isBusy)
                            .VAlign(VerticalAlignment.Center)
                            .AutomationId("Setting_DevDeps_UpdateNuGetButton")
                            .Grid(0, 1)
                        : AurequoTokens.FluentBadge("OK", BadgeTone.Success).VAlign(VerticalAlignment.Center).Grid(0, 1)))
                .Padding(16, 10)
                .HAlign(HorizontalAlignment.Stretch));

            foreach (DevNuGetPackageItem pkg in snapshot.Packages.Where(static p => !p.IsExcluded))
            {
                string detail = pkg.IsOutdated
                    ? $"{pkg.CurrentVersion} -> {pkg.LatestVersion} ({pkg.Channel})"
                    : $"{pkg.CurrentVersion} ({pkg.Channel})";
                if (!string.IsNullOrWhiteSpace(pkg.PairedPackageId) && pkg.IsOutdated)
                {
                    detail += $" - paired with {pkg.PairedPackageId}";
                }

                bool isTargetPrerelease = DevDependenciesService.IsPrereleaseVersion(pkg.LatestVersion);
                Element trailing = pkg.IsOutdated
                    ? HStack(8,
                        isTargetPrerelease
                            ? AurequoTokens.FluentBadge("Prerelease", BadgeTone.Accent)
                                .AutomationId($"Setting_DevDeps_PkgPreBadge_{SafeId(pkg.PackageId)}")
                            : null,
                        AurequoTokens.FluentBadge("Update", BadgeTone.Caution)
                            .AutomationId($"Setting_DevDeps_PkgBadge_{SafeId(pkg.PackageId)}"),
                        Button(
                                L("Common.Update"),
                                () => { _ = RunUpdateOperationAsync((p, ct) => _service.UpdateNuGetPackagesAsync(snapshot, (string[])[pkg.PackageId], verifyBuildAndTests, p, ct), Lf("Settings.DevDeps.UpdatingPackageDesc", pkg.PackageId)); })
                            .IsEnabled(!isBusy)
                            .VAlign(VerticalAlignment.Center)
                            .AutomationId($"Setting_DevDeps_UpdatePkg_{SafeId(pkg.PackageId)}"))
                        .VAlign(VerticalAlignment.Center)
                    : AurequoTokens.FluentBadge("OK", BadgeTone.Success)
                        .AutomationId($"Setting_DevDeps_PkgBadge_{SafeId(pkg.PackageId)}");

                items.Add(FluentCard(
                    header: pkg.PackageId,
                    description: detail,
                    content: trailing,
                    embedded: true,
                    automationId: $"Setting_DevDeps_Pkg_{SafeId(pkg.PackageId)}"));
            }

            // Section 2: Shared Development Tools (.NET SDK & Templates)
            items.Add(Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Caption(L("Settings.DevDeps.GroupTools")).SemiBold().Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    snapshot.HasTemplateUpdate
                        ? Button(
                                L("Settings.DevDeps.UpdateTemplates"),
                                () => { _ = RunUpdateOperationAsync((p, ct) => _service.UpdateTemplatesAsync(p, ct), L("Settings.DevDeps.UpdatingTemplatesDesc")); })
                            .IsEnabled(!isBusy)
                            .VAlign(VerticalAlignment.Center)
                            .AutomationId("Setting_DevDeps_UpdateTemplatesButton")
                            .Grid(0, 1)
                        : AurequoTokens.FluentBadge("OK", BadgeTone.Success).VAlign(VerticalAlignment.Center).Grid(0, 1)))
                .Padding(16, 10)
                .HAlign(HorizontalAlignment.Stretch));

            bool sdkNeedsUpdate = snapshot.Sdk.ActiveNeedsUpdate || snapshot.Sdk.OutdatedBandCount > 0;
            items.Add(FluentCard(
                header: ".NET SDK",
                description: snapshot.Sdk.Summary,
                content: AurequoTokens.FluentBadge(
                    sdkNeedsUpdate ? "Update" : "OK",
                    sdkNeedsUpdate ? BadgeTone.Caution : BadgeTone.Success),
                embedded: true,
                automationId: "Setting_DevDeps_Sdk"));

            if (snapshot.Templates.Count == 0)
            {
                items.Add(FluentCard(
                    header: ".NET Templates",
                    description: L("Settings.DevDeps.NoTemplates"),
                    content: AurequoTokens.FluentBadge("OK", BadgeTone.Neutral),
                    embedded: true));
            }
            else
            {
                foreach (DevTemplatePackItem tpl in snapshot.Templates)
                {
                    string tplDesc = tpl.HasUpdate && !string.IsNullOrWhiteSpace(tpl.LatestVersion)
                        ? $"{tpl.CurrentVersion} -> {tpl.LatestVersion}"
                        : tpl.CurrentVersion;
                    BadgeTone tone = tpl.HasUpdate ? BadgeTone.Caution : (tpl.HasFeedWarning ? BadgeTone.Neutral : BadgeTone.Success);
                    string badge = tpl.HasUpdate ? "Update" : (tpl.HasFeedWarning ? "Warn" : "OK");
                    items.Add(FluentCard(
                        header: tpl.PackageId,
                        description: tplDesc,
                        content: AurequoTokens.FluentBadge(badge, tone),
                        embedded: true,
                        automationId: $"Setting_DevDeps_Tpl_{SafeId(tpl.PackageId)}"));
                }
            }

            if (snapshot.Warnings.Count > 0)
            {
                items.Add(Border(
                    Caption(string.Join(" | ", snapshot.Warnings))
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.Wrap))
                    .Padding(16, 8)
                    .HAlign(HorizontalAlignment.Stretch));
            }
        }

        return FluentExpander(
            header: L("Settings.DevDeps.Title"),
            description: description,
            headerIcon: Icon(FontIcon(FluentIcons.Code)),
            content: headerActions,
            isExpanded: isExpanded,
            onExpandedChanged: setIsExpanded,
            items: items.ToArray(),
            automationId: "Setting_DevDeps_Card",
            isContentInteractive: true);
    }
}
#endif

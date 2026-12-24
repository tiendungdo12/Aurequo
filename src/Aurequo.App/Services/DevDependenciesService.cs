#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Aurequo.App.Services;

/// <summary>Result of a CLI command executed by <see cref="DevDependenciesService"/>.</summary>
public sealed record DevCliResult(int ExitCode, string Output);

/// <summary>Represents a centrally managed NuGet package in <c>Directory.Packages.props</c>.</summary>
public sealed record DevNuGetPackageItem(
    string PackageId,
    string CurrentVersion,
    string LatestVersion,
    string Channel,
    string ProjectsLabel,
    bool IsOutdated,
    bool IsExcluded,
    string? PairedPackageId,
    string? StableLatestVersion = null,
    string? PrereleaseLatestVersion = null);

/// <summary>Represents an installed .NET template pack and its update status.</summary>
public sealed record DevTemplatePackItem(
    string PackageId,
    string CurrentVersion,
    string? LatestVersion,
    bool HasUpdate,
    bool HasFeedWarning);

/// <summary>Represents the active and installed .NET SDK status.</summary>
public sealed record DevSdkStatus(
    bool InstalledOk,
    string ActiveSdk,
    string? PinnedSdk,
    bool ActiveNeedsUpdate,
    int OutdatedBandCount,
    string Summary);

/// <summary>Snapshot produced by <see cref="DevDependenciesService.CheckAllAsync"/>.</summary>
public sealed record DevDepsCheckSnapshot(
    bool Success,
    string RepoRoot,
    string Summary,
    int ActivePackages,
    int ExcludedPackages,
    int OutdatedPackages,
    IReadOnlyList<DevNuGetPackageItem> Packages,
    bool HasTemplateUpdate,
    IReadOnlyList<DevTemplatePackItem> Templates,
    IReadOnlyList<string> Warnings,
    DevSdkStatus Sdk,
    string? ErrorMessage = null,
    bool IncludePrerelease = false);

/// <summary>Version change recorded during a package or template update.</summary>
public sealed record DevPackageUpdateDiff(string PackageId, string BeforeVersion, string AfterVersion);

/// <summary>Outcome of an in-app NuGet, .NET Template, or combined update operation.</summary>
public sealed record DevUpdateOperationResult(
    bool Success,
    bool RolledBack,
    string Title,
    string Message,
    IReadOnlyList<DevPackageUpdateDiff> UpdatedItems);

/// <summary>
/// Debug-only native C# dependency checker and updater ported from <c>scripts/Update-Dependencies.ps1</c>.
/// Runs <c>dotnet</c> CLI directly with zero PowerShell wrapper overhead, handles Central Package Management
/// (<c>Directory.Packages.props</c>), paired WinAppSDK/Reactor versions, .NET Templates, .NET SDK status,
/// Release build + Core test verification, and automatic rollback on failure.
/// Excluded from Release and Microsoft Store builds.
/// </summary>
public sealed partial class DevDependenciesService
{
    public delegate Task<DevCliResult> CliRunner(
        string exe,
        string[] args,
        string? workingDirectory,
        CancellationToken cancellationToken);

    private static readonly (string First, string Second)[] PairedGroups =
    [
        ("Microsoft.WindowsAppSDK.WinUI", "Microsoft.WindowsAppSDK.Runtime"),
        ("Microsoft.UI.Reactor", "Microsoft.UI.Reactor.Devtools")
    ];

    private readonly string? _repoRootOverride;
    private readonly CliRunner _cliRunner;

    public DevDependenciesService(string? repoRootOverride = null, CliRunner? cliRunner = null)
    {
        _repoRootOverride = repoRootOverride;
        _cliRunner = cliRunner ?? DefaultRunCliAsync;
    }

    public string? TryFindRepoRoot()
    {
        if (!string.IsNullOrWhiteSpace(_repoRootOverride))
        {
            return Directory.Exists(_repoRootOverride) ? _repoRootOverride : null;
        }

        string? fromBase = WalkUpForRepoRoot(AppContext.BaseDirectory);
        if (!string.IsNullOrWhiteSpace(fromBase))
        {
            return fromBase;
        }

        return WalkUpForRepoRoot(Environment.CurrentDirectory);
    }

    private static string? WalkUpForRepoRoot(string startDir)
    {
        try
        {
            var dir = new DirectoryInfo(startDir);
            for (int depth = 0; depth < 10 && dir is not null; depth++, dir = dir.Parent)
            {
                string slnPath = Path.Combine(dir.FullName, "Aurequo.sln");
                string propsPath = Path.Combine(dir.FullName, "Directory.Packages.props");
                if (File.Exists(slnPath) && File.Exists(propsPath))
                {
                    return dir.FullName;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    public async Task<DevDepsCheckSnapshot> CheckAllAsync(
        bool includePrerelease,
        CancellationToken cancellationToken = default)
    {
        string? repoRoot = TryFindRepoRoot();
        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            return new DevDepsCheckSnapshot(
                Success: false,
                RepoRoot: string.Empty,
                Summary: "Repository root (Aurequo.sln + Directory.Packages.props) not found.",
                ActivePackages: 0,
                ExcludedPackages: 0,
                OutdatedPackages: 0,
                Packages: [],
                HasTemplateUpdate: false,
                Templates: [],
                Warnings: [],
                Sdk: new DevSdkStatus(false, "?", null, false, 0, "Not detected"),
                ErrorMessage: "Repo root not found");
        }

        string solutionPath = Path.Combine(repoRoot, "Aurequo.sln");
        string propsPath = Path.Combine(repoRoot, "Directory.Packages.props");
        string globalJsonPath = Path.Combine(repoRoot, "global.json");

        Dictionary<string, (string PackageId, string Version)> centralMap = ReadCentralPackageMap(propsPath);
        HashSet<string> excludedSet = ReadExcludedPackageSet(repoRoot);

        // Run all 5 independent dotnet queries concurrently.
        Task<DevCliResult> allPkgTask = _cliRunner("dotnet", ["list", solutionPath, "package", "--format", "json"], repoRoot, cancellationToken);
        Task<DevCliResult> stableOutTask = _cliRunner("dotnet", ["list", solutionPath, "package", "--outdated", "--format", "json"], repoRoot, cancellationToken);
        Task<DevCliResult> preOutTask = _cliRunner("dotnet", ["list", solutionPath, "package", "--outdated", "--include-prerelease", "--format", "json"], repoRoot, cancellationToken);
        Task<(IReadOnlyList<DevTemplatePackItem> Items, bool HasUpdate, IReadOnlyList<string> Warnings)> templatesTask = CheckTemplatesAsync(repoRoot, cancellationToken);
        Task<DevSdkStatus> sdkTask = CheckSdkStatusAsync(repoRoot, globalJsonPath, cancellationToken);

        await Task.WhenAll(allPkgTask, stableOutTask, preOutTask, templatesTask, sdkTask).ConfigureAwait(false);

        var warnings = new List<string>();
        DevCliResult allPkgRes = await allPkgTask.ConfigureAwait(false);
        DevCliResult stableOutRes = await stableOutTask.ConfigureAwait(false);
        DevCliResult preOutRes = await preOutTask.ConfigureAwait(false);
        var templatesResult = await templatesTask.ConfigureAwait(false);
        DevSdkStatus sdkStatus = await sdkTask.ConfigureAwait(false);
        warnings.AddRange(templatesResult.Warnings);

        Dictionary<string, string> stableLatest = ParseOutdatedVersions(stableOutRes.Output, out string? stableErr);
        if (!string.IsNullOrWhiteSpace(stableErr))
        {
            warnings.Add($"NuGet stable check: {stableErr}");
        }

        Dictionary<string, string> preLatest = ParseOutdatedVersions(preOutRes.Output, out string? preErr);
        if (!string.IsNullOrWhiteSpace(preErr))
        {
            warnings.Add($"NuGet prerelease check: {preErr}");
        }

        var packages = new List<DevNuGetPackageItem>();
        Dictionary<string, (string PackageId, string Version, HashSet<string> Projects)> resolvedMap = ParseAllPackages(allPkgRes.Output, centralMap, out string? allErr);
        if (!string.IsNullOrWhiteSpace(allErr) || resolvedMap.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(allErr))
            {
                warnings.Add($"NuGet inventory: {allErr}");
            }

            foreach (var entry in centralMap.Values.OrderBy(static e => e.PackageId, StringComparer.OrdinalIgnoreCase))
            {
                string key = entry.PackageId.ToLowerInvariant();
                bool isExcluded = excludedSet.Contains(key);
                stableLatest.TryGetValue(key, out string? stableCandidate);
                preLatest.TryGetValue(key, out string? preCandidate);
                packages.Add(BuildPackageItem(
                    entry.PackageId,
                    entry.Version,
                    "Aurequo",
                    isExcluded,
                    FindPairedPeer(entry.PackageId, centralMap),
                    stableCandidate,
                    preCandidate,
                    includePrerelease));
            }
        }
        else
        {
            foreach (var entry in resolvedMap.Values.OrderBy(static e => e.PackageId, StringComparer.OrdinalIgnoreCase))
            {
                string key = entry.PackageId.ToLowerInvariant();
                bool isExcluded = excludedSet.Contains(key);
                stableLatest.TryGetValue(key, out string? stableCandidate);
                preLatest.TryGetValue(key, out string? preCandidate);
                packages.Add(BuildPackageItem(
                    entry.PackageId,
                    entry.Version,
                    string.Join(", ", entry.Projects.OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)),
                    isExcluded,
                    FindPairedPeer(entry.PackageId, centralMap),
                    stableCandidate,
                    preCandidate,
                    includePrerelease));
            }
        }

        int activeCount = packages.Count(static p => !p.IsExcluded);
        int excludedCount = packages.Count(static p => p.IsExcluded);
        int outdatedCount = packages.Count(static p => p.IsOutdated);
        string summary = FormatSummary(outdatedCount, activeCount, templatesResult.HasUpdate, sdkStatus, includePrerelease);

        return new DevDepsCheckSnapshot(
            Success: true,
            RepoRoot: repoRoot,
            Summary: summary,
            ActivePackages: activeCount,
            ExcludedPackages: excludedCount,
            OutdatedPackages: outdatedCount,
            Packages: packages,
            HasTemplateUpdate: templatesResult.HasUpdate,
            Templates: templatesResult.Items,
            Warnings: warnings,
            Sdk: sdkStatus,
            IncludePrerelease: includePrerelease);
    }

    /// <summary>
    /// Recomputes package update targets and channel labels instantaneously from an existing snapshot
    /// when the user toggles the <c>Include prerelease</c> option (zero extra CLI/network calls).
    /// </summary>
    public DevDepsCheckSnapshot ApplyChannel(DevDepsCheckSnapshot snapshot, bool includePrerelease)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.IncludePrerelease == includePrerelease)
        {
            return snapshot;
        }

        var updatedPackages = snapshot.Packages
            .Select(pkg => BuildPackageItem(
                pkg.PackageId,
                pkg.CurrentVersion,
                pkg.ProjectsLabel,
                pkg.IsExcluded,
                pkg.PairedPackageId,
                pkg.StableLatestVersion,
                pkg.PrereleaseLatestVersion,
                includePrerelease))
            .ToList();

        int activeCount = updatedPackages.Count(static p => !p.IsExcluded);
        int excludedCount = updatedPackages.Count(static p => p.IsExcluded);
        int outdatedCount = updatedPackages.Count(static p => p.IsOutdated);
        string summary = FormatSummary(outdatedCount, activeCount, snapshot.HasTemplateUpdate, snapshot.Sdk, includePrerelease);

        return snapshot with
        {
            Summary = summary,
            ActivePackages = activeCount,
            ExcludedPackages = excludedCount,
            OutdatedPackages = outdatedCount,
            Packages = updatedPackages,
            IncludePrerelease = includePrerelease
        };
    }

    private static string FormatSummary(
        int outdatedCount,
        int activeCount,
        bool hasTemplateUpdate,
        DevSdkStatus sdkStatus,
        bool includePrerelease)
    {
        string nugetLabel = includePrerelease ? "NuGet (incl. prerelease)" : "NuGet";
        string tplText = hasTemplateUpdate ? "update available" : "up to date";
        string sdkText = (sdkStatus.ActiveNeedsUpdate || sdkStatus.OutdatedBandCount > 0) ? "update available" : "up to date";
        return $"{nugetLabel}: {outdatedCount}/{activeCount} outdated - Templates: {tplText} - SDK: {sdkText}";
    }

    private static DevNuGetPackageItem BuildPackageItem(
        string packageId,
        string currentVersion,
        string projectsLabel,
        bool isExcluded,
        string? pairedPackageId,
        string? stableCandidate,
        string? prereleaseCandidate,
        bool includePrerelease)
    {
        bool isCurrentPre = IsPrereleaseVersion(currentVersion);
        string? cleanStable = (!string.IsNullOrWhiteSpace(stableCandidate)
            && ValidVersionRegex().IsMatch(stableCandidate)
            && !IsPrereleaseVersion(stableCandidate))
            ? stableCandidate
            : null;
        string? cleanPre = (!string.IsNullOrWhiteSpace(prereleaseCandidate)
            && ValidVersionRegex().IsMatch(prereleaseCandidate))
            ? prereleaseCandidate
            : null;

        string latest = currentVersion;
        bool isOutdated = false;
        if (!isExcluded)
        {
            string? target = SelectTargetVersion(currentVersion, isCurrentPre, cleanStable, cleanPre, includePrerelease);
            if (!string.IsNullOrWhiteSpace(target) && ComparePackageVersions(target, currentVersion) > 0)
            {
                latest = target;
                isOutdated = true;
            }
        }

        string channel = FormatChannelLabel(currentVersion, latest, isOutdated);
        return new DevNuGetPackageItem(
            packageId,
            currentVersion,
            latest,
            channel,
            projectsLabel,
            isOutdated,
            isExcluded,
            pairedPackageId,
            cleanStable,
            cleanPre);
    }

    private static string? SelectTargetVersion(
        string currentVersion,
        bool isCurrentPre,
        string? stableCandidate,
        string? prereleaseCandidate,
        bool includePrerelease)
    {
        bool stableNewer = !string.IsNullOrWhiteSpace(stableCandidate)
            && ComparePackageVersions(stableCandidate, currentVersion) > 0;
        bool preNewer = !string.IsNullOrWhiteSpace(prereleaseCandidate)
            && ComparePackageVersions(prereleaseCandidate, currentVersion) > 0;

        if (!isCurrentPre)
        {
            if (!includePrerelease)
            {
                // Stable packages stay strictly on Stable when Include prerelease is unchecked.
                return stableNewer ? stableCandidate : null;
            }

            // Include prerelease: pick the highest SemVer between prerelease and stable results.
            if (preNewer && stableNewer)
            {
                return ComparePackageVersions(prereleaseCandidate!, stableCandidate!) >= 0
                    ? prereleaseCandidate
                    : stableCandidate;
            }
            return preNewer ? prereleaseCandidate : (stableNewer ? stableCandidate : null);
        }

        // Package is already on a prerelease track:
        if (!includePrerelease)
        {
            // Prefer graduating to a newer Stable release when one exists; otherwise continue preview track.
            return stableNewer ? stableCandidate : (preNewer ? prereleaseCandidate : null);
        }

        if (preNewer && stableNewer)
        {
            return ComparePackageVersions(prereleaseCandidate!, stableCandidate!) >= 0
                ? prereleaseCandidate
                : stableCandidate;
        }
        return preNewer ? prereleaseCandidate : (stableNewer ? stableCandidate : null);
    }

    private static string FormatChannelLabel(string currentVersion, string latestVersion, bool isOutdated)
    {
        bool curPre = IsPrereleaseVersion(currentVersion);
        if (!isOutdated)
        {
            return curPre ? "Prerelease" : "Stable";
        }

        bool targetPre = IsPrereleaseVersion(latestVersion);
        return (curPre, targetPre) switch
        {
            (false, false) => "Stable",
            (true, true) => "Prerelease",
            (false, true) => "Stable -> Prerelease",
            (true, false) => "Prerelease -> Stable"
        };
    }

    public async Task<DevUpdateOperationResult> UpdateTemplatesAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? repoRoot = TryFindRepoRoot();
        progress?.Report("Reading installed .NET template versions...");
        var beforePacks = await ReadInstalledTemplatePacksAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        var beforeMap = beforePacks.ToDictionary(static p => p.PackageId, static p => p.Version, StringComparer.OrdinalIgnoreCase);

        progress?.Report("Running dotnet new update...");
        DevCliResult res = await _cliRunner("dotnet", ["new", "update"], repoRoot, cancellationToken).ConfigureAwait(false);
        if (res.ExitCode != 0 && res.ExitCode != 106)
        {
            string err = TrimSnippet(res.Output, 240);
            return new DevUpdateOperationResult(
                Success: false,
                RolledBack: false,
                Title: ".NET Templates update failed",
                Message: $"dotnet new update exited with code {res.ExitCode}: {err}",
                UpdatedItems: []);
        }

        var afterPacks = await ReadInstalledTemplatePacksAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        var diffs = new List<DevPackageUpdateDiff>();
        foreach (var pack in afterPacks)
        {
            if (beforeMap.TryGetValue(pack.PackageId, out string? oldVer)
                && !string.Equals(oldVer, pack.Version, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add(new DevPackageUpdateDiff(pack.PackageId, oldVer, pack.Version));
            }
        }

        string msg = diffs.Count > 0
            ? $"Updated {diffs.Count} template pack(s): {string.Join(", ", diffs.Select(static d => $"{d.PackageId} ({d.BeforeVersion} -> {d.AfterVersion})"))}"
            : (res.ExitCode == 106
                ? ".NET Templates updated with feed warnings (exit 106)."
                : ".NET Templates are already up to date.");

        return new DevUpdateOperationResult(
            Success: true,
            RolledBack: false,
            Title: ".NET Templates updated",
            Message: msg,
            UpdatedItems: diffs);
    }

    public async Task<DevUpdateOperationResult> UpdateNuGetPackagesAsync(
        DevDepsCheckSnapshot currentSnapshot,
        IReadOnlyCollection<string>? requestedPackageIds = null,
        bool verifyBuildAndTests = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentSnapshot);
        string repoRoot = string.IsNullOrWhiteSpace(currentSnapshot.RepoRoot)
            ? TryFindRepoRoot() ?? string.Empty
            : currentSnapshot.RepoRoot;
        string propsPath = Path.Combine(repoRoot, "Directory.Packages.props");
        string solutionPath = Path.Combine(repoRoot, "Aurequo.sln");
        string coreTestsPath = Path.Combine(repoRoot, "tests", "Aurequo.Core.Tests", "Aurequo.Core.Tests.csproj");

        if (string.IsNullOrWhiteSpace(repoRoot) || !File.Exists(propsPath))
        {
            return new DevUpdateOperationResult(
                Success: false,
                RolledBack: false,
                Title: "NuGet update failed",
                Message: "Directory.Packages.props not found.",
                UpdatedItems: []);
        }

        var centralMap = ReadCentralPackageMap(propsPath);
        var targets = ResolveTargetPackages(currentSnapshot, requestedPackageIds, centralMap);
        if (targets.Count == 0)
        {
            return new DevUpdateOperationResult(
                Success: true,
                RolledBack: false,
                Title: "NuGet up to date",
                Message: "No outdated Aurequo NuGet packages matched this update.",
                UpdatedItems: []);
        }

        string backupPath = propsPath + ".backup";
        bool keepChanges = false;
        var diffs = new List<DevPackageUpdateDiff>();

        try
        {
            File.Copy(propsPath, backupPath, overwrite: true);

            progress?.Report($"Updating {targets.Count} package(s) in Directory.Packages.props...");
            string content = File.ReadAllText(propsPath, Encoding.UTF8);
            foreach (var item in targets)
            {
                content = ReplacePackageVersion(content, item.PackageId, item.CurrentVersion, item.LatestVersion);
                diffs.Add(new DevPackageUpdateDiff(item.PackageId, item.CurrentVersion, item.LatestVersion));
            }
            File.WriteAllText(propsPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (File.Exists(solutionPath))
            {
                progress?.Report("Running dotnet restore...");
                DevCliResult restoreRes = await _cliRunner(
                    "dotnet",
                    ["restore", solutionPath, "-p:Platform=x64", "-p:TargetLatestRuntimePatch=false", "-p:NuGetAudit=false", "--nologo"],
                    repoRoot,
                    cancellationToken).ConfigureAwait(false);
                if (restoreRes.ExitCode != 0)
                {
                    return new DevUpdateOperationResult(
                        Success: false,
                        RolledBack: true,
                        Title: "NuGet restore failed - rolled back",
                        Message: $"Restored Directory.Packages.props. Restore exit {restoreRes.ExitCode}: {TrimSnippet(restoreRes.Output, 220)}",
                        UpdatedItems: []);
                }

                if (verifyBuildAndTests)
                {
                    // Build Release|x64 so verification never collides with the locked running Debug Aurequo.App.exe.
                    progress?.Report("Verifying Release|x64 build...");
                    DevCliResult buildRes = await _cliRunner(
                        "dotnet",
                        ["build", solutionPath, "-c", "Release", "-p:Platform=x64", "-m:1", "--no-restore", "-p:TargetLatestRuntimePatch=false", "-p:NuGetAudit=false", "--nologo"],
                        repoRoot,
                        cancellationToken).ConfigureAwait(false);
                    if (buildRes.ExitCode != 0)
                    {
                        return new DevUpdateOperationResult(
                            Success: false,
                            RolledBack: true,
                            Title: "Release build failed - rolled back",
                            Message: $"Restored Directory.Packages.props. Build exit {buildRes.ExitCode}: {TrimSnippet(buildRes.Output, 220)}",
                            UpdatedItems: []);
                    }

                    if (File.Exists(coreTestsPath))
                    {
                        progress?.Report("Running Aurequo.Core.Tests (Release)...");
                        DevCliResult testRes = await _cliRunner(
                            "dotnet",
                            ["test", coreTestsPath, "-c", "Release", "--nologo"],
                            repoRoot,
                            cancellationToken).ConfigureAwait(false);
                        if (testRes.ExitCode != 0)
                        {
                            return new DevUpdateOperationResult(
                                Success: false,
                                RolledBack: true,
                                Title: "Core tests failed - rolled back",
                                Message: $"Restored Directory.Packages.props. Test exit {testRes.ExitCode}: {TrimSnippet(testRes.Output, 220)}",
                                UpdatedItems: []);
                        }
                    }
                }
            }

            keepChanges = true;
            string summary = string.Join(", ", diffs.Select(static d => $"{d.PackageId} ({d.BeforeVersion} -> {d.AfterVersion})"));
            return new DevUpdateOperationResult(
                Success: true,
                RolledBack: false,
                Title: $"Updated {diffs.Count} NuGet package(s)",
                Message: $"{summary}. Rebuild/restart the Debug app to load new binaries.",
                UpdatedItems: diffs);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DevUpdateOperationResult(
                Success: false,
                RolledBack: File.Exists(backupPath),
                Title: "NuGet update failed - rolled back",
                Message: ex.Message,
                UpdatedItems: []);
        }
        finally
        {
            if (File.Exists(backupPath))
            {
                if (!keepChanges)
                {
                    try
                    {
                        File.Copy(backupPath, propsPath, overwrite: true);
                    }
                    catch
                    {
                    }
                }

                try
                {
                    if (keepChanges || File.Exists(propsPath))
                    {
                        File.Delete(backupPath);
                    }
                }
                catch
                {
                }
            }
        }
    }

    public async Task<DevUpdateOperationResult> UpdateAllAsync(
        DevDepsCheckSnapshot currentSnapshot,
        bool verifyBuildAndTests = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentSnapshot);
        var allDiffs = new List<DevPackageUpdateDiff>();
        var notes = new List<string>();
        bool rolledBack = false;
        bool ok = true;

        if (currentSnapshot.HasTemplateUpdate)
        {
            DevUpdateOperationResult tplRes = await UpdateTemplatesAsync(progress, cancellationToken).ConfigureAwait(false);
            allDiffs.AddRange(tplRes.UpdatedItems);
            notes.Add(tplRes.Message);
            if (!tplRes.Success)
            {
                ok = false;
            }
        }

        if (currentSnapshot.OutdatedPackages > 0)
        {
            DevUpdateOperationResult nugetRes = await UpdateNuGetPackagesAsync(
                currentSnapshot,
                requestedPackageIds: null,
                verifyBuildAndTests,
                progress,
                cancellationToken).ConfigureAwait(false);
            allDiffs.AddRange(nugetRes.UpdatedItems);
            notes.Add(nugetRes.Message);
            if (!nugetRes.Success)
            {
                ok = false;
                rolledBack |= nugetRes.RolledBack;
            }
        }

        if (notes.Count == 0)
        {
            return new DevUpdateOperationResult(true, false, "Everything up to date", "No NuGet or template updates are pending.", []);
        }

        return new DevUpdateOperationResult(
            Success: ok,
            RolledBack: rolledBack,
            Title: ok ? "All updates completed" : (rolledBack ? "Update failed - NuGet rolled back" : "Update completed with errors"),
            Message: string.Join(" | ", notes),
            UpdatedItems: allDiffs);
    }

    private static List<DevNuGetPackageItem> ResolveTargetPackages(
        DevDepsCheckSnapshot snapshot,
        IReadOnlyCollection<string>? requestedPackageIds,
        Dictionary<string, (string PackageId, string Version)> centralMap)
    {
        HashSet<string>? filter = requestedPackageIds is { Count: > 0 }
            ? requestedPackageIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var selected = new Dictionary<string, DevNuGetPackageItem>(StringComparer.OrdinalIgnoreCase);
        foreach (DevNuGetPackageItem pkg in snapshot.Packages)
        {
            if (pkg.IsExcluded || !pkg.IsOutdated)
            {
                continue;
            }

            if (filter is not null && !filter.Contains(pkg.PackageId))
            {
                continue;
            }

            // Defense in depth: never downgrade, and never apply a prerelease update to a stable package when IncludePrerelease is off.
            if (ComparePackageVersions(pkg.LatestVersion, pkg.CurrentVersion) <= 0)
            {
                continue;
            }

            if (!snapshot.IncludePrerelease
                && !IsPrereleaseVersion(pkg.CurrentVersion)
                && IsPrereleaseVersion(pkg.LatestVersion))
            {
                continue;
            }

            selected[pkg.PackageId] = pkg;
        }

        // Expand paired WinAppSDK / Reactor groups so paired versions never drift apart.
        foreach (var (first, second) in PairedGroups)
        {
            DevNuGetPackageItem? hit = null;
            if (selected.TryGetValue(first, out var hitFirst)) hit = hitFirst;
            else if (selected.TryGetValue(second, out var hitSecond)) hit = hitSecond;
            if (hit is null) continue;

            string targetVersion = hit.LatestVersion;
            foreach (string peer in (string[])[first, second])
            {
                if (!selected.ContainsKey(peer)
                    && centralMap.TryGetValue(peer.ToLowerInvariant(), out var peerInfo)
                    && !string.Equals(peerInfo.Version, targetVersion, StringComparison.OrdinalIgnoreCase))
                {
                    selected[peer] = new DevNuGetPackageItem(
                        peerInfo.PackageId,
                        peerInfo.Version,
                        targetVersion,
                        FormatChannelLabel(peerInfo.Version, targetVersion, isOutdated: true),
                        "Paired",
                        IsOutdated: true,
                        IsExcluded: false,
                        PairedPackageId: hit.PackageId);
                }
            }
        }

        return selected.Values.OrderBy(static p => p.PackageId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ReplacePackageVersion(string propsXml, string packageId, string oldVersion, string newVersion)
    {
        string pattern = "(<PackageVersion\\s+Include=\"" + Regex.Escape(packageId) + "\"\\s+Version=\")" + Regex.Escape(oldVersion) + "\"";
        var matches = Regex.Matches(propsXml, pattern);
        if (matches.Count != 1)
        {
            throw new InvalidOperationException($"Could not uniquely match PackageVersion '{packageId}' ({oldVersion}) in Directory.Packages.props.");
        }

        return Regex.Replace(propsXml, pattern, "${1}" + newVersion + "\"");
    }

    private static string? FindPairedPeer(string packageId, Dictionary<string, (string PackageId, string Version)> centralMap)
    {
        foreach (var (first, second) in PairedGroups)
        {
            if (string.Equals(packageId, first, StringComparison.OrdinalIgnoreCase) && centralMap.ContainsKey(second.ToLowerInvariant()))
            {
                return second;
            }
            if (string.Equals(packageId, second, StringComparison.OrdinalIgnoreCase) && centralMap.ContainsKey(first.ToLowerInvariant()))
            {
                return first;
            }
        }
        return null;
    }

    private static Dictionary<string, (string PackageId, string Version)> ReadCentralPackageMap(string propsPath)
    {
        var map = new Dictionary<string, (string PackageId, string Version)>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(propsPath))
        {
            return map;
        }

        try
        {
            XDocument doc = XDocument.Load(propsPath);
            foreach (XElement el in doc.Descendants().Where(static e => e.Name.LocalName == "PackageVersion"))
            {
                string? id = el.Attribute("Include")?.Value;
                string? ver = el.Attribute("Version")?.Value;
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(ver))
                {
                    map[id.ToLowerInvariant()] = (id, ver);
                }
            }
        }
        catch
        {
        }

        return map;
    }

    private static HashSet<string> ReadExcludedPackageSet(string repoRoot)
    {
        var stateByKey = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string file in Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories))
            {
                if (file.Contains("\\.git\\", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    XDocument doc = XDocument.Load(file);
                    foreach (XElement el in doc.Descendants().Where(static e => e.Name.LocalName == "PackageReference"))
                    {
                        string? id = el.Attribute("Include")?.Value ?? el.Attribute("Update")?.Value;
                        if (string.IsNullOrWhiteSpace(id)) continue;

                        string? excludeRaw = el.Attribute("ExcludeAssets")?.Value
                            ?? el.Elements().FirstOrDefault(static e => e.Name.LocalName == "ExcludeAssets")?.Value;
                        bool isAllExcluded = !string.IsNullOrWhiteSpace(excludeRaw)
                            && excludeRaw.Split([';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
                                .Any(static t => string.Equals(t.Trim(), "all", StringComparison.OrdinalIgnoreCase));

                        string key = id.Trim().ToLowerInvariant();
                        if (!stateByKey.ContainsKey(key))
                        {
                            stateByKey[key] = isAllExcluded;
                        }
                        else if (!isAllExcluded)
                        {
                            stateByKey[key] = false;
                        }
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return stateByKey.Where(static kv => kv.Value).Select(static kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ParseOutdatedVersions(string output, out string? error)
    {
        error = null;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? json = TryExtractJsonObject(output);
        if (json is null)
        {
            error = TrimSnippet(output, 160);
            return map;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
            {
                return map;
            }

            foreach (JsonElement proj in projects.EnumerateArray())
            {
                if (!proj.TryGetProperty("frameworks", out var frameworks) || frameworks.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement fw in frameworks.EnumerateArray())
                {
                    if (!fw.TryGetProperty("topLevelPackages", out var top) || top.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (JsonElement pkg in top.EnumerateArray())
                    {
                        string? id = pkg.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        string? latest = pkg.TryGetProperty("latestVersion", out var latEl) ? latEl.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(latest) && ValidVersionRegex().IsMatch(latest))
                        {
                            string key = id.ToLowerInvariant();
                            if (!map.TryGetValue(key, out string? existing) || ComparePackageVersions(latest, existing) > 0)
                            {
                                map[key] = latest;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        return map;
    }

    private static Dictionary<string, (string PackageId, string Version, HashSet<string> Projects)> ParseAllPackages(
        string output,
        Dictionary<string, (string PackageId, string Version)> centralMap,
        out string? error)
    {
        error = null;
        var result = new Dictionary<string, (string PackageId, string Version, HashSet<string> Projects)>(StringComparer.OrdinalIgnoreCase);
        string? json = TryExtractJsonObject(output);
        if (json is null)
        {
            error = TrimSnippet(output, 160);
            return result;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (JsonElement proj in projects.EnumerateArray())
            {
                string projPath = proj.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? string.Empty : string.Empty;
                string projName = Path.GetFileNameWithoutExtension(projPath).Replace("Aurequo.", string.Empty, StringComparison.OrdinalIgnoreCase);
                if (!proj.TryGetProperty("frameworks", out var frameworks) || frameworks.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement fw in frameworks.EnumerateArray())
                {
                    if (!fw.TryGetProperty("topLevelPackages", out var top) || top.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (JsonElement pkg in top.EnumerateArray())
                    {
                        string? id = pkg.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        string? ver = pkg.TryGetProperty("resolvedVersion", out var vEl) ? vEl.GetString() : null;
                        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(ver)) continue;

                        string key = id.ToLowerInvariant();
                        if (!centralMap.ContainsKey(key)) continue;

                        if (!result.TryGetValue(key, out var existing))
                        {
                            existing = (id, ver, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                            result[key] = existing;
                        }
                        if (!string.IsNullOrWhiteSpace(projName))
                        {
                            existing.Projects.Add(projName);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        return result;
    }

    private async Task<List<(string PackageId, string Version)>> ReadInstalledTemplatePacksAsync(string? repoRoot, CancellationToken ct)
    {
        var packs = new List<(string PackageId, string Version)>();
        DevCliResult res = await _cliRunner("dotnet", ["new", "uninstall"], repoRoot, ct).ConfigureAwait(false);
        string? currentId = null;
        foreach (string line in SplitLines(res.Output))
        {
            var idMatch = TemplateIdLineRegex().Match(line);
            if (idMatch.Success)
            {
                string candidate = idMatch.Groups[1].Value.Trim();
                if (!candidate.StartsWith('(')
                    && !Regex.IsMatch(candidate, "^(Version|Details|Author|Owners|Reserved|NuGetSource|Templates|Uninstall):?$", RegexOptions.IgnoreCase))
                {
                    currentId = candidate;
                }
                continue;
            }

            if (currentId is not null)
            {
                var verMatch = TemplateVersionLineRegex().Match(line);
                if (verMatch.Success)
                {
                    packs.Add((currentId, verMatch.Groups[1].Value.Trim()));
                    currentId = null;
                }
            }
        }

        return packs;
    }

    private async Task<(IReadOnlyList<DevTemplatePackItem> Items, bool HasUpdate, IReadOnlyList<string> Warnings)> CheckTemplatesAsync(
        string repoRoot,
        CancellationToken ct)
    {
        Task<List<(string PackageId, string Version)>> installedTask = ReadInstalledTemplatePacksAsync(repoRoot, ct);
        Task<DevCliResult> checkTask = _cliRunner("dotnet", ["new", "update", "--check-only"], repoRoot, ct);
        await Task.WhenAll(installedTask, checkTask).ConfigureAwait(false);

        var installed = await installedTask.ConfigureAwait(false);
        DevCliResult checkRes = await checkTask.ConfigureAwait(false);

        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        bool hasUpdate = false;
        bool inUpdatesBlock = false;

        foreach (string rawLine in SplitLines(checkRes.Output))
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith("An update for template package", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("The following template packages will be updated:", StringComparison.OrdinalIgnoreCase))
            {
                hasUpdate = true;
                inUpdatesBlock = true;
                continue;
            }

            var warnMatch = TemplateWarningRegex().Match(trimmed);
            if (warnMatch.Success)
            {
                warnings.Add($"{warnMatch.Groups[1].Value}: {warnMatch.Groups[2].Value}");
                continue;
            }

            if (!inUpdatesBlock || string.IsNullOrWhiteSpace(trimmed)) continue;
            if (trimmed.StartsWith("Package", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Use dotnet", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("To update", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var colMatch = TemplateUpdateRowRegex().Match(trimmed);
            if (colMatch.Success)
            {
                updates[colMatch.Groups[1].Value] = colMatch.Groups[3].Value;
                hasUpdate = true;
                continue;
            }

            var pairMatch = TemplateUpdatePairRegex().Match(trimmed);
            if (pairMatch.Success)
            {
                updates[pairMatch.Groups[1].Value] = pairMatch.Groups[2].Value;
                hasUpdate = true;
            }
        }

        var items = new List<DevTemplatePackItem>(installed.Count);
        foreach (var (pkgId, version) in installed)
        {
            bool upd = updates.TryGetValue(pkgId, out string? latest);
            bool hasWarn = warnings.Any(w => w.Contains(pkgId, StringComparison.OrdinalIgnoreCase));
            items.Add(new DevTemplatePackItem(pkgId, version, latest, upd, hasWarn));
        }

        // Include any reported update pack missing from uninstall list
        foreach (var (pkgId, latest) in updates)
        {
            if (items.All(i => !string.Equals(i.PackageId, pkgId, StringComparison.OrdinalIgnoreCase)))
            {
                items.Add(new DevTemplatePackItem(pkgId, "?", latest, true, false));
            }
        }

        return (items, hasUpdate, warnings);
    }

    private async Task<DevSdkStatus> CheckSdkStatusAsync(string repoRoot, string globalJsonPath, CancellationToken ct)
    {
        string? pinned = null;
        if (File.Exists(globalJsonPath))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(globalJsonPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("sdk", out var sdkObj)
                    && sdkObj.TryGetProperty("version", out var vEl))
                {
                    pinned = vEl.GetString();
                }
            }
            catch
            {
            }
        }

        Task<DevCliResult> activeTask = _cliRunner("dotnet", ["--version"], repoRoot, ct);
        Task<DevCliResult> checkTask = _cliRunner("dotnet", ["sdk", "check"], repoRoot, ct);
        await Task.WhenAll(activeTask, checkTask).ConfigureAwait(false);

        string activeSdk = (await activeTask.ConfigureAwait(false)).Output.Trim().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        string rawCheck = (await checkTask.ConfigureAwait(false)).Output;

        bool inSdkTable = false;
        bool activeNeedsUpdate = false;
        var rows = new List<(string Version, string Latest, bool NeedsUpdate)>();
        foreach (string line in SplitLines(rawCheck))
        {
            if (line.StartsWith(".NET SDKs:", StringComparison.OrdinalIgnoreCase))
            {
                inSdkTable = true;
                continue;
            }
            if (line.StartsWith(".NET Runtimes:", StringComparison.OrdinalIgnoreCase))
            {
                inSdkTable = false;
                continue;
            }
            if (!inSdkTable) continue;

            var m = SdkRowRegex().Match(line);
            if (!m.Success) continue;

            string ver = m.Groups[1].Value.Trim();
            string statusText = m.Groups[2].Value.Trim();
            var patchMatch = SdkPatchRegex().Match(statusText);
            bool hasPatch = patchMatch.Success || statusText.Contains("newer", StringComparison.OrdinalIgnoreCase) || statusText.Contains("out of support", StringComparison.OrdinalIgnoreCase);
            string latest = patchMatch.Success ? patchMatch.Groups[1].Value.Trim() : ver;
            if (string.Equals(ver, activeSdk, StringComparison.OrdinalIgnoreCase) && hasPatch)
            {
                activeNeedsUpdate = true;
            }
            rows.Add((ver, latest, hasPatch));
        }

        var installedVersions = rows.Select(static r => r.Version).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int outdatedBands = rows.Count(r => r.NeedsUpdate && !installedVersions.Contains(r.Latest));
        bool installedOk = !string.IsNullOrWhiteSpace(activeSdk);
        string pinText = !string.IsNullOrWhiteSpace(pinned) ? $" (global.json: {pinned})" : string.Empty;
        string summary = !installedOk
            ? ".NET SDK not found"
            : (activeNeedsUpdate || outdatedBands > 0)
                ? $"Active {activeSdk}{pinText} - {outdatedBands} band update(s) available"
                : $"Active {activeSdk}{pinText} - up to date";

        return new DevSdkStatus(installedOk, activeSdk, pinned, activeNeedsUpdate, outdatedBands, summary);
    }

    private static async Task<DevCliResult> DefaultRunCliAsync(
        string exe,
        string[] args,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start '{exe}'.");
        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }
        });

        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);
        string combined = string.IsNullOrWhiteSpace(stderr)
            ? stdout
            : string.IsNullOrWhiteSpace(stdout)
                ? stderr
                : stdout + Environment.NewLine + stderr;

        return new DevCliResult(proc.ExitCode, combined);
    }

    /// <summary>Returns <see langword="true"/> when a NuGet/SemVer version contains a prerelease suffix (ignoring build metadata).</summary>
    public static bool IsPrereleaseVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        int plusIdx = version.IndexOf('+');
        string core = plusIdx >= 0 ? version[..plusIdx] : version;
        return PrereleaseVersionRegex().IsMatch(core);
    }

    /// <summary>Compares two NuGet/SemVer 2.0 versions (returns &lt;0, 0, or &gt;0).</summary>
    public static int ComparePackageVersions(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (!TryParsePackageVersion(left, out var lv) || !TryParsePackageVersion(right, out var rv))
        {
            return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        }

        for (int i = 0; i < 4; i++)
        {
            int cmp = lv.Core[i].CompareTo(rv.Core[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        bool leftIsPre = lv.Prerelease.Length > 0;
        bool rightIsPre = rv.Prerelease.Length > 0;
        if (!leftIsPre && !rightIsPre) return 0;
        if (!leftIsPre) return 1;
        if (!rightIsPre) return -1;

        int minLen = Math.Min(lv.Prerelease.Length, rv.Prerelease.Length);
        for (int i = 0; i < minLen; i++)
        {
            string li = lv.Prerelease[i];
            string ri = rv.Prerelease[i];
            bool liNum = long.TryParse(li, out long ln);
            bool riNum = long.TryParse(ri, out long rn);
            int cmp = (liNum, riNum) switch
            {
                (true, true) => ln.CompareTo(rn),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(li, ri, StringComparison.OrdinalIgnoreCase)
            };
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return lv.Prerelease.Length.CompareTo(rv.Prerelease.Length);
    }

    private static bool TryParsePackageVersion(string version, out (long[] Core, string[] Prerelease) parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        string trimmed = version.Trim();
        int plusIdx = trimmed.IndexOf('+');
        if (plusIdx >= 0)
        {
            trimmed = trimmed[..plusIdx];
        }

        int dashIdx = trimmed.IndexOf('-');
        string corePart = dashIdx >= 0 ? trimmed[..dashIdx] : trimmed;
        string[] preParts = dashIdx >= 0
            ? trimmed[(dashIdx + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries)
            : [];

        string[] coreTokens = corePart.Split('.');
        if (coreTokens.Length is < 3 or > 4)
        {
            return false;
        }

        long[] core = new long[4];
        for (int i = 0; i < coreTokens.Length; i++)
        {
            if (!long.TryParse(coreTokens[i], out core[i]) || core[i] < 0)
            {
                return false;
            }
        }

        parsed = (core, preParts);
        return true;
    }

    /// <summary>
    /// Extracts the first balanced JSON object from CLI output so trailing warnings or stderr lines
    /// appended after the closing brace never break <see cref="JsonDocument.Parse"/>.
    /// </summary>
    private static string? TryExtractJsonObject(string output)
    {
        if (string.IsNullOrEmpty(output))
        {
            return null;
        }

        int start = output.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        int depth = 0;
        bool inString = false;
        bool escaped = false;
        for (int i = start; i < output.Length; i++)
        {
            char c = output[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return output[start..(i + 1)];
                }
            }
        }

        return null;
    }

    private static string[] SplitLines(string text) =>
        text.Split(["\r\n", "\n"], StringSplitOptions.None);

    private static string TrimSnippet(string text, int maxLen)
    {
        string clean = (text ?? string.Empty).Trim();
        return clean.Length <= maxLen ? clean : clean[..maxLen] + "...";
    }

    [GeneratedRegex(@"-[0-9A-Za-z.-]+$")]
    private static partial Regex PrereleaseVersionRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex ValidVersionRegex();

    [GeneratedRegex(@"^\s{3}(\S+)\s*$")]
    private static partial Regex TemplateIdLineRegex();

    [GeneratedRegex(@"^\s{6}Version:\s*(.+)$")]
    private static partial Regex TemplateVersionLineRegex();

    [GeneratedRegex(@"^Failed to check update for\s+([^:]+):\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TemplateWarningRegex();

    [GeneratedRegex(@"^([A-Za-z0-9._-]+)\s+(\S+)\s+(\S+)")]
    private static partial Regex TemplateUpdateRowRegex();

    [GeneratedRegex(@"^([A-Za-z0-9._-]+)::([0-9A-Za-z._-]+)$")]
    private static partial Regex TemplateUpdatePairRegex();

    [GeneratedRegex(@"^\s*(\d+\.\d+\.\d+\S*)\s+(.+?)\s*$")]
    private static partial Regex SdkRowRegex();

    [GeneratedRegex(@"Patch\s+(\S+)\s+is available", RegexOptions.IgnoreCase)]
    private static partial Regex SdkPatchRegex();
}
#endif

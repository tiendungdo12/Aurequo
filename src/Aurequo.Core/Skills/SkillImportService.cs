using Aurequo.Core.Models;
using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Skills;

/// <summary>Installed agent/workspace target where a scanned import skill already exists.</summary>
public sealed record SkillImportInstalledTarget(
    string TargetId,
    SkillAgentTarget AgentTarget,
    string DisplayName,
    bool IsReadOnly);

/// <summary>A skill discovered from a user-provided repository link.</summary>
public sealed record SkillImportCandidate(
    UpstreamSkillEntry Entry,
    string? PluginName,
    bool AlreadyInstalled,
    string Description,
    IReadOnlyList<SkillImportInstalledTarget>? InstalledTargets = null)
{
    /// <summary>Stable identity for an individual source skill, including its source path.</summary>
    public string Key =>
        $"{Entry.SourceHost}:{Entry.SourceRepo}@{Entry.Branch}:{Entry.RelativePath}:{Entry.SkillId}";

    /// <summary>Returns the targets where this skill is already installed.</summary>
    public IReadOnlyList<SkillImportInstalledTarget> EffectiveInstalledTargets =>
        InstalledTargets ?? Array.Empty<SkillImportInstalledTarget>();

    /// <summary>Returns true when this skill is already installed on <paramref name="targetId"/>.</summary>
    public bool IsInstalledOnTarget(string? targetId) =>
        !string.IsNullOrWhiteSpace(targetId) &&
        EffectiveInstalledTargets.Any(t => string.Equals(t.TargetId, targetId, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Outcome of installing one selected import candidate.</summary>
public sealed record SkillImportItemResult(
    string SkillId,
    bool Installed,
    bool Skipped,
    string? Error = null);

/// <summary>Summary of a batch install from a scanned repository.</summary>
public sealed record SkillImportResult(IReadOnlyList<SkillImportItemResult> Items)
{
    /// <summary>Number of skills successfully installed.</summary>
    public int InstalledCount => Items.Count(item => item.Installed);

    /// <summary>Number of selected skills that were already installed and skipped.</summary>
    public int SkippedCount => Items.Count(item => item.Skipped);

    /// <summary>Number of selected skills that could not be installed.</summary>
    public int FailedCount => Items.Count(item => !item.Installed && !item.Skipped);
}

/// <summary>Scans user-provided links and installs only selected skills into one chosen target.</summary>
public sealed class SkillImportService
{
    private readonly ISkillSourceProviderResolver _providers;
    private readonly ISkillsScannerService _scanner;
    private readonly ISkillsSyncService _sync;
    private readonly Func<AppSettings> _settingsProvider;

    /// <summary>Creates a link-import service using source providers and the existing atomic sync pipeline.</summary>
    public SkillImportService(
        ISkillSourceProviderResolver providers,
        ISkillsScannerService scanner,
        ISkillsSyncService sync,
        Func<AppSettings> settingsProvider)
    {
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
    }

    /// <summary>Scans a GitHub/GitLab link and annotates skills that already exist locally.</summary>
    public async Task<IReadOnlyList<SkillImportCandidate>> ScanAsync(
        string link,
        CancellationToken cancellationToken = default)
    {
        if (!SkillSourceUrlParser.TryParse(link, out SkillSourceRef? source, out string? error) || source is null)
        {
            throw new ArgumentException(error ?? "The skill source link is invalid.", nameof(link));
        }

        ISkillSourceProvider provider = _providers.GetProvider(source.Host);
        SkillSourceTree tree = await provider.FetchTreeAsync(source, forceRefresh: true, cancellationToken)
            .ConfigureAwait(false);
        SkillsScanResult installed = await Task.Run(
            () => _scanner.ScanAsync(_settingsProvider(), forceRefresh: false, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        var targetsById = installed.Targets.ToDictionary(t => t.TargetId, StringComparer.OrdinalIgnoreCase);
        var installedSkills = installed.Skills.Where(skill => skill.IsInstalledAnywhere).ToArray();
        var byImportKey = installedSkills
            .GroupBy(skill => ImportKey(
                skill.SourceHost,
                skill.SourceRepo,
                skill.Branch ?? "main",
                skill.RelativeSourcePath,
                skill.Id), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var bySkillId = installedSkills.ToLookup(skill => skill.Id, StringComparer.OrdinalIgnoreCase);

        return tree.Skills
            .OrderBy(skill => skill.PluginName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(skill => skill.SkillId, StringComparer.OrdinalIgnoreCase)
            .Select(skill =>
            {
                string key = ImportKey(
                    source.Host,
                    source.Repo,
                    skill.Branch,
                    skill.RelativePath,
                    skill.SkillId);
                IEnumerable<SkillItem> matchedSkills = byImportKey.TryGetValue(key, out var exactMatches)
                    ? exactMatches.Concat(bySkillId[skill.SkillId])
                    : bySkillId[skill.SkillId];

                var installedTargets = matchedSkills
                    .SelectMany(matched => matched.InstalledPaths.Keys)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(targetId => targetsById.TryGetValue(targetId, out var target)
                        ? new SkillImportInstalledTarget(target.TargetId, target.AgentTarget, target.DisplayName, target.IsReadOnly)
                        : new SkillImportInstalledTarget(targetId, SkillAgentTarget.AntigravityGlobal, targetId, IsReadOnly: false))
                    .OrderBy(t => t.IsReadOnly ? 1 : 0)
                    .ThenBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                return new SkillImportCandidate(
                    skill with { SourceUrl = source.SourceUrl, SourceHost = source.Host },
                    skill.PluginName,
                    installedTargets.Length > 0,
                    string.IsNullOrWhiteSpace(skill.PluginName)
                        ? $"Skill from {source.Repo}"
                        : $"{skill.PluginName} plugin · {source.Repo}",
                    installedTargets);
            })
            .ToArray();
    }

    /// <summary>Installs each selected candidate through the existing staging and atomic-swap service.</summary>
    public async Task<SkillImportResult> InstallAsync(
        IReadOnlyList<SkillImportCandidate> selected,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(target);
        if (target.IsReadOnly)
        {
            throw new InvalidOperationException($"The target '{target.DisplayName}' is read-only.");
        }

        var results = new List<SkillImportItemResult>(selected.Count);
        foreach (SkillImportCandidate candidate in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool alreadyOnTarget = candidate.EffectiveInstalledTargets.Count > 0
                ? candidate.IsInstalledOnTarget(target.TargetId)
                : candidate.AlreadyInstalled;
            if (alreadyOnTarget)
            {
                results.Add(new SkillImportItemResult(candidate.Entry.SkillId, Installed: false, Skipped: true));
                continue;
            }

            UpstreamSkillEntry entry = candidate.Entry;
            try
            {
                var source = new SkillSourceRef(
                    entry.SourceHost,
                    ResolveBaseUrl(entry),
                    entry.SourceRepo,
                    entry.Branch,
                    Subpath: null,
                    entry.SourceUrl ?? ResolveSourceUrl(entry));
                ISkillSourceProvider provider = _providers.GetProvider(entry.SourceHost);
                SkillManifest? manifest = await provider.FetchManifestAsync(source, entry, cancellationToken)
                    .ConfigureAwait(false);

                var skill = new SkillItem
                {
                    Id = entry.SkillId,
                    Name = string.IsNullOrWhiteSpace(manifest?.Name) ? entry.SkillId : manifest.Name,
                    Description = string.IsNullOrWhiteSpace(manifest?.Description)
                        ? candidate.Description
                        : manifest.Description,
                    Group = candidate.PluginName ?? "Imported skills",
                    SourceRepo = entry.SourceRepo,
                    SourceHost = entry.SourceHost,
                    SourceUrl = entry.SourceUrl,
                    PluginName = candidate.PluginName,
                    RelativeSourcePath = entry.RelativePath,
                    Branch = entry.Branch,
                    IsProjectCustom = false,
                    IsBuiltIn = false,
                    License = manifest?.License,
                    Compatibility = manifest?.Compatibility,
                    Metadata = manifest?.Metadata ?? new Dictionary<string, string>(),
                    AllowedTools = manifest?.AllowedTools ?? Array.Empty<string>(),
                    MarkdownBody = manifest?.MarkdownBody ?? string.Empty,
                    TargetInstances = [],
                    InstanceStatuses = new Dictionary<string, SkillUpdateStatus>(StringComparer.OrdinalIgnoreCase),
                    InstalledPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    UpstreamTreeSha = entry.TreeSha,
                    UpstreamSkillMdBlobSha = entry.SkillMdBlobSha,
                    UpstreamFiles = entry.Files
                };

                bool installed = await _sync.InstallSkillAsync(skill, target, cancellationToken).ConfigureAwait(false);
                results.Add(new SkillImportItemResult(
                    entry.SkillId,
                    installed,
                    Skipped: false,
                    installed ? null : $"Could not install '{entry.SkillId}' to '{target.DisplayName}'."));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                results.Add(new SkillImportItemResult(entry.SkillId, Installed: false, Skipped: false, exception.Message));
            }
        }

        return new SkillImportResult(results);
    }

    private static string ResolveBaseUrl(UpstreamSkillEntry entry)
    {
        string input = entry.SourceUrl ?? ResolveSourceUrl(entry);
        return SkillSourceUrlParser.TryParse(input, out SkillSourceRef? source, out _)
            ? source!.BaseUrl
            : entry.SourceHost == SkillSourceHost.GitHub ? "https://github.com" : string.Empty;
    }

    private static string ResolveSourceUrl(UpstreamSkillEntry entry) => entry.SourceHost switch
    {
        SkillSourceHost.GitHub => $"https://github.com/{entry.SourceRepo}",
        _ => string.Empty
    };

    private static string ImportKey(
        SkillSourceHost host,
        string repo,
        string branch,
        string relativePath,
        string skillId) =>
        $"{host}:{repo}@{branch}:{relativePath}:{skillId}";
}
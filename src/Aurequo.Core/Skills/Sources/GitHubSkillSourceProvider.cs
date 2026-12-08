using System.Net;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Skills.Sources;

/// <summary>Adapts the cached GitHub Trees registry to the host-neutral skill source contract.</summary>
public sealed class GitHubSkillSourceProvider(IGitHubSkillsRegistryService registry) : ISkillSourceProvider
{

    /// <inheritdoc />
    public SkillSourceHost Host => SkillSourceHost.GitHub;

    /// <inheritdoc />
    public async Task<SkillSourceTree> FetchTreeAsync(
        SkillSourceRef source,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Host != Host)
        {
            throw new ArgumentException("The GitHub provider only accepts GitHub sources.", nameof(source));
        }

        string branch = string.IsNullOrWhiteSpace(source.Branch)
            ? await registry.GetDefaultBranchAsync(source.Repo, cancellationToken).ConfigureAwait(false)
            : source.Branch;
        var resolvedSource = source with { Branch = branch };
        var repo = new SkillSourceRepo
        {
            OwnerRepo = source.Repo,
            Url = source.SourceUrl,
            Branch = branch,
            SkillsSubpath = source.Subpath
        };

        IReadOnlyList<RepoTreeFetchResult> results = await registry
            .RefreshUpstreamAsync([repo], forceRefresh, cancellationToken)
            .ConfigureAwait(false);
        RepoTreeFetchResult? result = results.FirstOrDefault();
        if (result is null)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.InvalidResponse,
                $"GitHub returned no tree result for '{source.Repo}'.");
        }

        if (result.HttpStatusCode is { } statusCode)
        {
            throw CreateStatusException((HttpStatusCode)statusCode, source.Repo);
        }

        if (!string.IsNullOrWhiteSpace(result.WarningMessage) && result.Skills.Count == 0)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.Network,
                result.WarningMessage);
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.WarningMessage))
        {
            warnings.Add(result.WarningMessage);
        }
        if (result.Truncated)
        {
            warnings.Add($"GitHub returned a truncated tree for '{source.Repo}'; missing skills were not inferred from this result.");
        }

        var tree = new SkillSourceTree(
            resolvedSource,
            branch,
            result.Skills.Select(skill => skill with
            {
                SourceHost = Host,
                SourceUrl = source.SourceUrl
            }).ToArray(),
            warnings.Count == 0 ? null : warnings);

        return tree;
    }

    /// <inheritdoc />
    public Task<SkillManifest?> FetchManifestAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);
        return registry.FetchSkillManifestAsync(skill with
        {
            SourceHost = Host,
            SourceUrl = source.SourceUrl
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        if (source.Host != Host || !skill.SourceRepo.Equals(source.Repo, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The selected skill does not belong to this GitHub source.", nameof(skill));
        }

        return await registry.DownloadSkillToStagingAsync(skill with
        {
            SourceHost = Host,
            SourceUrl = source.SourceUrl
        }, stagingDirectory, cancellationToken)
            .ConfigureAwait(false);
    }

    private static SkillSourceException CreateStatusException(HttpStatusCode statusCode, string repo)
    {
        SkillSourceFailureKind kind = statusCode switch
        {
            HttpStatusCode.NotFound => SkillSourceFailureKind.NotFound,
            HttpStatusCode.Unauthorized => SkillSourceFailureKind.Unauthorized,
            HttpStatusCode.Forbidden => SkillSourceFailureKind.Forbidden,
            HttpStatusCode.TooManyRequests => SkillSourceFailureKind.RateLimited,
            _ => SkillSourceFailureKind.InvalidResponse
        };
        return new SkillSourceException(kind, $"GitHub returned {(int)statusCode} for '{repo}'.");
    }
}
using Aurequo.Core.Skills;

namespace Aurequo.Core.Skills.Sources;

/// <summary>Supported upstream skill hosts.</summary>
public enum SkillSourceHost
{
    GitHub,
    GitLab
}

/// <summary>Normalized repository coordinates parsed from a user-provided source URL.</summary>
public sealed record SkillSourceRef(
    SkillSourceHost Host,
    string BaseUrl,
    string Repo,
    string? Branch,
    string? Subpath,
    string SourceUrl);

/// <summary>Resolved repository tree and the skill entries discovered within it.</summary>
public sealed record SkillSourceTree(
    SkillSourceRef Source,
    string ResolvedBranch,
    IReadOnlyList<UpstreamSkillEntry> Skills,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Reason a provider could not fetch or download a source.</summary>
public enum SkillSourceFailureKind
{
    NotFound,
    Unauthorized,
    Forbidden,
    RateLimited,
    Network,
    InvalidResponse
}

/// <summary>Describes a provider failure without converting transient errors into missing-source status.</summary>
public sealed class SkillSourceException : Exception
{
    /// <summary>Creates a typed error for an upstream operation.</summary>
    public SkillSourceException(
        SkillSourceFailureKind kind,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    /// <summary>Gets the failure classification.</summary>
    public SkillSourceFailureKind Kind { get; }
}

/// <summary>Retrieves a repository tree and downloads skill files from one supported host.</summary>
public interface ISkillSourceProvider
{
    /// <summary>Gets the host supported by this provider.</summary>
    SkillSourceHost Host { get; }

    /// <summary>Fetches a repository tree and resolves its default branch when none was supplied.</summary>
    Task<SkillSourceTree> FetchTreeAsync(
        SkillSourceRef source,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    /// <summary>Fetches and parses a candidate's SKILL.md manifest.</summary>
    Task<SkillManifest?> FetchManifestAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        CancellationToken cancellationToken = default);

    /// <summary>Downloads one skill into a caller-owned staging directory.</summary>
    Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default);
}

/// <summary>Resolves provider instances by source host.</summary>
public interface ISkillSourceProviderResolver
{
    /// <summary>Returns the provider for <paramref name="host"/>.</summary>
    ISkillSourceProvider GetProvider(SkillSourceHost host);
}

/// <summary>Immutable provider lookup used by scanning, import, and synchronization services.</summary>
public sealed class SkillSourceProviderResolver : ISkillSourceProviderResolver
{
    private readonly IReadOnlyDictionary<SkillSourceHost, ISkillSourceProvider> _providers;

    /// <summary>Creates a resolver containing exactly one provider for every registered host.</summary>
    public SkillSourceProviderResolver(IEnumerable<ISkillSourceProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToDictionary(provider => provider.Host);
    }

    /// <inheritdoc />
    public ISkillSourceProvider GetProvider(SkillSourceHost host) =>
        _providers.TryGetValue(host, out var provider)
            ? provider
            : throw new NotSupportedException($"No skill source provider is registered for '{host}'.");
}
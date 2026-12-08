using System.Net;
using System.Net.Http.Headers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aurequo.Core.Models;
using Aurequo.Core.Net;
using Aurequo.Core.Security;
using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Skills;

/// <summary>
/// Queries GitHub repository trees directly via the GitHub Trees API (<c>?recursive=1</c>),
/// caches ETags at <c>%LOCALAPPDATA%\Aurequo\skills-tree-cache.json</c>, computes LF-normalized Git Blob SHA-1
/// hashes, and downloads skill files from <c>raw.githubusercontent.com</c> into a staging directory.
/// </summary>
public interface IGitHubSkillsRegistryService
{
    Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    Task<SkillManifest?> FetchSkillManifestAsync(
        UpstreamSkillEntry skill,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default GitHub-direct skills registry implementation.
/// Uses unauthenticated requests by default (60 req/hr with <c>ETag</c>/<c>304 Not Modified</c> optimization)
/// and attaches an optional PAT only from <see cref="Win32CredentialStore.ReadGitHubSkillsPat"/> (or injected provider).
/// </summary>
public sealed class GitHubSkillsRegistryService : IGitHubSkillsRegistryService, IDisposable
{
    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions GitHubJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly Func<string?> _patProvider;
    private readonly TimeSpan _cacheTtl;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private readonly ConcurrentDictionary<string, (string Branch, DateTimeOffset FetchedAtUtc)> _defaultBranches =
        new(StringComparer.OrdinalIgnoreCase);
    private int _disposed;

    public GitHubSkillsRegistryService(
        HttpClient? httpClient = null,
        string? cachePath = null,
        Func<string?>? patProvider = null,
        TimeSpan? cacheTtl = null)
    {
        _http = httpClient ?? SharedHttp.Client;
        _patProvider = patProvider ?? Win32CredentialStore.ReadGitHubSkillsPat;
        _cacheTtl = cacheTtl ?? TimeSpan.FromMinutes(15);

        if (!string.IsNullOrWhiteSpace(cachePath))
        {
            _cachePath = Path.HasExtension(cachePath)
                ? cachePath
                : Path.Combine(cachePath, "skills-tree-cache.json");
        }
        else
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _cachePath = Path.Combine(localAppData, "Aurequo", "skills-tree-cache.json");
        }
    }

    /// <summary>
    /// Computes the Git Blob SHA-1 of <paramref name="rawBytes"/> using LF line-ending normalization for text files
    /// (files containing no <c>0x00</c> bytes) so Windows CRLF checkouts match GitHub tree blob hashes.
    /// </summary>
    public static string ComputeGitBlobSha1Lf(ReadOnlySpan<byte> rawBytes)
    {
        bool isBinary = rawBytes.Contains((byte)0);
        byte[]? rentedNormalized = null;
        ReadOnlySpan<byte> payload = rawBytes;

        if (!isBinary && rawBytes.Contains((byte)'\r'))
        {
            rentedNormalized = new byte[rawBytes.Length];
            int writeIndex = 0;
            for (int i = 0; i < rawBytes.Length; i++)
            {
                byte b = rawBytes[i];
                if (b == (byte)'\r' && i + 1 < rawBytes.Length && rawBytes[i + 1] == (byte)'\n')
                {
                    continue;
                }
                rentedNormalized[writeIndex++] = b;
            }
            payload = rentedNormalized.AsSpan(0, writeIndex);
        }

        return ComputeGitBlobSha1Raw(payload);
    }

    /// <summary>
    /// Computes the raw Git Blob SHA-1 of <paramref name="rawBytes"/> without line-ending normalization.
    /// </summary>
    public static string ComputeGitBlobSha1Raw(ReadOnlySpan<byte> rawBytes)
    {
        byte[] header = Encoding.ASCII.GetBytes($"blob {rawBytes.Length}\0");
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hasher.AppendData(header);
        hasher.AppendData(rawBytes);
        byte[] digest = hasher.GetHashAndReset();
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Computes a skill-relative POSIX path -> LF-normalized Git Blob SHA-1 map for all files in <paramref name="skillDirectory"/>,
    /// excluding Aurequo's own <c>.aurequo-skill.json</c> metadata file.
    /// </summary>
    public static Dictionary<string, string> ComputeLocalFileBlobShas(string skillDirectory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(skillDirectory))
        {
            return result;
        }

        foreach (string file in Directory.GetFiles(skillDirectory, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(skillDirectory, file).Replace('\\', '/');
            if (IsDotPrefixedRelativePath(rel))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(file);
            result[rel] = ComputeGitBlobSha1Lf(bytes);
        }

        return result;
    }

    public async Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(repos);

        var enabledRepos = repos
            .Where(r => r is not null && r.IsEnabled && !string.IsNullOrWhiteSpace(r.OwnerRepo))
            .ToList();

        if (enabledRepos.Count == 0)
        {
            return [];
        }

        var cache = await LoadCacheAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<RepoTreeFetchResult>(enabledRepos.Count);
        var updatedEntries = new Dictionary<string, CachedRepoTree>(StringComparer.OrdinalIgnoreCase);

        foreach (SkillSourceRepo repo in enabledRepos)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string branch = string.IsNullOrWhiteSpace(repo.Branch) ? "main" : repo.Branch.Trim();
            string cacheKey = BuildCacheKey(repo.OwnerRepo, branch, repo.SkillsSubpath);
            cache.Entries.TryGetValue(cacheKey, out CachedRepoTree? cachedEntry);

            if (!forceRefresh &&
                cachedEntry is not null &&
                (DateTimeOffset.UtcNow - cachedEntry.FetchedAtUtc) < _cacheTtl)
            {
                results.Add(new RepoTreeFetchResult(
                    repo.OwnerRepo,
                    branch,
                    cachedEntry.Skills,
                    FromCache: true,
                    NotModified: false,
                    Truncated: cachedEntry.Truncated,
                    WarningMessage: cachedEntry.Truncated
                        ? $"Repository '{repo.OwnerRepo}' tree was truncated by GitHub API."
                        : null));
                continue;
            }

            var fetchOutcome = await FetchRepoTreeAsync(repo, branch, cachedEntry, cancellationToken).ConfigureAwait(false);
            results.Add(fetchOutcome.Result);

            if (fetchOutcome.UpdatedCacheEntry is not null)
            {
                updatedEntries[cacheKey] = fetchOutcome.UpdatedCacheEntry;
            }
        }

        if (updatedEntries.Count > 0)
        {
            await SaveCacheAsync(updatedEntries, cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    public async Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var results = await RefreshUpstreamAsync(repos, forceRefresh, cancellationToken).ConfigureAwait(false);
        return results.SelectMany(r => r.Skills).ToList();
    }

    public async Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerRepo);
        if (!SkillSourceUrlParser.TryParse(ownerRepo, out SkillSourceRef? source, out string? parseError)
            || source is null
            || source.Host != SkillSourceHost.GitHub)
        {
            throw new ArgumentException(parseError ?? "A GitHub owner/repo is required.", nameof(ownerRepo));
        }

        if (_defaultBranches.TryGetValue(source.Repo, out var cached)
            && DateTimeOffset.UtcNow - cached.FetchedAtUtc < _cacheTtl)
        {
            return cached.Branch;
        }

        string[] repoSegments = source.Repo.Split('/');
        string repoPath = string.Join('/', repoSegments.Select(Uri.EscapeDataString));
        string url = $"https://api.github.com/repos/{repoPath}";

        try
        {
            var (response, _) = await SendGitHubWithAnonymousFallbackAsync(
                includeAuth =>
                {
                    var req = CreateGitHubRequest(url, acceptHeader: "application/vnd.github+json", includeAuth: includeAuth);
                    req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                    return req;
                },
                cancellationToken).ConfigureAwait(false);
            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw CreateSourceException(response.StatusCode, source.Repo);
                }

                using JsonDocument document = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                if (!document.RootElement.TryGetProperty("default_branch", out JsonElement branchElement)
                    || string.IsNullOrWhiteSpace(branchElement.GetString()))
                {
                    throw new SkillSourceException(
                        SkillSourceFailureKind.InvalidResponse,
                        $"GitHub did not return a default branch for '{source.Repo}'.");
                }

                string branch = branchElement.GetString()!;
                _defaultBranches[source.Repo] = (branch, DateTimeOffset.UtcNow);
                return branch;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.Network,
                $"Could not reach GitHub while resolving '{source.Repo}'.",
                exception);
        }
    }

    public async Task<SkillManifest?> FetchSkillManifestAsync(
        UpstreamSkillEntry skill,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);

        string repoRelPath = string.IsNullOrWhiteSpace(skill.RelativePath)
            ? "SKILL.md"
            : $"{skill.RelativePath.Trim('/')}/SKILL.md";

        string url = BuildRawGitHubUrl(skill.SourceRepo, skill.Branch, repoRelPath);
        var (response, _) = await SendGitHubWithAnonymousFallbackAsync(
            includeAuth => CreateGitHubRequest(url, acceptHeader: "text/plain", includeAuth: includeAuth),
            cancellationToken).ConfigureAwait(false);
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string markdown = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return SkillManifestParser.ParseContent(markdown, skill.SkillId);
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);

        if (skill.Files.Count == 0)
        {
            throw new InvalidOperationException($"Skill '{skill.SkillId}' from '{skill.SourceRepo}' has no upstream file entries.");
        }

        Directory.CreateDirectory(stagingDirectory);
        var verifiedShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (UpstreamSkillFile file in skill.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string destPath = SkillSafetyGuard.ResolveSafeChildPath(stagingDirectory, file.RelativePath);
            string repoRelPath = string.IsNullOrWhiteSpace(skill.RelativePath)
                ? file.RelativePath
                : $"{skill.RelativePath.Trim('/')}/{file.RelativePath}";

            string url = BuildRawGitHubUrl(skill.SourceRepo, skill.Branch, repoRelPath);
            var (response, _) = await SendGitHubWithAnonymousFallbackAsync(
                includeAuth => CreateGitHubRequest(url, acceptHeader: "application/octet-stream", includeAuth: includeAuth),
                cancellationToken).ConfigureAwait(false);
            using (response)
            {
                response.EnsureSuccessStatusCode();

                byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                string lfSha = ComputeGitBlobSha1Lf(bytes);
                string rawSha = ComputeGitBlobSha1Raw(bytes);
                if (!lfSha.Equals(file.BlobSha, StringComparison.OrdinalIgnoreCase) &&
                    !rawSha.Equals(file.BlobSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Git Blob SHA-1 mismatch for '{file.RelativePath}' in '{skill.SourceRepo}': expected '{file.BlobSha}', computed '{lfSha}'.");
                }

                string? parentDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                await File.WriteAllBytesAsync(destPath, bytes, cancellationToken).ConfigureAwait(false);
                verifiedShas[file.RelativePath] = lfSha;
            }
        }

        return verifiedShas;
    }

    private async Task<(RepoTreeFetchResult Result, CachedRepoTree? UpdatedCacheEntry)> FetchRepoTreeAsync(
        SkillSourceRepo repo,
        string branch,
        CachedRepoTree? cachedEntry,
        CancellationToken cancellationToken)
    {
        string url = $"https://api.github.com/repos/{repo.OwnerRepo}/git/trees/{EscapeBranchPath(branch)}?recursive=1";

        try
        {
            var (response, fellBackToAnonymous) = await SendGitHubWithAnonymousFallbackAsync(
                includeAuth =>
                {
                    var req = CreateGitHubRequest(url, acceptHeader: "application/vnd.github+json", includeAuth: includeAuth);
                    req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                    if (!string.IsNullOrWhiteSpace(cachedEntry?.ETag))
                    {
                        req.Headers.TryAddWithoutValidation("If-None-Match", cachedEntry.ETag);
                    }
                    return req;
                },
                cancellationToken).ConfigureAwait(false);

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotModified && cachedEntry is not null)
                {
                    var refreshed = cachedEntry with { FetchedAtUtc = DateTimeOffset.UtcNow };
                    return (
                        new RepoTreeFetchResult(
                            repo.OwnerRepo,
                            branch,
                            refreshed.Skills,
                            FromCache: true,
                            NotModified: true,
                            Truncated: refreshed.Truncated,
                            WarningMessage: CombineWarnings(
                                fellBackToAnonymous ? InvalidTokenFallbackWarning : null,
                                refreshed.Truncated
                                    ? $"Repository '{repo.OwnerRepo}' tree was truncated by GitHub API."
                                    : null)),
                        refreshed);
                }

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    string rateWarning = $"GitHub API rate limit or access restriction ({(int)response.StatusCode}) for '{repo.OwnerRepo}'.";
                    if (cachedEntry is not null)
                    {
                        return (
                            new RepoTreeFetchResult(
                                repo.OwnerRepo,
                                branch,
                                cachedEntry.Skills,
                                FromCache: true,
                                NotModified: false,
                                Truncated: cachedEntry.Truncated,
                                WarningMessage: $"{rateWarning} Using cached tree.",
                                HttpStatusCode: (int)response.StatusCode),
                            null);
                    }

                    return (
                        new RepoTreeFetchResult(
                            repo.OwnerRepo,
                            branch,
                            [],
                            FromCache: false,
                            NotModified: false,
                            Truncated: false,
                            WarningMessage: rateWarning,
                            HttpStatusCode: (int)response.StatusCode),
                        null);
                }

                if (!response.IsSuccessStatusCode)
                {
                    string httpWarning = response.StatusCode == HttpStatusCode.Unauthorized
                        ? $"GitHub rejected the stored token (HTTP 401) for '{repo.OwnerRepo}'. Update or clear your GitHub token in Settings."
                        : $"GitHub API returned {(int)response.StatusCode} for '{repo.OwnerRepo}'.";
                    if (cachedEntry is not null)
                    {
                        return (
                            new RepoTreeFetchResult(
                                repo.OwnerRepo,
                                branch,
                                cachedEntry.Skills,
                                FromCache: true,
                                NotModified: false,
                                Truncated: cachedEntry.Truncated,
                                WarningMessage: $"{httpWarning} Using cached tree.",
                                HttpStatusCode: (int)response.StatusCode),
                            null);
                    }

                    return (
                        new RepoTreeFetchResult(
                            repo.OwnerRepo,
                            branch,
                            [],
                            FromCache: false,
                            NotModified: false,
                            Truncated: false,
                            WarningMessage: httpWarning,
                            HttpStatusCode: (int)response.StatusCode),
                        null);
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var treeDoc = JsonSerializer.Deserialize<GitHubTreeResponse>(json, GitHubJsonOptions);
                if (treeDoc?.Tree is null)
                {
                    return (
                        new RepoTreeFetchResult(
                            repo.OwnerRepo,
                            branch,
                            cachedEntry?.Skills ?? [],
                            FromCache: cachedEntry is not null,
                            NotModified: false,
                            Truncated: false,
                            WarningMessage: $"Invalid GitHub tree payload for '{repo.OwnerRepo}'."),
                        null);
                }

                var parsedSkills = ParseSkillsFromTree(repo, branch, treeDoc);
                string? etag = ExtractETag(response);
                string? warning = CombineWarnings(
                    fellBackToAnonymous ? InvalidTokenFallbackWarning : null,
                    treeDoc.Truncated
                        ? $"Repository '{repo.OwnerRepo}' tree response was truncated by GitHub API; some skills may be omitted."
                        : null);

                var newCacheEntry = new CachedRepoTree
                {
                    OwnerRepo = repo.OwnerRepo,
                    Branch = branch,
                    SkillsSubpath = repo.SkillsSubpath,
                    ETag = etag,
                    TreeSha = treeDoc.Sha,
                    Truncated = treeDoc.Truncated,
                    FetchedAtUtc = DateTimeOffset.UtcNow,
                    Skills = parsedSkills
                };

                return (
                    new RepoTreeFetchResult(
                        repo.OwnerRepo,
                        branch,
                        parsedSkills,
                        FromCache: false,
                        NotModified: false,
                        Truncated: treeDoc.Truncated,
                        WarningMessage: warning),
                    newCacheEntry);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string warning = $"Failed to query GitHub tree for '{repo.OwnerRepo}': {ex.Message}";
            int? statusCode = ex is HttpRequestException { StatusCode: { } httpStatusCode }
                ? (int)httpStatusCode
                : null;
            if (cachedEntry is not null)
            {
                return (
                    new RepoTreeFetchResult(
                        repo.OwnerRepo,
                        branch,
                        cachedEntry.Skills,
                        FromCache: true,
                        NotModified: false,
                        Truncated: cachedEntry.Truncated,
                        WarningMessage: $"{warning} Using cached tree.",
                        HttpStatusCode: statusCode),
                    null);
            }

            return (
                new RepoTreeFetchResult(
                    repo.OwnerRepo,
                    branch,
                    [],
                    FromCache: false,
                    NotModified: false,
                    Truncated: false,
                    WarningMessage: warning,
                    HttpStatusCode: statusCode),
                null);
        }
    }

    private static IReadOnlyList<UpstreamSkillEntry> ParseSkillsFromTree(
        SkillSourceRepo repo,
        string branch,
        GitHubTreeResponse treeDoc)
    {
        var blobs = treeDoc.Tree!
            .Where(item => string.Equals(item.Type, "blob", StringComparison.OrdinalIgnoreCase) &&
                           !string.IsNullOrWhiteSpace(item.Path) &&
                           !string.IsNullOrWhiteSpace(item.Sha))
            .ToList();

        string? normalizedSubpath = string.IsNullOrWhiteSpace(repo.SkillsSubpath)
            ? null
            : repo.SkillsSubpath.Replace('\\', '/').Trim('/');

        var skillMdBlobs = blobs
            .Where(b => b.Path.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase) ||
                        b.Path.EndsWith("/SKILL.md", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var candidates = new List<(GitHubTreeNode SkillMd, string SkillDirPath, string SkillId)>();
        var seenSkillDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var skillMd in skillMdBlobs)
        {
            string skillDirPath = skillMd.Path.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : skillMd.Path[..^"/SKILL.md".Length];

            if (!seenSkillDirs.Add(skillDirPath))
            {
                continue;
            }

            if (normalizedSubpath is not null)
            {
                bool matchesSubpath =
                    skillDirPath.Equals(normalizedSubpath, StringComparison.OrdinalIgnoreCase) ||
                    skillDirPath.StartsWith(normalizedSubpath + "/", StringComparison.OrdinalIgnoreCase);

                if (!matchesSubpath)
                {
                    continue;
                }
            }

            string skillId = string.IsNullOrEmpty(skillDirPath)
                ? repo.OwnerRepo.Split('/').Last()
                : skillDirPath.Split('/').Last();

            if (skillId.StartsWith('.'))
            {
                continue;
            }

            // Skip paths inside hidden folders unless explicitly permitted by SkillsSubpath
            if (HasDisallowedHiddenSegment(skillDirPath, normalizedSubpath))
            {
                continue;
            }

            candidates.Add((skillMd, skillDirPath, skillId));
        }

        var results = new List<UpstreamSkillEntry>(candidates.Count);
        foreach (var (skillMd, skillDirPath, skillId) in candidates)
        {
            string prefix = string.IsNullOrEmpty(skillDirPath) ? string.Empty : skillDirPath + "/";
            var nestedPrefixes = candidates
                .Select(c => c.SkillDirPath)
                .Where(other => !string.IsNullOrEmpty(other) &&
                                !other.Equals(skillDirPath, StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrEmpty(prefix) || other.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Select(other => other + "/")
                .ToList();

            var files = blobs
                .Where(b => (string.IsNullOrEmpty(prefix) || b.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) &&
                            !nestedPrefixes.Any(np => b.Path.StartsWith(np, StringComparison.OrdinalIgnoreCase)))
                .Select(b =>
                {
                    string rel = string.IsNullOrEmpty(prefix) ? b.Path : b.Path[prefix.Length..];
                    return new UpstreamSkillFile(rel, b.Sha, b.Size ?? 0);
                })
                .Where(f => !string.IsNullOrWhiteSpace(f.RelativePath) &&
                            !IsDotPrefixedRelativePath(f.RelativePath))
                .OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();

            results.Add(new UpstreamSkillEntry
            {
                SkillId = skillId,
                SourceHost = SkillSourceHost.GitHub,
                SourceUrl = $"https://github.com/{repo.OwnerRepo}",
                PluginName = PluginDetector.DetectPluginName(skillDirPath, blobs.Select(blob => blob.Path)),
                SourceRepo = repo.OwnerRepo,
                Branch = branch,
                RelativePath = skillDirPath,
                SkillMdBlobSha = skillMd.Sha,
                TreeSha = treeDoc.Sha,
                Files = files
            });
        }

        return results;
    }

    private static bool IsDotPrefixedRelativePath(string relativePath)
    {
        foreach (string segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.StartsWith('.'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasDisallowedHiddenSegment(string skillDirPath, string? normalizedSubpath)
    {
        if (string.IsNullOrEmpty(skillDirPath))
        {
            return false;
        }

        string remainder = normalizedSubpath is not null &&
                           skillDirPath.StartsWith(normalizedSubpath + "/", StringComparison.OrdinalIgnoreCase)
            ? skillDirPath[(normalizedSubpath.Length + 1)..]
            : skillDirPath;

        return remainder.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(seg => seg.StartsWith('.'));
    }

    private const string InvalidTokenFallbackWarning =
        "Stored GitHub token was rejected (HTTP 401); fetched public repository anonymously. Update or clear your GitHub token in Settings.";

    private async Task<(HttpResponseMessage Response, bool FellBackToAnonymous)> SendGitHubWithAnonymousFallbackAsync(
        Func<bool, HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        bool hasPat = !string.IsNullOrWhiteSpace(_patProvider());
        using HttpRequestMessage initialRequest = requestFactory(hasPat);
        HttpResponseMessage response = await _http.SendAsync(initialRequest, cancellationToken).ConfigureAwait(false);

        if (hasPat && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            using HttpRequestMessage anonymousRequest = requestFactory(false);
            HttpResponseMessage fallbackResponse = await _http.SendAsync(anonymousRequest, cancellationToken).ConfigureAwait(false);
            if (fallbackResponse.IsSuccessStatusCode || fallbackResponse.StatusCode == HttpStatusCode.NotModified)
            {
                response.Dispose();
                return (fallbackResponse, true);
            }

            fallbackResponse.Dispose();
        }

        return (response, false);
    }

    private static string? CombineWarnings(params string?[] warnings)
    {
        var parts = warnings.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray();
        return parts.Length == 0 ? null : string.Join(" ", parts);
    }

    private HttpRequestMessage CreateGitHubRequest(string url, string acceptHeader, bool includeAuth = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Aurequo");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptHeader));

        if (includeAuth)
        {
            string? pat = _patProvider();
            if (!string.IsNullOrWhiteSpace(pat))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat.Trim());
            }
        }

        return request;
    }

    private static SkillSourceException CreateSourceException(HttpStatusCode statusCode, string repo)
    {
        SkillSourceFailureKind kind = statusCode switch
        {
            HttpStatusCode.NotFound => SkillSourceFailureKind.NotFound,
            HttpStatusCode.Unauthorized => SkillSourceFailureKind.Unauthorized,
            HttpStatusCode.Forbidden => SkillSourceFailureKind.Forbidden,
            HttpStatusCode.TooManyRequests => SkillSourceFailureKind.RateLimited,
            _ => SkillSourceFailureKind.InvalidResponse
        };

        string message = statusCode == HttpStatusCode.Unauthorized
            ? $"GitHub rejected the stored token (HTTP 401) while accessing '{repo}'. Update or clear your GitHub token in Settings → Source access tokens."
            : $"GitHub returned {(int)statusCode} while accessing '{repo}'.";

        return new SkillSourceException(kind, message);
    }

    private static string? ExtractETag(HttpResponseMessage response)
    {
        if (response.Headers.ETag is not null)
        {
            return response.Headers.ETag.ToString();
        }

        if (response.Headers.TryGetValues("ETag", out var values))
        {
            return values.FirstOrDefault();
        }

        return null;
    }

    private static string BuildRawGitHubUrl(string ownerRepo, string branch, string repoRelPath)
    {
        string escapedBranch = EscapeBranchPath(branch);
        string escapedPath = string.Join('/', repoRelPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
        return $"https://raw.githubusercontent.com/{ownerRepo}/{escapedBranch}/{escapedPath}";
    }

    private static string EscapeBranchPath(string branch) =>
        string.Join('/', branch.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    private static string BuildCacheKey(string ownerRepo, string branch, string? skillsSubpath) =>
        $"{ownerRepo.Trim().ToLowerInvariant()}@{branch.Trim()}#{(skillsSubpath ?? string.Empty).Replace('\\', '/').Trim('/')}";

    private async Task<SkillsTreeCacheDocument> LoadCacheAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadCacheCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private async Task<SkillsTreeCacheDocument> ReadCacheCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return new SkillsTreeCacheDocument();
            }

            string json = await File.ReadAllTextAsync(_cachePath, cancellationToken).ConfigureAwait(false);
            var doc = JsonSerializer.Deserialize<SkillsTreeCacheDocument>(json, CacheJsonOptions);
            return doc is null
                ? new SkillsTreeCacheDocument()
                : doc with
                {
                    Entries = new Dictionary<string, CachedRepoTree>(doc.Entries, StringComparer.OrdinalIgnoreCase)
                };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new SkillsTreeCacheDocument();
        }
    }

    private async Task SaveCacheAsync(
        IReadOnlyDictionary<string, CachedRepoTree> updatedEntries,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SkillsTreeCacheDocument mergedCache = await ReadCacheCoreAsync(cancellationToken).ConfigureAwait(false);
            foreach (var (key, entry) in updatedEntries)
            {
                mergedCache.Entries[key] = entry;
            }

            string? dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = $"{_cachePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try
            {
                string json = JsonSerializer.Serialize(mergedCache, CacheJsonOptions);
                await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, _cachePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    /// <summary>
    /// Releases internal synchronization resources.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cacheLock.Dispose();
    }

    private sealed record SkillsTreeCacheDocument
    {
        public int SchemaVersion { get; init; } = 1;
        public Dictionary<string, CachedRepoTree> Entries { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record CachedRepoTree
    {
        public required string OwnerRepo { get; init; }
        public required string Branch { get; init; }
        public string? SkillsSubpath { get; init; }
        public string? ETag { get; init; }
        public string? TreeSha { get; init; }
        public bool Truncated { get; init; }
        public DateTimeOffset FetchedAtUtc { get; init; }
        public IReadOnlyList<UpstreamSkillEntry> Skills { get; init; } = [];
    }

    private sealed record GitHubTreeResponse
    {
        [JsonPropertyName("sha")]
        public string? Sha { get; init; }

        [JsonPropertyName("truncated")]
        public bool Truncated { get; init; }

        [JsonPropertyName("tree")]
        public IReadOnlyList<GitHubTreeNode>? Tree { get; init; }
    }

    private sealed record GitHubTreeNode
    {
        [JsonPropertyName("path")]
        public string Path { get; init; } = string.Empty;

        [JsonPropertyName("mode")]
        public string? Mode { get; init; }

        [JsonPropertyName("type")]
        public string Type { get; init; } = string.Empty;

        [JsonPropertyName("sha")]
        public string Sha { get; init; } = string.Empty;

        [JsonPropertyName("size")]
        public long? Size { get; init; }
    }
}

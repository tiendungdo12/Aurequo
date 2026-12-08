using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Aurequo.Core.Net;
using Aurequo.Core.Security;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Skills.Sources;

/// <summary>Fetches GitLab project trees and raw skill files, including self-hosted GitLab instances.</summary>
public sealed class GitLabSkillSourceProvider : ISkillSourceProvider
{
    private const int PageSize = 100;
    private const int MaximumTreePages = 2000;
    private readonly HttpClient _http;
    private readonly Func<string?> _tokenProvider;
    private readonly TimeSpan _cacheTtl;
    private readonly ConcurrentDictionary<string, (SkillSourceTree Tree, DateTimeOffset FetchedAtUtc)> _treeCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates a provider with injectable transport and GitLab token source.</summary>
    public GitLabSkillSourceProvider(
        HttpClient? httpClient = null,
        Func<string?>? tokenProvider = null,
        TimeSpan? cacheTtl = null)
    {
        _http = httpClient ?? SharedHttp.Client;
        _tokenProvider = tokenProvider ?? Win32CredentialStore.ReadGitLabSkillsToken;
        _cacheTtl = cacheTtl ?? TimeSpan.FromMinutes(15);
    }

    /// <inheritdoc />
    public SkillSourceHost Host => SkillSourceHost.GitLab;

    /// <inheritdoc />
    public async Task<SkillSourceTree> FetchTreeAsync(
        SkillSourceRef source,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        string? branch = source.Branch;
        if (string.IsNullOrWhiteSpace(branch))
        {
            branch = await ResolveDefaultBranchAsync(source, cancellationToken).ConfigureAwait(false);
        }

        var resolvedSource = source with { Branch = branch };
        string cacheKey = CacheKey(resolvedSource);
        if (!forceRefresh
            && _treeCache.TryGetValue(cacheKey, out var cached)
            && DateTimeOffset.UtcNow - cached.FetchedAtUtc < _cacheTtl)
        {
            return cached.Tree;
        }

        string encodedProject = Uri.EscapeDataString(source.Repo);
        var nodes = new List<GitLabTreeNode>();
        string? page = "1";
        for (int pageIndex = 0; page is not null && pageIndex < MaximumTreePages; pageIndex++)
        {
            string url = $"{source.BaseUrl.TrimEnd('/')}/api/v4/projects/{encodedProject}/repository/tree"
                + $"?recursive=true&per_page={PageSize}&page={page}&ref={Uri.EscapeDataString(branch)}";
            using HttpResponseMessage response = await SendUrlAsync(url, source.Repo, cancellationToken).ConfigureAwait(false);
            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            GitLabTreeNode[] pageNodes;
            try
            {
                pageNodes = JsonSerializer.Deserialize<GitLabTreeNode[]>(json, JsonOptions) ?? [];
            }
            catch (JsonException exception)
            {
                throw new SkillSourceException(
                    SkillSourceFailureKind.InvalidResponse,
                    $"GitLab returned an invalid repository tree for '{source.Repo}'.",
                    exception);
            }

            nodes.AddRange(pageNodes);
            page = response.Headers.TryGetValues("X-Next-Page", out var nextPageValues)
                ? nextPageValues.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                : null;
        }

        if (page is not null)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.InvalidResponse,
                $"GitLab returned too many tree pages for '{source.Repo}'.");
        }

        SkillSourceTree tree = ParseTree(resolvedSource, nodes);
        _treeCache[cacheKey] = (tree, DateTimeOffset.UtcNow);
        return tree;
    }

    /// <inheritdoc />
    public async Task<SkillManifest?> FetchManifestAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        string branch = string.IsNullOrWhiteSpace(source.Branch)
            ? await ResolveDefaultBranchAsync(source, cancellationToken).ConfigureAwait(false)
            : source.Branch;
        string path = $"{skill.RelativePath.TrimEnd('/')}/SKILL.md";
        byte[] content = await FetchRawFileAsync(source, branch, path, cancellationToken).ConfigureAwait(false);
        return SkillManifestParser.ParseContent(System.Text.Encoding.UTF8.GetString(content), skill.SkillId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> DownloadToStagingAsync(
        SkillSourceRef source,
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        if (!skill.SourceRepo.Equals(source.Repo, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(skill.Branch, source.Branch, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The selected skill does not belong to this GitLab source.", nameof(skill));
        }

        string stagingRoot = Path.GetFullPath(stagingDirectory);
        Directory.CreateDirectory(stagingRoot);
        var fileBlobShas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (UpstreamSkillFile file in skill.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSafeRelativePath(file.RelativePath))
            {
                throw new SkillSourceException(
                    SkillSourceFailureKind.InvalidResponse,
                    $"GitLab returned an unsafe file path for skill '{skill.SkillId}'.");
            }

            string outputPath = Path.GetFullPath(Path.Combine(stagingRoot, file.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!outputPath.StartsWith(stagingRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new SkillSourceException(
                    SkillSourceFailureKind.InvalidResponse,
                    $"GitLab returned a file path outside the staging directory for '{skill.SkillId}'.");
            }

            byte[] content = await FetchRawFileAsync(
                source,
                skill.Branch,
                $"{skill.RelativePath.TrimEnd('/')}/{file.RelativePath}",
                cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await File.WriteAllBytesAsync(outputPath, content, cancellationToken).ConfigureAwait(false);
            fileBlobShas[file.RelativePath] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(content);
        }

        return fileBlobShas;
    }

    private async Task<string> ResolveDefaultBranchAsync(SkillSourceRef source, CancellationToken cancellationToken)
    {
        string encodedProject = Uri.EscapeDataString(source.Repo);
        using HttpResponseMessage response = await SendUrlAsync(
            $"{source.BaseUrl.TrimEnd('/')}/api/v4/projects/{encodedProject}",
            source.Repo,
            cancellationToken).ConfigureAwait(false);
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("default_branch", out JsonElement branchElement)
                && !string.IsNullOrWhiteSpace(branchElement.GetString()))
            {
                return branchElement.GetString()!;
            }
        }
        catch (JsonException exception)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.InvalidResponse,
                $"GitLab did not return valid project information for '{source.Repo}'.",
                exception);
        }

        throw new SkillSourceException(
            SkillSourceFailureKind.InvalidResponse,
            $"GitLab did not return a default branch for '{source.Repo}'.");
    }

    private SkillSourceTree ParseTree(SkillSourceRef source, IReadOnlyList<GitLabTreeNode> nodes)
    {
        string[] skillFiles = nodes
            .Where(node => node.Type.Equals("blob", StringComparison.OrdinalIgnoreCase)
                && node.Path.Split('/').Last().Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)
                && IsWithinSubpath(node.Path, source.Subpath)
                && !HasHiddenSegment(node.Path))
            .Select(node => node.Path.Replace('\\', '/').Trim('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var blobByPath = nodes
            .Where(node => node.Type.Equals("blob", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(node => node.Path.Replace('\\', '/').Trim('/'), StringComparer.OrdinalIgnoreCase);

        var skills = new List<UpstreamSkillEntry>(skillFiles.Length);
        foreach (string skillFilePath in skillFiles)
        {
            int lastSlash = skillFilePath.LastIndexOf('/');
            string skillDirectory = lastSlash < 0 ? string.Empty : skillFilePath[..lastSlash];
            string skillPrefix = string.IsNullOrEmpty(skillDirectory) ? string.Empty : skillDirectory + "/";
            var nestedSkillPrefixes = skillFiles
                .Select(file => file[..Math.Max(0, file.LastIndexOf('/'))].TrimEnd('/'))
                .Where(directory => directory.StartsWith(skillPrefix, StringComparison.OrdinalIgnoreCase)
                    && !directory.Equals(skillDirectory, StringComparison.OrdinalIgnoreCase))
                .Where(directory => !string.IsNullOrEmpty(directory))
                .Select(directory => directory + "/")
                .ToArray();

            var files = nodes
                .Where(node => node.Type.Equals("blob", StringComparison.OrdinalIgnoreCase)
                    && node.Path.StartsWith(skillPrefix, StringComparison.OrdinalIgnoreCase)
                    && !nestedSkillPrefixes.Any(prefix => node.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Select(node =>
                {
                    string relative = node.Path[skillPrefix.Length..].Replace('\\', '/');
                    return new UpstreamSkillFile(relative, node.Id, node.Size);
                })
                .Where(file => IsSafeRelativePath(file.RelativePath) && !HasHiddenSegment(file.RelativePath))
                .OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (files.Length == 0 || !blobByPath.TryGetValue(skillFilePath, out var skillManifest))
            {
                continue;
            }

            skills.Add(new UpstreamSkillEntry
            {
                SkillId = string.IsNullOrEmpty(skillDirectory) ? source.Repo.Split('/').Last() : skillDirectory.Split('/').Last(),
                SourceHost = Host,
                SourceUrl = source.SourceUrl,
                PluginName = PluginDetector.DetectPluginName(skillDirectory, nodes.Select(node => node.Path)),
                SourceRepo = source.Repo,
                Branch = source.Branch!,
                RelativePath = skillDirectory,
                SkillMdBlobSha = skillManifest.Id,
                TreeSha = null,
                Files = files
            });
        }

        return new SkillSourceTree(source, source.Branch!, skills);
    }

    private async Task<byte[]> FetchRawFileAsync(
        SkillSourceRef source,
        string branch,
        string path,
        CancellationToken cancellationToken)
    {
        if (!IsSafeRelativePath(path))
        {
            throw new SkillSourceException(SkillSourceFailureKind.InvalidResponse, "The requested GitLab file path is invalid.");
        }

        string project = Uri.EscapeDataString(source.Repo);
        string encodedPath = Uri.EscapeDataString(path);
        string url = $"{source.BaseUrl.TrimEnd('/')}/api/v4/projects/{project}/repository/files/{encodedPath}/raw?ref={Uri.EscapeDataString(branch)}";
        using HttpResponseMessage response = await SendUrlAsync(url, source.Repo, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private HttpRequestMessage CreateRequest(string url, bool includeAuth = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Aurequo");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (includeAuth)
        {
            string? token = _tokenProvider();
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.TryAddWithoutValidation("PRIVATE-TOKEN", token.Trim());
            }
        }
        return request;
    }

    private async Task<HttpResponseMessage> SendUrlAsync(
        string url,
        string repo,
        CancellationToken cancellationToken)
    {
        try
        {
            bool hasToken = !string.IsNullOrWhiteSpace(_tokenProvider());
            using HttpRequestMessage request = CreateRequest(url, includeAuth: hasToken);
            HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (hasToken && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                using HttpRequestMessage anonymousRequest = CreateRequest(url, includeAuth: false);
                HttpResponseMessage fallbackResponse = await _http.SendAsync(anonymousRequest, cancellationToken).ConfigureAwait(false);
                if (fallbackResponse.IsSuccessStatusCode)
                {
                    response.Dispose();
                    return fallbackResponse;
                }

                fallbackResponse.Dispose();
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            HttpStatusCode statusCode = response.StatusCode;
            response.Dispose();
            throw CreateStatusException(statusCode, repo);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            throw new SkillSourceException(
                SkillSourceFailureKind.Network,
                $"Could not reach GitLab while accessing '{repo}'.",
                exception);
        }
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
        string message = statusCode == HttpStatusCode.Unauthorized
            ? $"GitLab rejected the stored token (HTTP 401) for '{repo}'. Update or clear your GitLab token in Settings → Source access tokens."
            : $"GitLab returned {(int)statusCode} for '{repo}'.";
        return new SkillSourceException(kind, message);
    }

    private static void ValidateSource(SkillSourceRef source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Host != SkillSourceHost.GitLab
            || !Uri.TryCreate(source.BaseUrl, UriKind.Absolute, out Uri? baseUri)
            || baseUri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || string.IsNullOrWhiteSpace(source.Repo)
            || source.Repo.Split('/').Any(segment => segment is "." or ".." || segment.Contains('/')))
        {
            throw new ArgumentException("A secure GitLab source URL is required.", nameof(source));
        }
    }

    private static bool IsWithinSubpath(string path, string? subpath)
    {
        if (string.IsNullOrWhiteSpace(subpath))
        {
            return true;
        }
        string normalized = subpath.Replace('\\', '/').Trim('/');
        return path.Equals(normalized, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasHiddenSegment(string path) =>
        path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment.StartsWith('.'));

    private static bool IsSafeRelativePath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && !Path.IsPathRooted(path)
        && path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .All(segment => segment is not "." and not "..");

    private static string CacheKey(SkillSourceRef source) =>
        $"{source.BaseUrl.TrimEnd('/')}|{source.Repo}@{source.Branch}:{source.Subpath ?? "*"}";

    private sealed record GitLabTreeNode
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public long Size { get; init; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
}
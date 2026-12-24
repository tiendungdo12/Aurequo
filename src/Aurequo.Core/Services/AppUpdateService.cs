using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Aurequo.Core.Net;

namespace Aurequo.Core.Services;

/// <summary>
/// Active packaging and distribution channel of the running Aurequo instance.
/// </summary>
public enum AppDistributionChannel
{
    /// <summary>Unpackaged standalone / portable / installer build distributed via GitHub Releases.</summary>
    Standalone,

    /// <summary>Packaged MSIX distributed through the Microsoft Store.</summary>
    MicrosoftStore
}

/// <summary>
/// Status of an application release check against upstream release metadata.
/// </summary>
public enum AppUpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Error
}

/// <summary>
/// Result of checking whether a newer Aurequo application version is available.
/// </summary>
public sealed record AppUpdateCheckResult(
    AppUpdateStatus Status,
    string CurrentVersion,
    string? LatestVersion = null,
    string? ReleaseTitle = null,
    string? ReleaseNotes = null,
    string? ReleaseUrl = null,
    DateTimeOffset? PublishedAt = null,
    DateTimeOffset CheckedAt = default,
    string? ErrorMessage = null);

/// <summary>
/// Checks the official GitHub Releases API for newer Aurequo releases and resolves
/// Store-policy-compliant update actions per distribution channel.
/// </summary>
public sealed class AppUpdateService
{
    public const string DefaultRepoOwner = "tiendungdo12";
    public const string DefaultRepoName = "Aurequo";
    public const string DefaultLatestReleaseApiUrl = $"https://api.github.com/repos/{DefaultRepoOwner}/{DefaultRepoName}/releases/latest";
    public const string DefaultReleasesPageUrl = $"https://github.com/{DefaultRepoOwner}/{DefaultRepoName}/releases";
    public const string DefaultMicrosoftStoreUri = "ms-windows-store://pdp/?productid=9P7GJMTMDXZ3";
    public const string DefaultMicrosoftStoreWebUrl = "https://apps.microsoft.com/detail/9P7GJMTMDXZ3";

    private readonly HttpClient _http;
    private readonly string _latestReleaseApiUrl;

    public AppUpdateService(HttpClient? httpClient = null, string? latestReleaseApiUrl = null)
    {
        _http = httpClient ?? SharedHttp.Client;
        _latestReleaseApiUrl = string.IsNullOrWhiteSpace(latestReleaseApiUrl)
            ? DefaultLatestReleaseApiUrl
            : latestReleaseApiUrl.Trim();
    }

    /// <summary>
    /// Normalizes a version string to a clean display form (<c>vX.Y.Z</c> or preserved prerelease).
    /// </summary>
    public static string NormalizeDisplayVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "v0.0.0";
        }

        string trimmed = raw.Trim();
        if (TryParseSemanticVersion(trimmed, out int major, out int minor, out int patch, out string? pre))
        {
            return string.IsNullOrWhiteSpace(pre)
                ? $"v{major}.{minor}.{patch}"
                : $"v{major}.{minor}.{patch}-{pre}";
        }

        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? $"v{trimmed[1..]}"
            : $"v{trimmed}";
    }

    /// <summary>
    /// Parses SemVer-like strings (<c>1.0.0</c>, <c>v1.2.3-beta.1+build</c>, or 4-part <c>1.0.0.0</c>).
    /// </summary>
    public static bool TryParseSemanticVersion(
        string? raw,
        out int major,
        out int minor,
        out int patch,
        out string? prerelease)
    {
        major = 0;
        minor = 0;
        patch = 0;
        prerelease = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string clean = raw.Trim();
        if (clean.StartsWith('v') || clean.StartsWith('V'))
        {
            clean = clean[1..].Trim();
        }

        int plusIdx = clean.IndexOf('+');
        if (plusIdx >= 0)
        {
            clean = clean[..plusIdx];
        }

        int dashIdx = clean.IndexOf('-');
        string corePart = dashIdx >= 0 ? clean[..dashIdx] : clean;
        string? prePart = dashIdx >= 0 ? clean[(dashIdx + 1)..].Trim() : null;
        if (string.IsNullOrWhiteSpace(prePart))
        {
            prePart = null;
        }

        string[] segments = corePart.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2 || segments.Length > 4)
        {
            return false;
        }

        if (!int.TryParse(segments[0], NumberStyles.None, CultureInfo.InvariantCulture, out major) ||
            !int.TryParse(segments[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor))
        {
            return false;
        }

        if (segments.Length >= 3)
        {
            if (!int.TryParse(segments[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
            {
                return false;
            }
        }

        if (segments.Length == 4)
        {
            // Support 4-part Windows/MSIX assembly version strings; ignore trailing 0 revision.
            if (!int.TryParse(segments[3], NumberStyles.None, CultureInfo.InvariantCulture, out int revision))
            {
                return false;
            }

            if (revision > 0 && prePart is null)
            {
                // Preserve non-zero 4th segment order cleanly by folding via prerelease fallback comparison only if needed.
                prePart = $"rev.{revision}";
            }
        }

        prerelease = prePart;
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="candidateVersion"/> is strictly newer than <paramref name="currentVersion"/>.
    /// </summary>
    public static bool IsNewerVersion(string? currentVersion, string? candidateVersion)
    {
        if (!TryParseSemanticVersion(currentVersion, out int curMaj, out int curMin, out int curPat, out string? curPre) ||
            !TryParseSemanticVersion(candidateVersion, out int candMaj, out int candMin, out int candPat, out string? candPre))
        {
            return false;
        }

        int cmp = candMaj.CompareTo(curMaj);
        if (cmp != 0) return cmp > 0;

        cmp = candMin.CompareTo(curMin);
        if (cmp != 0) return cmp > 0;

        cmp = candPat.CompareTo(curPat);
        if (cmp != 0) return cmp > 0;

        // If core versions match: release (null prerelease) > prerelease (1.1.0 > 1.1.0-beta.1)
        if (curPre is null && candPre is null) return false;
        if (curPre is null) return false;
        if (candPre is null) return true;

        return ComparePrerelease(candPre, curPre) > 0;
    }

    private static int ComparePrerelease(string left, string right)
    {
        string[] leftParts = left.Split('.', StringSplitOptions.RemoveEmptyEntries);
        string[] rightParts = right.Split('.', StringSplitOptions.RemoveEmptyEntries);
        int count = Math.Min(leftParts.Length, rightParts.Length);

        for (int i = 0; i < count; i++)
        {
            bool leftNumOk = int.TryParse(leftParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int leftNum);
            bool rightNumOk = int.TryParse(rightParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int rightNum);

            int diff = (leftNumOk, rightNumOk) switch
            {
                (true, true) => leftNum.CompareTo(rightNum),
                (true, false) => -1, // SemVer: numeric identifiers have lower precedence than non-numeric
                (false, true) => 1,
                _ => string.Compare(leftParts[i], rightParts[i], StringComparison.OrdinalIgnoreCase)
            };

            if (diff != 0) return diff;
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    /// <summary>
    /// Restricts release URLs strictly to HTTPS links under the official Aurequo GitHub repository.
    /// </summary>
    public static string SanitizeReleaseUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return DefaultReleasesPageUrl;
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultReleasesPageUrl;
        }

        bool validHost = uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase);
        if (!validHost)
        {
            return DefaultReleasesPageUrl;
        }

        string expectedPrefix = $"/{DefaultRepoOwner}/{DefaultRepoName}";
        if (!uri.AbsolutePath.Equals(expectedPrefix, StringComparison.OrdinalIgnoreCase) &&
            !uri.AbsolutePath.StartsWith(expectedPrefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultReleasesPageUrl;
        }

        return uri.AbsoluteUri;
    }

    /// <summary>
    /// Resolves the update action URL according to distribution channel.
    /// Microsoft Store builds always open the Store listing URI; Standalone builds open GitHub Releases.
    /// </summary>
    public static string ResolveActionUrl(AppUpdateCheckResult? result, AppDistributionChannel channel) =>
        channel == AppDistributionChannel.MicrosoftStore
            ? DefaultMicrosoftStoreUri
            : SanitizeReleaseUrl(result?.ReleaseUrl);

    private HttpRequestMessage CreateLatestReleaseRequest(string normalizedCurrent, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseApiUrl);
        request.Headers.UserAgent.Clear();
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Aurequo", normalizedCurrent.TrimStart('v')));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    /// <summary>
    /// Queries GitHub Releases for the latest stable release and compares it against <paramref name="currentVersion"/>.
    /// </summary>
    public async Task<AppUpdateCheckResult> CheckForUpdateAsync(
        string currentVersion,
        string? githubToken = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedCurrent = NormalizeDisplayVersion(currentVersion);
        DateTimeOffset checkedAt = DateTimeOffset.UtcNow;

        try
        {
            string? trimmedToken = string.IsNullOrWhiteSpace(githubToken) ? null : githubToken.Trim();
            using HttpRequestMessage initialRequest = CreateLatestReleaseRequest(normalizedCurrent, trimmedToken);
            HttpResponseMessage response = await _http.SendAsync(initialRequest, cancellationToken).ConfigureAwait(false);

            if (trimmedToken is not null &&
                response.StatusCode is HttpStatusCode.Unauthorized
                    or HttpStatusCode.Forbidden
                    or HttpStatusCode.NotFound
                    or HttpStatusCode.BadRequest)
            {
                using HttpRequestMessage anonymousRequest = CreateLatestReleaseRequest(normalizedCurrent, token: null);
                HttpResponseMessage fallbackResponse = await _http.SendAsync(anonymousRequest, cancellationToken).ConfigureAwait(false);
                response.Dispose();
                response = fallbackResponse;
            }

            using HttpResponseMessage finalResponse = response;

            // A repository with no published releases yet returns HTTP 404 from /releases/latest; treat as UpToDate.
            if (finalResponse.StatusCode == HttpStatusCode.NotFound)
            {
                return new AppUpdateCheckResult(
                    Status: AppUpdateStatus.UpToDate,
                    CurrentVersion: normalizedCurrent,
                    ReleaseUrl: DefaultReleasesPageUrl,
                    CheckedAt: checkedAt);
            }

            if (!finalResponse.IsSuccessStatusCode)
            {
                return new AppUpdateCheckResult(
                    Status: AppUpdateStatus.Error,
                    CurrentVersion: normalizedCurrent,
                    ReleaseUrl: DefaultReleasesPageUrl,
                    CheckedAt: checkedAt,
                    ErrorMessage: $"HTTP {(int)finalResponse.StatusCode} ({finalResponse.ReasonPhrase})");
            }

            string payload = await finalResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;

            bool isDraft = root.TryGetProperty("draft", out JsonElement draftProp) && draftProp.ValueKind == JsonValueKind.True;
            bool isPrerelease = root.TryGetProperty("prerelease", out JsonElement preProp) && preProp.ValueKind == JsonValueKind.True;
            if (isDraft || isPrerelease)
            {
                return new AppUpdateCheckResult(
                    Status: AppUpdateStatus.UpToDate,
                    CurrentVersion: normalizedCurrent,
                    ReleaseUrl: DefaultReleasesPageUrl,
                    CheckedAt: checkedAt);
            }

            string? tagName = root.TryGetProperty("tag_name", out JsonElement tagProp) && tagProp.ValueKind == JsonValueKind.String
                ? tagProp.GetString()
                : null;
            string? releaseTitle = root.TryGetProperty("name", out JsonElement nameProp) && nameProp.ValueKind == JsonValueKind.String
                ? nameProp.GetString()
                : null;
            string? releaseBody = root.TryGetProperty("body", out JsonElement bodyProp) && bodyProp.ValueKind == JsonValueKind.String
                ? bodyProp.GetString()
                : null;
            string? htmlUrl = root.TryGetProperty("html_url", out JsonElement urlProp) && urlProp.ValueKind == JsonValueKind.String
                ? urlProp.GetString()
                : null;

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out JsonElement pubProp) &&
                pubProp.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(pubProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedDate))
            {
                publishedAt = parsedDate;
            }

            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new AppUpdateCheckResult(
                    Status: AppUpdateStatus.UpToDate,
                    CurrentVersion: normalizedCurrent,
                    ReleaseUrl: DefaultReleasesPageUrl,
                    CheckedAt: checkedAt);
            }

            string normalizedLatest = NormalizeDisplayVersion(tagName);
            string safeUrl = SanitizeReleaseUrl(htmlUrl);
            bool updateAvailable = IsNewerVersion(normalizedCurrent, tagName);

            return new AppUpdateCheckResult(
                Status: updateAvailable ? AppUpdateStatus.UpdateAvailable : AppUpdateStatus.UpToDate,
                CurrentVersion: normalizedCurrent,
                LatestVersion: normalizedLatest,
                ReleaseTitle: releaseTitle,
                ReleaseNotes: releaseBody,
                ReleaseUrl: safeUrl,
                PublishedAt: publishedAt,
                CheckedAt: checkedAt);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(
                Status: AppUpdateStatus.Error,
                CurrentVersion: normalizedCurrent,
                ReleaseUrl: DefaultReleasesPageUrl,
                CheckedAt: checkedAt,
                ErrorMessage: ex.Message);
        }
    }
}

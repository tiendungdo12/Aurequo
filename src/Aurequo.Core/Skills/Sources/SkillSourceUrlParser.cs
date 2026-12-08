namespace Aurequo.Core.Skills.Sources;

/// <summary>Parses GitHub and GitLab repository links into safe source coordinates.</summary>
public static class SkillSourceUrlParser
{
    /// <summary>Parses owner/repo shorthand and GitHub/GitLab HTTPS repository or tree URLs.</summary>
    public static bool TryParse(string? input, out SkillSourceRef? source, out string? error)
    {
        source = null;
        error = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Enter a repository link or owner/repo.";
            return false;
        }

        string value = input.Trim();
        if (value.Contains("://", StringComparison.Ordinal))
        {
            return TryParseUrl(value, out source, out error);
        }

        if (value.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("www.github.com/", StringComparison.OrdinalIgnoreCase)
            || value.Contains(':')
            || value.Contains('\\'))
        {
            error = "Use a valid HTTPS GitHub or GitLab URL.";
            return false;
        }

        string[] shorthand = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (shorthand.Length != 2 || !TryNormalizeRepo(shorthand, out string repo))
        {
            error = "Repository shorthand must use the owner/repo format.";
            return false;
        }

        source = new SkillSourceRef(
            SkillSourceHost.GitHub,
            "https://github.com",
            repo,
            null,
            null,
            $"https://github.com/{repo}");
        return true;
    }

    private static bool TryParseUrl(string value, out SkillSourceRef? source, out string? error)
    {
        source = null;
        error = null;
        if (ContainsTraversalSegment(value))
        {
            error = "The repository URL contains an invalid path segment.";
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "Source links must be secure HTTPS URLs without credentials, query strings, or fragments.";
            return false;
        }

        string[] segments;
        try
        {
            segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.UnescapeDataString)
                .ToArray();
        }
        catch (UriFormatException)
        {
            error = "The repository URL contains invalid path encoding.";
            return false;
        }

        if (segments.Any(segment => segment is "." or ".."))
        {
            error = "The repository URL contains an invalid path segment.";
            return false;
        }

        bool isGitHub = uri.IdnHost.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.IdnHost.Equals("www.github.com", StringComparison.OrdinalIgnoreCase);
        if (uri.IdnHost.Equals("bitbucket.org", StringComparison.OrdinalIgnoreCase))
        {
            error = "Bitbucket links are not supported. Use GitHub or GitLab.";
            return false;
        }

        return isGitHub
            ? TryParseGitHubUrl(uri, segments, out source, out error)
            : TryParseGitLabUrl(uri, segments, out source, out error);
    }

    private static bool TryParseGitHubUrl(
        Uri uri,
        string[] segments,
        out SkillSourceRef? source,
        out string? error)
    {
        source = null;
        error = null;
        if (segments.Length < 2 || !TryNormalizeRepo(segments.Take(2).ToArray(), out string repo))
        {
            error = "A GitHub link must include an owner and repository name.";
            return false;
        }

        string? branch = null;
        string? subpath = null;
        if (segments.Length > 2)
        {
            if (segments.Length < 4 || !segments[2].Equals("tree", StringComparison.OrdinalIgnoreCase))
            {
                error = "GitHub links may point to a repository or a /tree/<branch>/<folder> path.";
                return false;
            }
            if (!IsValidBranchName(segments[3]))
            {
                error = "The GitHub branch name is invalid.";
                return false;
            }

            branch = segments[3];
            if (segments.Length > 4)
            {
                if (!segments.Skip(4).All(IsValidPathSegment))
                {
                    error = "The GitHub subfolder path is invalid.";
                    return false;
                }
                subpath = string.Join('/', segments.Skip(4));
            }
        }

        source = new SkillSourceRef(
            SkillSourceHost.GitHub,
            uri.GetLeftPart(UriPartial.Authority),
            repo,
            branch,
            subpath,
            BuildSourceUrl(uri, segments));
        return true;
    }

    private static bool TryParseGitLabUrl(
        Uri uri,
        string[] segments,
        out SkillSourceRef? source,
        out string? error)
    {
        source = null;
        error = null;
        int marker = -1;
        for (int index = 0; index + 1 < segments.Length; index++)
        {
            if (segments[index].Equals("-", StringComparison.Ordinal)
                && segments[index + 1].Equals("tree", StringComparison.OrdinalIgnoreCase))
            {
                marker = index;
                break;
            }
        }

        string[] repoSegments = marker >= 0 ? segments.Take(marker).ToArray() : segments;
        if (repoSegments.Length < 2 || !TryNormalizeRepo(repoSegments, out string repo))
        {
            error = "A GitLab link must include a project path such as group/repo.";
            return false;
        }

        string? branch = null;
        string? subpath = null;
        if (marker >= 0)
        {
            if (segments.Length <= marker + 2 || !IsValidBranchName(segments[marker + 2]))
            {
                error = "A GitLab tree link must include a branch after /-/tree/.";
                return false;
            }
            branch = segments[marker + 2];
            string[] subpathSegments = segments.Skip(marker + 3).ToArray();
            if (!subpathSegments.All(IsValidPathSegment))
            {
                error = "The GitLab subfolder path is invalid.";
                return false;
            }
            if (subpathSegments.Length > 0)
            {
                subpath = string.Join('/', subpathSegments);
            }
        }

        source = new SkillSourceRef(
            SkillSourceHost.GitLab,
            uri.GetLeftPart(UriPartial.Authority),
            repo,
            branch,
            subpath,
            BuildSourceUrl(uri, segments));
        return true;
    }

    private static string BuildSourceUrl(Uri uri, IEnumerable<string> segments)
    {
        string path = string.Join('/', segments.Select(Uri.EscapeDataString));
        return $"{uri.GetLeftPart(UriPartial.Authority)}/{path}";
    }

    private static bool TryNormalizeRepo(IEnumerable<string> inputSegments, out string repo)
    {
        string[] segments = inputSegments.ToArray();
        if (segments.Length < 2 || segments.Any(segment => !IsValidPathSegment(segment)))
        {
            repo = string.Empty;
            return false;
        }

        segments[^1] = segments[^1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? segments[^1][..^4]
            : segments[^1];
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment)))
        {
            repo = string.Empty;
            return false;
        }

        repo = string.Join('/', segments);
        return true;
    }

    private static bool ContainsTraversalSegment(string value)
    {
        int authorityStart = value.IndexOf("://", StringComparison.Ordinal);
        int pathStart = authorityStart < 0 ? -1 : value.IndexOf('/', authorityStart + 3);
        if (pathStart < 0)
        {
            return false;
        }

        string rawPath = value[pathStart..].Split('?', '#')[0];
        foreach (string segment in rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string decoded = Uri.UnescapeDataString(segment);
                if (decoded.Split('/').Any(pathSegment => pathSegment is "." or ".."))
                {
                    return true;
                }
            }
            catch (UriFormatException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidPathSegment(string segment) =>
        !string.IsNullOrWhiteSpace(segment)
        && segment is not "." and not ".."
        && segment.All(character => char.IsLetterOrDigit(character) || character is '.' or '_' or '-');

    private static bool IsValidBranchName(string branch) =>
        !string.IsNullOrWhiteSpace(branch)
        && !branch.StartsWith('/')
        && !branch.EndsWith('/')
        && branch.Split('/').All(IsValidPathSegment);
}
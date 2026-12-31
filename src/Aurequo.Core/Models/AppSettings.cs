using System.Text.Json.Serialization;

using Aurequo.Core.Skills;

namespace Aurequo.Core.Models;

/// <summary>
/// Configured local project workspace folder scanned for project-scoped Agent Skills.
/// </summary>
public sealed record WorkspaceFolderEntry
{
    /// <summary>
    /// Absolute directory path of the project workspace root.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Optional user-friendly display name; falls back to folder name when empty.
    /// </summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>
    /// Whether this workspace is actively scanned and offered as an install target.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// Default relative subpath within the workspace for installing skills (default: <c>.agents/skills</c>).
    /// </summary>
    public string PreferredSkillFolder { get; init; } = ".agents/skills";
}

/// <summary>
/// User-managed GitHub repository source for discovering and syncing Agent Skills.
/// </summary>
public sealed record SkillSourceRepo
{
    /// <summary>
    /// Unique identifier for this repository link entry.
    /// </summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// GitHub repository slug in <c>owner/repo</c> format.
    /// </summary>
    public required string OwnerRepo { get; init; }

    /// <summary>
    /// Optional explicit GitHub repository URL.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// Git branch or ref to query via the GitHub Trees API (default: <c>main</c>).
    /// </summary>
    public string Branch { get; init; } = "main";

    /// <summary>
    /// Optional repository-relative directory prefix restricting skill discovery within the repo.
    /// </summary>
    public string? SkillsSubpath { get; init; }

    /// <summary>
    /// Whether this repository link is enabled for upstream discovery and updates.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// Canonical HTTPS URL for the GitHub repository.
    /// </summary>
    [JsonIgnore]
    public string EffectiveUrl => !string.IsNullOrWhiteSpace(Url)
        ? Url
        : $"https://github.com/{OwnerRepo}";

    /// <summary>
    /// Parses user input (<c>owner/repo</c>, <c>https://github.com/owner/repo</c>, or <c>.../tree/{branch}/{subpath}</c>)
    /// into normalized GitHub coordinates.
    /// </summary>
    public static bool TryParseGitHubSource(
        string? input,
        out string ownerRepo,
        out string? branch,
        out string? skillsSubpath)
    {
        ownerRepo = string.Empty;
        branch = null;
        skillsSubpath = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();

        // Check shorthand "owner/repo" (no scheme, no host)
        if (!trimmed.Contains("://", StringComparison.Ordinal) &&
            !trimmed.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("www.github.com/", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = trimmed.Trim('/').Split('/');
            if (parts.Length != 2)
            {
                return false;
            }

            string owner = parts[0].Trim();
            string repo = StripGitSuffix(parts[1].Trim());
            if (!IsValidGitHubSegment(owner) || !IsValidGitHubSegment(repo))
            {
                return false;
            }

            ownerRepo = $"{owner}/{repo}";
            return true;
        }

        string urlCandidate = trimmed.Contains("://", StringComparison.Ordinal)
            ? trimmed
            : $"https://{trimmed}";

        if (HasDotPathSegments(urlCandidate))
        {
            return false;
        }

        if (!Uri.TryCreate(urlCandidate, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
            !uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        string uriOwner = segments[0];
        string uriRepo = StripGitSuffix(segments[1]);
        if (!IsValidGitHubSegment(uriOwner) || !IsValidGitHubSegment(uriRepo))
        {
            return false;
        }

        if (segments.Length > 2)
        {
            if (segments.Length < 4 || !segments[2].Equals("tree", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string parsedBranch = Uri.UnescapeDataString(segments[3]).Trim();
            if (string.IsNullOrWhiteSpace(parsedBranch) ||
                parsedBranch is "." or ".." ||
                parsedBranch.Contains('\\'))
            {
                return false;
            }

            string? parsedSubpath = null;
            if (segments.Length > 4)
            {
                string subpath = string.Join('/', segments.Skip(4).Select(Uri.UnescapeDataString)).Trim('/');
                if (subpath.Contains('\\'))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(subpath))
                {
                    parsedSubpath = subpath;
                }
            }

            branch = parsedBranch;
            skillsSubpath = parsedSubpath;
        }

        ownerRepo = $"{uriOwner}/{uriRepo}";
        return true;
    }

    /// <summary>
    /// Creates a <see cref="SkillSourceRepo"/> from user input, or returns <c>null</c> if the input is invalid.
    /// </summary>
    public static SkillSourceRepo? FromUserInput(
        string? input,
        string? branchOverride = null,
        string? subpathOverride = null,
        bool isEnabled = true)
    {
        if (!TryParseGitHubSource(input, out string ownerRepo, out string? parsedBranch, out string? parsedSubpath))
        {
            return null;
        }

        string branch = !string.IsNullOrWhiteSpace(branchOverride)
            ? branchOverride.Trim()
            : (!string.IsNullOrWhiteSpace(parsedBranch) ? parsedBranch : "main");

        string? subpath = !string.IsNullOrWhiteSpace(subpathOverride)
            ? subpathOverride.Trim().Trim('/')
            : parsedSubpath;

        return new SkillSourceRepo
        {
            Id = Guid.NewGuid().ToString("N"),
            OwnerRepo = ownerRepo,
            Url = $"https://github.com/{ownerRepo}",
            Branch = branch,
            SkillsSubpath = string.IsNullOrWhiteSpace(subpath) ? null : subpath,
            IsEnabled = isEnabled
        };
    }

    private static bool HasDotPathSegments(string urlCandidate)
    {
        int schemeEnd = urlCandidate.IndexOf("://", StringComparison.Ordinal);
        int searchStart = schemeEnd >= 0 ? schemeEnd + 3 : 0;
        int pathStart = urlCandidate.IndexOfAny(['/', '\\', '?', '#'], searchStart);
        if (pathStart < 0 || urlCandidate[pathStart] is '?' or '#')
        {
            return false;
        }

        int queryOrFragmentStart = urlCandidate.IndexOfAny(['?', '#'], pathStart);
        string rawPath = queryOrFragmentStart >= 0
            ? urlCandidate[pathStart..queryOrFragmentStart]
            : urlCandidate[pathStart..];

        const int maxUnescapePasses = 5;
        string current = rawPath;
        for (int pass = 0; pass <= maxUnescapePasses; pass++)
        {
            foreach (string rawSegment in current.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmedSeg = rawSegment.Trim();
                string unescaped = Uri.UnescapeDataString(trimmedSeg).Trim();
                if (trimmedSeg is "." or ".." || unescaped is "." or "..")
                {
                    return true;
                }
            }

            string next = Uri.UnescapeDataString(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return false;
    }

    private static string StripGitSuffix(string repo) =>
        repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && repo.Length > 4
            ? repo[..^4]
            : repo;

    private static bool IsValidGitHubSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment is "." or "..")
        {
            return false;
        }

        foreach (char c in segment)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Per-agent visibility and scanning mode controlled in Settings -&gt; Agents.
/// </summary>
public enum AgentVisibilityMode
{
    /// <summary>
    /// Automatically show and scan when the agent's app folder or config/skills path is detected on disk.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Always show and scan this agent even if no app folder or config file exists yet.
    /// </summary>
    AlwaysShow = 1,

    /// <summary>
    /// Hide from all lists, filters, sync pickers, and tray, and skip scanning this agent.
    /// </summary>
    Hidden = 2
}

/// <summary>
/// Persistent user configuration for Aurequo.
/// Stored atomically as JSON at %LOCALAPPDATA%\Aurequo\settings.json.
/// </summary>
public sealed record AppSettings
{
    /// <summary>
    /// UI Theme mode: "System", "Light", or "Dark".
    /// </summary>
    public string Theme { get; init; } = "System";

    /// <summary>
    /// Window background material: "None (Solid)", "Mica", "Mica Alt", "Acrylic (Base)", "Acrylic (Thin)", or "Glass (Clear Acrylic)".
    /// </summary>
    public string Backdrop { get; init; } = "Mica";

    /// <summary>
    /// Tray widget material. Same labels as <see cref="Backdrop"/>. Defaults to Acrylic (Base) because the widget is a transient popup.
    /// </summary>
    public string WidgetBackdrop { get; init; } = "Acrylic (Base)";

    /// <summary>
    /// Whether window and widget system backdrops remain lit/translucent instead of falling back to a flat solid color when inactive.
    /// </summary>
    public bool KeepBackdropLitWhenInactive { get; init; } = true;

    /// <summary>
    /// Whether clicking the window Close (X) button minimizes/hides to System Tray instead of terminating.
    /// </summary>
    public bool CloseToTray { get; init; } = true;

    /// <summary>
    /// Whether the main window starts minimized to the System Tray on launch.
    /// </summary>
    public bool StartMinimized { get; init; } = false;

    /// <summary>
    /// Whether the application registers in HKCU Run to launch at Windows sign-in.
    /// </summary>
    public bool LaunchAtStartup { get; init; } = false;

    /// <summary>
    /// Manually added project workspace folders scanned for project-local Agent Skills and workspace MCP configs.
    /// </summary>
    public IReadOnlyList<WorkspaceFolderEntry> WorkspaceFolders { get; init; } = [];

    /// <summary>Default destination used when importing an Agent Skill from a source link.</summary>
    public SkillAgentTarget DefaultSkillInstallTarget { get; init; } = SkillAgentTarget.UniversalAgentsGlobal;

    /// <summary>
    /// Whether read-only built-in and bundled agent skills are displayed in the Agent Skills list.
    /// </summary>
    public bool ShowBuiltInAgentSkills { get; init; } = false;

    /// <summary>
    /// Whether read-only built-in and plugin MCP servers are displayed in the MCP Servers list.
    /// </summary>
    public bool ShowBuiltInMcps { get; init; } = false;

    /// <summary>
    /// Whether Windows toast notifications are raised when upstream updates are detected
    /// for MCP servers or Agent Skills.
    /// </summary>
    public bool EnableSkillUpdateNotifications { get; init; } = true;

    /// <summary>
    /// Unified alias for <see cref="EnableSkillUpdateNotifications"/> covering both MCP servers and Agent Skills.
    /// </summary>
    [JsonIgnore]
    public bool EnableUpdateNotifications => EnableSkillUpdateNotifications;

    /// <summary>
    /// Explicit opt-in to anonymous background release checks in standalone builds.
    /// Uses a new key because the old, inactive EnableAppUpdateChecks defaulted to true.
    /// </summary>
    public bool EnableBackgroundAppUpdateChecks { get; init; }

    public DateTimeOffset? LastSuccessfulAppUpdateCheckUtc { get; init; }
    public string? LastNotifiedAppUpdateVersion { get; init; }

    /// <summary>
    /// UI display language setting: "system" (Follow System), "en-US" (English US), or "vi-VN" (Tiếng Việt).
    /// </summary>
    public string Language { get; init; } = "system";

    /// <summary>
    /// When <see langword="true"/>, Aurequo follows the Windows system accent color;
    /// when <see langword="false"/>, <see cref="CustomAccentColor"/> is applied across the app.
    /// </summary>
    public bool UseSystemAccentColor { get; init; } = true;

    /// <summary>
    /// Custom hex accent color (<c>#RRGGBB</c>) used when <see cref="UseSystemAccentColor"/> is <see langword="false"/>.
    /// </summary>
    public string CustomAccentColor { get; init; } = "#0078D4";

    /// <summary>
    /// Seasonal celebration theme mode: "Auto", "None", "NewYear", or "LunarNewYear".
    /// Legacy values (e.g. "Christmas") fall back safely to "Auto".
    /// </summary>
    public string SeasonalTheme { get; init; } = SeasonalThemeResolver.AutoMode;

    /// <summary>
    /// Whether subtle GPU-accelerated seasonal ambient animations (snow, sparkles, blossom petals) are enabled.
    /// </summary>
    public bool EnableSeasonalEffects { get; init; } = true;

    /// <summary>
    /// Per-agent visibility and scanning overrides keyed by canonical agent key
    /// (e.g. <c>"antigravity"</c>, <c>"vscode-insiders"</c>, <c>"jetbrains"</c>, <c>"opencode"</c>, <c>"zed"</c>).
    /// Missing entries default to <see cref="AgentVisibilityMode.Auto"/>.
    /// </summary>
    public IReadOnlyDictionary<string, AgentVisibilityMode> AgentVisibility { get; init; } =
        new Dictionary<string, AgentVisibilityMode>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Legacy flag from the removed onboarding InfoBar (kept for backwards JSON compatibility).
    /// </summary>
    public bool HasDismissedOnboardingBanner { get; init; } = false;

    /// <summary>
    /// Whether the one-time first-run Quick Setup Dialog has been completed or skipped.
    /// Existing installations upgrading from earlier versions default to <see langword="true"/> on load.
    /// </summary>
    public bool HasCompletedInitialSetup { get; init; } = false;

    /// <summary>
    /// Resolves the effective <see cref="AgentVisibilityMode"/> for <paramref name="agentKey"/>.
    /// </summary>
    public AgentVisibilityMode GetAgentVisibility(string? agentKey)
    {
        if (string.IsNullOrWhiteSpace(agentKey) || AgentVisibility is null || AgentVisibility.Count == 0)
        {
            return AgentVisibilityMode.Auto;
        }

        if (AgentVisibility.TryGetValue(agentKey, out AgentVisibilityMode mode))
        {
            return mode;
        }

        foreach (var kv in AgentVisibility)
        {
            if (string.Equals(kv.Key, agentKey, StringComparison.OrdinalIgnoreCase))
            {
                return kv.Value;
            }
        }

        return AgentVisibilityMode.Auto;
    }

    /// <summary>
    /// Default settings instance.
    /// </summary>
    public static AppSettings Default { get; } = new();
}

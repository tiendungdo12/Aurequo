using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Skills;

/// <summary>
/// Supported AI Coding Agent deployment targets for skills.
/// </summary>
public enum SkillAgentTarget
{
    /// <summary>
    /// Google Antigravity global user skills (%USERPROFILE%\.gemini\config\skills).
    /// </summary>
    AntigravityGlobal = 0,

    /// <summary>
    /// OpenAI Codex user skills (%USERPROFILE%\.codex\skills).
    /// </summary>
    OpenAiCodex = 1,

    /// <summary>
    /// Active or configured project workspace skills (e.g. &lt;workspace&gt;\.agents\skills, .github\skills, etc.).
    /// </summary>
    Workspace = 2,

    /// <summary>
    /// Claude Code skills (%USERPROFILE%\.claude\skills).
    /// </summary>
    ClaudeCode = 3,

    /// <summary>
    /// GitHub Copilot user skills (%USERPROFILE%\.copilot\skills).
    /// </summary>
    GitHubCopilot = 4,

    /// <summary>
    /// Cursor user skills (%USERPROFILE%\.cursor\skills).
    /// </summary>
    Cursor = 5,

    /// <summary>
    /// Universal Agents global skills (%USERPROFILE%\.agents\skills).
    /// </summary>
    UniversalAgentsGlobal = 6,

    /// <summary>
    /// OpenCode global user skills (%USERPROFILE%\.config\opencode\skills).
    /// </summary>
    OpenCode = 7
}

/// <summary>
/// Synchronization status of an individual skill on a specific agent target.
/// </summary>
public enum SkillUpdateStatus
{
    /// <summary>
    /// Skill is installed and its content matches upstream repository (latest).
    /// </summary>
    UpToDate,

    /// <summary>
    /// Skill is installed and unmodified locally, and upstream repository has newer content.
    /// </summary>
    UpdateAvailable,

    /// <summary>
    /// Skill exists in upstream repository but is not installed on this target.
    /// </summary>
    NotInstalled,

    /// <summary>
    /// Skill was modified locally compared to its recorded <c>.aurequo-skill.json</c> install baseline.
    /// </summary>
    ModifiedLocally,

    /// <summary>
    /// Skill resides in a read-only built-in, bundled, system, or plugin directory and cannot be modified or removed.
    /// </summary>
    BuiltInReadOnly,

    /// <summary>
    /// Skill exists locally on the target with no matching upstream source (protected internal/custom skill).
    /// </summary>
    ProjectCustomProtected,

    /// <summary>
    /// Skill has upstream provenance metadata, but the skill or repository source is no longer available upstream.
    /// </summary>
    MissingSource
}

/// <summary>
/// Concrete deployment or discovery location for an agent target (global or workspace-scoped).
/// </summary>
public sealed record SkillTargetInstance
{
    /// <summary>
    /// Unique identifier for this target instance (e.g., <c>global:antigravity</c> or <c>workspace:d:\proj|.agents/skills</c>).
    /// </summary>
    public required string TargetId { get; init; }

    /// <summary>
    /// Agent family represented by this target instance.
    /// </summary>
    public required SkillAgentTarget AgentTarget { get; init; }

    /// <summary>
    /// User-facing display label for this target instance.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Absolute directory path containing skill subdirectories.
    /// </summary>
    public required string RootPath { get; init; }

    /// <summary>
    /// Whether this is a user-global directory rather than a workspace folder.
    /// </summary>
    public bool IsGlobal { get; init; }

    /// <summary>
    /// Whether this target is structurally read-only (built-in, system, or plugin managed).
    /// </summary>
    public bool IsReadOnly { get; init; }

    /// <summary>
    /// Associated workspace root path when <see cref="IsGlobal"/> is <c>false</c>.
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Relative skill subdirectory inside a workspace (e.g. <c>.agents/skills</c>, <c>.github/skills</c>).
    /// </summary>
    public string? RelativeSubpath { get; init; }

    /// <summary>
    /// Canonical agent family key used for visibility/auto-detection settings (e.g. <c>antigravity</c>, <c>opencode</c>).
    /// </summary>
    public string AgentKey { get; init; } = string.Empty;

    /// <summary>
    /// Whether this agent's application directory or skills folder was detected on disk.
    /// </summary>
    public bool IsInstalledOrDetected { get; init; } = true;
}

/// <summary>
/// Parsed <c>agentskills.io</c> manifest from a skill's <c>SKILL.md</c>.
/// </summary>
public sealed record SkillManifest
{
    /// <summary>
    /// Skill display name from frontmatter (or fallback skill folder ID).
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Skill description from frontmatter (or fallback summary extracted from Markdown body).
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Optional license string from frontmatter.
    /// </summary>
    public string? License { get; init; }

    /// <summary>
    /// Optional compatibility note from frontmatter.
    /// </summary>
    public string? Compatibility { get; init; }

    /// <summary>
    /// Arbitrary metadata key-value pairs parsed from YAML map or JSON object.
    /// </summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Parsed list of allowed tool identifiers from <c>allowed-tools</c>.
    /// </summary>
    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    /// <summary>
    /// Raw <c>allowed-tools</c> field value when present.
    /// </summary>
    public string? AllowedToolsRaw { get; init; }

    /// <summary>
    /// Markdown instruction body following the YAML frontmatter block.
    /// </summary>
    public string MarkdownBody { get; init; } = string.Empty;

    /// <summary>
    /// Whether a valid YAML frontmatter header was present in <c>SKILL.md</c>.
    /// </summary>
    public bool HasFrontmatter { get; init; }
}

/// <summary>
/// Install-time provenance and LF-normalized file hash manifest persisted at <c>&lt;skillDir&gt;\.aurequo-skill.json</c>.
/// </summary>
public sealed record AurequoSkillMetadata
{
    /// <summary>
    /// Schema version of the metadata manifest.
    /// </summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Source provider used for the upstream skill.</summary>
    public SkillSourceHost SourceHost { get; init; } = SkillSourceHost.GitHub;

    /// <summary>
    /// Skill directory identifier.
    /// </summary>
    public required string SkillId { get; init; }

    /// <summary>
    /// Upstream GitHub repository slug (<c>owner/repo</c>).
    /// </summary>
    public required string SourceRepo { get; init; }

    /// <summary>Canonical source URL, including a self-hosted GitLab authority where applicable.</summary>
    public string? SourceUrl { get; init; }

    /// <summary>Plugin directory name inferred from the source repository tree.</summary>
    public string? PluginName { get; init; }

    /// <summary>
    /// Upstream branch name used when installed/updated.
    /// </summary>
    public string Branch { get; init; } = "main";

    /// <summary>
    /// Repository-relative directory path of the skill.
    /// </summary>
    public required string RelativePath { get; init; }

    /// <summary>
    /// Upstream repository tree SHA at install/update time.
    /// </summary>
    public string? UpstreamTreeSha { get; init; }

    /// <summary>
    /// Upstream LF-normalized Git Blob SHA-1 of <c>SKILL.md</c>.
    /// </summary>
    public string? SkillMdBlobSha { get; init; }

    /// <summary>
    /// Map of skill-relative POSIX file path to LF-normalized Git Blob SHA-1 at install/update time.
    /// </summary>
    public Dictionary<string, string> FileBlobShas { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// UTC timestamp when the skill was installed or last updated by Aurequo.
    /// </summary>
    public DateTimeOffset InstalledAtUtc { get; init; }
}

/// <summary>
/// Single file entry within an upstream GitHub skill directory.
/// </summary>
/// <param name="RelativePath">Skill-relative POSIX path (e.g. <c>SKILL.md</c>, <c>references/guide.md</c>).</param>
/// <param name="BlobSha">Git Blob SHA-1 reported by the GitHub Trees API.</param>
/// <param name="Size">Blob size in bytes reported by GitHub.</param>
public sealed record UpstreamSkillFile(string RelativePath, string BlobSha, long Size);

/// <summary>
/// Discovered upstream skill entry from a GitHub repository tree.
/// </summary>
public sealed record UpstreamSkillEntry
{
    /// <summary>
    /// Skill folder name / identifier.
    /// </summary>
    public required string SkillId { get; init; }

    /// <summary>Provider hosting the upstream skill.</summary>
    public SkillSourceHost SourceHost { get; init; } = SkillSourceHost.GitHub;

    /// <summary>Canonical source URL for the repository.</summary>
    public string? SourceUrl { get; init; }

    /// <summary>Plugin name inferred from a containing <c>.claude-plugin/plugin.json</c>.</summary>
    public string? PluginName { get; init; }

    /// <summary>
    /// GitHub repository slug (<c>owner/repo</c>).
    /// </summary>
    public required string SourceRepo { get; init; }

    /// <summary>
    /// Repository branch.
    /// </summary>
    public required string Branch { get; init; }

    /// <summary>
    /// Repository-relative path to the skill directory containing <c>SKILL.md</c>.
    /// </summary>
    public required string RelativePath { get; init; }

    /// <summary>
    /// Git Blob SHA-1 of <c>SKILL.md</c> in the upstream tree.
    /// </summary>
    public required string SkillMdBlobSha { get; init; }

    /// <summary>
    /// Root tree SHA of the repository snapshot.
    /// </summary>
    public string? TreeSha { get; init; }

    /// <summary>
    /// All blob files belonging to this skill directory.
    /// </summary>
    public IReadOnlyList<UpstreamSkillFile> Files { get; init; } = [];
}

/// <summary>
/// Outcome of querying or reading cached tree data for a single <see cref="Aurequo.Core.Models.SkillSourceRepo"/>.
/// </summary>
public sealed record RepoTreeFetchResult(
    string OwnerRepo,
    string Branch,
    IReadOnlyList<UpstreamSkillEntry> Skills,
    bool FromCache,
    bool NotModified,
    bool Truncated,
    string? WarningMessage = null,
    int? HttpStatusCode = null);

/// <summary>
/// Complete descriptor of an Agent Skill with cross-agent deployment statuses and <c>agentskills.io</c> metadata.
/// </summary>
public sealed record SkillItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Group { get; init; }
    public required string SourceRepo { get; init; }
    public SkillSourceHost SourceHost { get; init; } = SkillSourceHost.GitHub;
    public string? SourceUrl { get; init; }
    public string? PluginName { get; init; }
    public required string RelativeSourcePath { get; init; }
    public string? Branch { get; init; }
    public bool IsProjectCustom { get; init; }
    public bool IsBuiltIn { get; init; }

    /// <summary>
    /// Stable key distinguishing skills with identical folder IDs across different source repositories and branches.
    /// </summary>
    public string CatalogKey
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SourceRepo))
            {
                return Id;
            }

            string pathPart = string.IsNullOrWhiteSpace(RelativeSourcePath)
                ? "."
                : RelativeSourcePath.Trim().Trim('/');

            return string.IsNullOrWhiteSpace(Branch)
                ? $"{SourceHost}:{SourceRepo}:{pathPart}:{Id}"
                : $"{SourceHost}:{SourceRepo}@{Branch}:{pathPart}:{Id}";
        }
    }

    // agentskills.io fields
    public string? License { get; init; }
    public string? Compatibility { get; init; }
    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    public string MarkdownBody { get; init; } = string.Empty;

    // Multi-target instance tracking
    public IReadOnlyList<SkillTargetInstance> TargetInstances { get; init; } = [];
    public IReadOnlyDictionary<string, SkillUpdateStatus> InstanceStatuses { get; init; } =
        new Dictionary<string, SkillUpdateStatus>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> InstalledPaths { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // Upstream metadata for imported skills and selected-source updates.
    public string? UpstreamTreeSha { get; init; }
    public string? UpstreamSkillMdBlobSha { get; init; }
    public IReadOnlyList<UpstreamSkillFile> UpstreamFiles { get; init; } = [];

    /// <summary>
    /// Looks up the status for a specific <see cref="SkillTargetInstance.TargetId"/>.
    /// </summary>
    public SkillUpdateStatus GetStatus(string targetId) =>
        InstanceStatuses.TryGetValue(targetId, out var status) ? status : SkillUpdateStatus.NotInstalled;

    /// <summary>
    /// Convenience helper indicating if this skill is installed on at least one target.
    /// </summary>
    public bool IsInstalledAnywhere =>
        InstanceStatuses.Values.Any(s => s is
            SkillUpdateStatus.UpToDate or
            SkillUpdateStatus.UpdateAvailable or
            SkillUpdateStatus.ModifiedLocally or
            SkillUpdateStatus.BuiltInReadOnly or
            SkillUpdateStatus.ProjectCustomProtected or
            SkillUpdateStatus.MissingSource);

    /// <summary>
    /// Convenience helper indicating if an update is available on any installed target.
    /// </summary>
    public bool HasUpdateAvailable =>
        InstanceStatuses.Values.Any(s => s == SkillUpdateStatus.UpdateAvailable);
}

/// <summary>
/// Overall scan result from <see cref="ISkillsScannerService"/>.
/// </summary>
public sealed record SkillsScanResult
{
    public required IReadOnlyList<SkillItem> Skills { get; init; }
    public IReadOnlyList<SkillTargetInstance> Targets { get; init; } = [];
    public required DateTimeOffset ScannedAt { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public int TotalSkills => Skills.Count;
    public int InstalledSkillsCount => Skills.Count(s => s.IsInstalledAnywhere);
    public int UpdateAvailableCount => Skills.Count(s => s.HasUpdateAvailable);
    public int MissingSourceCount => Skills.Count(s =>
        s.InstanceStatuses.Values.Any(status => status == SkillUpdateStatus.MissingSource));

    public int CustomSkillsCount => Skills.Count(s => s.IsProjectCustom);
    public int BuiltInSkillsCount => Skills.Count(s => s.IsBuiltIn);
}

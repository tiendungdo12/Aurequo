using Aurequo.Core.Mcp;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Models;

/// <summary>
/// Canonical descriptor of a supported AI coding agent, IDE, or editor managed by Aurequo.
/// </summary>
public sealed record AgentCatalogEntry(
    string Key,
    string DisplayName,
    bool SupportsMcp,
    bool SupportsSkills,
    string? McpTargetId,
    string? SkillTargetId,
    McpAgentTarget? McpAgentTarget,
    SkillAgentTarget? SkillAgentTarget);

/// <summary>
/// Live detection and visibility status for a single entry in <see cref="AgentCatalog"/>.
/// </summary>
public sealed record AgentDetectionStatus(
    AgentCatalogEntry Entry,
    bool IsDetected,
    AgentVisibilityMode ConfiguredMode,
    bool IsVisible,
    string? McpConfigPath,
    string? SkillsRootPath);

/// <summary>
/// Single source of truth for supported global agents, installation/config detection probes,
/// and <see cref="AgentVisibilityMode"/> resolution.
/// </summary>
public static class AgentCatalog
{
    public const string KeyAntigravity = "antigravity";
    public const string KeyCodex = "codex";
    public const string KeyCopilot = "copilot";
    public const string KeyClaudeCode = "claude-code";
    public const string KeyVsCode = "vscode";
    public const string KeyVsCodeInsiders = "vscode-insiders";
    public const string KeyCursor = "cursor";
    public const string KeyClaudeDesktop = "claude-desktop";
    public const string KeyJetBrains = "jetbrains";
    public const string KeyOpenCode = "opencode";
    public const string KeyZed = "zed";
    public const string KeyVisualStudio = "visual-studio";
    public const string KeyUniversalAgents = "agents";

    /// <summary>
    /// Ordered list of all supported global agents/IDEs shown in Settings -&gt; Agents.
    /// </summary>
    public static IReadOnlyList<AgentCatalogEntry> All { get; } =
    [
        new(KeyAntigravity, "Antigravity", true, true, "global:antigravity", "global:antigravity", McpAgentTarget.Antigravity, SkillAgentTarget.AntigravityGlobal),
        new(KeyCodex, "OpenAI Codex", true, true, "global:codex", "global:codex", McpAgentTarget.OpenAiCodex, SkillAgentTarget.OpenAiCodex),
        new(KeyCopilot, "GitHub Copilot", true, true, "global:copilot", "global:copilot", McpAgentTarget.GitHubCopilot, SkillAgentTarget.GitHubCopilot),
        new(KeyClaudeCode, "Claude Code", true, true, "global:claude-code", "global:claude", McpAgentTarget.ClaudeCode, SkillAgentTarget.ClaudeCode),
        new(KeyVsCode, "VS Code", true, false, "global:vscode", null, McpAgentTarget.VsCode, null),
        new(KeyVsCodeInsiders, "VS Code Insiders", true, false, "global:vscode-insiders", null, McpAgentTarget.VsCodeInsiders, null),
        new(KeyCursor, "Grok Build", true, true, "global:cursor", "global:cursor", McpAgentTarget.Cursor, SkillAgentTarget.Cursor),
        new(KeyClaudeDesktop, "Claude Desktop", true, false, "global:claude-desktop", null, McpAgentTarget.ClaudeDesktop, null),
        new(KeyJetBrains, "JetBrains", true, false, "global:jetbrains", null, McpAgentTarget.JetBrains, null),
        new(KeyOpenCode, "OpenCode", true, true, "global:opencode", "global:opencode", McpAgentTarget.OpenCode, SkillAgentTarget.OpenCode),
        new(KeyZed, "Zed", true, false, "global:zed", null, McpAgentTarget.Zed, null),
        new(KeyVisualStudio, "Visual Studio", true, false, "global:visual-studio", null, McpAgentTarget.VisualStudio, null),
        new(KeyUniversalAgents, "Universal Agents (.agents)", false, true, null, "global:agents", null, SkillAgentTarget.UniversalAgentsGlobal)
    ];

    /// <summary>
    /// Maps an <see cref="McpAgentTarget"/> to its canonical agent key (or empty string for workspace targets).
    /// </summary>
    public static string GetAgentKey(McpAgentTarget target) => target switch
    {
        McpAgentTarget.Antigravity or McpAgentTarget.AntigravityPlugin => KeyAntigravity,
        McpAgentTarget.OpenAiCodex => KeyCodex,
        McpAgentTarget.GitHubCopilot => KeyCopilot,
        McpAgentTarget.ClaudeCode => KeyClaudeCode,
        McpAgentTarget.VsCode => KeyVsCode,
        McpAgentTarget.VsCodeInsiders => KeyVsCodeInsiders,
        McpAgentTarget.Cursor => KeyCursor,
        McpAgentTarget.ClaudeDesktop => KeyClaudeDesktop,
        McpAgentTarget.JetBrains => KeyJetBrains,
        McpAgentTarget.OpenCode => KeyOpenCode,
        McpAgentTarget.Zed => KeyZed,
        McpAgentTarget.VisualStudio => KeyVisualStudio,
        _ => string.Empty
    };

    /// <summary>
    /// Maps a <see cref="SkillAgentTarget"/> to its canonical agent key (or empty string for workspace targets).
    /// </summary>
    public static string GetAgentKey(SkillAgentTarget target) => target switch
    {
        SkillAgentTarget.AntigravityGlobal => KeyAntigravity,
        SkillAgentTarget.OpenAiCodex => KeyCodex,
        SkillAgentTarget.GitHubCopilot => KeyCopilot,
        SkillAgentTarget.ClaudeCode => KeyClaudeCode,
        SkillAgentTarget.Cursor => KeyCursor,
        SkillAgentTarget.UniversalAgentsGlobal => KeyUniversalAgents,
        SkillAgentTarget.OpenCode => KeyOpenCode,
        _ => string.Empty
    };

    /// <summary>
    /// Resolves effective paths without leaking host AppData/LocalAppData into hermetic test environments
    /// when a test specifies <paramref name="userProfileOverride"/>.
    /// </summary>
    public static (string UserProfile, string AppData, string LocalAppData) ResolveEffectiveEnvironment(
        string? userProfileOverride = null,
        string? appDataOverride = null,
        string? localAppDataOverride = null)
    {
        bool isolated = !string.IsNullOrWhiteSpace(userProfileOverride) || !string.IsNullOrWhiteSpace(appDataOverride);
        string userProfile = McpSafetyGuard.ResolveUserProfile(userProfileOverride);
        string appData = !string.IsNullOrWhiteSpace(appDataOverride)
            ? McpSafetyGuard.NormalizePath(appDataOverride)
            : isolated
                ? Path.Combine(userProfile, ".isolated-roaming-appdata")
                : McpSafetyGuard.ResolveAppDataDir();
        string localAppData = !string.IsNullOrWhiteSpace(localAppDataOverride)
            ? McpSafetyGuard.NormalizePath(localAppDataOverride)
            : isolated
                ? Path.Combine(userProfile, ".isolated-local-appdata")
                : McpSafetyGuard.ResolveLocalAppDataDir();

        return (userProfile, appData, localAppData);
    }

    /// <summary>
    /// Resolves OpenCode's preferred MCP config file path (<c>opencode.jsonc</c>, falling back to <c>opencode.json</c> if only that exists).
    /// </summary>
    public static string ResolveOpenCodeConfigPath(string userProfile)
    {
        string dir = Path.Combine(userProfile, ".config", "opencode");
        string jsonc = Path.Combine(dir, "opencode.jsonc");
        if (File.Exists(McpSafetyGuard.ResolveFinalTargetPath(jsonc)))
        {
            return jsonc;
        }

        string json = Path.Combine(dir, "opencode.json");
        if (File.Exists(McpSafetyGuard.ResolveFinalTargetPath(json)))
        {
            return json;
        }

        return jsonc;
    }

    /// <summary>
    /// Resolves Antigravity's active MCP config file path.
    /// </summary>
    public static string ResolveAntigravityConfigPath(string userProfile)
    {
        string canonicalPath = Path.Combine(userProfile, ".gemini", "config", "mcp_config.json");
        if (File.Exists(canonicalPath))
        {
            return canonicalPath;
        }

        string legacyOrSymlinkPath = Path.Combine(userProfile, ".gemini", "antigravity", "mcp_config.json");
        if (File.Exists(legacyOrSymlinkPath))
        {
            return McpSafetyGuard.ResolveFinalTargetPath(legacyOrSymlinkPath);
        }

        return canonicalPath;
    }

    /// <summary>
    /// Probes whether <paramref name="agentKey"/> is installed or configured on disk
    /// by checking both config/skills paths and application data directories.
    /// </summary>
    public static bool IsAgentDetected(
        string agentKey,
        string userProfile,
        string appData,
        string localAppData)
    {
        return agentKey.ToLowerInvariant() switch
        {
            KeyAntigravity => AnyPathExists(
                Path.Combine(userProfile, ".gemini", "antigravity", "mcp_config.json"),
                Path.Combine(userProfile, ".gemini", "config", "mcp_config.json"),
                Path.Combine(userProfile, ".gemini", "config", "skills"),
                Path.Combine(userProfile, ".gemini", "antigravity"),
                Path.Combine(userProfile, ".gemini", "antigravity-insiders"),
                Path.Combine(appData, "Antigravity"),
                Path.Combine(appData, "Antigravity - Insiders"),
                Path.Combine(localAppData, "Programs", "antigravity"),
                Path.Combine(localAppData, "Programs", "antigravity-insiders")),

            KeyCodex => AnyPathExists(
                Path.Combine(userProfile, ".codex", "config.toml"),
                Path.Combine(userProfile, ".codex", "skills"),
                Path.Combine(userProfile, ".codex"),
                Path.Combine(appData, "Codex"),
                Path.Combine(localAppData, "Codex")),

            KeyCopilot => AnyPathExists(
                Path.Combine(userProfile, ".copilot", "mcp-config.json"),
                Path.Combine(userProfile, ".copilot", "skills"),
                Path.Combine(userProfile, ".copilot"),
                Path.Combine(localAppData, "github-copilot"),
                Path.Combine(localAppData, "GitHubCopilotCLI")),

            KeyClaudeCode => AnyPathExists(
                Path.Combine(userProfile, ".claude.json"),
                Path.Combine(userProfile, ".claude", "skills"),
                Path.Combine(userProfile, ".claude")),

            KeyVsCode => AnyPathExists(
                Path.Combine(appData, "Code", "User", "mcp.json"),
                Path.Combine(appData, "Code"),
                Path.Combine(userProfile, ".vscode")),

            KeyVsCodeInsiders => AnyPathExists(
                Path.Combine(appData, "Code - Insiders", "User", "mcp.json"),
                Path.Combine(appData, "Code - Insiders"),
                Path.Combine(userProfile, ".vscode-insiders")),

            KeyCursor => AnyPathExists(
                Path.Combine(userProfile, ".cursor", "mcp.json"),
                Path.Combine(userProfile, ".cursor", "skills"),
                Path.Combine(userProfile, ".cursor"),
                Path.Combine(appData, "Cursor"),
                Path.Combine(localAppData, "Cursor"),
                Path.Combine(userProfile, ".grok")),

            KeyClaudeDesktop => AnyPathExists(
                Path.Combine(appData, "Claude", "claude_desktop_config.json"),
                Path.Combine(appData, "Claude"),
                Path.Combine(localAppData, "Claude")),

            KeyJetBrains => AnyPathExists(
                Path.Combine(userProfile, ".jetbrains", "mcp", "mcp.json"),
                Path.Combine(userProfile, ".jetbrains"),
                Path.Combine(appData, "JetBrains"),
                Path.Combine(localAppData, "JetBrains")),

            KeyOpenCode => AnyPathExists(
                Path.Combine(userProfile, ".config", "opencode", "opencode.jsonc"),
                Path.Combine(userProfile, ".config", "opencode", "opencode.json"),
                Path.Combine(userProfile, ".config", "opencode", "skills"),
                Path.Combine(userProfile, ".config", "opencode"),
                Path.Combine(appData, "ai.opencode.desktop"),
                Path.Combine(localAppData, "Programs", "ai.opencode.desktop.dev"),
                Path.Combine(localAppData, "co.anomaly.opencode")),

            KeyZed => AnyPathExists(
                Path.Combine(appData, "Zed", "settings.json"),
                Path.Combine(appData, "Zed"),
                Path.Combine(localAppData, "Zed"),
                Path.Combine(localAppData, "Programs", "Zed"),
                Path.Combine(localAppData, "Programs", "Zed Preview")),

            KeyVisualStudio => AnyPathExists(
                Path.Combine(userProfile, ".mcp.json"),
                Path.Combine(localAppData, "Microsoft", "VisualStudio")),

            KeyUniversalAgents => AnyPathExists(
                Path.Combine(userProfile, ".agents", "skills"),
                Path.Combine(userProfile, ".agents")),

            _ => false
        };
    }

    /// <summary>
    /// Computes whether an agent should be visible and scanned given its configured mode and detection result.
    /// </summary>
    public static bool IsAgentVisible(AppSettings settings, string agentKey, bool isDetected)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(agentKey))
        {
            return true;
        }

        AgentVisibilityMode mode = settings.GetAgentVisibility(agentKey);
        return mode switch
        {
            AgentVisibilityMode.AlwaysShow => true,
            AgentVisibilityMode.Hidden => false,
            _ => isDetected
        };
    }

    /// <summary>
    /// Evaluates detection and visibility status for every agent in <see cref="All"/>.
    /// </summary>
    public static IReadOnlyList<AgentDetectionStatus> DetectAll(
        AppSettings settings,
        string? userProfileOverride = null,
        string? appDataOverride = null,
        string? localAppDataOverride = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var (userProfile, appData, localAppData) = ResolveEffectiveEnvironment(
            userProfileOverride,
            appDataOverride,
            localAppDataOverride);

        var list = new List<AgentDetectionStatus>(All.Count);
        foreach (AgentCatalogEntry entry in All)
        {
            bool detected = IsAgentDetected(entry.Key, userProfile, appData, localAppData);
            AgentVisibilityMode mode = settings.GetAgentVisibility(entry.Key);
            bool visible = IsAgentVisible(settings, entry.Key, detected);
            string? mcpPath = ResolveMcpConfigPath(entry.Key, userProfile, appData);
            string? skillsPath = ResolveSkillsRootPath(entry.Key, userProfile);
            list.Add(new AgentDetectionStatus(entry, detected, mode, visible, mcpPath, skillsPath));
        }

        return list;
    }

    public static string? ResolveMcpConfigPath(string agentKey, string userProfile, string appData) =>
        agentKey.ToLowerInvariant() switch
        {
            KeyAntigravity => ResolveAntigravityConfigPath(userProfile),
            KeyCodex => Path.Combine(userProfile, ".codex", "config.toml"),
            KeyCopilot => Path.Combine(userProfile, ".copilot", "mcp-config.json"),
            KeyClaudeCode => Path.Combine(userProfile, ".claude.json"),
            KeyVsCode => Path.Combine(appData, "Code", "User", "mcp.json"),
            KeyVsCodeInsiders => Path.Combine(appData, "Code - Insiders", "User", "mcp.json"),
            KeyCursor => Path.Combine(userProfile, ".cursor", "mcp.json"),
            KeyClaudeDesktop => Path.Combine(appData, "Claude", "claude_desktop_config.json"),
            KeyJetBrains => Path.Combine(userProfile, ".jetbrains", "mcp", "mcp.json"),
            KeyOpenCode => ResolveOpenCodeConfigPath(userProfile),
            KeyZed => Path.Combine(appData, "Zed", "settings.json"),
            KeyVisualStudio => Path.Combine(userProfile, ".mcp.json"),
            _ => null
        };

    public static string? ResolveSkillsRootPath(string agentKey, string userProfile) =>
        agentKey.ToLowerInvariant() switch
        {
            KeyAntigravity => Path.Combine(userProfile, ".gemini", "config", "skills"),
            KeyCodex => Path.Combine(userProfile, ".codex", "skills"),
            KeyCopilot => Path.Combine(userProfile, ".copilot", "skills"),
            KeyClaudeCode => Path.Combine(userProfile, ".claude", "skills"),
            KeyCursor => Path.Combine(userProfile, ".cursor", "skills"),
            KeyOpenCode => Path.Combine(userProfile, ".config", "opencode", "skills"),
            KeyUniversalAgents => Path.Combine(userProfile, ".agents", "skills"),
            _ => null
        };

    private static bool AnyPathExists(params string[] candidates)
    {
        foreach (string path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            try
            {
                string resolved = McpSafetyGuard.ResolveFinalTargetPath(path);
                if (File.Exists(resolved) || Directory.Exists(resolved))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore inaccessible paths during passive detection.
            }
        }

        return false;
    }
}

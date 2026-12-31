using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Supported AI coding agents and configuration scopes for MCP servers.
/// </summary>
public enum McpAgentTarget
{
    /// <summary>
    /// Google Antigravity global configuration (<c>~/.gemini/config/mcp_config.json</c>).
    /// </summary>
    Antigravity = 0,

    /// <summary>
    /// OpenAI Codex configuration (<c>~/.codex/config.toml</c>).
    /// </summary>
    OpenAiCodex = 1,

    /// <summary>
    /// GitHub Copilot CLI/Agent configuration (<c>~/.copilot/mcp-config.json</c>).
    /// </summary>
    GitHubCopilot = 2,

    /// <summary>
    /// Claude Code configuration (<c>~/.claude.json</c> root and project-scoped entries).
    /// </summary>
    ClaudeCode = 3,

    /// <summary>
    /// Visual Studio Code MCP configuration (<c>%APPDATA%\Code\User\mcp.json</c> and <c>&lt;workspace&gt;\.vscode\mcp.json</c>).
    /// </summary>
    VsCode = 4,

    /// <summary>
    /// Cursor global MCP configuration (<c>~/.cursor/mcp.json</c>).
    /// </summary>
    Cursor = 5,

    /// <summary>
    /// Claude Desktop configuration (<c>%APPDATA%\Claude\claude_desktop_config.json</c>).
    /// </summary>
    ClaudeDesktop = 6,

    /// <summary>
    /// Project workspace-scoped MCP configuration (<c>.mcp.json</c>, <c>.cursor/mcp.json</c>).
    /// </summary>
    Workspace = 7,

    /// <summary>
    /// Read-only Antigravity plugin MCP configuration (<c>~/.gemini/config/plugins/*/mcp_config.json</c>).
    /// </summary>
    AntigravityPlugin = 8,

    /// <summary>
    /// Visual Studio Code Insiders MCP configuration (<c>%APPDATA%\Code - Insiders\User\mcp.json</c>).
    /// </summary>
    VsCodeInsiders = 9,

    /// <summary>
    /// JetBrains IDEs (Rider, IntelliJ IDEA, etc.) shared MCP configuration (<c>~/.jetbrains/mcp/mcp.json</c>).
    /// </summary>
    JetBrains = 10,

    /// <summary>
    /// OpenCode MCP configuration (<c>~/.config/opencode/opencode.jsonc</c> or <c>opencode.json</c>).
    /// </summary>
    OpenCode = 11,

    /// <summary>
    /// Zed / Zed Preview MCP configuration (<c>%APPDATA%\Zed\settings.json</c> under <c>context_servers</c>).
    /// </summary>
    Zed = 12,

    /// <summary>
    /// Visual Studio global MCP configuration (<c>~/.mcp.json</c>).
    /// </summary>
    VisualStudio = 13
}

/// <summary>
/// Transport protocol used by an MCP server.
/// </summary>
public enum McpTransportKind
{
    /// <summary>
    /// Transport could not be determined from configuration fields.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Local child process communicating over standard input/output.
    /// </summary>
    Stdio = 1,

    /// <summary>
    /// Remote HTTP / Streamable HTTP MCP endpoint.
    /// </summary>
    StreamableHttp = 2,

    /// <summary>
    /// Remote Server-Sent Events (SSE) MCP endpoint.
    /// </summary>
    Sse = 3
}

/// <summary>
/// Effective state of an MCP server on a particular agent target.
/// </summary>
public enum McpTargetEntryState
{
    /// <summary>
    /// Server is not present on this target.
    /// </summary>
    NotInstalled = 0,

    /// <summary>
    /// Server is present in the live config file and enabled.
    /// </summary>
    Enabled = 1,

    /// <summary>
    /// Server is present in the live config file with a native disable flag (e.g. Codex <c>enabled = false</c>).
    /// </summary>
    DisabledNative = 2,

    /// <summary>
    /// Server was disabled via Aurequo stash (<c>mcp-stash.json</c>) and removed from the live config file.
    /// </summary>
    DisabledStashed = 3,

    /// <summary>
    /// Server is a built-in or plugin-managed MCP entry and is locked read-only.
    /// </summary>
    ReadOnlyBuiltIn = 4
}

/// <summary>
/// Canonical representation of a single MCP server configuration, preserving agent-specific fields losslessly.
/// </summary>
public sealed record McpServerDefinition
{
    /// <summary>
    /// Native server key/identifier within its configuration file.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Detected or configured transport kind.
    /// </summary>
    public McpTransportKind Transport { get; init; } = McpTransportKind.Unknown;

    /// <summary>
    /// Executable path or command name for STDIO servers.
    /// </summary>
    public string? Command { get; init; }

    /// <summary>
    /// Command-line arguments for STDIO servers.
    /// </summary>
    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>
    /// Remote endpoint URL for Streamable HTTP or SSE servers.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// Environment variables passed to the MCP server process.
    /// </summary>
    public IReadOnlyDictionary<string, string> Env { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// HTTP headers sent to remote MCP endpoints.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Optional working directory for STDIO server execution.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Optional request or startup timeout in seconds.
    /// </summary>
    public int? TimeoutSeconds { get; init; }

    /// <summary>
    /// Optional native enabled state from the underlying config file (e.g. Codex <c>enabled</c>).
    /// </summary>
    public bool? NativeEnabled { get; init; }

    /// <summary>
    /// Unrecognized agent-specific fields preserved losslessly across read/write round-trips.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> ExtraProperties { get; init; } =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    /// <summary>
    /// Human-readable command or endpoint summary (with secrets unmasked; use <see cref="McpSafetyGuard"/> for UI masking).
    /// </summary>
    [JsonIgnore]
    public string DisplayEndpoint
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Url))
            {
                return Url;
            }

            if (!string.IsNullOrWhiteSpace(Command))
            {
                return Args.Count > 0
                    ? $"{Command} {string.Join(' ', Args)}"
                    : Command;
            }

            return string.Empty;
        }
    }

    /// <summary>
    /// Infers the <see cref="McpTransportKind"/> from explicit transport/type markers, command, or URL.
    /// </summary>
    public static McpTransportKind InferTransport(string? command, string? url, string? rawType = null)
    {
        if (!string.IsNullOrWhiteSpace(rawType))
        {
            string normalized = rawType.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "stdio":
                case "local":
                    return McpTransportKind.Stdio;
                case "sse":
                    return McpTransportKind.Sse;
                case "http":
                case "https":
                case "streamablehttp":
                case "streamable-http":
                case "streamable_http":
                case "remote":
                    return McpTransportKind.StreamableHttp;
            }
        }

        if (!string.IsNullOrWhiteSpace(command))
        {
            return McpTransportKind.Stdio;
        }

        if (!string.IsNullOrWhiteSpace(url))
        {
            if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
            {
                string path = uri.AbsolutePath.TrimEnd('/');
                if (path.EndsWith("/sse", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("sse", StringComparison.OrdinalIgnoreCase))
                {
                    return McpTransportKind.Sse;
                }
            }
            else if (url.TrimEnd('/').EndsWith("/sse", StringComparison.OrdinalIgnoreCase))
            {
                return McpTransportKind.Sse;
            }

            return McpTransportKind.StreamableHttp;
        }

        return McpTransportKind.Unknown;
    }
}

/// <summary>
/// Concrete configuration file target belonging to an AI coding agent or project workspace.
/// </summary>
public sealed record McpTargetInstance
{
    /// <summary>
    /// Stable identifier for this target (e.g. <c>global:antigravity</c>, <c>global:codex</c>, <c>workspace:d:\proj|.mcp.json</c>).
    /// </summary>
    public required string TargetId { get; init; }

    /// <summary>
    /// Agent family represented by this configuration target.
    /// </summary>
    public required McpAgentTarget AgentTarget { get; init; }

    /// <summary>
    /// User-facing label for this target.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Absolute path to the configuration file.
    /// </summary>
    public required string ConfigPath { get; init; }

    /// <summary>
    /// Associated workspace directory path for workspace-scoped targets, or <c>null</c> for user-global targets.
    /// </summary>
    public string? WorkspacePath { get; init; }

    /// <summary>
    /// Whether this target is read-only and must never be mutated.
    /// </summary>
    public bool IsReadOnly { get; init; }

    /// <summary>
    /// Whether the underlying configuration file currently exists on disk.
    /// </summary>
    public bool ExistsOnDisk { get; init; }

    /// <summary>
    /// Canonical agent family key used for visibility/auto-detection settings (e.g. <c>antigravity</c>, <c>zed</c>).
    /// </summary>
    public string AgentKey { get; init; } = string.Empty;

    /// <summary>
    /// Whether this agent's application directory or configuration file was detected on disk.
    /// </summary>
    public bool IsInstalledOrDetected { get; init; } = true;

    /// <summary>
    /// Root section/property name storing MCP servers in this file (<c>mcpServers</c>, <c>servers</c>, or <c>mcp_servers</c>).
    /// </summary>
    public string NativeRootKey { get; init; } = "mcpServers";

    /// <summary>
    /// Optional project key inside Claude Code's <c>~/.claude.json</c> <c>projects</c> object.
    /// </summary>
    public string? ClaudeProjectKey { get; init; }

    /// <summary>
    /// Whether this target is user-global rather than workspace-scoped.
    /// </summary>
    [JsonIgnore]
    public bool IsGlobal => string.IsNullOrWhiteSpace(WorkspacePath);
}

/// <summary>
/// Cross-agent grouped MCP server inventory entry preserving per-target native keys and definitions.
/// </summary>
public sealed record McpInventoryItem
{
    /// <summary>
    /// Canonical normalized identifier shared across grouped targets.
    /// </summary>
    public required string CanonicalId { get; init; }

    /// <summary>
    /// User-facing display name for the grouped MCP server.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Canonical URL or command fingerprint used for cross-agent grouping when server names differ.
    /// </summary>
    public string? Fingerprint { get; init; }

    /// <summary>
    /// Representative server definition selected from the highest-priority active target.
    /// </summary>
    public required McpServerDefinition PrimaryDefinition { get; init; }

    /// <summary>
    /// Whether this inventory item exists solely as a built-in/plugin read-only server.
    /// </summary>
    public bool IsBuiltIn { get; init; }

    /// <summary>
    /// State of this MCP server keyed by <see cref="McpTargetInstance.TargetId"/>.
    /// </summary>
    public IReadOnlyDictionary<string, McpTargetEntryState> TargetStates { get; init; } =
        new Dictionary<string, McpTargetEntryState>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Original native configuration key per <see cref="McpTargetInstance.TargetId"/> so write-backs preserve native naming.
    /// </summary>
    public IReadOnlyDictionary<string, string> NativeKeyByTarget { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Concrete server definition per <see cref="McpTargetInstance.TargetId"/>.
    /// </summary>
    public IReadOnlyDictionary<string, McpServerDefinition> DefinitionsByTarget { get; init; } =
        new Dictionary<string, McpServerDefinition>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Transport kind of <see cref="PrimaryDefinition"/>.
    /// </summary>
    [JsonIgnore]
    public McpTransportKind Transport => PrimaryDefinition.Transport;

    /// <summary>
    /// Returns the state for the specified <paramref name="targetId"/>, defaulting to <see cref="McpTargetEntryState.NotInstalled"/>.
    /// </summary>
    public McpTargetEntryState GetState(string targetId) =>
        TargetStates.TryGetValue(targetId, out McpTargetEntryState state) ? state : McpTargetEntryState.NotInstalled;

    /// <summary>
    /// Returns the original native key for <paramref name="targetId"/>, falling back to <see cref="CanonicalId"/>.
    /// </summary>
    public string GetNativeKey(string targetId) =>
        NativeKeyByTarget.TryGetValue(targetId, out string? key) && !string.IsNullOrWhiteSpace(key)
            ? key
            : CanonicalId;

    /// <summary>
    /// Returns the target-specific definition for <paramref name="targetId"/>, falling back to <see cref="PrimaryDefinition"/>.
    /// </summary>
    public McpServerDefinition GetDefinition(string targetId) =>
        DefinitionsByTarget.TryGetValue(targetId, out McpServerDefinition? def) ? def : PrimaryDefinition;

    /// <summary>
    /// Whether this server is enabled on at least one writable target.
    /// </summary>
    [JsonIgnore]
    public bool IsEnabledAnywhere =>
        TargetStates.Values.Any(s => s == McpTargetEntryState.Enabled);

    /// <summary>
    /// Whether this server is disabled (native or stashed) on at least one target.
    /// </summary>
    [JsonIgnore]
    public bool IsDisabledAnywhere =>
        TargetStates.Values.Any(s => s is McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed);
}

/// <summary>
/// Aggregate result produced by <see cref="IMcpScannerService.ScanAsync"/>.
/// </summary>
public sealed record McpScanResult
{
    /// <summary>
    /// Grouped MCP server items discovered across targets and stash.
    /// </summary>
    public required IReadOnlyList<McpInventoryItem> Items { get; init; }

    /// <summary>
    /// All resolved agent and workspace configuration targets.
    /// </summary>
    public required IReadOnlyList<McpTargetInstance> Targets { get; init; }

    /// <summary>
    /// Non-fatal warnings encountered while scanning (e.g. malformed config files).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>
    /// UTC timestamp when the scan completed.
    /// </summary>
    public required DateTimeOffset ScannedAt { get; init; }

    /// <summary>
    /// Total number of grouped MCP servers in <see cref="Items"/>.
    /// </summary>
    public int TotalServers => Items.Count;

    /// <summary>
    /// Total number of active (enabled) target installations across all servers.
    /// </summary>
    public int ActiveInstancesCount =>
        Items.Sum(i => i.TargetStates.Values.Count(s => s == McpTargetEntryState.Enabled));

    /// <summary>
    /// Total number of disabled (native or stashed) target installations across all servers.
    /// </summary>
    public int DisabledCount =>
        Items.Sum(i => i.TargetStates.Values.Count(s => s is McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed));

    /// <summary>
    /// Number of built-in/plugin read-only servers included in <see cref="Items"/>.
    /// </summary>
    public int BuiltInCount => Items.Count(i => i.IsBuiltIn);
}

/// <summary>
/// Outcome of probing a single MCP server's health (STDIO binary resolution or HTTP/SSE reachability).
/// </summary>
public sealed record McpHealthCheckResult
{
    /// <summary>
    /// Whether the server passed the health check.
    /// </summary>
    public required bool IsHealthy { get; init; }

    /// <summary>
    /// Concise status summary suitable for UI display.
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// Optional extended diagnostic detail (resolved binary path, HTTP status/headers, or error message).
    /// </summary>
    public string? Detail { get; init; }
}

/// <summary>
/// Outcome of an MCP write, toggle, sync, or removal operation.
/// </summary>
public sealed record McpMutationResult
{
    /// <summary>
    /// Whether the requested operation succeeded.
    /// </summary>
    public required bool Success { get; init; }

    /// <summary>
    /// Optional status or failure message.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Non-fatal warnings generated during the mutation (e.g. VS Code <c>${input:...}</c> placeholders).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

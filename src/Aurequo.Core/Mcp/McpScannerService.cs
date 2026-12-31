using System.Text;
using Aurequo.Core.Models;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Discovers MCP configuration targets across all supported AI coding agents and workspaces,
/// reads live + stashed server definitions, classifies read-only built-ins, and groups entries
/// across agents via normalized ID and canonical URL/command fingerprint.
/// </summary>
public interface IMcpScannerService
{
    /// <summary>
    /// Resolves all known agent and workspace MCP configuration targets.
    /// </summary>
    Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
        IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
        bool includeBuiltInPlugins = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves visible agent and workspace MCP configuration targets filtered by <see cref="AppSettings.AgentVisibility"/>
    /// and local installation/config detection.
    /// </summary>
    Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
        AppSettings settings,
        bool includeBuiltInPlugins = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Scans all resolved targets and stash entries, returning a grouped cross-agent inventory.
    /// </summary>
    Task<McpScanResult> ScanAsync(
        IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
        bool showBuiltInMcps = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Convenience overload scanning using <see cref="AppSettings.WorkspaceFolders"/> and <see cref="AppSettings.ShowBuiltInMcps"/>.
    /// </summary>
    Task<McpScanResult> ScanAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Scans using <paramref name="settings"/> while emitting live <see cref="ScanProgress"/> milestones.
    /// </summary>
    Task<McpScanResult> ScanAsync(
        AppSettings settings,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken = default) =>
        ScanAsync(settings, cancellationToken);
}

/// <summary>
/// Default implementation of <see cref="IMcpScannerService"/> with injectable filesystem paths for hermetic testing.
/// </summary>
public sealed class McpScannerService : IMcpScannerService
{
    private static readonly HashSet<string> PackageRunners = new(StringComparer.OrdinalIgnoreCase)
    {
        "npx",
        "uvx",
        "pnpx",
        "bunx"
    };

    private static readonly HashSet<string> RunnerTransientFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-y",
        "--yes",
        "-q",
        "--quiet",
        "--no-install",
        "--from"
    };

    private readonly IMcpStashStore _stashStore;
    private readonly IReadOnlyList<IMcpConfigAdapter> _adapters;
    private readonly string? _userProfileOverride;
    private readonly string? _appDataOverride;
    private readonly string? _localAppDataOverride;

    /// <summary>
    /// Initializes a new instance of <see cref="McpScannerService"/>.
    /// </summary>
    public McpScannerService(
        IMcpStashStore? stashStore = null,
        IEnumerable<IMcpConfigAdapter>? adapters = null,
        string? userProfileOverride = null,
        string? appDataOverride = null,
        string? stashPathOverride = null,
        string? localAppDataOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
        _appDataOverride = string.IsNullOrWhiteSpace(appDataOverride) ? null : appDataOverride;
        _localAppDataOverride = string.IsNullOrWhiteSpace(localAppDataOverride) ? null : localAppDataOverride;
        _stashStore = stashStore ?? new McpStashStore(stashPathOverride);
        _adapters = adapters?.ToList() ??
        [
            new JsonMcpConfigAdapter(_userProfileOverride),
            new CodexTomlMcpConfigAdapter(_userProfileOverride),
            new ZedMcpConfigAdapter(_userProfileOverride),
            new OpenCodeMcpConfigAdapter(_userProfileOverride)
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
        AppSettings settings,
        bool includeBuiltInPlugins = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        IReadOnlyList<McpTargetInstance> allTargets = await ResolveTargetsAsync(
            settings.WorkspaceFolders,
            includeBuiltInPlugins,
            cancellationToken).ConfigureAwait(false);

        return FilterVisibleTargets(allTargets, settings);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<McpTargetInstance>> ResolveTargetsAsync(
        IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
        bool includeBuiltInPlugins = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspaceFolders);

        var (userProfile, appData, localAppData) = AgentCatalog.ResolveEffectiveEnvironment(
            _userProfileOverride,
            _appDataOverride,
            _localAppDataOverride);

        string antigravityConfigPath = ResolveAntigravityConfigPath(userProfile);
        string codexConfigPath = Path.Combine(userProfile, ".codex", "config.toml");
        string copilotConfigPath = Path.Combine(userProfile, ".copilot", "mcp-config.json");
        string claudeCodeConfigPath = Path.Combine(userProfile, ".claude.json");
        string vsCodeConfigPath = Path.Combine(appData, "Code", "User", "mcp.json");
        string vsCodeInsidersConfigPath = Path.Combine(appData, "Code - Insiders", "User", "mcp.json");
        string cursorConfigPath = Path.Combine(userProfile, ".cursor", "mcp.json");
        string claudeDesktopConfigPath = Path.Combine(appData, "Claude", "claude_desktop_config.json");
        string jetBrainsConfigPath = Path.Combine(userProfile, ".jetbrains", "mcp", "mcp.json");
        string openCodeConfigPath = AgentCatalog.ResolveOpenCodeConfigPath(userProfile);
        string zedConfigPath = Path.Combine(appData, "Zed", "settings.json");
        string visualStudioConfigPath = Path.Combine(userProfile, ".mcp.json");

        bool agyDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyAntigravity, userProfile, appData, localAppData);
        bool codexDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCodex, userProfile, appData, localAppData);
        bool copilotDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCopilot, userProfile, appData, localAppData);
        bool claudeCodeDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyClaudeCode, userProfile, appData, localAppData);
        bool vsCodeDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyVsCode, userProfile, appData, localAppData);
        bool vsCodeInsidersDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyVsCodeInsiders, userProfile, appData, localAppData);
        bool cursorDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCursor, userProfile, appData, localAppData);
        bool claudeDesktopDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyClaudeDesktop, userProfile, appData, localAppData);
        bool jetBrainsDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyJetBrains, userProfile, appData, localAppData);
        bool openCodeDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyOpenCode, userProfile, appData, localAppData);
        bool zedDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyZed, userProfile, appData, localAppData);
        bool visualStudioDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyVisualStudio, userProfile, appData, localAppData);

        var targets = new List<McpTargetInstance>
        {
            new()
            {
                TargetId = "global:antigravity",
                AgentTarget = McpAgentTarget.Antigravity,
                AgentKey = AgentCatalog.KeyAntigravity,
                DisplayName = "Antigravity",
                ConfigPath = antigravityConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(antigravityConfigPath)),
                IsInstalledOrDetected = agyDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:codex",
                AgentTarget = McpAgentTarget.OpenAiCodex,
                AgentKey = AgentCatalog.KeyCodex,
                DisplayName = "OpenAI Codex",
                ConfigPath = codexConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(codexConfigPath)),
                IsInstalledOrDetected = codexDetected,
                NativeRootKey = "mcp_servers"
            },
            new()
            {
                TargetId = "global:copilot",
                AgentTarget = McpAgentTarget.GitHubCopilot,
                AgentKey = AgentCatalog.KeyCopilot,
                DisplayName = "GitHub Copilot",
                ConfigPath = copilotConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(copilotConfigPath)),
                IsInstalledOrDetected = copilotDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:claude-code",
                AgentTarget = McpAgentTarget.ClaudeCode,
                AgentKey = AgentCatalog.KeyClaudeCode,
                DisplayName = "Claude Code",
                ConfigPath = claudeCodeConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(claudeCodeConfigPath)),
                IsInstalledOrDetected = claudeCodeDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:vscode",
                AgentTarget = McpAgentTarget.VsCode,
                AgentKey = AgentCatalog.KeyVsCode,
                DisplayName = "VS Code",
                ConfigPath = vsCodeConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(vsCodeConfigPath)),
                IsInstalledOrDetected = vsCodeDetected,
                NativeRootKey = "servers"
            },
            new()
            {
                TargetId = "global:vscode-insiders",
                AgentTarget = McpAgentTarget.VsCodeInsiders,
                AgentKey = AgentCatalog.KeyVsCodeInsiders,
                DisplayName = "VS Code Insiders",
                ConfigPath = vsCodeInsidersConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(vsCodeInsidersConfigPath)),
                IsInstalledOrDetected = vsCodeInsidersDetected,
                NativeRootKey = "servers"
            },
            new()
            {
                TargetId = "global:cursor",
                AgentTarget = McpAgentTarget.Cursor,
                AgentKey = AgentCatalog.KeyCursor,
                DisplayName = "Grok Build",
                ConfigPath = cursorConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(cursorConfigPath)),
                IsInstalledOrDetected = cursorDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:claude-desktop",
                AgentTarget = McpAgentTarget.ClaudeDesktop,
                AgentKey = AgentCatalog.KeyClaudeDesktop,
                DisplayName = "Claude Desktop",
                ConfigPath = claudeDesktopConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(claudeDesktopConfigPath)),
                IsInstalledOrDetected = claudeDesktopDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:jetbrains",
                AgentTarget = McpAgentTarget.JetBrains,
                AgentKey = AgentCatalog.KeyJetBrains,
                DisplayName = "JetBrains",
                ConfigPath = jetBrainsConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(jetBrainsConfigPath)),
                IsInstalledOrDetected = jetBrainsDetected,
                NativeRootKey = "mcpServers"
            },
            new()
            {
                TargetId = "global:opencode",
                AgentTarget = McpAgentTarget.OpenCode,
                AgentKey = AgentCatalog.KeyOpenCode,
                DisplayName = "OpenCode",
                ConfigPath = openCodeConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(openCodeConfigPath)),
                IsInstalledOrDetected = openCodeDetected,
                NativeRootKey = "mcp"
            },
            new()
            {
                TargetId = "global:zed",
                AgentTarget = McpAgentTarget.Zed,
                AgentKey = AgentCatalog.KeyZed,
                DisplayName = "Zed",
                ConfigPath = zedConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(zedConfigPath)),
                IsInstalledOrDetected = zedDetected,
                NativeRootKey = "context_servers"
            },
            new()
            {
                TargetId = "global:visual-studio",
                AgentTarget = McpAgentTarget.VisualStudio,
                AgentKey = AgentCatalog.KeyVisualStudio,
                DisplayName = "Visual Studio",
                ConfigPath = visualStudioConfigPath,
                IsReadOnly = false,
                ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(visualStudioConfigPath)),
                IsInstalledOrDetected = visualStudioDetected,
                NativeRootKey = "servers"
            }
        };

        // Claude Code project-scoped targets inside ~/.claude.json -> projects["<workspace>"].mcpServers
        var seenClaudeProjectTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool claudeJsonExists = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(claudeCodeConfigPath));
        if (claudeJsonExists)
        {
            try
            {
                IReadOnlyList<string> projectKeys = await JsonMcpConfigAdapter
                    .DiscoverClaudeProjectKeysAsync(claudeCodeConfigPath, cancellationToken)
                    .ConfigureAwait(false);

                foreach (string projectKey in projectKeys)
                {
                    string normalizedProject = NormalizeSafeProjectPath(projectKey);
                    string targetId = $"claude-project:{normalizedProject}";
                    if (!seenClaudeProjectTargets.Add(targetId))
                    {
                        continue;
                    }

                    string shortName = Path.GetFileName(normalizedProject);
                    if (string.IsNullOrWhiteSpace(shortName))
                    {
                        shortName = projectKey;
                    }

                    targets.Add(new McpTargetInstance
                    {
                        TargetId = targetId,
                        AgentTarget = McpAgentTarget.ClaudeCode,
                        AgentKey = AgentCatalog.KeyClaudeCode,
                        DisplayName = $"Claude Code ({shortName})",
                        ConfigPath = claudeCodeConfigPath,
                        WorkspacePath = normalizedProject,
                        ClaudeProjectKey = projectKey,
                        IsReadOnly = false,
                        ExistsOnDisk = true,
                        IsInstalledOrDetected = true,
                        NativeRootKey = "mcpServers"
                    });
                }
            }
            catch
            {
                // Malformed ~/.claude.json will be surfaced as a scan warning when reading global:claude-code
            }
        }

        // Also materialize any claude-project:* targets present in stash (e.g. when the sole project MCP was disabled/stashed)
        const string claudeProjectPrefix = "claude-project:";
        IReadOnlyList<McpStashEntry> stashedEntries = await _stashStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (McpStashEntry stashed in stashedEntries)
        {
            if (!stashed.TargetId.StartsWith(claudeProjectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string rawProject = stashed.TargetId[claudeProjectPrefix.Length..].Trim();
            if (string.IsNullOrWhiteSpace(rawProject))
            {
                continue;
            }

            string normalizedProject = NormalizeSafeProjectPath(rawProject);
            string targetId = $"{claudeProjectPrefix}{normalizedProject}";
            if (!seenClaudeProjectTargets.Add(targetId))
            {
                continue;
            }

            string shortName = Path.GetFileName(normalizedProject);
            if (string.IsNullOrWhiteSpace(shortName))
            {
                shortName = rawProject;
            }

            targets.Add(new McpTargetInstance
            {
                TargetId = targetId,
                AgentTarget = McpAgentTarget.ClaudeCode,
                AgentKey = AgentCatalog.KeyClaudeCode,
                DisplayName = $"Claude Code ({shortName})",
                ConfigPath = claudeCodeConfigPath,
                WorkspacePath = normalizedProject,
                ClaudeProjectKey = normalizedProject,
                IsReadOnly = false,
                ExistsOnDisk = claudeJsonExists,
                IsInstalledOrDetected = claudeCodeDetected,
                NativeRootKey = "mcpServers"
            });
        }

        // Read-only Antigravity Plugin MCPs (~/.gemini/config/plugins/*/mcp_config.json)
        if (includeBuiltInPlugins)
        {
            string pluginsRoot = Path.Combine(userProfile, ".gemini", "config", "plugins");
            if (Directory.Exists(pluginsRoot))
            {
                string[] pluginDirs;
                try
                {
                    pluginDirs = Directory.GetDirectories(pluginsRoot);
                    Array.Sort(pluginDirs, StringComparer.OrdinalIgnoreCase);
                }
                catch
                {
                    pluginDirs = [];
                }

                foreach (string pluginDir in pluginDirs)
                {
                    string pluginConfig = Path.Combine(pluginDir, "mcp_config.json");
                    if (!File.Exists(pluginConfig))
                    {
                        continue;
                    }

                    string pluginName = Path.GetFileName(pluginDir);
                    targets.Add(new McpTargetInstance
                    {
                        TargetId = $"readonly:antigravity-plugin:{pluginName}",
                        AgentTarget = McpAgentTarget.AntigravityPlugin,
                        AgentKey = AgentCatalog.KeyAntigravity,
                        DisplayName = $"Antigravity Plugin ({pluginName})",
                        ConfigPath = pluginConfig,
                        IsReadOnly = true,
                        ExistsOnDisk = true,
                        IsInstalledOrDetected = true,
                        NativeRootKey = "mcpServers"
                    });
                }
            }
        }

        // Configured project workspace targets (.mcp.json, .vscode/mcp.json, .cursor/mcp.json)
        var seenWorkspaceTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (WorkspaceFolderEntry ws in workspaceFolders.Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path)))
        {
            string wsPath;
            try
            {
                wsPath = McpSafetyGuard.NormalizePath(ws.Path);
            }
            catch
            {
                continue;
            }

            string wsName = !string.IsNullOrWhiteSpace(ws.DisplayName)
                ? ws.DisplayName.Trim()
                : (Path.GetFileName(wsPath) is { Length: > 0 } folderName ? folderName : wsPath);

            AddWorkspaceTarget(targets, seenWorkspaceTargets, wsPath, wsName, ".mcp.json", McpAgentTarget.Workspace, "mcpServers");
            AddWorkspaceTarget(targets, seenWorkspaceTargets, wsPath, wsName, ".vscode/mcp.json", McpAgentTarget.VsCode, "servers");
            AddWorkspaceTarget(targets, seenWorkspaceTargets, wsPath, wsName, ".cursor/mcp.json", McpAgentTarget.Workspace, "mcpServers");
        }

        return targets;
    }

    /// <inheritdoc />
    public Task<McpScanResult> ScanAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default) =>
        ScanAsync(settings, progress: null, cancellationToken);

    /// <inheritdoc />
    public async Task<McpScanResult> ScanAsync(
        AppSettings settings,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        progress?.Report(new ScanProgress(5, ScanStage.ResolvingTargets, 0, 0, 0));

        IReadOnlyList<McpTargetInstance> visibleTargets = await ResolveTargetsAsync(
            settings,
            includeBuiltInPlugins: true,
            cancellationToken).ConfigureAwait(false);

        return await ScanResolvedTargetsAsync(visibleTargets, settings.ShowBuiltInMcps, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<McpScanResult> ScanAsync(
        IReadOnlyList<WorkspaceFolderEntry> workspaceFolders,
        bool showBuiltInMcps = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspaceFolders);

        IReadOnlyList<McpTargetInstance> targets = await ResolveTargetsAsync(
            workspaceFolders,
            includeBuiltInPlugins: true,
            cancellationToken).ConfigureAwait(false);

        return await ScanResolvedTargetsAsync(targets, showBuiltInMcps, progress: null, cancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<McpTargetInstance> FilterVisibleTargets(
        IReadOnlyList<McpTargetInstance> allTargets,
        AppSettings settings)
    {
        var visible = new List<McpTargetInstance>(allTargets.Count);
        foreach (McpTargetInstance target in allTargets)
        {
            if (string.IsNullOrWhiteSpace(target.AgentKey))
            {
                visible.Add(target);
                continue;
            }

            if (AgentCatalog.IsAgentVisible(settings, target.AgentKey, target.IsInstalledOrDetected))
            {
                visible.Add(target);
            }
        }

        return visible;
    }

    private async Task<McpScanResult> ScanResolvedTargetsAsync(
        IReadOnlyList<McpTargetInstance> targets,
        bool showBuiltInMcps,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var groups = new List<InventoryGroupBuilder>();
        int totalTargets = targets.Count;

        progress?.Report(new ScanProgress(12, ScanStage.ScanningLocal, 0, totalTargets, 0));

        IReadOnlyList<McpStashEntry> stashedEntries = await _stashStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var stashedByTarget = stashedEntries
            .GroupBy(e => e.TargetId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        int scannedTargets = 0;
        foreach (McpTargetInstance target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            scannedTargets++;
            int pct = totalTargets > 0 ? 15 + (int)Math.Round(70.0 * scannedTargets / totalTargets) : 85;
            progress?.Report(new ScanProgress(
                Math.Clamp(pct, 15, 85),
                ScanStage.ScanningLocal,
                scannedTargets,
                totalTargets,
                groups.Count,
                target.DisplayName));

            IMcpConfigAdapter? adapter = _adapters.FirstOrDefault(a => a.CanHandle(target));
            if (adapter is null)
            {
                continue;
            }

            IReadOnlyDictionary<string, McpServerDefinition> liveServers;
            try
            {
                liveServers = await adapter.ReadServersAsync(target, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"Failed to parse {target.DisplayName} ({target.ConfigPath}): {ex.Message}");
                liveServers = new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
            }

            var seenNativeKeysOnTarget = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (nativeKey, definition) in liveServers)
            {
                seenNativeKeysOnTarget.Add(nativeKey);

                bool isBuiltIn = McpSafetyGuard.IsReadOnlyBuiltInServer(target, nativeKey, definition, _userProfileOverride);
                McpTargetEntryState state = isBuiltIn
                    ? McpTargetEntryState.ReadOnlyBuiltIn
                    : definition.NativeEnabled == false
                        ? McpTargetEntryState.DisabledNative
                        : McpTargetEntryState.Enabled;

                MergeIntoGroups(groups, target, nativeKey, definition, state, isBuiltIn);
            }

            // Merge stashed disabled entries for this target (skip if re-added live externally)
            if (!target.IsReadOnly && stashedByTarget.TryGetValue(target.TargetId, out List<McpStashEntry>? targetStash))
            {
                foreach (McpStashEntry entry in targetStash)
                {
                    if (seenNativeKeysOnTarget.Contains(entry.NativeKey))
                    {
                        continue;
                    }

                    MergeIntoGroups(
                        groups,
                        target,
                        entry.NativeKey,
                        entry.Definition,
                        McpTargetEntryState.DisabledStashed,
                        isBuiltIn: false);
                }
            }
        }

        progress?.Report(new ScanProgress(90, ScanStage.Indexing, totalTargets, totalTargets, groups.Count));
        var writableTargets = targets.Where(t => !t.IsReadOnly).ToList();
        var items = new List<McpInventoryItem>(groups.Count);

        foreach (InventoryGroupBuilder group in groups)
        {
            bool hasAnyNonBuiltInState = group.TargetStates.Values.Any(s =>
                s is McpTargetEntryState.Enabled or McpTargetEntryState.DisabledNative or McpTargetEntryState.DisabledStashed);

            bool isPureBuiltIn = !hasAnyNonBuiltInState &&
                                 group.TargetStates.Values.Any(s => s == McpTargetEntryState.ReadOnlyBuiltIn);

            if (isPureBuiltIn && !showBuiltInMcps)
            {
                continue;
            }

            foreach (McpTargetInstance writable in writableTargets)
            {
                group.TargetStates.TryAdd(writable.TargetId, McpTargetEntryState.NotInstalled);
            }

            items.Add(new McpInventoryItem
            {
                CanonicalId = group.CanonicalId,
                DisplayName = group.DisplayName,
                Fingerprint = group.Fingerprint,
                PrimaryDefinition = group.PrimaryDefinition,
                IsBuiltIn = isPureBuiltIn,
                TargetStates = group.TargetStates,
                NativeKeyByTarget = group.NativeKeyByTarget,
                DefinitionsByTarget = group.DefinitionsByTarget
            });
        }

        var orderedItems = items
            .OrderBy(i => i.IsBuiltIn ? 1 : 0)
            .ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.CanonicalId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        progress?.Report(new ScanProgress(100, ScanStage.Completed, totalTargets, totalTargets, orderedItems.Count));

        return new McpScanResult
        {
            Items = orderedItems,
            Targets = targets,
            Warnings = warnings,
            ScannedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// Normalizes a server identifier across agent naming conventions (<c>-</c> and <c>_</c> equivalent, case-insensitive).
    /// </summary>
    public static string NormalizeServerId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(id.Length);
        bool previousDash = false;

        foreach (char raw in id.Trim())
        {
            char c = char.ToLowerInvariant(raw);
            if (c is '-' or '_' or ' ' or '\t')
            {
                if (!previousDash && sb.Length > 0)
                {
                    sb.Append('-');
                    previousDash = true;
                }
            }
            else
            {
                sb.Append(c);
                previousDash = false;
            }
        }

        return sb.ToString().Trim('-');
    }

    /// <summary>
    /// Computes a canonical URL or STDIO command fingerprint so identical MCP servers with different agent keys
    /// (e.g. <c>burp-mcp</c> vs <c>burp</c>, <c>ida</c> vs <c>ida-pro-mcp</c>) group cleanly.
    /// </summary>
    public static string? ComputeFingerprint(McpServerDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (!string.IsNullOrWhiteSpace(definition.Url))
        {
            return ComputeUrlFingerprint(definition.Url);
        }

        if (!string.IsNullOrWhiteSpace(definition.Command))
        {
            return ComputeCommandFingerprint(definition.Command, definition.Args);
        }

        return null;
    }

    private static string ComputeUrlFingerprint(string rawUrl)
    {
        string trimmed = rawUrl.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            string scheme = uri.Scheme.ToLowerInvariant();
            string host = uri.Host.ToLowerInvariant();
            if (host is "127.0.0.1" or "[::1]" or "::1")
            {
                host = "localhost";
            }

            string portPart = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            string path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
            return $"url:{scheme}://{host}{portPart}{path}";
        }

        return $"url:{trimmed.TrimEnd('/').ToLowerInvariant()}";
    }

    private static string ComputeCommandFingerprint(string command, IReadOnlyList<string> args)
    {
        var tokens = new List<string>(1 + args.Count) { command.Trim().Trim('"') };
        foreach (string arg in args)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                tokens.Add(arg.Trim());
            }
        }

        // Unwrap Windows shell wrappers: cmd /c <realCmd> ...
        if (tokens.Count >= 3 &&
            StripExecutableExtension(Path.GetFileName(tokens[0])).Equals("cmd", StringComparison.OrdinalIgnoreCase) &&
            (tokens[1].Equals("/c", StringComparison.OrdinalIgnoreCase) || tokens[1].Equals("/k", StringComparison.OrdinalIgnoreCase)))
        {
            tokens.RemoveRange(0, 2);
        }

        string exeBase = StripExecutableExtension(Path.GetFileName(tokens[0])).ToLowerInvariant();
        if (exeBase is "python3" or "py")
        {
            exeBase = "python";
        }

        // Package runners (npx/uvx/pnpx/bunx): strip transient runner flags so "uvx ida-pro-mcp" matches "ida-pro-mcp.exe"
        if (PackageRunners.Contains(exeBase))
        {
            var meaningful = new List<string>();
            for (int i = 1; i < tokens.Count; i++)
            {
                string tok = tokens[i];
                if (meaningful.Count == 0 && RunnerTransientFlags.Contains(tok))
                {
                    if (tok.Equals("--from", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
                    {
                        i++;
                    }
                    continue;
                }

                meaningful.Add(NormalizeArgToken(tok));
            }

            if (meaningful.Count > 0)
            {
                return $"stdio:{string.Join('|', meaningful)}";
            }
        }

        // Python module execution: "python -m ida_pro_mcp" -> "stdio:ida-pro-mcp"
        if (exeBase == "python" &&
            tokens.Count >= 3 &&
            tokens[1].Equals("-m", StringComparison.OrdinalIgnoreCase))
        {
            var moduleTokens = new List<string> { NormalizeServerId(tokens[2]) };
            for (int i = 3; i < tokens.Count; i++)
            {
                moduleTokens.Add(NormalizeArgToken(tokens[i]));
            }

            return $"stdio:{string.Join('|', moduleTokens)}";
        }

        if (tokens.Count == 1)
        {
            return $"stdio:{NormalizeServerId(exeBase)}";
        }

        var normalizedRest = tokens.Skip(1).Select(NormalizeArgToken);
        return $"stdio:{exeBase}|{string.Join('|', normalizedRest)}";
    }

    private static string NormalizeArgToken(string token)
    {
        string trimmed = token.Trim().Trim('"').Replace('\\', '/');
        if (!trimmed.Contains('/') && !trimmed.StartsWith('-') && !trimmed.StartsWith('@'))
        {
            return NormalizeServerId(StripExecutableExtension(trimmed));
        }

        return trimmed.ToLowerInvariant();
    }

    private static string StripExecutableExtension(string fileName)
    {
        foreach (string ext in new[] { ".exe", ".cmd", ".bat", ".com", ".ps1" })
        {
            if (fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && fileName.Length > ext.Length)
            {
                return fileName[..^ext.Length];
            }
        }

        return fileName;
    }

    private static void MergeIntoGroups(
        List<InventoryGroupBuilder> groups,
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition definition,
        McpTargetEntryState state,
        bool isBuiltIn)
    {
        string normalizedId = NormalizeServerId(nativeKey);
        string? fingerprint = ComputeFingerprint(definition);

        InventoryGroupBuilder? match = null;

        // 1. Prefer exact canonical URL/command fingerprint match (handles burp-mcp <-> burp, ida <-> ida-pro-mcp)
        if (!string.IsNullOrWhiteSpace(fingerprint))
        {
            match = groups.FirstOrDefault(g =>
                !g.TargetStates.ContainsKey(target.TargetId) &&
                !string.IsNullOrWhiteSpace(g.Fingerprint) &&
                g.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase));
        }

        // 2. Fallback to normalized ID match (handles microsoft-learn <-> microsoft_learn)
        if (match is null && !string.IsNullOrWhiteSpace(normalizedId))
        {
            match = groups.FirstOrDefault(g =>
                !g.TargetStates.ContainsKey(target.TargetId) &&
                g.NormalizedIds.Contains(normalizedId));
        }

        if (match is null)
        {
            match = new InventoryGroupBuilder
            {
                CanonicalId = string.IsNullOrWhiteSpace(normalizedId) ? nativeKey : normalizedId,
                DisplayName = nativeKey,
                Fingerprint = fingerprint,
                PrimaryDefinition = definition,
                PrimaryPriority = ComputePrimaryPriority(state, target, isBuiltIn)
            };

            if (!string.IsNullOrWhiteSpace(normalizedId))
            {
                match.NormalizedIds.Add(normalizedId);
            }

            groups.Add(match);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(normalizedId))
            {
                match.NormalizedIds.Add(normalizedId);
            }

            if (string.IsNullOrWhiteSpace(match.Fingerprint) && !string.IsNullOrWhiteSpace(fingerprint))
            {
                match.Fingerprint = fingerprint;
            }

            int candidatePriority = ComputePrimaryPriority(state, target, isBuiltIn);
            if (candidatePriority > match.PrimaryPriority)
            {
                match.PrimaryDefinition = definition;
                match.DisplayName = nativeKey;
                match.PrimaryPriority = candidatePriority;
            }
        }

        match.TargetStates[target.TargetId] = state;
        match.NativeKeyByTarget[target.TargetId] = nativeKey;
        match.DefinitionsByTarget[target.TargetId] = definition;
    }

    private static int ComputePrimaryPriority(McpTargetEntryState state, McpTargetInstance target, bool isBuiltIn)
    {
        int score = state switch
        {
            McpTargetEntryState.Enabled => 40,
            McpTargetEntryState.DisabledNative => 30,
            McpTargetEntryState.DisabledStashed => 20,
            McpTargetEntryState.ReadOnlyBuiltIn => 10,
            _ => 0
        };

        if (!isBuiltIn && target.IsGlobal)
        {
            score += 5;
        }

        if (target.AgentTarget == McpAgentTarget.Antigravity)
        {
            score += 2;
        }

        return score;
    }

    private static string ResolveAntigravityConfigPath(string userProfile)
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

    private static void AddWorkspaceTarget(
        List<McpTargetInstance> targets,
        HashSet<string> seenTargetIds,
        string workspacePath,
        string workspaceDisplayName,
        string relativeConfigFile,
        McpAgentTarget agentTarget,
        string nativeRootKey)
    {
        string[] segments = relativeConfigFile.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        string configPath = Path.Combine(workspacePath, Path.Combine(segments));
        string targetId = $"workspace:{workspacePath}|{relativeConfigFile}";

        if (!seenTargetIds.Add(targetId))
        {
            return;
        }

        targets.Add(new McpTargetInstance
        {
            TargetId = targetId,
            AgentTarget = agentTarget,
            DisplayName = $"{workspaceDisplayName} ({relativeConfigFile})",
            ConfigPath = configPath,
            WorkspacePath = workspacePath,
            IsReadOnly = false,
            ExistsOnDisk = File.Exists(McpSafetyGuard.ResolveFinalTargetPath(configPath)),
            NativeRootKey = nativeRootKey
        });
    }

    private static string NormalizeSafeProjectPath(string projectKey)
    {
        try
        {
            return McpSafetyGuard.NormalizePath(projectKey);
        }
        catch
        {
            return projectKey.Trim();
        }
    }

    private sealed class InventoryGroupBuilder
    {
        public required string CanonicalId { get; init; }
        public required string DisplayName { get; set; }
        public string? Fingerprint { get; set; }
        public required McpServerDefinition PrimaryDefinition { get; set; }
        public int PrimaryPriority { get; set; }
        public HashSet<string> NormalizedIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, McpTargetEntryState> TargetStates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> NativeKeyByTarget { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, McpServerDefinition> DefinitionsByTarget { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

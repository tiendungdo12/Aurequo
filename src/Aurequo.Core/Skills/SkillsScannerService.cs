using System.Security.Cryptography;
using System.Text.Json;
using Aurequo.Core.Models;
using Aurequo.Core.Serialization;
using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Skills;

/// <summary>
/// Scans global and workspace Agent Skill targets, dynamically detects built-in/plugin read-only skills,
/// classifies installed skills via <c>.aurequo-skill.json</c>, and checks only the recorded upstream sources.
/// </summary>
public interface ISkillsScannerService
{
    Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        CancellationToken cancellationToken);

    /// <summary>
    /// Scans skills with live <see cref="ScanProgress"/> milestones and an optional <paramref name="onLocalReady"/>
    /// callback invoked once local disk scanning completes (before upstream GitHub/GitLab checks begin).
    /// </summary>
    Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        bool forceRefresh,
        IProgress<ScanProgress>? progress,
        Action<SkillsScanResult>? onLocalReady = null,
        CancellationToken cancellationToken = default) =>
        ScanAsync(settings, forceRefresh, cancellationToken);

    IReadOnlyList<SkillTargetInstance> ResolveTargetInstances(AppSettings settings);

    string ResolveTargetDirectory(SkillAgentTarget target, string? customWorkspacePath = null);
}

public class SkillsScannerService : ISkillsScannerService
{
    private static readonly string[] WorkspaceProbeSubpaths =
    [
        ".agents/skills",
        ".github/skills",
        ".grok/skills",
        ".cursor/skills",
        ".codex/skills",
        ".claude/skills"
    ];

    private readonly ISkillSourceProviderResolver _providers;
    private readonly string? _userProfileOverride;
    private readonly string? _appDataOverride;
    private readonly string? _localAppDataOverride;

    public SkillsScannerService() : this(null, null, null, null, null) { }

    public SkillsScannerService(
        IGitHubSkillsRegistryService? registry,
        string? userProfileOverride = null,
        ISkillSourceProviderResolver? providers = null,
        string? appDataOverride = null,
        string? localAppDataOverride = null)
    {
        var githubRegistry = registry ?? new GitHubSkillsRegistryService();
        _providers = providers ?? new SkillSourceProviderResolver(
        [
            new GitHubSkillSourceProvider(githubRegistry),
            new GitLabSkillSourceProvider()
        ]);
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
        _appDataOverride = string.IsNullOrWhiteSpace(appDataOverride) ? null : appDataOverride;
        _localAppDataOverride = string.IsNullOrWhiteSpace(localAppDataOverride) ? null : localAppDataOverride;
    }

    public string ResolveTargetDirectory(SkillAgentTarget target, string? customWorkspacePath = null)
    {
        string userProfile = SkillSafetyGuard.ResolveUserProfile(_userProfileOverride);
        return target switch
        {
            SkillAgentTarget.AntigravityGlobal => Path.Combine(userProfile, ".gemini", "config", "skills"),
            SkillAgentTarget.OpenAiCodex => Path.Combine(userProfile, ".codex", "skills"),
            SkillAgentTarget.ClaudeCode => Path.Combine(userProfile, ".claude", "skills"),
            SkillAgentTarget.GitHubCopilot => Path.Combine(userProfile, ".copilot", "skills"),
            SkillAgentTarget.Cursor => Path.Combine(userProfile, ".cursor", "skills"),
            SkillAgentTarget.UniversalAgentsGlobal => Path.Combine(userProfile, ".agents", "skills"),
            SkillAgentTarget.OpenCode => Path.Combine(userProfile, ".config", "opencode", "skills"),
            SkillAgentTarget.Workspace => Path.Combine(customWorkspacePath ?? Directory.GetCurrentDirectory(), ".agents", "skills"),
            _ => Path.Combine(userProfile, ".gemini", "config", "skills")
        };
    }

    public IReadOnlyList<SkillTargetInstance> ResolveTargetInstances(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var (userProfile, appData, localAppData) = AgentCatalog.ResolveEffectiveEnvironment(
            _userProfileOverride,
            _appDataOverride,
            _localAppDataOverride);

        bool agyDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyAntigravity, userProfile, appData, localAppData);
        bool codexDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCodex, userProfile, appData, localAppData);
        bool claudeDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyClaudeCode, userProfile, appData, localAppData);
        bool copilotDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCopilot, userProfile, appData, localAppData);
        bool cursorDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyCursor, userProfile, appData, localAppData);
        bool openCodeDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyOpenCode, userProfile, appData, localAppData);
        bool agentsDetected = AgentCatalog.IsAgentDetected(AgentCatalog.KeyUniversalAgents, userProfile, appData, localAppData);

        var allGlobalTargets = new List<SkillTargetInstance>
        {
            // Writable global targets
            new()
            {
                TargetId = "global:antigravity",
                AgentTarget = SkillAgentTarget.AntigravityGlobal,
                AgentKey = AgentCatalog.KeyAntigravity,
                DisplayName = "Antigravity Global",
                RootPath = Path.Combine(userProfile, ".gemini", "config", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = agyDetected
            },
            new()
            {
                TargetId = "global:codex",
                AgentTarget = SkillAgentTarget.OpenAiCodex,
                AgentKey = AgentCatalog.KeyCodex,
                DisplayName = "OpenAI Codex",
                RootPath = Path.Combine(userProfile, ".codex", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = codexDetected
            },
            new()
            {
                TargetId = "global:claude",
                AgentTarget = SkillAgentTarget.ClaudeCode,
                AgentKey = AgentCatalog.KeyClaudeCode,
                DisplayName = "Claude Code",
                RootPath = Path.Combine(userProfile, ".claude", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = claudeDetected
            },
            new()
            {
                TargetId = "global:copilot",
                AgentTarget = SkillAgentTarget.GitHubCopilot,
                AgentKey = AgentCatalog.KeyCopilot,
                DisplayName = "GitHub Copilot",
                RootPath = Path.Combine(userProfile, ".copilot", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = copilotDetected
            },
            new()
            {
                TargetId = "global:cursor",
                AgentTarget = SkillAgentTarget.Cursor,
                AgentKey = AgentCatalog.KeyCursor,
                DisplayName = "Grok Build",
                RootPath = Path.Combine(userProfile, ".cursor", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = cursorDetected
            },
            new()
            {
                TargetId = "global:opencode",
                AgentTarget = SkillAgentTarget.OpenCode,
                AgentKey = AgentCatalog.KeyOpenCode,
                DisplayName = "OpenCode",
                RootPath = Path.Combine(userProfile, ".config", "opencode", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = openCodeDetected
            },
            new()
            {
                TargetId = "global:agents",
                AgentTarget = SkillAgentTarget.UniversalAgentsGlobal,
                AgentKey = AgentCatalog.KeyUniversalAgents,
                DisplayName = "Universal Agents (.agents)",
                RootPath = Path.Combine(userProfile, ".agents", "skills"),
                IsGlobal = true,
                IsReadOnly = false,
                IsInstalledOrDetected = agentsDetected
            },

            // Read-only structural built-in and plugin targets
            new()
            {
                TargetId = "readonly:antigravity-builtin",
                AgentTarget = SkillAgentTarget.AntigravityGlobal,
                AgentKey = AgentCatalog.KeyAntigravity,
                DisplayName = "Antigravity Built-in",
                RootPath = Path.Combine(userProfile, ".gemini", "antigravity", "builtin", "skills"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = agyDetected
            },
            new()
            {
                TargetId = "readonly:antigravity-insiders-builtin",
                AgentTarget = SkillAgentTarget.AntigravityGlobal,
                AgentKey = AgentCatalog.KeyAntigravity,
                DisplayName = "Antigravity Insiders Built-in",
                RootPath = Path.Combine(userProfile, ".gemini", "antigravity-insiders", "builtin", "skills"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = agyDetected
            },
            new()
            {
                TargetId = "readonly:antigravity-plugins",
                AgentTarget = SkillAgentTarget.AntigravityGlobal,
                AgentKey = AgentCatalog.KeyAntigravity,
                DisplayName = "Antigravity Plugins",
                RootPath = Path.Combine(userProfile, ".gemini", "config", "plugins"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = agyDetected
            },
            new()
            {
                TargetId = "readonly:codex-system",
                AgentTarget = SkillAgentTarget.OpenAiCodex,
                AgentKey = AgentCatalog.KeyCodex,
                DisplayName = "Codex System Skills",
                RootPath = Path.Combine(userProfile, ".codex", "skills", ".system"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = codexDetected
            },
            new()
            {
                TargetId = "readonly:cursor-builtin",
                AgentTarget = SkillAgentTarget.Cursor,
                AgentKey = AgentCatalog.KeyCursor,
                DisplayName = "Grok Build Built-in",
                RootPath = Path.Combine(userProfile, ".cursor", "skills-cursor"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = cursorDetected
            },
            new()
            {
                TargetId = "readonly:claude-plugins",
                AgentTarget = SkillAgentTarget.ClaudeCode,
                AgentKey = AgentCatalog.KeyClaudeCode,
                DisplayName = "Claude Plugins",
                RootPath = Path.Combine(userProfile, ".claude", "plugins"),
                IsGlobal = true,
                IsReadOnly = true,
                IsInstalledOrDetected = claudeDetected
            }
        };

        var targets = new List<SkillTargetInstance>(allGlobalTargets.Count + 4);
        foreach (SkillTargetInstance candidate in allGlobalTargets)
        {
            if (AgentCatalog.IsAgentVisible(settings, candidate.AgentKey, candidate.IsInstalledOrDetected))
            {
                targets.Add(candidate);
            }
        }

        // Clean-machine fallback: if zero writable global skill targets were detected/visible and
        // Universal (.agents) was not explicitly hidden, keep global:agents available as a safe default target.
        bool hasAnyWritableGlobal = targets.Any(t => t.IsGlobal && !t.IsReadOnly);
        if (!hasAnyWritableGlobal && settings.GetAgentVisibility(AgentCatalog.KeyUniversalAgents) != AgentVisibilityMode.Hidden)
        {
            SkillTargetInstance? universal = allGlobalTargets.FirstOrDefault(t => t.TargetId == "global:agents");
            if (universal is not null)
            {
                targets.Add(universal);
            }
        }

        // Workspace targets
        var seenWorkspaceTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (WorkspaceFolderEntry ws in settings.WorkspaceFolders.Where(w => w is not null && w.IsEnabled && !string.IsNullOrWhiteSpace(w.Path)))
        {
            string wsPath = SkillSafetyGuard.NormalizePath(ws.Path);
            string wsName = !string.IsNullOrWhiteSpace(ws.DisplayName)
                ? ws.DisplayName.Trim()
                : (Path.GetFileName(wsPath) is { Length: > 0 } folderName ? folderName : wsPath);

            string preferredSubpath = ResolveWorkspaceInstallSubpath(ws);

            var candidateSubpaths = new List<string> { preferredSubpath };
            foreach (string probe in WorkspaceProbeSubpaths)
            {
                if (!candidateSubpaths.Contains(probe, StringComparer.OrdinalIgnoreCase))
                {
                    candidateSubpaths.Add(probe);
                }
            }

            foreach (string subpath in candidateSubpaths)
            {
                string rootPath = SkillSafetyGuard.ResolveSafeChildPath(wsPath, subpath);
                bool isPreferred = subpath.Equals(preferredSubpath, StringComparison.OrdinalIgnoreCase);
                if (!isPreferred && !Directory.Exists(rootPath))
                {
                    continue;
                }

                string targetId = $"workspace:{wsPath}|{subpath}";
                if (!seenWorkspaceTargets.Add(targetId))
                {
                    continue;
                }

                targets.Add(new SkillTargetInstance
                {
                    TargetId = targetId,
                    AgentTarget = SkillAgentTarget.Workspace,
                    DisplayName = $"{wsName} ({subpath})",
                    RootPath = rootPath,
                    IsGlobal = false,
                    IsReadOnly = false,
                    WorkspacePath = wsPath,
                    RelativeSubpath = subpath
                });
            }
        }

        return targets;
    }

    /// <summary>Returns the effective relative install path without probing the filesystem.</summary>
    public static string ResolveWorkspaceInstallSubpath(WorkspaceFolderEntry workspace)
    {
        if (!string.IsNullOrWhiteSpace(workspace.PreferredSkillFolder))
        {
            string candidate = workspace.PreferredSkillFolder.Trim();
            try
            {
                _ = SkillSafetyGuard.ResolveSafeChildPath(workspace.Path, candidate);
                return string.Join('/', candidate.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // Invalid preferences use the same default as a new workspace.
            }
        }

        return ".agents/skills";
    }

    public Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        CancellationToken cancellationToken) =>
        ScanAsync(settings, forceRefresh: false, progress: null, onLocalReady: null, cancellationToken);

    public Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default) =>
        ScanAsync(settings, forceRefresh, progress: null, onLocalReady: null, cancellationToken);

    public async Task<SkillsScanResult> ScanAsync(
        AppSettings settings,
        bool forceRefresh,
        IProgress<ScanProgress>? progress,
        Action<SkillsScanResult>? onLocalReady = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        progress?.Report(new ScanProgress(4, ScanStage.ResolvingTargets, 0, 0, 0));

        var targets = ResolveTargetInstances(settings);
        var writableTargets = targets.Where(t => !t.IsReadOnly).ToList();
        int totalTargets = targets.Count;

        progress?.Report(new ScanProgress(10, ScanStage.ScanningLocal, 0, totalTargets, 0));

        var warnings = new List<string>();
        var discoveredSkills = new List<(SkillTargetInstance Target, DiscoveredSkillDir Skill, AurequoSkillMetadata? Metadata, SkillManifest Manifest)>();
        int scannedTargets = 0;
        foreach (SkillTargetInstance target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            scannedTargets++;
            int pct = totalTargets > 0 ? 10 + (int)Math.Round(45.0 * scannedTargets / totalTargets) : 55;
            progress?.Report(new ScanProgress(
                Math.Clamp(pct, 10, 55),
                ScanStage.ScanningLocal,
                scannedTargets,
                totalTargets,
                discoveredSkills.Count,
                target.DisplayName));

            if (!Directory.Exists(target.RootPath))
            {
                continue;
            }

            bool allowDotRoot = target.TargetId == "readonly:codex-system";
            int maxDepth = target.TargetId switch
            {
                "readonly:claude-plugins" => 6,
                "readonly:antigravity-plugins" => 4,
                _ => 2
            };

            foreach (DiscoveredSkillDir discovered in DiscoverSkillDirectories(target.RootPath, maxDepth, allowDotRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string skillDirectory = discovered.SkillDir;
                SkillManifest manifest = SkillManifestParser.ParseDirectory(skillDirectory, discovered.SkillId);
                discoveredSkills.Add((target, discovered, ReadAurequoMetadata(skillDirectory), manifest));
            }
        }

        var sourceRequests = new Dictionary<string, SkillSourceRef>(StringComparer.OrdinalIgnoreCase);
        var sourceKeysBySkillPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var localSkill in discoveredSkills.Where(entry => !entry.Target.IsReadOnly && entry.Metadata is not null))
        {
            AurequoSkillMetadata metadata = localSkill.Metadata!;
            string localKey = LocalSkillKey(localSkill.Target, localSkill.Skill);
            if (!TryCreateSourceRef(metadata, out SkillSourceRef? source, out string? sourceError)
                || source is null)
            {
                if (!string.IsNullOrWhiteSpace(sourceError))
                {
                    warnings.Add(sourceError);
                }
                continue;
            }

            string sourceKey = SourceGroupKey(source);
            sourceRequests.TryAdd(sourceKey, source);
            sourceKeysBySkillPath[localKey] = sourceKey;
        }

        var sourceTrees = new Dictionary<string, SkillSourceTree>(StringComparer.OrdinalIgnoreCase);
        var sourceFailures = new Dictionary<string, SkillSourceException>(StringComparer.OrdinalIgnoreCase);

        // Phase 1 local-first atomic publish: if upstream network checks are needed, let the UI display
        // the complete local Skills list immediately while upstream update badges resolve in the background.
        if (sourceRequests.Count > 0 && onLocalReady is not null)
        {
            SkillsScanResult localPreview = AssembleScanResult(
                settings,
                targets,
                writableTargets,
                discoveredSkills,
                sourceKeysBySkillPath,
                sourceTrees,
                sourceFailures,
                warnings,
                cancellationToken);
            onLocalReady(localPreview);
        }

        int totalSources = sourceRequests.Count;
        int checkedSources = 0;
        foreach (var (sourceKey, source) in sourceRequests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int pct = totalSources > 0 ? 55 + (int)Math.Round(35.0 * checkedSources / totalSources) : 90;
            progress?.Report(new ScanProgress(
                Math.Clamp(pct, 55, 90),
                ScanStage.CheckingUpstream,
                checkedSources + 1,
                totalSources,
                discoveredSkills.Count,
                source.Repo));

            try
            {
                ISkillSourceProvider provider = _providers.GetProvider(source.Host);
                sourceTrees[sourceKey] = await provider.FetchTreeAsync(source, forceRefresh, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (SkillSourceException exception)
            {
                sourceFailures[sourceKey] = exception;
                warnings.Add(exception.Message);
            }
            catch (Exception exception)
            {
                var failure = new SkillSourceException(
                    SkillSourceFailureKind.Network,
                    $"Could not check skill source '{source.Repo}': {exception.Message}",
                    exception);
                sourceFailures[sourceKey] = failure;
                warnings.Add(failure.Message);
            }
            finally
            {
                checkedSources++;
            }
        }

        progress?.Report(new ScanProgress(92, ScanStage.Indexing, totalTargets, totalTargets, discoveredSkills.Count));

        SkillsScanResult finalResult = AssembleScanResult(
            settings,
            targets,
            writableTargets,
            discoveredSkills,
            sourceKeysBySkillPath,
            sourceTrees,
            sourceFailures,
            warnings,
            cancellationToken);

        progress?.Report(new ScanProgress(100, ScanStage.Completed, totalTargets, totalTargets, finalResult.TotalSkills));
        return finalResult;
    }

    private SkillsScanResult AssembleScanResult(
        AppSettings settings,
        IReadOnlyList<SkillTargetInstance> targets,
        List<SkillTargetInstance> writableTargets,
        List<(SkillTargetInstance Target, DiscoveredSkillDir Skill, AurequoSkillMetadata? Metadata, SkillManifest Manifest)> discoveredSkills,
        Dictionary<string, string> sourceKeysBySkillPath,
        Dictionary<string, SkillSourceTree> sourceTrees,
        Dictionary<string, SkillSourceException> sourceFailures,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        // Scan installed skills only; upstream requests are limited to metadata-backed sources above.
        var builders = new Dictionary<string, SkillItemBuilder>(StringComparer.OrdinalIgnoreCase);

        foreach (var (target, discovered, aurequoMeta, manifest) in discoveredSkills)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isBuiltIn = target.IsReadOnly ||
                             SkillSafetyGuard.IsBuiltInSkillDirectory(discovered.SkillDir, _userProfileOverride);

            string? originRepo = !isBuiltIn ? aurequoMeta?.SourceRepo : null;
            string? originBranch = !isBuiltIn ? aurequoMeta?.Branch : null;
            string? originRelPath = !isBuiltIn ? aurequoMeta?.RelativePath : null;
            SkillSourceHost sourceHost = !isBuiltIn && aurequoMeta is not null
                ? aurequoMeta.SourceHost
                : SkillSourceHost.GitHub;
            string? sourceUrl = !isBuiltIn ? aurequoMeta?.SourceUrl : null;
            UpstreamSkillEntry? matchedUpstream = null;
            bool sourceCheckedSuccessfully = false;
            bool sourceMissing = false;

            if (!isBuiltIn && aurequoMeta is not null
                && sourceKeysBySkillPath.TryGetValue(LocalSkillKey(target, discovered), out string? sourceKey))
            {
                if (sourceTrees.TryGetValue(sourceKey, out SkillSourceTree? tree))
                {
                    sourceCheckedSuccessfully = tree.Warnings is null or { Count: 0 };
                    matchedUpstream = tree.Skills.FirstOrDefault(entry =>
                        entry.RelativePath.Equals(originRelPath, StringComparison.OrdinalIgnoreCase)
                        && entry.Branch.Equals(originBranch, StringComparison.OrdinalIgnoreCase));
                    sourceMissing = sourceCheckedSuccessfully && matchedUpstream is null;
                    sourceUrl ??= tree.Source.SourceUrl;
                }
                else if (sourceFailures.TryGetValue(sourceKey, out SkillSourceException? sourceFailure))
                {
                    sourceMissing = sourceFailure.Kind == SkillSourceFailureKind.NotFound;
                }
            }

            SkillUpdateStatus status = ComputeStatusForInstalledSkill(
                discovered.SkillDir,
                isBuiltIn,
                aurequoMeta,
                matchedUpstream,
                sourceMissing,
                sourceCheckedSuccessfully);

            bool hasUpstreamOrigin = !isBuiltIn && aurequoMeta is not null;
            string effectiveRelPath = matchedUpstream?.RelativePath ?? originRelPath ?? string.Empty;
            string effectiveBranch = matchedUpstream?.Branch ?? originBranch ?? "main";
            string? pluginName = matchedUpstream?.PluginName ?? aurequoMeta?.PluginName;
            string catalogKey = isBuiltIn
                ? $"builtin:{discovered.SkillId}"
                : hasUpstreamOrigin
                    ? $"{sourceHost}:{originRepo}@{effectiveBranch}:{(string.IsNullOrWhiteSpace(effectiveRelPath) ? "." : effectiveRelPath)}:{discovered.SkillId}"
                    : $"local:{discovered.SkillId}";

                if (!builders.TryGetValue(catalogKey, out SkillItemBuilder? builder))
                {
                    builder = new SkillItemBuilder
                    {
                        Id = discovered.SkillId,
                        Name = manifest.Name,
                        Description = manifest.Description,
                        Group = isBuiltIn
                            ? "Built-in / Plugin"
                            : hasUpstreamOrigin
                                ? pluginName ?? DeriveGroup(originRepo!, matchedUpstream?.RelativePath ?? originRelPath ?? string.Empty)
                                : "Custom / Project",
                        SourceRepo = isBuiltIn
                            ? target.DisplayName
                            : (originRepo ?? "Local Agent"),
                        SourceHost = sourceHost,
                        SourceUrl = sourceUrl,
                        PluginName = pluginName,
                        RelativeSourcePath = matchedUpstream?.RelativePath ?? originRelPath ?? string.Empty,
                        Branch = matchedUpstream?.Branch ?? originBranch,
                        IsProjectCustom = !isBuiltIn && !hasUpstreamOrigin,
                        IsBuiltIn = isBuiltIn,
                        License = manifest.License,
                        Compatibility = manifest.Compatibility,
                        Metadata = manifest.Metadata,
                        AllowedTools = manifest.AllowedTools,
                        MarkdownBody = manifest.MarkdownBody,
                        UpstreamTreeSha = matchedUpstream?.TreeSha,
                        UpstreamSkillMdBlobSha = matchedUpstream?.SkillMdBlobSha,
                        UpstreamFiles = matchedUpstream?.Files ?? []
                    };
                    builders[catalogKey] = builder;
                }
                else
                {
                    if (!isBuiltIn && builder.IsBuiltIn)
                    {
                        builder.IsBuiltIn = false;
                    }
                    if (builder.UpstreamFiles.Count == 0 && matchedUpstream is not null)
                    {
                        builder.UpstreamTreeSha = matchedUpstream.TreeSha;
                        builder.UpstreamSkillMdBlobSha = matchedUpstream.SkillMdBlobSha;
                        builder.UpstreamFiles = matchedUpstream.Files;
                    }
                }

            builder.InstanceStatuses[target.TargetId] = status;
            builder.InstalledPaths[target.TargetId] = discovered.SkillDir;
        }

        // Deduplicate writable local:<id> entries when exactly one upstream-tracked builder exists for the same skill ID.
        var localKeysToMerge = builders.Keys
            .Where(k => k.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (string localKey in localKeysToMerge)
        {
            if (!builders.TryGetValue(localKey, out SkillItemBuilder? localBuilder))
            {
                continue;
            }

            var matchingUpstream = builders
                .Where(kv => !kv.Key.StartsWith("local:", StringComparison.OrdinalIgnoreCase)
                    && !kv.Key.StartsWith("builtin:", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(kv.Value.Id, localBuilder.Id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matchingUpstream.Length != 1)
            {
                continue;
            }

            SkillItemBuilder upstreamBuilder = matchingUpstream[0].Value;
            foreach (var (targetId, path) in localBuilder.InstalledPaths)
            {
                upstreamBuilder.InstalledPaths.TryAdd(targetId, path);
            }
            foreach (var (targetId, targetStatus) in localBuilder.InstanceStatuses)
            {
                upstreamBuilder.InstanceStatuses.TryAdd(targetId, targetStatus);
            }

            builders.Remove(localKey);
        }

        // Finalize installed SkillItems and populate workspace/global status slots.
        var items = new List<SkillItem>(builders.Count);
        foreach (SkillItemBuilder builder in builders.Values)
        {
            // Omit pure built-in items unless ShowBuiltInAgentSkills is enabled
            bool installedOnWritableNonBuiltIn = builder.InstanceStatuses.Any(kv =>
                kv.Value != SkillUpdateStatus.BuiltInReadOnly &&
                kv.Value != SkillUpdateStatus.NotInstalled);

            if (builder.IsBuiltIn && !installedOnWritableNonBuiltIn && !settings.ShowBuiltInAgentSkills)
            {
                continue;
            }

            foreach (SkillTargetInstance writable in writableTargets)
            {
                builder.InstanceStatuses.TryAdd(writable.TargetId, SkillUpdateStatus.NotInstalled);
            }

            var targetInstances = targets
                .Where(t => !t.IsReadOnly || builder.InstanceStatuses.ContainsKey(t.TargetId))
                .ToList();

            items.Add(new SkillItem
            {
                Id = builder.Id,
                Name = builder.Name,
                Description = builder.Description,
                Group = builder.Group,
                SourceRepo = builder.SourceRepo,
                SourceHost = builder.SourceHost,
                SourceUrl = builder.SourceUrl,
                PluginName = builder.PluginName,
                RelativeSourcePath = builder.RelativeSourcePath,
                Branch = builder.Branch,
                IsProjectCustom = builder.IsProjectCustom,
                IsBuiltIn = builder.IsBuiltIn,
                License = builder.License,
                Compatibility = builder.Compatibility,
                Metadata = builder.Metadata,
                AllowedTools = builder.AllowedTools,
                MarkdownBody = builder.MarkdownBody,
                TargetInstances = targetInstances,
                InstanceStatuses = builder.InstanceStatuses,
                InstalledPaths = builder.InstalledPaths,
                UpstreamTreeSha = builder.UpstreamTreeSha,
                UpstreamSkillMdBlobSha = builder.UpstreamSkillMdBlobSha,
                UpstreamFiles = builder.UpstreamFiles
            });
        }

        var orderedSkills = items
            .OrderBy(s => s.IsBuiltIn ? 2 : s.IsProjectCustom ? 1 : 0)
            .ThenBy(s => s.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SkillsScanResult
        {
            Skills = orderedSkills,
            Targets = targets,
            ScannedAt = DateTimeOffset.UtcNow,
            Warnings = warnings
        };
    }

    /// <summary>
    /// Parses name and description from SKILL.md YAML frontmatter if available.
    /// </summary>
    public static (string Name, string Description) ParseSkillMetadata(string skillDirectory, string defaultId)
    {
        SkillManifest manifest = SkillManifestParser.ParseDirectory(skillDirectory, defaultId);
        return (manifest.Name, manifest.Description);
    }

    /// <summary>
    /// Computes concatenated SHA256 of all files in directory.
    /// </summary>
    public static string ComputeDirectoryHash(string dirPath)
    {
        if (!Directory.Exists(dirPath)) return string.Empty;

        try
        {
            using var sha = SHA256.Create();
            var files = Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories)
                .OrderBy(f => Path.GetRelativePath(dirPath, f).Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
                .ToList();

            var hashes = new List<string>(files.Count);
            foreach (var file in files)
            {
                byte[] bytes = File.ReadAllBytes(file);
                hashes.Add(Convert.ToHexString(sha.ComputeHash(bytes)));
            }

            return string.Concat(hashes);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static SkillUpdateStatus ComputeStatusForInstalledSkill(
        string skillDir,
        bool isBuiltIn,
        AurequoSkillMetadata? aurequoMeta,
        UpstreamSkillEntry? matchedUpstream,
        bool sourceMissing,
        bool sourceCheckedSuccessfully)
    {
        if (isBuiltIn)
        {
            return SkillUpdateStatus.BuiltInReadOnly;
        }

        if (aurequoMeta is null)
        {
            return SkillUpdateStatus.ProjectCustomProtected;
        }

        if (sourceMissing)
        {
            return SkillUpdateStatus.MissingSource;
        }

        Dictionary<string, string> localBlobShas = GitHubSkillsRegistryService.ComputeLocalFileBlobShas(skillDir);

        if (!AreFileShaMapsEqual(localBlobShas, aurequoMeta.FileBlobShas))
        {
            return SkillUpdateStatus.ModifiedLocally;
        }

        if (matchedUpstream is not null)
        {
            var upstreamShaMap = matchedUpstream.Files.ToDictionary(
                f => f.RelativePath,
                f => f.BlobSha,
                StringComparer.OrdinalIgnoreCase);

            if (AreFileShaMapsEqual(localBlobShas, upstreamShaMap))
            {
                return SkillUpdateStatus.UpToDate;
            }

            Dictionary<string, string> localRawShas = ComputeLocalFileBlobShasRaw(skillDir);
            return AreFileShaMapsEqual(localRawShas, upstreamShaMap)
                ? SkillUpdateStatus.UpToDate
                : SkillUpdateStatus.UpdateAvailable;
        }

        if (sourceMissing || sourceCheckedSuccessfully)
        {
            return SkillUpdateStatus.MissingSource;
        }

        return SkillUpdateStatus.UpToDate;
    }

    private static bool TryCreateSourceRef(
        AurequoSkillMetadata metadata,
        out SkillSourceRef? source,
        out string? error)
    {
        string input = string.IsNullOrWhiteSpace(metadata.SourceUrl)
            ? metadata.SourceRepo
            : metadata.SourceUrl;
        if (!SkillSourceUrlParser.TryParse(input, out SkillSourceRef? parsed, out error) || parsed is null)
        {
            error = $"Could not check installed skill source '{metadata.SourceRepo}': {error}";
            source = null;
            return false;
        }

        if (metadata.SourceHost != parsed.Host)
        {
            error = $"Could not check installed skill source '{metadata.SourceRepo}': source host metadata does not match its URL.";
            source = null;
            return false;
        }

        string branch = string.IsNullOrWhiteSpace(metadata.Branch)
            ? parsed.Branch ?? "main"
            : metadata.Branch;
        source = parsed with
        {
            Repo = metadata.SourceRepo,
            Branch = branch,
            Subpath = null,
            SourceUrl = string.IsNullOrWhiteSpace(metadata.SourceUrl) ? parsed.SourceUrl : metadata.SourceUrl
        };
        error = null;
        return true;
    }

    private static string LocalSkillKey(SkillTargetInstance target, DiscoveredSkillDir skill) =>
        $"{target.TargetId}|{Path.GetFullPath(skill.SkillDir)}";

    private static string SourceGroupKey(SkillSourceRef source) =>
        $"{source.Host}|{source.BaseUrl.TrimEnd('/')}|{source.Repo}@{source.Branch}";

    private static bool AreFileShaMapsEqual(
        IReadOnlyDictionary<string, string> left,
        IReadOnlyDictionary<string, string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (var (path, sha) in left)
        {
            if (!right.TryGetValue(path, out string? otherSha) ||
                !sha.Equals(otherSha, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<string, string> ComputeLocalFileBlobShasRaw(string skillDirectory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(skillDirectory))
        {
            return result;
        }

        foreach (string file in Directory.GetFiles(skillDirectory, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(skillDirectory, file).Replace('\\', '/');
            if (rel.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(seg => seg.StartsWith('.')))
            {
                continue;
            }

            result[rel] = GitHubSkillsRegistryService.ComputeGitBlobSha1Raw(File.ReadAllBytes(file));
        }

        return result;
    }


    private static IEnumerable<DiscoveredSkillDir> DiscoverSkillDirectories(
        string rootDir,
        int maxDepth,
        bool allowDotRoot)
    {
        if (!Directory.Exists(rootDir))
        {
            yield break;
        }

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (currentDir, depth) = queue.Dequeue();

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
            }
            catch
            {
                continue;
            }

            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);

            foreach (string subDir in subDirs)
            {
                string dirName = Path.GetFileName(subDir);
                if (string.IsNullOrEmpty(dirName))
                {
                    continue;
                }

                // Skip hidden/staging dot-directories (e.g. .git, .aurequo-staging-*, .kits)
                if (dirName.StartsWith('.') && !(allowDotRoot && depth == 0 && dirName.Equals(".system", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (File.Exists(Path.Combine(subDir, "SKILL.md")))
                {
                    // Stop recursing once SKILL.md is found so references/ or scripts/ are never misclassified
                    yield return new DiscoveredSkillDir(dirName, subDir);
                    continue;
                }

                if (depth + 1 < maxDepth)
                {
                    queue.Enqueue((subDir, depth + 1));
                }
            }
        }
    }

    private static AurequoSkillMetadata? ReadAurequoMetadata(string skillDir)
    {
        string metaPath = Path.Combine(skillDir, ".aurequo-skill.json");
        if (!File.Exists(metaPath))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(metaPath);
            var meta = JsonSerializer.Deserialize(json, SkillMetadataJsonContext.Default.AurequoSkillMetadata);
            return meta is not null && !string.IsNullOrWhiteSpace(meta.SourceRepo) ? meta : null;
        }
        catch
        {
            return null;
        }
    }

    private static string DeriveGroup(string sourceRepo, string relativePath)
    {
        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            string[] segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length >= 2)
            {
                int skillsIdx = Array.FindIndex(segments, s => s.Equals("skills", StringComparison.OrdinalIgnoreCase));
                if (skillsIdx > 0)
                {
                    return FormatGroupSegment(segments[skillsIdx - 1]);
                }
            }
        }

        return sourceRepo;
    }

    private static string FormatGroupSegment(string segment)
    {
        if (segment.Equals("agent-plugin", StringComparison.OrdinalIgnoreCase))
        {
            return "WinUI";
        }
        return segment;
    }

    private sealed record DiscoveredSkillDir(string SkillId, string SkillDir);

    private sealed class SkillItemBuilder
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
        public bool IsBuiltIn { get; set; }
        public string? License { get; init; }
        public string? Compatibility { get; init; }
        public IReadOnlyDictionary<string, string> Metadata { get; init; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<string> AllowedTools { get; init; } = [];
        public string MarkdownBody { get; init; } = string.Empty;
        public string? UpstreamTreeSha { get; set; }
        public string? UpstreamSkillMdBlobSha { get; set; }
        public IReadOnlyList<UpstreamSkillFile> UpstreamFiles { get; set; } = [];
        public Dictionary<string, SkillUpdateStatus> InstanceStatuses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> InstalledPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

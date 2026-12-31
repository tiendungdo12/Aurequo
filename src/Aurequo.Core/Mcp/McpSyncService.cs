using System.Net;
using Aurequo.Core.Net;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Performs MCP server mutations (toggle enable/disable via native flags or stash, upsert, remove,
/// cross-agent sync with automatic JSON/TOML translation) and server health probes.
/// </summary>
public interface IMcpSyncService
{
    /// <summary>
    /// Enables or disables <paramref name="nativeKey"/> on <paramref name="target"/>.
    /// Uses native <c>enabled = true/false</c> for Codex and stash+remove / restore+unstash for JSON agents.
    /// </summary>
    Task<McpMutationResult> SetEnabledAsync(
        McpTargetInstance target,
        string nativeKey,
        bool enabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates an MCP server definition on <paramref name="target"/>.
    /// </summary>
    Task<McpMutationResult> UpsertServerAsync(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition definition,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently removes an MCP server from both live configuration and stash on <paramref name="target"/>.
    /// </summary>
    Task<McpMutationResult> RemoveServerAsync(
        McpTargetInstance target,
        string nativeKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies/syncs <paramref name="sourceDefinition"/> to <paramref name="destinationTarget"/>,
    /// translating formats automatically (JSON &lt;-&gt; TOML, <c>serverUrl</c> &lt;-&gt; <c>url</c>, <c>mcpServers</c> &lt;-&gt; <c>servers</c>).
    /// </summary>
    Task<McpMutationResult> SyncToTargetAsync(
        McpServerDefinition sourceDefinition,
        McpTargetInstance destinationTarget,
        string? nativeKeyOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs a lightweight health check: verifies STDIO executable resolution on disk/PATH,
    /// or probes HTTP/SSE endpoint reachability with a short timeout.
    /// </summary>
    Task<McpHealthCheckResult> CheckHealthAsync(
        McpServerDefinition definition,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="IMcpSyncService"/>.
/// </summary>
public sealed class McpSyncService : IMcpSyncService
{
    private static readonly TimeSpan HttpProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly IMcpStashStore _stashStore;
    private readonly IReadOnlyList<IMcpConfigAdapter> _adapters;
    private readonly HttpClient _httpClient;
    private readonly string? _userProfileOverride;

    /// <summary>
    /// Initializes a new instance of <see cref="McpSyncService"/>.
    /// </summary>
    public McpSyncService(
        IMcpStashStore? stashStore = null,
        IEnumerable<IMcpConfigAdapter>? adapters = null,
        HttpClient? httpClient = null,
        string? userProfileOverride = null,
        string? stashPathOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
        _stashStore = stashStore ?? new McpStashStore(stashPathOverride);
        _httpClient = httpClient ?? SharedHttp.Client;
        _adapters = adapters?.ToList() ??
        [
            new JsonMcpConfigAdapter(_userProfileOverride),
            new CodexTomlMcpConfigAdapter(_userProfileOverride),
            new ZedMcpConfigAdapter(_userProfileOverride),
            new OpenCodeMcpConfigAdapter(_userProfileOverride)
        ];
    }

    /// <inheritdoc />
    public async Task<McpMutationResult> SetEnabledAsync(
        McpTargetInstance target,
        string nativeKey,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        McpSafetyGuard.VerifyWritable(target, nativeKey, definition: null, _userProfileOverride);

        IMcpConfigAdapter adapter = ResolveAdapter(target);

        if (adapter.SupportsNativeEnabled(target))
        {
            bool updated = await adapter.SetNativeEnabledAsync(target, nativeKey, enabled, cancellationToken).ConfigureAwait(false);
            return new McpMutationResult
            {
                Success = updated,
                Message = updated
                    ? $"Set '{nativeKey}' enabled={enabled.ToString().ToLowerInvariant()} in {target.DisplayName}."
                    : $"Server '{nativeKey}' was not found in {target.DisplayName}."
            };
        }

        if (!enabled)
        {
            IReadOnlyDictionary<string, McpServerDefinition> liveServers =
                await adapter.ReadServersAsync(target, cancellationToken).ConfigureAwait(false);

            if (!liveServers.TryGetValue(nativeKey, out McpServerDefinition? existingDef))
            {
                McpStashEntry? alreadyStashed = await _stashStore.GetAsync(target.TargetId, nativeKey, cancellationToken).ConfigureAwait(false);
                return new McpMutationResult
                {
                    Success = alreadyStashed is not null,
                    Message = alreadyStashed is not null
                        ? $"Server '{nativeKey}' is already disabled (stashed) for {target.DisplayName}."
                        : $"Server '{nativeKey}' was not found in {target.DisplayName}."
                };
            }

            McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);

            // Stash FIRST so a failure during live removal never causes configuration loss
            await _stashStore.PutAsync(target.TargetId, nativeKey, existingDef, cancellationToken).ConfigureAwait(false);
            await adapter.RemoveServerAsync(target, nativeKey, cancellationToken).ConfigureAwait(false);

            return new McpMutationResult
            {
                Success = true,
                Message = $"Disabled '{nativeKey}' on {target.DisplayName} and preserved its configuration in stash."
            };
        }
        else
        {
            McpStashEntry? stashed = await _stashStore.GetAsync(target.TargetId, nativeKey, cancellationToken).ConfigureAwait(false);
            if (stashed is not null)
            {
                McpSafetyGuard.VerifyWritable(target, nativeKey, stashed.Definition, _userProfileOverride);

                // Restore live config FIRST before clearing stash so a write failure preserves the stash copy
                await adapter.UpsertServerAsync(target, nativeKey, stashed.Definition, cancellationToken).ConfigureAwait(false);
                await _stashStore.RemoveAsync(target.TargetId, nativeKey, cancellationToken).ConfigureAwait(false);

                return new McpMutationResult
                {
                    Success = true,
                    Message = $"Restored '{nativeKey}' to {target.DisplayName} from stash."
                };
            }

            IReadOnlyDictionary<string, McpServerDefinition> liveServers =
                await adapter.ReadServersAsync(target, cancellationToken).ConfigureAwait(false);

            if (liveServers.ContainsKey(nativeKey))
            {
                return new McpMutationResult
                {
                    Success = true,
                    Message = $"Server '{nativeKey}' is already enabled on {target.DisplayName}."
                };
            }

            return new McpMutationResult
            {
                Success = false,
                Message = $"Server '{nativeKey}' was not found in stash or live configuration for {target.DisplayName}."
            };
        }
    }

    /// <inheritdoc />
    public async Task<McpMutationResult> UpsertServerAsync(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(definition);

        McpSafetyGuard.VerifyWritable(target, nativeKey, definition, _userProfileOverride);

        IMcpConfigAdapter adapter = ResolveAdapter(target);
        var warnings = BuildCompatibilityWarnings(definition, target);

        await adapter.UpsertServerAsync(target, nativeKey, definition with { Id = nativeKey }, cancellationToken).ConfigureAwait(false);

        // If previously stashed as disabled, clear stale stash entry because it is now live
        await _stashStore.RemoveAsync(target.TargetId, nativeKey, cancellationToken).ConfigureAwait(false);

        return new McpMutationResult
        {
            Success = true,
            Message = $"Saved '{nativeKey}' to {target.DisplayName}.",
            Warnings = warnings
        };
    }

    /// <inheritdoc />
    public async Task<McpMutationResult> RemoveServerAsync(
        McpTargetInstance target,
        string nativeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        McpSafetyGuard.VerifyWritable(target, nativeKey, definition: null, _userProfileOverride);

        IMcpConfigAdapter adapter = ResolveAdapter(target);

        bool removedLive = await adapter.RemoveServerAsync(target, nativeKey, cancellationToken).ConfigureAwait(false);
        bool removedStash = await _stashStore.RemoveAsync(target.TargetId, nativeKey, cancellationToken).ConfigureAwait(false);

        bool removedAny = removedLive || removedStash;
        return new McpMutationResult
        {
            Success = removedAny,
            Message = removedAny
                ? $"Removed '{nativeKey}' from {target.DisplayName}."
                : $"Server '{nativeKey}' was not found on {target.DisplayName}."
        };
    }

    /// <inheritdoc />
    public async Task<McpMutationResult> SyncToTargetAsync(
        McpServerDefinition sourceDefinition,
        McpTargetInstance destinationTarget,
        string? nativeKeyOverride = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceDefinition);
        ArgumentNullException.ThrowIfNull(destinationTarget);

        string destKey = !string.IsNullOrWhiteSpace(nativeKeyOverride)
            ? nativeKeyOverride.Trim()
            : sourceDefinition.Id;

        McpSafetyGuard.VerifyWritable(destinationTarget, destKey, sourceDefinition, _userProfileOverride);

        McpServerDefinition translated = sourceDefinition with
        {
            Id = destKey,
            Transport = sourceDefinition.Transport == McpTransportKind.Unknown
                ? McpServerDefinition.InferTransport(sourceDefinition.Command, sourceDefinition.Url)
                : sourceDefinition.Transport,
            NativeEnabled = destinationTarget.AgentTarget == McpAgentTarget.OpenAiCodex
                ? (sourceDefinition.NativeEnabled ?? true)
                : null
        };

        return await UpsertServerAsync(destinationTarget, destKey, translated, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<McpHealthCheckResult> CheckHealthAsync(
        McpServerDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);

        McpTransportKind transport = definition.Transport == McpTransportKind.Unknown
            ? McpServerDefinition.InferTransport(definition.Command, definition.Url)
            : definition.Transport;

        if (transport == McpTransportKind.Stdio || !string.IsNullOrWhiteSpace(definition.Command))
        {
            return CheckStdioHealth(definition);
        }

        if (transport is McpTransportKind.StreamableHttp or McpTransportKind.Sse || !string.IsNullOrWhiteSpace(definition.Url))
        {
            return await CheckHttpHealthAsync(definition, cancellationToken).ConfigureAwait(false);
        }

        return new McpHealthCheckResult
        {
            IsHealthy = false,
            Summary = "Incomplete configuration",
            Detail = "Neither a STDIO command nor a remote URL is configured."
        };
    }

    private static McpHealthCheckResult CheckStdioHealth(McpServerDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.Command))
        {
            return new McpHealthCheckResult
            {
                IsHealthy = false,
                Summary = "Missing STDIO command",
                Detail = "No executable path or command name is configured."
            };
        }

        string? resolved = ResolveExecutableOnDiskOrPath(definition.Command.Trim().Trim('"'));
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return new McpHealthCheckResult
            {
                IsHealthy = true,
                Summary = $"Executable found ({Path.GetFileName(resolved)})",
                Detail = resolved
            };
        }

        return new McpHealthCheckResult
        {
            IsHealthy = false,
            Summary = $"Command '{definition.Command}' not found",
            Detail = $"Could not locate '{definition.Command}' on disk or in PATH."
        };
    }

    private async Task<McpHealthCheckResult> CheckHttpHealthAsync(
        McpServerDefinition definition,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(definition.Url))
        {
            return new McpHealthCheckResult
            {
                IsHealthy = false,
                Summary = "Missing remote URL",
                Detail = "No HTTP/SSE endpoint URL is configured."
            };
        }

        if (!Uri.TryCreate(definition.Url.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new McpHealthCheckResult
            {
                IsHealthy = false,
                Summary = "Invalid endpoint URL",
                Detail = $"'{definition.Url}' is not a valid HTTP or HTTPS URI."
            };
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(HttpProbeTimeout);

        try
        {
            using HttpResponseMessage headResponse = await SendProbeRequestAsync(
                HttpMethod.Head,
                uri,
                definition.Headers,
                timeoutCts.Token).ConfigureAwait(false);

            HttpResponseMessage finalResponse = headResponse;
            HttpResponseMessage? getResponse = null;

            if (headResponse.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
            {
                getResponse = await SendProbeRequestAsync(
                    HttpMethod.Get,
                    uri,
                    definition.Headers,
                    timeoutCts.Token).ConfigureAwait(false);
                finalResponse = getResponse;
            }

            try
            {
                int code = (int)finalResponse.StatusCode;
                bool reachable = code is >= 200 and < 500;
                return new McpHealthCheckResult
                {
                    IsHealthy = reachable,
                    Summary = reachable
                        ? $"Reachable (HTTP {code} {finalResponse.ReasonPhrase})"
                        : $"Server error (HTTP {code} {finalResponse.ReasonPhrase})",
                    Detail = uri.ToString()
                };
            }
            finally
            {
                getResponse?.Dispose();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new McpHealthCheckResult
            {
                IsHealthy = false,
                Summary = $"Timed out after {(int)HttpProbeTimeout.TotalSeconds}s",
                Detail = uri.ToString()
            };
        }
        catch (HttpRequestException ex)
        {
            return new McpHealthCheckResult
            {
                IsHealthy = false,
                Summary = "Connection failed",
                Detail = ex.Message
            };
        }
    }

    private async Task<HttpResponseMessage> SendProbeRequestAsync(
        HttpMethod method,
        Uri uri,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, uri);
        foreach (var (key, value) in headers)
        {
            if (!string.IsNullOrWhiteSpace(key) && !value.Contains("${input:", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.TryAddWithoutValidation(key, value);
            }
        }

        return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
    }

    private static string? ResolveExecutableOnDiskOrPath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        string[] pathExts = GetPathExtensions();

        // Rooted or relative path with directory separator
        if (Path.IsPathRooted(command) || command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
        {
            if (File.Exists(command))
            {
                return Path.GetFullPath(command);
            }

            if (!Path.HasExtension(command))
            {
                foreach (string ext in pathExts)
                {
                    string candidate = command + ext;
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
            }

            return null;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        bool hasExt = Path.HasExtension(command);
        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            try
            {
                string direct = Path.Combine(dir, command);
                if (File.Exists(direct))
                {
                    return Path.GetFullPath(direct);
                }

                if (!hasExt)
                {
                    foreach (string ext in pathExts)
                    {
                        string withExt = Path.Combine(dir, command + ext);
                        if (File.Exists(withExt))
                        {
                            return Path.GetFullPath(withExt);
                        }
                    }
                }
            }
            catch
            {
                // Skip invalid PATH segments
            }
        }

        return null;
    }

    private static string[] GetPathExtensions()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        string? pathext = Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(pathext))
        {
            return [".exe", ".cmd", ".bat", ".com", ".ps1"];
        }

        return pathext
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().StartsWith('.') ? e.Trim() : "." + e.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> BuildCompatibilityWarnings(McpServerDefinition definition, McpTargetInstance destination)
    {
        var warnings = new List<string>();
        if (destination.AgentTarget != McpAgentTarget.VsCode &&
            McpSafetyGuard.ContainsVsCodeInputVariables(definition))
        {
            warnings.Add(
                $"Server '{definition.Id}' contains VS Code '${{input:...}}' placeholders that will not be prompted automatically in {destination.DisplayName}. Replace them with concrete values or environment variables.");
        }

        return warnings;
    }

    private IMcpConfigAdapter ResolveAdapter(McpTargetInstance target) =>
        _adapters.FirstOrDefault(a => a.CanHandle(target))
        ?? throw new NotSupportedException($"No MCP configuration adapter registered for target '{target.DisplayName}' ({target.AgentTarget}).");
}

using System.Net.Http.Headers;
using System.Text.Json;
using Aurequo.Core.Net;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Package registry ecosystem identified for an MCP STDIO server command.
/// </summary>
public enum McpPackageEcosystem
{
    None = 0,
    Npm = 1,
    PyPi = 2
}

/// <summary>
/// Outcome status of checking an MCP server for upstream updates or endpoint availability.
/// </summary>
public enum McpUpdateStatus
{
    Unknown = 0,
    UpToDate = 1,
    UpdateAvailable = 2,
    RemoteOnline = 3,
    RemoteUnreachable = 4,
    LocalFound = 5,
    LocalMissing = 6,
    Error = 7
}

/// <summary>
/// Detected registry package reference parsed from an MCP server definition.
/// </summary>
public sealed record McpPackageSpec(
    McpPackageEcosystem Ecosystem,
    string PackageName,
    string? PinnedVersion,
    int ArgIndex,
    string? Prefix = null,
    string? Extras = null);

/// <summary>
/// Result of checking a single MCP server for updates (npm/PyPI registry) or reachability.
/// </summary>
public sealed record McpUpdateCheckResult(
    string CanonicalId,
    McpUpdateStatus Status,
    McpPackageEcosystem Ecosystem,
    string? PackageName,
    string? PinnedVersion,
    string? LatestVersion,
    string Summary,
    string? Detail,
    DateTimeOffset CheckedAtUtc);

/// <summary>
/// Checks installed MCP servers for upstream registry updates (npm / PyPI) or endpoint/binary availability,
/// and produces updated server definitions when upgrading pinned package versions.
/// </summary>
public interface IMcpUpdateService
{
    Task<IReadOnlyDictionary<string, McpUpdateCheckResult>> CheckUpdatesAsync(
        IReadOnlyList<McpInventoryItem> items,
        CancellationToken cancellationToken = default);

    Task<McpUpdateCheckResult> CheckSingleServerAsync(
        McpInventoryItem item,
        CancellationToken cancellationToken = default);

    McpServerDefinition? BuildUpdatedDefinition(
        McpServerDefinition current,
        McpUpdateCheckResult checkResult);

    McpServerDefinition? BuildPinnedDefinition(
        McpServerDefinition current,
        McpUpdateCheckResult checkResult);
}

/// <summary>
/// Live implementation of <see cref="IMcpUpdateService"/> querying npm, PyPI, and <see cref="IMcpSyncService"/>.
/// </summary>
public sealed class McpUpdateService : IMcpUpdateService
{
    private static readonly TimeSpan RegistryTimeout = TimeSpan.FromSeconds(6);

    private static readonly HashSet<string> UvxValueFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--from", "--with", "--with-editable", "--with-requirements", "--python", "-p",
        "--index-url", "-i", "--extra-index-url", "--find-links", "-f",
        "--exclude-newer", "--spec", "--directory", "-C", "--refresh-package"
    };

    private static readonly HashSet<string> NpxValueFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-p", "--package", "-c", "--call", "--shell", "--cache", "--prefix", "--userconfig"
    };

    private readonly IMcpSyncService _syncService;
    private readonly HttpClient _httpClient;
    private readonly bool _enableNetwork;

    public McpUpdateService(
        IMcpSyncService? syncService = null,
        HttpClient? httpClient = null,
        bool enableNetwork = true)
    {
        _syncService = syncService ?? new McpSyncService();
        _httpClient = httpClient ?? SharedHttp.Client;
        _enableNetwork = enableNetwork;
    }

    public async Task<IReadOnlyDictionary<string, McpUpdateCheckResult>> CheckUpdatesAsync(
        IReadOnlyList<McpInventoryItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        var results = new Dictionary<string, McpUpdateCheckResult>(StringComparer.OrdinalIgnoreCase);
        if (items.Count == 0)
        {
            return results;
        }

        // Scope update checking strictly to package-managed MCP servers (npm / PyPI).
        // Remote HTTP/SSE web MCPs and local binaries/scripts remain fully managed and
        // can be verified individually via Test connection (CheckHealthAsync).
        McpInventoryItem[] packageManagedItems = items
            .Where(item => TryDetectPackageSpec(item.PrimaryDefinition, out _))
            .ToArray();

        if (packageManagedItems.Length == 0)
        {
            return results;
        }

        using var throttle = new SemaphoreSlim(4, 4);
        var tasks = packageManagedItems.Select(async item =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                McpUpdateCheckResult res = await CheckSingleAsync(item, cancellationToken).ConfigureAwait(false);
                lock (results)
                {
                    results[item.CanonicalId] = res;
                }
            }
            finally
            {
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    public Task<McpUpdateCheckResult> CheckSingleServerAsync(
        McpInventoryItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return CheckSingleAsync(item, cancellationToken);
    }

    public McpServerDefinition? BuildUpdatedDefinition(
        McpServerDefinition current,
        McpUpdateCheckResult checkResult)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(checkResult);

        if (checkResult.Status != McpUpdateStatus.UpdateAvailable
            || string.IsNullOrWhiteSpace(checkResult.LatestVersion))
        {
            return null;
        }

        return ReplacePackageVersionArg(current, checkResult.LatestVersion);
    }

    public McpServerDefinition? BuildPinnedDefinition(
        McpServerDefinition current,
        McpUpdateCheckResult checkResult)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(checkResult);

        if (checkResult.Status is not (McpUpdateStatus.UpToDate or McpUpdateStatus.UpdateAvailable)
            || string.IsNullOrWhiteSpace(checkResult.LatestVersion))
        {
            return null;
        }

        return ReplacePackageVersionArg(current, checkResult.LatestVersion);
    }

    private static McpServerDefinition? ReplacePackageVersionArg(
        McpServerDefinition current,
        string targetVersion)
    {
        if (!TryDetectPackageSpec(current, out McpPackageSpec? spec)
            || spec is null
            || spec.ArgIndex < 0
            || spec.ArgIndex >= current.Args.Count)
        {
            return null;
        }

        string updatedSpec = spec.Ecosystem switch
        {
            McpPackageEcosystem.Npm => $"{spec.PackageName}@{targetVersion}",
            McpPackageEcosystem.PyPi => $"{spec.PackageName}{spec.Extras ?? string.Empty}=={targetVersion}",
            _ => string.Empty
        };
        if (string.IsNullOrEmpty(updatedSpec))
        {
            return null;
        }

        string[] nextArgs = current.Args.ToArray();
        nextArgs[spec.ArgIndex] = (spec.Prefix ?? string.Empty) + updatedSpec;

        return current with { Args = nextArgs };
    }

    /// <summary>
    /// Returns <see langword="true"/> when the MCP server definition references a version-managed
    /// package registry (npm or PyPI) eligible for update checking.
    /// </summary>
    public static bool IsVersionManaged(McpServerDefinition definition) =>
        TryDetectPackageSpec(definition, out _);

    public static bool TryDetectPackageSpec(McpServerDefinition definition, out McpPackageSpec? spec)
    {
        ArgumentNullException.ThrowIfNull(definition);
        spec = null;

        if (definition.Transport != McpTransportKind.Stdio || string.IsNullOrWhiteSpace(definition.Command))
        {
            return false;
        }

        string cmdName = Path.GetFileNameWithoutExtension(definition.Command.Trim()).ToLowerInvariant();
        IReadOnlyList<string> args = definition.Args;

        if (cmdName is "npx" or "bunx" or "npm" or "pnpm")
        {
            return TryParseNpmArgs(cmdName, args, out spec);
        }

        if (cmdName is "uvx" or "uv" or "pipx")
        {
            return TryParsePyPiArgs(cmdName, args, out spec);
        }

        return false;
    }

    private static bool TryParseNpmArgs(string cmdName, IReadOnlyList<string> args, out McpPackageSpec? spec)
    {
        spec = null;
        int i = 0;

        if (cmdName == "npm" && args.Count > 0 && args[0].Equals("exec", StringComparison.OrdinalIgnoreCase))
        {
            i = 1;
        }
        else if (cmdName == "pnpm" && args.Count > 0 && (args[0].Equals("dlx", StringComparison.OrdinalIgnoreCase) || args[0].Equals("exec", StringComparison.OrdinalIgnoreCase)))
        {
            i = 1;
        }

        while (i < args.Count)
        {
            string arg = args[i];
            if (string.IsNullOrWhiteSpace(arg) || arg == "--")
            {
                i++;
                continue;
            }

            if (arg.StartsWith("--package=", StringComparison.OrdinalIgnoreCase))
            {
                string raw = arg["--package=".Length..];
                if (TrySplitNpmNameAndVersion(raw, out string pkg, out string? ver))
                {
                    spec = new McpPackageSpec(McpPackageEcosystem.Npm, pkg, ver, i, Prefix: "--package=");
                    return true;
                }
                i++;
                continue;
            }

            if (NpxValueFlags.Contains(arg))
            {
                if ((arg.Equals("-p", StringComparison.Ordinal) || arg.Equals("--package", StringComparison.OrdinalIgnoreCase))
                    && i + 1 < args.Count)
                {
                    string raw = args[i + 1];
                    if (TrySplitNpmNameAndVersion(raw, out string pkg, out string? ver))
                    {
                        spec = new McpPackageSpec(McpPackageEcosystem.Npm, pkg, ver, i + 1);
                        return true;
                    }
                }
                i += 2;
                continue;
            }

            if (arg.StartsWith('-'))
            {
                i++;
                continue;
            }

            if (TrySplitNpmNameAndVersion(arg, out string pkgName, out string? version))
            {
                spec = new McpPackageSpec(McpPackageEcosystem.Npm, pkgName, version, i);
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool TryParsePyPiArgs(string cmdName, IReadOnlyList<string> args, out McpPackageSpec? spec)
    {
        spec = null;
        int i = 0;

        if (cmdName == "uv")
        {
            if (args.Count >= 2 && args[0].Equals("tool", StringComparison.OrdinalIgnoreCase) && args[1].Equals("run", StringComparison.OrdinalIgnoreCase))
            {
                i = 2;
            }
            else if (args.Count >= 1 && args[0].Equals("run", StringComparison.OrdinalIgnoreCase))
            {
                i = 1;
            }
            else
            {
                return false;
            }
        }
        else if (cmdName == "pipx")
        {
            if (args.Count >= 1 && args[0].Equals("run", StringComparison.OrdinalIgnoreCase))
            {
                i = 1;
            }
            else if (args.Count >= 1 && args[0].StartsWith('-'))
            {
                return false;
            }
        }

        while (i < args.Count)
        {
            string arg = args[i];
            if (string.IsNullOrWhiteSpace(arg) || arg == "--")
            {
                i++;
                continue;
            }

            if (arg.StartsWith("--from=", StringComparison.OrdinalIgnoreCase))
            {
                string raw = arg["--from=".Length..];
                if (TrySplitPyPiNameAndVersion(raw, out string pkg, out string? extras, out string? ver))
                {
                    spec = new McpPackageSpec(McpPackageEcosystem.PyPi, pkg, ver, i, Prefix: "--from=", Extras: extras);
                    return true;
                }
                i++;
                continue;
            }

            if (arg.Equals("--from", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                string raw = args[i + 1];
                if (TrySplitPyPiNameAndVersion(raw, out string pkg, out string? extras, out string? ver))
                {
                    spec = new McpPackageSpec(McpPackageEcosystem.PyPi, pkg, ver, i + 1, Extras: extras);
                    return true;
                }
                i += 2;
                continue;
            }

            if (UvxValueFlags.Contains(arg))
            {
                i += 2;
                continue;
            }

            if (arg.StartsWith('-'))
            {
                i++;
                continue;
            }

            if (TrySplitPyPiNameAndVersion(arg, out string pkgName, out string? pkgExtras, out string? version))
            {
                spec = new McpPackageSpec(McpPackageEcosystem.PyPi, pkgName, version, i, Extras: pkgExtras);
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool TrySplitNpmNameAndVersion(string token, out string packageName, out string? pinnedVersion)
    {
        packageName = string.Empty;
        pinnedVersion = null;
        string trimmed = token.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        int atIndex = trimmed.StartsWith('@')
            ? trimmed.IndexOf('@', 1)
            : trimmed.IndexOf('@');

        if (atIndex > 0)
        {
            packageName = trimmed[..atIndex];
            string ver = trimmed[(atIndex + 1)..];
            pinnedVersion = IsPinnedConcreteVersion(ver) ? ver : null;
        }
        else
        {
            packageName = trimmed;
        }

        return !string.IsNullOrWhiteSpace(packageName);
    }

    private static bool TrySplitPyPiNameAndVersion(
        string token,
        out string packageName,
        out string? extras,
        out string? pinnedVersion)
    {
        packageName = string.Empty;
        extras = null;
        pinnedVersion = null;

        string trimmed = token.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("git+", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int eqIdx = trimmed.IndexOf("==", StringComparison.Ordinal);
        int atIdx = trimmed.IndexOf('@');
        string rawName = trimmed;
        if (eqIdx > 0)
        {
            rawName = trimmed[..eqIdx];
            string ver = trimmed[(eqIdx + 2)..];
            pinnedVersion = IsPinnedConcreteVersion(ver) ? ver : null;
        }
        else if (atIdx > 0)
        {
            rawName = trimmed[..atIdx];
            string ver = trimmed[(atIdx + 1)..];
            pinnedVersion = IsPinnedConcreteVersion(ver) ? ver : null;
        }

        int bracketIdx = rawName.IndexOf('[');
        if (bracketIdx > 0)
        {
            packageName = rawName[..bracketIdx].Trim();
            extras = rawName[bracketIdx..].Trim();
        }
        else
        {
            packageName = rawName.Trim();
        }

        return !string.IsNullOrWhiteSpace(packageName);
    }

    private static bool IsPinnedConcreteVersion(string version)
    {
        string v = version.Trim();
        if (string.IsNullOrEmpty(v)) return false;
        if (v.Equals("latest", StringComparison.OrdinalIgnoreCase)
            || v.Equals("next", StringComparison.OrdinalIgnoreCase)
            || v.Equals("beta", StringComparison.OrdinalIgnoreCase)
            || v.Equals("canary", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return char.IsDigit(v[0]) || (v.Length > 1 && v[0] is 'v' or 'V' && char.IsDigit(v[1]));
    }

    private async Task<McpUpdateCheckResult> CheckSingleAsync(McpInventoryItem item, CancellationToken ct)
    {
        McpServerDefinition def = item.PrimaryDefinition;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        if (!TryDetectPackageSpec(def, out McpPackageSpec? detectedPkgSpec) || detectedPkgSpec is null)
        {
            string summary = def.Transport is McpTransportKind.StreamableHttp or McpTransportKind.Sse
                ? "Remote endpoint"
                : "Local command";
            string detail = def.Transport is McpTransportKind.StreamableHttp or McpTransportKind.Sse
                ? "Managed remotely (not package-versioned). Use Test connection to check endpoint availability."
                : "Not managed via npm or PyPI. Use Test connection to verify command availability.";
            return new McpUpdateCheckResult(
                item.CanonicalId,
                McpUpdateStatus.Unknown,
                McpPackageEcosystem.None,
                PackageName: null,
                PinnedVersion: null,
                LatestVersion: null,
                summary,
                detail,
                now);
        }

        if (!_enableNetwork)
        {
            return new McpUpdateCheckResult(
                item.CanonicalId,
                McpUpdateStatus.Unknown,
                detectedPkgSpec.Ecosystem,
                detectedPkgSpec.PackageName,
                detectedPkgSpec.PinnedVersion,
                LatestVersion: null,
                "Offline",
                "Network registry checks are disabled.",
                now);
        }

        string ecoLabel = detectedPkgSpec.Ecosystem == McpPackageEcosystem.Npm ? "npm" : "PyPI";
        try
        {
            string? latest = detectedPkgSpec.Ecosystem == McpPackageEcosystem.Npm
                ? await FetchLatestNpmVersionAsync(detectedPkgSpec.PackageName, ct).ConfigureAwait(false)
                : await FetchLatestPyPiVersionAsync(detectedPkgSpec.PackageName, ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(latest))
            {
                if (!string.IsNullOrWhiteSpace(detectedPkgSpec.PinnedVersion)
                    && !VersionsEqual(detectedPkgSpec.PinnedVersion, latest))
                {
                    return new McpUpdateCheckResult(
                        item.CanonicalId,
                        McpUpdateStatus.UpdateAvailable,
                        detectedPkgSpec.Ecosystem,
                        detectedPkgSpec.PackageName,
                        detectedPkgSpec.PinnedVersion,
                        latest,
                        $"Update: v{latest}",
                        $"Pinned {detectedPkgSpec.PackageName} ({detectedPkgSpec.PinnedVersion}) -> latest on {ecoLabel}: {latest}.",
                        now);
                }

                string summary = !string.IsNullOrWhiteSpace(detectedPkgSpec.PinnedVersion)
                    ? $"v{latest} · {ecoLabel}"
                    : $"v{latest} · {ecoLabel} (auto)";
                string detail = !string.IsNullOrWhiteSpace(detectedPkgSpec.PinnedVersion)
                    ? $"Pinned to latest {ecoLabel} release ({latest})."
                    : $"Uses floating latest {ecoLabel} release (current latest: {latest}).";
                return new McpUpdateCheckResult(
                    item.CanonicalId,
                    McpUpdateStatus.UpToDate,
                    detectedPkgSpec.Ecosystem,
                    detectedPkgSpec.PackageName,
                    detectedPkgSpec.PinnedVersion,
                    latest,
                    summary,
                    detail,
                    now);
            }

            return new McpUpdateCheckResult(
                item.CanonicalId,
                McpUpdateStatus.Error,
                detectedPkgSpec.Ecosystem,
                detectedPkgSpec.PackageName,
                detectedPkgSpec.PinnedVersion,
                LatestVersion: null,
                "Package not found",
                $"{ecoLabel} package '{detectedPkgSpec.PackageName}' could not be resolved from registry.",
                now);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new McpUpdateCheckResult(
                item.CanonicalId,
                McpUpdateStatus.Error,
                detectedPkgSpec.Ecosystem,
                detectedPkgSpec.PackageName,
                detectedPkgSpec.PinnedVersion,
                LatestVersion: null,
                "Check failed",
                ex.Message,
                now);
        }
    }

    private async Task<string?> FetchLatestNpmVersionAsync(string packageName, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RegistryTimeout);

        string safePkg = string.Join('/', packageName.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(seg => seg.StartsWith('@') ? "@" + Uri.EscapeDataString(seg[1..]) : Uri.EscapeDataString(seg)));

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://registry.npmjs.org/{safePkg}/latest");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using HttpResponseMessage resp = await _httpClient.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        await using Stream stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("version", out JsonElement verEl) ? verEl.GetString() : null;
    }

    private async Task<string?> FetchLatestPyPiVersionAsync(string packageName, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RegistryTimeout);

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://pypi.org/pypi/{Uri.EscapeDataString(packageName)}/json");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using HttpResponseMessage resp = await _httpClient.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        await using Stream stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("info", out JsonElement infoEl)
            && infoEl.TryGetProperty("version", out JsonElement verEl))
        {
            return verEl.GetString();
        }

        return null;
    }

    private static bool VersionsEqual(string a, string b) =>
        string.Equals(a.Trim().TrimStart('v', 'V'), b.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
}

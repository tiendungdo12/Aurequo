using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Aurequo.Core.Mcp;

/// <summary>Display only: never restore update actions, health or freshness from disk.</summary>
public sealed partial class McpVersionCache
{
    private const int MaxBytes = 256 * 1024;
    private readonly Dictionary<string, string> _latest = new(StringComparer.Ordinal);
    private static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aurequo", "mcp-versions-v1.txt");

    public (string Version, bool IsPinned)? Resolve(McpInventoryItem item)
    {
        if (!McpUpdateService.TryDetectPackageSpec(item.PrimaryDefinition, out var spec) || spec is null)
            return null;
        if (spec.PinnedVersion is { } pin)
            return IsVersion(pin) ? (pin.TrimStart('v', 'V'), true) : null;
        return _latest.Count > 0 && _latest.TryGetValue(Key(item, spec), out var latest)
            ? (latest, false) : null;
    }

    private readonly Dictionary<(McpPackageEcosystem, string), string?> _local = new();

    public (string? Version, string Source)? Display(McpInventoryItem item, McpUpdateCheckResult? check)
    {
        if (!McpUpdateService.TryDetectPackageSpec(item.PrimaryDefinition, out var spec) || spec is null
            || !PackageName().IsMatch(spec.PackageName)) return null;
        var known = Resolve(item);
        if (known is { IsPinned: true } pin) return (pin.Version, "pin");
        if (spec.PinnedVersion is null)
        {
            if (SupportsLocal(item) && _local.TryGetValue(LocalKey(spec), out var local) && local != null)
                return (local, "local");
            if (Latest(item, spec, check) is { } latest) return (latest, "latest");
            if (known is { } cached) return (cached.Version, "cached");
        }
        return (null, "unknown");
    }

    private static string? Latest(McpInventoryItem item, McpPackageSpec spec, McpUpdateCheckResult? result) =>
        result is { Status: McpUpdateStatus.UpToDate, PinnedVersion: null, LatestVersion: { } version }
        && result.CanonicalId == item.CanonicalId && IsVersion(version)
        && spec.Ecosystem == result.Ecosystem && spec.PackageName == result.PackageName
            ? version.TrimStart('v', 'V') : null;

    [GeneratedRegex(@"\A(?:@[a-zA-Z0-9_-][a-zA-Z0-9_.-]*/)?[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\z")]
    private static partial Regex PackageName();

    private static (McpPackageEcosystem, string) LocalKey(McpPackageSpec spec) =>
        (spec.Ecosystem, spec.Ecosystem == McpPackageEcosystem.PyPi ? Normalize(spec.PackageName) : spec.PackageName);

    private static bool SupportsLocal(McpInventoryItem item) =>
        Path.GetFileNameWithoutExtension(item.PrimaryDefinition.Command!.Trim()).ToLowerInvariant()
            is "uv" or "uvx" or "npm" or "npx";

    private static string Normalize(string name) => Regex.Replace(name, "[-_.]+", "-").ToLowerInvariant();

    // Run on the scan worker, never during row rendering. Only inspect standard local
    // cache layouts, not paths, environment overrides or URLs from a server definition.
    public static McpVersionCache LoadForScan(IEnumerable<McpInventoryItem> items, string? path,
        CancellationToken ct, string? localRoot = null, string? roamingRoot = null)
    {
        var cache = Load(path);
        localRoot ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        roamingRoot ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var python = new HashSet<string>();
        var npm = new HashSet<string>();
        foreach (var item in items)
        {
            if (!McpUpdateService.TryDetectPackageSpec(item.PrimaryDefinition, out var spec)
                || spec is not { PinnedVersion: null } || !PackageName().IsMatch(spec.PackageName)) continue;
            if (!SupportsLocal(item)) continue;
            if (spec.Ecosystem == McpPackageEcosystem.PyPi) python.Add(Normalize(spec.PackageName));
            else npm.Add(spec.PackageName);
        }

        void Record(McpPackageEcosystem eco, string name, string? value)
        {
            if (value is null || !IsVersion(value)) return;
            string version = value.TrimStart('v', 'V');
            // Multiple cached environments are not evidence of which one will run.
            if (!cache._local.TryAdd((eco, name), version) && cache._local[(eco, name)] != version)
                cache._local[(eco, name)] = null;
        }

        if (python.Count > 0)
        {
            foreach (string root in new[] { Path.Combine(localRoot, "uv", "cache", "archive-v0"),
                                            Path.Combine(roamingRoot, "uv", "tools") })
            foreach (string env in Children(root))
            {
                ct.ThrowIfCancellationRequested();
                foreach (string dir in Children(Path.Combine(env, "Lib", "site-packages"), "*.dist-info"))
                {
                    string name = Normalize(Path.GetFileName(dir).Split('-')[0]);
                    if (!python.Contains(name) || ReadMetadata(Path.Combine(dir, "METADATA")) is not { } text) continue;
                    using var reader = new StringReader(text);
                    string? distribution = null, version = null;
                    while (reader.ReadLine() is { Length: > 0 } line)
                    {
                        if (line.StartsWith("Name: ", StringComparison.Ordinal)) distribution = Normalize(line[6..].Trim());
                        if (line.StartsWith("Version: ", StringComparison.Ordinal)) version = line[9..].Trim();
                    }
                    if (distribution == name) Record(McpPackageEcosystem.PyPi, name, version);
                }
            }
        }
        if (npm.Count > 0)
        {
            foreach (string env in Children(Path.Combine(localRoot, "npm-cache", "_npx")))
            foreach (string name in npm)
            {
                ct.ThrowIfCancellationRequested();
                if (ReadMetadata(Path.Combine(env, "node_modules", name, "package.json")) is not { } text) continue;
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    var obj = doc.RootElement;
                    if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty("name", out var id)
                        && id.ValueKind == JsonValueKind.String && id.GetString() == name
                        && obj.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                        Record(McpPackageEcosystem.Npm, name, v.GetString());
                }
                catch (JsonException) { }
            }
        }
        return cache;
    }

    private static bool LocalDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: 3 } root
            || new DriveInfo(root).DriveType != DriveType.Fixed) return false;
        string current = root;
        foreach (string part in path[root.Length..].Split('\\', '/'))
        {
            current = Path.Combine(current, part);
            if (!Directory.Exists(current) || File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return false;
        }
        return true;
    }

    private static string[] Children(string path, string pattern = "*")
    {
        try
        {
            if (!LocalDirectory(path)) return [];
            var entries = Directory.EnumerateDirectories(path, pattern).Take(513).ToArray();
            return entries.Length > 512 ? [] : entries;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    private static string? ReadMetadata(string path)
    {
        try
        {
            if (!LocalDirectory(Path.GetDirectoryName(path)!)) return null;
            var file = new FileInfo(path);
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length <= MaxBytes
                ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public static McpVersionCache Load(string? path = null)
    {
        var cache = new McpVersionCache();
        try
        {
            var file = new FileInfo(path ?? DefaultPath);
            if (!file.Exists || file.Length > MaxBytes) return cache;
            foreach (string line in File.ReadLines(file.FullName))
            {
                if (line.Length > 65 && line[64] == ' ' && IsVersion(line[65..]))
                    cache._latest[line[..64]] = line[65..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return cache;
    }

    public static void Save(IEnumerable<McpInventoryItem> items,
        IReadOnlyDictionary<string, McpUpdateCheckResult> results, string? path = null)
    {
        // Carry forward only exact, still-present floating identities (including partial checks).
        var previous = Load(path);
        var lines = new List<string>();
        int remaining = MaxBytes;
        foreach (var item in items)
        {
            if (!McpUpdateService.TryDetectPackageSpec(item.PrimaryDefinition, out var spec)
                || spec is not { PinnedVersion: null }) continue;
            string key = Key(item, spec);
            results.TryGetValue(item.CanonicalId, out var result);
            if ((Latest(item, spec, result) ?? previous._latest.GetValueOrDefault(key)) is { } version)
            {
                string line = $"{key} {version}";
                // Hex keys and validated versions are ASCII; WriteAllLines uses BOM-less UTF-8.
                remaining -= line.Length + Environment.NewLine.Length;
                if (remaining < 0) break;
                lines.Add(line);
            }
        }

        try
        {
            path ??= DefaultPath;
            if (lines.Count == 0 && !File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllLines(temp, lines);
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Length-prefixed, case-sensitive identity. No raw IDs, paths, commands or arguments on disk.
    private static string Key(McpInventoryItem item, McpPackageSpec spec)
    {
        var def = item.PrimaryDefinition;
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(item.CanonicalId);
        writer.Write(def.Id);
        writer.Write((int)spec.Ecosystem);
        writer.Write(spec.PackageName);
        writer.Write(def.Command!);
        writer.Write(def.WorkingDirectory ?? string.Empty);
        writer.Write(def.Args.Count);
        foreach (string arg in def.Args) writer.Write(arg);
        foreach (string target in item.TargetStates.Keys.Order(StringComparer.Ordinal)) writer.Write(target);
        if (def.Env.Count + def.Headers.Count + def.ExtraProperties.Count > 0)
        {
            writer.Write(def.Env.Count);
            foreach (var pair in def.Env.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value ?? string.Empty);
            }
            writer.Write(def.Headers.Count);
            foreach (var pair in def.Headers.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value ?? string.Empty);
            }
            foreach (var pair in def.ExtraProperties.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value.GetRawText());
            }
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }

    private static bool IsVersion(string value) => value.Length <= 64 && VersionPattern().IsMatch(value);

    [GeneratedRegex(@"\A[vV]?[0-9]+(?:\.[0-9]+)*(?:[a-zA-Z]+[0-9]+)?(?:\.(?:post|dev)[0-9]+)?(?:[-+][0-9a-zA-Z][-+.0-9a-zA-Z_]*)?\z")]
    private static partial Regex VersionPattern();
}

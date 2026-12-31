using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Serialization;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Services;

/// <summary>
/// Persists a lightweight read-only cold-start snapshot of the last scanned MCP and Agent Skills inventories
/// so frequent reopenings render immediately (&lt;10 ms) while a fresh background scan validates disk state.
/// 100% Native AOT compatible via <see cref="InventorySnapshotJsonContext"/>.
/// </summary>
public sealed class InventorySnapshotStore
{
    private const int CurrentSchemaVersion = 1;
    private readonly string _snapshotPath;
    private readonly object _ioLock = new();

    /// <summary>Serializable snapshot envelope persisted at <c>cache/inventory-snapshot.json</c>.</summary>
    public sealed record SnapshotDocument
    {
        public int SchemaVersion { get; init; } = CurrentSchemaVersion;
        public string SettingsFingerprint { get; init; } = string.Empty;
        public DateTimeOffset UpdatedAtUtc { get; init; }
        public McpScanResult? Mcp { get; init; }
        public SkillsScanResult? Skills { get; init; }
    }

    public InventorySnapshotStore(string snapshotPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);
        _snapshotPath = snapshotPath;
    }

    /// <summary>
    /// Creates a store co-located beside the given <c>settings.json</c> path
    /// (<c>&lt;dir&gt;\cache\inventory-snapshot.json</c>) so production and hermetic tests remain isolated.
    /// </summary>
    public static InventorySnapshotStore ForSettingsPath(string settingsFilePath)
    {
        string baseDir = Path.GetDirectoryName(settingsFilePath)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aurequo");
        return new InventorySnapshotStore(Path.Combine(baseDir, "cache", "inventory-snapshot.json"));
    }

    /// <summary>
    /// Computes a deterministic fingerprint of settings that affect MCP/Skills discovery scope.
    /// When this fingerprint changes, cached snapshots are ignored until refreshed.
    /// </summary>
    public static string ComputeSettingsFingerprint(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sb = new StringBuilder(256);
        sb.Append("v1|bM=").Append(settings.ShowBuiltInMcps ? '1' : '0')
          .Append("|bS=").Append(settings.ShowBuiltInAgentSkills ? '1' : '0')
          .Append("|dt=").Append((int)settings.DefaultSkillInstallTarget);

        if (settings.WorkspaceFolders is { Count: > 0 } workspaces)
        {
            foreach (WorkspaceFolderEntry ws in workspaces
                .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Path))
                .OrderBy(w => w.Path, StringComparer.OrdinalIgnoreCase))
            {
                sb.Append("|ws=")
                  .Append(ws.Path.Trim().ToLowerInvariant())
                  .Append(':')
                  .Append(ws.IsEnabled ? '1' : '0')
                  .Append(':')
                  .Append((ws.PreferredSkillFolder ?? string.Empty).Trim().ToLowerInvariant());
            }
        }

        if (settings.AgentVisibility is { Count: > 0 } vis)
        {
            foreach (var kv in vis.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                sb.Append("|av=")
                  .Append(kv.Key.Trim().ToLowerInvariant())
                  .Append('=')
                  .Append((int)kv.Value);
            }
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash)[..24];
    }

    /// <summary>
    /// Loads the cached snapshot when present, schema-compatible, and matching <paramref name="settings"/>.
    /// Returns <see langword="null"/> on first run, settings mismatch, or unreadable cache.
    /// </summary>
    public SnapshotDocument? TryLoad(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string expectedFingerprint = ComputeSettingsFingerprint(settings);

        lock (_ioLock)
        {
            if (!File.Exists(_snapshotPath))
            {
                return null;
            }

            try
            {
                string json = File.ReadAllText(_snapshotPath);
                SnapshotDocument? doc = JsonSerializer.Deserialize(json, InventorySnapshotJsonContext.Default.SnapshotDocument);
                if (doc is null
                    || doc.SchemaVersion != CurrentSchemaVersion
                    || !string.Equals(doc.SettingsFingerprint, expectedFingerprint, StringComparison.Ordinal))
                {
                    return null;
                }

                return doc with
                {
                    Mcp = doc.Mcp is not null ? NormalizeMcp(doc.Mcp) : null,
                    Skills = doc.Skills is not null ? NormalizeSkills(doc.Skills) : null
                };
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Atomically updates the MCP portion of the snapshot on disk while preserving any matching Skills snapshot.
    /// </summary>
    public void SaveMcp(AppSettings settings, McpScanResult result)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(result);
        SavePart(settings, mcp: result, skills: null);
    }

    /// <summary>
    /// Atomically updates the Skills portion of the snapshot on disk while preserving any matching MCP snapshot.
    /// </summary>
    public void SaveSkills(AppSettings settings, SkillsScanResult result)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(result);
        SavePart(settings, mcp: null, skills: result);
    }

    private void SavePart(AppSettings settings, McpScanResult? mcp, SkillsScanResult? skills)
    {
        string fingerprint = ComputeSettingsFingerprint(settings);
        lock (_ioLock)
        {
            try
            {
                SnapshotDocument? existing = null;
                if (File.Exists(_snapshotPath))
                {
                    try
                    {
                        string oldJson = File.ReadAllText(_snapshotPath);
                        SnapshotDocument? parsed = JsonSerializer.Deserialize(oldJson, InventorySnapshotJsonContext.Default.SnapshotDocument);
                        if (parsed is { SchemaVersion: CurrentSchemaVersion }
                            && string.Equals(parsed.SettingsFingerprint, fingerprint, StringComparison.Ordinal))
                        {
                            existing = parsed;
                        }
                    }
                    catch
                    {
                        existing = null;
                    }
                }

                var updated = new SnapshotDocument
                {
                    SchemaVersion = CurrentSchemaVersion,
                    SettingsFingerprint = fingerprint,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Mcp = mcp ?? existing?.Mcp,
                    Skills = skills ?? existing?.Skills
                };

                string? dir = Path.GetDirectoryName(_snapshotPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(updated, InventorySnapshotJsonContext.Default.SnapshotDocument);
                string tmp = $"{_snapshotPath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                File.Move(tmp, _snapshotPath, overwrite: true);
            }
            catch
            {
                // Cache persistence is strictly best-effort and must never interrupt scanning.
            }
        }
    }

    private static McpScanResult NormalizeMcp(McpScanResult scan)
    {
        var items = new List<McpInventoryItem>(scan.Items.Count);
        foreach (McpInventoryItem item in scan.Items)
        {
            items.Add(item with
            {
                TargetStates = new Dictionary<string, McpTargetEntryState>(item.TargetStates, StringComparer.OrdinalIgnoreCase),
                NativeKeyByTarget = new Dictionary<string, string>(item.NativeKeyByTarget, StringComparer.OrdinalIgnoreCase),
                DefinitionsByTarget = new Dictionary<string, McpServerDefinition>(item.DefinitionsByTarget, StringComparer.OrdinalIgnoreCase)
            });
        }

        return scan with { Items = items };
    }

    private static SkillsScanResult NormalizeSkills(SkillsScanResult scan)
    {
        var skills = new List<SkillItem>(scan.Skills.Count);
        foreach (SkillItem skill in scan.Skills)
        {
            skills.Add(skill with
            {
                Metadata = new Dictionary<string, string>(skill.Metadata, StringComparer.OrdinalIgnoreCase),
                InstanceStatuses = new Dictionary<string, SkillUpdateStatus>(skill.InstanceStatuses, StringComparer.OrdinalIgnoreCase),
                InstalledPaths = new Dictionary<string, string>(skill.InstalledPaths, StringComparer.OrdinalIgnoreCase)
            });
        }

        return scan with { Skills = skills };
    }
}

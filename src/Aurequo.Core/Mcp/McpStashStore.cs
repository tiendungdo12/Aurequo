using System.Text.Encodings.Web;
using System.Text.Json;

namespace Aurequo.Core.Mcp;

/// <summary>
/// A disabled MCP server entry preserved in <c>mcp-stash.json</c> for agents without a native disable flag.
/// </summary>
public sealed record McpStashEntry
{
    /// <summary>
    /// Target identifier (e.g. <c>global:antigravity</c>).
    /// </summary>
    public required string TargetId { get; init; }

    /// <summary>
    /// Original native server key within the target configuration file.
    /// </summary>
    public required string NativeKey { get; init; }

    /// <summary>
    /// Complete server definition saved prior to removing it from the live config file.
    /// </summary>
    public required McpServerDefinition Definition { get; init; }

    /// <summary>
    /// UTC timestamp when the server was disabled/stashed.
    /// </summary>
    public DateTimeOffset StashedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Persistent store for disabled MCP server entries belonging to agents without a native disable flag.
/// </summary>
public interface IMcpStashStore
{
    /// <summary>
    /// Absolute path to the backing stash JSON file.
    /// </summary>
    string StashFilePath { get; }

    /// <summary>
    /// Returns all stashed MCP server entries.
    /// </summary>
    Task<IReadOnlyList<McpStashEntry>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns all stashed entries for <paramref name="targetId"/>.
    /// </summary>
    Task<IReadOnlyList<McpStashEntry>> GetByTargetAsync(string targetId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a specific stashed entry by <paramref name="targetId"/> and <paramref name="nativeKey"/>, or <c>null</c> if absent.
    /// </summary>
    Task<McpStashEntry?> GetAsync(string targetId, string nativeKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or replaces a stashed entry atomically.
    /// </summary>
    Task PutAsync(string targetId, string nativeKey, McpServerDefinition definition, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a stashed entry atomically. Returns <c>true</c> if an entry was removed.
    /// </summary>
    Task<bool> RemoveAsync(string targetId, string nativeKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// JSON-backed implementation of <see cref="IMcpStashStore"/> persisted at
/// <c>%LOCALAPPDATA%\Aurequo\mcp-stash.json</c> (or an injected test path).
/// </summary>
public sealed class McpStashStore : IMcpStashStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of <see cref="McpStashStore"/>.
    /// </summary>
    /// <param name="stashFilePath">Optional explicit path to <c>mcp-stash.json</c> for isolated testing.</param>
    public McpStashStore(string? stashFilePath = null)
    {
        StashFilePath = !string.IsNullOrWhiteSpace(stashFilePath)
            ? Path.GetFullPath(stashFilePath)
            : Path.Combine(McpSafetyGuard.ResolveLocalAppDataDir(), "Aurequo", "mcp-stash.json");
    }

    /// <inheritdoc />
    public string StashFilePath { get; }

    /// <inheritdoc />
    public async Task<IReadOnlyList<McpStashEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StashDocument doc = await ReadDocumentUnlockedAsync(cancellationToken).ConfigureAwait(false);
            return doc.Entries.Values.ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<McpStashEntry>> GetByTargetAsync(string targetId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StashDocument doc = await ReadDocumentUnlockedAsync(cancellationToken).ConfigureAwait(false);
            return doc.Entries.Values
                .Where(e => e.TargetId.Equals(targetId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<McpStashEntry?> GetAsync(string targetId, string nativeKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StashDocument doc = await ReadDocumentUnlockedAsync(cancellationToken).ConfigureAwait(false);
            string compositeKey = BuildCompositeKey(targetId, nativeKey);
            return doc.Entries.TryGetValue(compositeKey, out McpStashEntry? entry) ? entry : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task PutAsync(
        string targetId,
        string nativeKey,
        McpServerDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeKey);
        ArgumentNullException.ThrowIfNull(definition);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StashDocument doc = await ReadDocumentUnlockedAsync(cancellationToken).ConfigureAwait(false);
            string compositeKey = BuildCompositeKey(targetId, nativeKey);
            doc.Entries[compositeKey] = new McpStashEntry
            {
                TargetId = targetId,
                NativeKey = nativeKey,
                Definition = definition with { Id = nativeKey },
                StashedAtUtc = DateTimeOffset.UtcNow
            };

            await WriteDocumentUnlockedAsync(doc, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(string targetId, string nativeKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StashDocument doc = await ReadDocumentUnlockedAsync(cancellationToken).ConfigureAwait(false);
            string compositeKey = BuildCompositeKey(targetId, nativeKey);
            if (!doc.Entries.Remove(compositeKey))
            {
                return false;
            }

            await WriteDocumentUnlockedAsync(doc, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string BuildCompositeKey(string targetId, string nativeKey) =>
        $"{targetId.Trim().ToLowerInvariant()}|{nativeKey.Trim()}";

    private async Task<StashDocument> ReadDocumentUnlockedAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(StashFilePath))
        {
            return new StashDocument();
        }

        try
        {
            string json = await File.ReadAllTextAsync(StashFilePath, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new StashDocument();
            }

            StashDocument? parsed = JsonSerializer.Deserialize<StashDocument>(json, JsonOptions);
            return parsed ?? new StashDocument();
        }
        catch (JsonException)
        {
            return new StashDocument();
        }
    }

    private async Task WriteDocumentUnlockedAsync(StashDocument doc, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(doc, JsonOptions) + Environment.NewLine;
        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            StashFilePath,
            json,
            createBackupOnFirstEdit: false,
            cancellationToken).ConfigureAwait(false);
    }

    private sealed class StashDocument
    {
        public int SchemaVersion { get; set; } = 1;
        public Dictionary<string, McpStashEntry> Entries { get; set; } = new(StringComparer.Ordinal);
    }
}

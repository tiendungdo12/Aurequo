namespace Aurequo.Core.Mcp;

/// <summary>
/// Format-preserving reader and writer for an agent's MCP server configuration file.
/// </summary>
public interface IMcpConfigAdapter
{
    /// <summary>
    /// Returns <c>true</c> if this adapter handles <paramref name="target"/>.
    /// </summary>
    bool CanHandle(McpTargetInstance target);

    /// <summary>
    /// Returns <c>true</c> if the target format natively supports toggling an <c>enabled</c> flag without removing the entry.
    /// </summary>
    bool SupportsNativeEnabled(McpTargetInstance target);

    /// <summary>
    /// Reads all MCP server definitions currently present in <paramref name="target"/>, keyed by their native names.
    /// </summary>
    Task<IReadOnlyDictionary<string, McpServerDefinition>> ReadServersAsync(
        McpTargetInstance target,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a server entry in <paramref name="target"/> while preserving unrelated keys, formatting, and symlinks.
    /// </summary>
    Task UpsertServerAsync(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition definition,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a server entry from <paramref name="target"/> while preserving unrelated keys and symlinks.
    /// Returns <c>true</c> if an entry was removed.
    /// </summary>
    Task<bool> RemoveServerAsync(
        McpTargetInstance target,
        string nativeKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the native enabled state on <paramref name="nativeKey"/> when supported by the target format.
    /// </summary>
    Task<bool> SetNativeEnabledAsync(
        McpTargetInstance target,
        string nativeKey,
        bool enabled,
        CancellationToken cancellationToken = default);
}

using System.Text;
using System.Text.RegularExpressions;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Safety guardrails for MCP configuration editing:
/// symlink-safe atomic file writes, first-edit <c>.aurequo.bak</c> backups,
/// structural built-in/plugin read-only locks, and secret masking.
/// </summary>
public static partial class McpSafetyGuard
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] ReadOnlyPathSegments =
    [
        ".gemini/config/plugins",
        ".gemini/antigravity/builtin",
        ".gemini/antigravity-insiders/builtin",
        ".claude/plugins"
    ];

    [GeneratedRegex("(KEY|TOKEN|SECRET|AUTH|PASS)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveKeyRegex();

    /// <summary>
    /// Resolves the effective user profile directory, honoring an optional test override.
    /// </summary>
    public static string ResolveUserProfile(string? userProfileOverride = null) =>
        !string.IsNullOrWhiteSpace(userProfileOverride)
            ? NormalizePath(userProfileOverride)
            : NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Resolves the effective roaming AppData directory, honoring an optional test override.
    /// </summary>
    public static string ResolveAppDataDir(string? appDataOverride = null) =>
        !string.IsNullOrWhiteSpace(appDataOverride)
            ? NormalizePath(appDataOverride)
            : NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>
    /// Resolves the effective local AppData directory, honoring an optional test override.
    /// </summary>
    public static string ResolveLocalAppDataDir(string? localAppDataOverride = null) =>
        !string.IsNullOrWhiteSpace(localAppDataOverride)
            ? NormalizePath(localAppDataOverride)
            : NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// Normalizes a filesystem path by resolving its full path and trimming trailing directory separators
    /// while preserving drive roots (e.g. <c>C:\</c>).
    /// </summary>
    public static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Resolves any symlink chain on <paramref name="filePath"/> using <see cref="FileSystemInfo.ResolveLinkTarget(bool)"/>
    /// so atomic writes update the real destination file without replacing or destroying the symlink itself.
    /// </summary>
    public static string ResolveFinalTargetPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string fullPath = Path.GetFullPath(filePath);
        try
        {
            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Exists || fileInfo.LinkTarget is not null)
            {
                FileSystemInfo? resolved = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
                if (resolved is not null && !string.IsNullOrWhiteSpace(resolved.FullName))
                {
                    return Path.GetFullPath(resolved.FullName);
                }
            }
        }
        catch (IOException)
        {
            // Broken symlink or inaccessible link target; fall back to fullPath.
        }
        catch (UnauthorizedAccessException)
        {
            // Fall back to fullPath if symlink target cannot be queried.
        }

        return fullPath;
    }

    /// <summary>
    /// Writes <paramref name="content"/> atomically to the final symlink-resolved destination of <paramref name="filePath"/>,
    /// creating a one-time <c>&lt;file&gt;.aurequo.bak</c> backup before the first edit when requested.
    /// </summary>
    public static async Task WriteAllTextAtomicSymlinkSafeAsync(
        string filePath,
        string content,
        bool createBackupOnFirstEdit = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(content);

        string effectivePath = ResolveFinalTargetPath(filePath);
        string? parentDir = Path.GetDirectoryName(effectivePath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        if (createBackupOnFirstEdit && File.Exists(effectivePath))
        {
            string backupPath = effectivePath + ".aurequo.bak";
            if (!File.Exists(backupPath))
            {
                File.Copy(effectivePath, backupPath, overwrite: false);
            }
        }

        string tempDir = !string.IsNullOrWhiteSpace(parentDir) ? parentDir : Directory.GetCurrentDirectory();
        string tempPath = Path.Combine(
            tempDir,
            $".{Path.GetFileName(effectivePath)}.{Guid.NewGuid():N}.aurequo.tmp");

        try
        {
            await File.WriteAllTextAsync(tempPath, content, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, effectivePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Determines whether <paramref name="configPath"/> resides under a read-only plugin or built-in directory
    /// (such as <c>~/.gemini/config/plugins/*/mcp_config.json</c>).
    /// </summary>
    public static bool IsReadOnlyConfigPath(string? configPath, string? userProfileOverride = null)
    {
        if (string.IsNullOrWhiteSpace(configPath))
        {
            return false;
        }

        string normalized = NormalizePath(ResolveFinalTargetPath(configPath));
        string posix = normalized.Replace('\\', '/');

        if (!string.IsNullOrWhiteSpace(userProfileOverride))
        {
            string userProfile = ResolveUserProfile(userProfileOverride);
            string[] protectedRoots =
            [
                NormalizePath(Path.Combine(userProfile, ".gemini", "config", "plugins")),
                NormalizePath(Path.Combine(userProfile, ".gemini", "antigravity", "builtin")),
                NormalizePath(Path.Combine(userProfile, ".gemini", "antigravity-insiders", "builtin")),
                NormalizePath(Path.Combine(userProfile, ".claude", "plugins"))
            ];

            foreach (string root in protectedRoots)
            {
                if (IsUnderOrEqual(normalized, root))
                {
                    return true;
                }
            }
        }

        foreach (string segment in ReadOnlyPathSegments)
        {
            string needle = "/" + segment;
            if (posix.EndsWith(needle, StringComparison.OrdinalIgnoreCase) ||
                posix.Contains(needle + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether an MCP server entry is a built-in/plugin runtime entry that must be locked read-only:
    /// plugin configs under <c>.gemini/config/plugins/*/mcp_config.json</c>, internal <c>agy-node</c> commands,
    /// Codex <c>node_repl</c>, or any server referencing <c>WindowsApps\OpenAI.Codex_</c>.
    /// </summary>
    public static bool IsReadOnlyBuiltInServer(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition? definition = null,
        string? userProfileOverride = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (target.IsReadOnly ||
            target.AgentTarget == McpAgentTarget.AntigravityPlugin ||
            IsReadOnlyConfigPath(target.ConfigPath, userProfileOverride))
        {
            return true;
        }

        if (target.AgentTarget == McpAgentTarget.OpenAiCodex &&
            nativeKey.Equals("node_repl", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (definition is not null)
        {
            if (IsInternalAgyNodeCommand(definition.Command) ||
                definition.Args.Any(IsInternalAgyNodeReference))
            {
                return true;
            }

            if (ReferencesCodexWindowsApps(definition.Command) ||
                definition.Args.Any(ReferencesCodexWindowsApps))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> if the specified target or server entry is read-only or invalid.
    /// </summary>
    public static void VerifyWritable(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition? definition = null,
        string? userProfileOverride = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (string.IsNullOrWhiteSpace(nativeKey))
        {
            throw new InvalidOperationException("Safety violation: MCP server key cannot be empty.");
        }

        if (IsReadOnlyBuiltInServer(target, nativeKey, definition, userProfileOverride))
        {
            throw new InvalidOperationException(
                $"Safety violation: MCP server '{nativeKey}' on target '{target.DisplayName}' is a read-only built-in or plugin entry and cannot be modified.");
        }
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="key"/> matches common secret patterns (<c>KEY|TOKEN|SECRET|AUTH|PASS</c>).
    /// </summary>
    public static bool IsSensitiveKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && SensitiveKeyRegex().IsMatch(key);

    /// <summary>
    /// Masks a sensitive value so secret material is never shown verbatim in logs or UI previews.
    /// </summary>
    public static string MaskSecretValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Length <= 10)
        {
            return "••••••••";
        }

        return $"{value[..3]}••••••{value[^2..]}";
    }

    /// <summary>
    /// Masks <paramref name="value"/> when <paramref name="key"/> is classified as sensitive; otherwise returns <paramref name="value"/> unchanged.
    /// </summary>
    public static string MaskIfSensitive(string key, string value) =>
        IsSensitiveKey(key) ? MaskSecretValue(value) : value;

    /// <summary>
    /// Returns a copy of <paramref name="entries"/> with all sensitive key values masked.
    /// </summary>
    public static IReadOnlyDictionary<string, string> MaskSensitiveDictionary(
        IReadOnlyDictionary<string, string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var masked = new Dictionary<string, string>(entries.Count, StringComparer.Ordinal);
        foreach (var (key, value) in entries)
        {
            masked[key] = MaskIfSensitive(key, value);
        }

        return masked;
    }

    /// <summary>
    /// Checks whether any field in <paramref name="definition"/> references VS Code <c>${input:...}</c> variables.
    /// </summary>
    public static bool ContainsVsCodeInputVariables(McpServerDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return ContainsInputVar(definition.Command) ||
               ContainsInputVar(definition.Url) ||
               ContainsInputVar(definition.WorkingDirectory) ||
               definition.Args.Any(ContainsInputVar) ||
               definition.Env.Values.Any(ContainsInputVar) ||
               definition.Headers.Values.Any(ContainsInputVar);
    }

    private static bool ContainsInputVar(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Contains("${input:", StringComparison.OrdinalIgnoreCase);

    private static bool IsInternalAgyNodeCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        string trimmed = command.Trim().Trim('"');
        string fileName = Path.GetFileNameWithoutExtension(trimmed);
        if (fileName.Equals("agy-node", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsInternalAgyNodeReference(trimmed);
    }

    private static bool IsInternalAgyNodeReference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string posix = value.Replace('\\', '/');
        return posix.Equals("agy-node", StringComparison.OrdinalIgnoreCase) ||
               posix.EndsWith("/agy-node", StringComparison.OrdinalIgnoreCase) ||
               posix.EndsWith("/agy-node.exe", StringComparison.OrdinalIgnoreCase) ||
               posix.Contains("/agy-node/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReferencesCodexWindowsApps(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string posix = value.Replace('\\', '/');
        return posix.Contains("WindowsApps/OpenAI.Codex_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderOrEqual(string candidateNormalized, string rootNormalized)
    {
        if (candidateNormalized.Equals(rootNormalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string rootWithSep = Path.EndsInDirectorySeparator(rootNormalized)
            ? rootNormalized
            : rootNormalized + Path.DirectorySeparatorChar;

        return candidateNormalized.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}

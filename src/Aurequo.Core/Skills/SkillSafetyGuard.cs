namespace Aurequo.Core.Skills;

/// <summary>
/// Structural built-in skill detector and path-traversal / write-lock guard.
/// Protects built-in, bundled, system, and plugin-managed skill directories without hardcoded skill IDs.
/// </summary>
public static class SkillSafetyGuard
{
    private static readonly string[] BuiltInRelativeSegments =
    [
        ".gemini/antigravity/builtin",
        ".gemini/antigravity-insiders/builtin",
        ".gemini/config/plugins",
        ".codex/skills/.system",
        ".cursor/skills-cursor",
        ".claude/plugins"
    ];

    /// <summary>
    /// Resolves the effective user profile directory, honoring an optional test override.
    /// </summary>
    public static string ResolveUserProfile(string? userProfileOverride = null) =>
        !string.IsNullOrWhiteSpace(userProfileOverride)
            ? userProfileOverride
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Returns the absolute paths of protected read-only built-in and plugin roots for the user profile.
    /// </summary>
    public static IReadOnlyList<string> GetProtectedBuiltInRoots(string? userProfileOverride = null)
    {
        string userProfile = ResolveUserProfile(userProfileOverride);
        return
        [
            NormalizePath(Path.Combine(userProfile, ".gemini", "antigravity", "builtin")),
            NormalizePath(Path.Combine(userProfile, ".gemini", "antigravity-insiders", "builtin")),
            NormalizePath(Path.Combine(userProfile, ".gemini", "config", "plugins")),
            NormalizePath(Path.Combine(userProfile, ".codex", "skills", ".system")),
            NormalizePath(Path.Combine(userProfile, ".cursor", "skills-cursor")),
            NormalizePath(Path.Combine(userProfile, ".claude", "plugins"))
        ];
    }

    /// <summary>
    /// Detects dynamically by directory structure and marker files whether <paramref name="skillDir"/>
    /// is a read-only built-in, bundled, system, or plugin-managed skill directory.
    /// </summary>
    public static bool IsBuiltInSkillDirectory(string skillDir, string? userProfileOverride = null)
    {
        if (string.IsNullOrWhiteSpace(skillDir))
        {
            return false;
        }

        string fullDir = NormalizePath(skillDir);
        string userProfile = NormalizePath(ResolveUserProfile(userProfileOverride));
        string copilotSkillsRoot = NormalizePath(Path.Combine(userProfile, ".copilot", "skills"));

        // 1. Copilot bundled skill marker (.bundled-version):
        //    Check directly on fullDir (unless fullDir itself is a .copilot/skills root),
        //    and walk ancestor directories ONLY when fullDir is strictly beneath a .copilot/skills root,
        //    stopping strictly BEFORE that .copilot/skills root (and never walking above userProfile).
        string? copilotStopRoot = TryGetCopilotSkillsRootForDescendant(fullDir, copilotSkillsRoot);
        if (!IsCopilotSkillsRoot(fullDir, copilotSkillsRoot) &&
            File.Exists(Path.Combine(fullDir, ".bundled-version")))
        {
            return true;
        }

        if (copilotStopRoot is not null)
        {
            string? currentDir = Path.GetDirectoryName(fullDir);
            while (!string.IsNullOrWhiteSpace(currentDir))
            {
                string normalizedCurrent = NormalizePath(currentDir);
                if (normalizedCurrent.Equals(copilotStopRoot, StringComparison.OrdinalIgnoreCase) ||
                    normalizedCurrent.Equals(userProfile, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (File.Exists(Path.Combine(normalizedCurrent, ".bundled-version")))
                {
                    return true;
                }

                string? nextParent = Path.GetDirectoryName(normalizedCurrent);
                if (string.IsNullOrWhiteSpace(nextParent))
                {
                    break;
                }

                string normalizedParent = NormalizePath(nextParent);
                if (normalizedParent.Equals(normalizedCurrent, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                currentDir = normalizedParent;
            }
        }

        // 2. Codex system skills marker in directory or immediate parent (.codex/skills/.system)
        if (File.Exists(Path.Combine(fullDir, ".codex-system-skills.marker")))
        {
            return true;
        }

        string? parentDir = Path.GetDirectoryName(fullDir);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            if (File.Exists(Path.Combine(parentDir, ".codex-system-skills.marker")))
            {
                return true;
            }

            // 3. Cursor built-in skills-cursor manifest (.cursor/skills-cursor/.sync-manifest.json)
            if (Path.GetFileName(parentDir).Equals("skills-cursor", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(parentDir, ".sync-manifest.json")))
            {
                return true;
            }
        }

        if (Path.GetFileName(fullDir).Equals("skills-cursor", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(fullDir, ".sync-manifest.json")))
        {
            return true;
        }

        // 4. Protected user-profile roots (Antigravity builtin/plugins, Codex .system, Cursor skills-cursor, Claude plugins)
        foreach (string protectedRoot in GetProtectedBuiltInRoots(userProfileOverride))
        {
            if (IsUnderOrEqual(fullDir, protectedRoot))
            {
                return true;
            }
        }

        // 5. Structural path-segment fallback for isolated trees
        string posixDir = fullDir.Replace('\\', '/');
        foreach (string markerSegment in BuiltInRelativeSegments)
        {
            string needle = "/" + markerSegment;
            if (posixDir.EndsWith(needle, StringComparison.OrdinalIgnoreCase) ||
                posixDir.Contains(needle + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Enforces write/delete safety before any install, update, or uninstall mutation.
    /// Throws <see cref="InvalidOperationException"/> if the target is read-only, built-in/bundled/plugin-managed,
    /// or if <paramref name="skillId"/> attempts path traversal.
    /// </summary>
    public static void VerifySafetyPath(
        string targetRootDir,
        string skillId,
        string? resolvedSkillDir = null,
        bool targetIsReadOnly = false,
        string? userProfileOverride = null)
    {
        if (targetIsReadOnly)
        {
            throw new InvalidOperationException("Safety violation: Cannot modify a read-only skill target.");
        }

        if (string.IsNullOrWhiteSpace(targetRootDir))
        {
            throw new InvalidOperationException("Safety violation: Target root directory cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(skillId) ||
            skillId.Contains('/') ||
            skillId.Contains('\\') ||
            skillId.Contains("..", StringComparison.Ordinal) ||
            skillId.StartsWith('.') ||
            Path.IsPathRooted(skillId) ||
            skillId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException($"Safety violation: Invalid skill identifier '{skillId}'.");
        }

        string rootFull = NormalizePath(targetRootDir);
        string destFull = NormalizePath(Path.Combine(rootFull, skillId));

        if (!destFull.StartsWith(EnsureTrailingSeparator(rootFull), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(NormalizePath(Path.GetDirectoryName(destFull) ?? string.Empty), rootFull, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Safety violation: Skill destination '{destFull}' escapes target root '{rootFull}'.");
        }

        if (IsBuiltInSkillDirectory(rootFull, userProfileOverride) ||
            IsBuiltInSkillDirectory(destFull, userProfileOverride) ||
            (!string.IsNullOrWhiteSpace(resolvedSkillDir) && IsBuiltInSkillDirectory(resolvedSkillDir, userProfileOverride)))
        {
            throw new InvalidOperationException("Safety violation: Cannot modify built-in, bundled, system, or plugin-managed skills.");
        }
    }

    /// <summary>
    /// Resolves a relative file path inside <paramref name="rootDir"/> and rejects any path traversal outside <paramref name="rootDir"/>.
    /// </summary>
    public static string ResolveSafeChildPath(string rootDir, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDir))
        {
            throw new InvalidOperationException("Safety violation: Root directory cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException($"Safety violation: Invalid relative path '{relativePath}'.");
        }

        string[] segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            throw new InvalidOperationException($"Safety violation: Relative path '{relativePath}' contains traversal segments.");
        }

        string rootFull = NormalizePath(rootDir);
        string combined = NormalizePath(Path.Combine(rootFull, Path.Combine(segments)));
        if (!combined.StartsWith(EnsureTrailingSeparator(rootFull), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Safety violation: Resolved path '{combined}' escapes '{rootFull}'.");
        }

        return combined;
    }

    /// <summary>
    /// Normalizes a filesystem path by resolving its full path and trimming trailing directory separators
    /// while preserving root directory separators (e.g. <c>C:\</c>).
    /// </summary>
    public static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    internal static bool IsUnderOrEqual(string candidateNormalized, string rootNormalized) =>
        candidateNormalized.Equals(rootNormalized, StringComparison.OrdinalIgnoreCase) ||
        candidateNormalized.StartsWith(EnsureTrailingSeparator(rootNormalized), StringComparison.OrdinalIgnoreCase);

    private static string EnsureTrailingSeparator(string normalizedPath) =>
        Path.EndsInDirectorySeparator(normalizedPath)
            ? normalizedPath
            : normalizedPath + Path.DirectorySeparatorChar;

    private static bool IsCopilotSkillsRoot(string normalizedDir, string normalizedUserCopilotSkillsRoot)
    {
        if (normalizedDir.Equals(normalizedUserCopilotSkillsRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string posixDir = normalizedDir.Replace('\\', '/');
        return posixDir.EndsWith("/.copilot/skills", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetCopilotSkillsRootForDescendant(string normalizedDir, string normalizedUserCopilotSkillsRoot)
    {
        if (normalizedDir.StartsWith(EnsureTrailingSeparator(normalizedUserCopilotSkillsRoot), StringComparison.OrdinalIgnoreCase))
        {
            return normalizedUserCopilotSkillsRoot;
        }

        const string marker = "/.copilot/skills/";
        string posixDir = normalizedDir.Replace('\\', '/');
        int idx = posixDir.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            string rootSlice = posixDir[..(idx + "/.copilot/skills".Length)];
            return NormalizePath(rootSlice);
        }

        return null;
    }
}

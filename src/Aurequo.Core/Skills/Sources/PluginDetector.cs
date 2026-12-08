namespace Aurequo.Core.Skills.Sources;

/// <summary>Infers a plugin label for a skill using paths already present in a repository tree.</summary>
public static class PluginDetector
{
    /// <summary>Returns the nearest ancestor directory containing a Claude plugin manifest.</summary>
    public static string? DetectPluginName(string skillRelativePath, IEnumerable<string> repositoryPaths)
    {
        ArgumentNullException.ThrowIfNull(repositoryPaths);
        if (string.IsNullOrWhiteSpace(skillRelativePath))
        {
            return null;
        }

        string[] skillSegments = skillRelativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (skillSegments.Length == 0)
        {
            return null;
        }

        var pathSet = repositoryPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path.Replace('\\', '/').Trim('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int ancestorLength = skillSegments.Length; ancestorLength >= 0; ancestorLength--)
        {
            string ancestor = string.Join('/', skillSegments.Take(ancestorLength));
            string manifestPath = string.IsNullOrEmpty(ancestor)
                ? ".claude-plugin/plugin.json"
                : $"{ancestor}/.claude-plugin/plugin.json";

            if (pathSet.Contains(manifestPath))
            {
                return ancestorLength == 0 ? null : skillSegments[ancestorLength - 1];
            }
        }

        return null;
    }
}
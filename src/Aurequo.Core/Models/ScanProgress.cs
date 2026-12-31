namespace Aurequo.Core.Models;

/// <summary>
/// Discrete scan phases reported while discovering MCP servers or Agent Skills.
/// </summary>
public enum ScanStage
{
    /// <summary>Resolving visible IDE, agent, and workspace targets.</summary>
    ResolvingTargets = 0,

    /// <summary>Reading local configuration files or skill folders on disk.</summary>
    ScanningLocal = 1,

    /// <summary>Checking tracked GitHub/GitLab upstream trees for skill updates.</summary>
    CheckingUpstream = 2,

    /// <summary>Grouping cross-agent inventory items and finalizing sort order.</summary>
    Indexing = 3,

    /// <summary>Scan finished.</summary>
    Completed = 4
}

/// <summary>
/// Live progress snapshot emitted by <see cref="Aurequo.Core.Mcp.IMcpScannerService"/>
/// and <see cref="Aurequo.Core.Skills.ISkillsScannerService"/>.
/// </summary>
public sealed record ScanProgress(
    int Percent,
    ScanStage Stage,
    int CompletedSteps,
    int TotalSteps,
    int ItemsFound,
    string? CurrentTargetName = null);

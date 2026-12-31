namespace Aurequo.App.Styling;

/// <summary>
/// Unicode glyph constants for Segoe Fluent Icons and SVG path geometries for brand marks.
/// Replaces emoji workarounds with crisp, native Windows 11 Fluent typography.
/// </summary>
public static class FluentIcons
{
    // Segoe Fluent Icons Unicode Glyphs
    public const string Subscriptions = "\uE9D9"; // Pie chart / Quota telemetry
    public const string Permissions   = "\uE8D7"; // Key / API permissions
    public const string Settings      = "\uE713"; // Settings gear
    public const string Refresh       = "\uE72C"; // Sync / Refresh cycle
    public const string Shield        = "\uEA18"; // Shield sentinel
    public const string Clock         = "\uE916"; // Stopwatch / Countdown
    public const string Warning       = "\uE7BA"; // Warning triangle
    public const string ErrorBadge    = "\uE783"; // Error circle
    public const string CheckMark     = "\uE73E"; // Success checkmark
    public const string OpenWindow    = "\uE8A7"; // Open in new window
    public const string ChevronDown   = "\uE70D"; // Chevron down expander
    public const string ChevronRight  = "\uE76C"; // Chevron right expander
    public const string Terminal      = "\uE756"; // Terminal / CLI
    public const string Key           = "\uE8D7"; // Key
    public const string Copy          = "\uE8C8"; // Copy to clipboard
    public const string SelectAll     = "\uE8B3"; // Select all text
    public const string Person        = "\uE77B"; // User account profile
    public const string Power         = "\uE7E8"; // Power / Exit
    public const string Sparkle       = "\uE735"; // Star / Sparkle
    public const string Calendar      = "\uE787"; // Calendar / Holiday schedule
    public const string Lightning     = "\uEA69"; // Lightning bolt
    public const string Desktop       = "\uE7F4"; // Desktop display
    public const string Color         = "\uE790"; // Color / Palette
    public const string Folder        = "\uE8B7"; // Folder
    public const string Tool          = "\uE74C"; // Tool / Settings wrench
    public const string Code          = "\uE943"; // Code
    public const string Bot           = "\uE99A"; // Bot / Robot
    public const string Search        = "\uE721"; // Search
    public const string Add           = "\uE710"; // Add / Plus
    public const string Delete        = "\uE74D"; // Delete / Trash
    public const string Download      = "\uE896"; // Download
    public const string Brightness    = "\uE706"; // Sun / Brightness (Keep backdrop lit)
    public const string Widget        = "\uE737"; // App window / Widget surface
    public const string Play          = "\uE768"; // Play / Launch at sign-in
    public const string Pin           = "\uE718"; // Pin / Start in tray
    public const string Notification  = "\uEA8F"; // Ringer bell / Notifications
    public const string Edit          = "\uE70F"; // Edit / Pencil
    public const string Globe         = "\uE774"; // Globe / Remote HTTP
    public const string ChevronUp     = "\uE70E"; // Chevron up sort ascending
    public const string Document      = "\uE8A5"; // Document / Markdown file
    public const string Link          = "\uE71B"; // Link / External repository
    public const string Sync          = "\uE895"; // Sync across targets
    public const string Info          = "\uE946"; // Info circle
    public const string Close         = "\uE711"; // Close / Dismiss X

    // Scalable SVG Vector Path Geometries for Brand Badges
    /// <summary>
    /// Antigravity 4-point geometric star diamond.
    /// </summary>
    public const string AntigravityStarPath =
        "M 12,2 C 12,7.52 7.52,12 2,12 C 7.52,12 12,16.48 12,22 C 12,16.48 16.48,12 22,12 C 16.48,12 12,7.52 12,2 Z";

    /// <summary>
    /// OpenAI geometric rosette path.
    /// </summary>
    public const string OpenAiRosettePath =
        "M 12,3 A 9,9 0 0,0 4.2,7.5 L 4.2,9.6 A 4.5,4.5 0 0,1 6,9 A 4.5,4.5 0 0,1 9.9,11.25 L 14.1,8.85 A 9,9 0 0,0 12,3 Z " +
        "M 19.8,7.5 A 9,9 0 0,0 12,3 L 12,5.25 A 4.5,4.5 0 0,1 14.25,6 A 4.5,4.5 0 0,1 16.5,9.9 L 18.9,8.55 A 9,9 0 0,0 19.8,7.5 Z";

    /// <summary>
    /// GitHub Copilot helmet mark.
    /// </summary>
    public const string CopilotMarkPath =
        "M 4,7 C 4,4.2 6.2,2 9,2 L 15,2 C 17.8,2 20,4.2 20,7 L 20,13 C 20,15.8 17.8,18 15,18 L 13,18 L 11,21 L 9,18 L 9,18 C 6.2,18 4,15.8 4,13 Z " +
        "M 8,8 A 1.5,1.5 0 1,1 8,11 A 1.5,1.5 0 1,1 8,8 Z " +
        "M 16,8 A 1.5,1.5 0 1,1 16,11 A 1.5,1.5 0 1,1 16,8 Z";

    /// <summary>
    /// Claude geometric starburst emblem.
    /// </summary>
    public const string ClaudeSparkPath =
        "M 12,1.5 L 13.8,8.4 L 19.6,4.2 L 15.6,10.2 L 22.5,12 L 15.6,13.8 L 19.6,19.8 L 13.8,15.6 L 12,22.5 L 10.2,15.6 L 4.4,19.8 L 8.4,13.8 L 1.5,12 L 8.4,10.2 L 4.4,4.2 L 10.2,8.4 Z";

    /// <summary>
    /// Cursor faceted cube / pointer emblem.
    /// </summary>
    public const string CursorCubePath =
        "M 12,2 L 20.5,7 V 17 L 12,22 L 3.5,17 V 7 Z M 12,4.4 L 6,7.9 L 12,11.4 L 18,7.9 Z M 5.5,9.7 V 15.9 L 11,19.1 V 12.9 Z";

    /// <summary>
    /// Visual Studio Code folded ribbon emblem.
    /// </summary>
    public const string VsCodeRibbonPath =
        "M 17.5,2.2 L 21.5,4.2 V 19.8 L 17.5,21.8 L 8.4,13.6 L 4.2,16.8 L 2.2,15.4 L 6.6,12 L 2.2,8.6 L 4.2,7.2 L 8.4,10.4 Z M 17.5,6.2 L 10.7,12 L 17.5,17.8 Z";
}

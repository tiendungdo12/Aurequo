using Aurequo.Core.Models;
using Windows.UI;

namespace Aurequo.App.Styling;

/// <summary>
/// Curated Fluent 2 festive visual palette for a seasonal theme across backdrop, title bar,
/// sidebar, background surfaces, and interactive controls.
/// </summary>
public sealed record SeasonalVisualSpec(
    SeasonalThemeKind Kind,
    Color PrimaryAccent,
    Color SecondaryAccent,
    Color HighlightAccent,
    Color[] RibbonColors,
    Color[] ParticleColorsLight,
    Color[] ParticleColorsDark,
    Color TopGlowLight,
    Color TopGlowDark,
    Color SidebarGlowTopLight,
    Color SidebarGlowBottomLight,
    Color SidebarGlowTopDark,
    Color SidebarGlowBottomDark,
    Color BackgroundGlowPrimaryLight,
    Color BackgroundGlowSecondaryLight,
    Color BackgroundGlowPrimaryDark,
    Color BackgroundGlowSecondaryDark,
    Color MotifStrokeLight,
    Color MotifStrokeDark,
    Color CardFillLight,
    Color CardFillDark,
    Color CardSecondaryFillLight,
    Color CardSecondaryFillDark,
    Color LayerFillLight,
    Color LayerFillDark,
    Color CardStrokeLight,
    Color CardStrokeDark,
    Color DividerStrokeLight,
    Color DividerStrokeDark,
    Color BackdropTintLight,
    Color BackdropTintDark,
    Color BackdropFallbackLight,
    Color BackdropFallbackDark,
    Color SolidBaseLight,
    Color SolidBaseDark,
    Color ControlFillLight,
    Color ControlFillDark,
    Color ControlFillSecondaryLight,
    Color ControlFillSecondaryDark,
    Color ControlFillTertiaryLight,
    Color ControlFillTertiaryDark,
    Color ControlStrokeLight,
    Color ControlStrokeDark,
    Color FlyoutSurfaceLight,
    Color FlyoutSurfaceDark);

/// <summary>
/// Provides Osaurus-inspired neutral frosted glass palettes paired with atmospheric holiday light washes
/// for Gregorian New Year (Midnight Aurora &amp; Champagne Bokeh) and Vietnamese Lunar New Year
/// (Warm Lantern Mist &amp; Silk Blossoms). Cards stay clean and neutral so the full-window aurora shines through naturally.
/// </summary>
public static class SeasonalThemePalette
{
    private static readonly SeasonalVisualSpec NewYearSpec = new(
        Kind: SeasonalThemeKind.NewYear,
        PrimaryAccent: Color.FromArgb(0xFF, 0x25, 0x63, 0xEB),    // Celebration Royal Cobalt
        SecondaryAccent: Color.FromArgb(0xFF, 0xD9, 0x9B, 0x16),  // Champagne Gold
        HighlightAccent: Color.FromArgb(0xFF, 0x7C, 0x3A, 0xED),  // Midnight Aurora Violet
        RibbonColors:
        [
            Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8),
            Color.FromArgb(0xFF, 0x63, 0x66, 0xF1),
            Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24)
        ],
        ParticleColorsLight:
        [
            Color.FromArgb(0x96, 0x25, 0x63, 0xEB),
            Color.FromArgb(0x9E, 0xD9, 0x77, 0x06),
            Color.FromArgb(0x8A, 0x7C, 0x3A, 0xED),
            Color.FromArgb(0x86, 0x02, 0x84, 0xC7)
        ],
        ParticleColorsDark:
        [
            Color.FromArgb(0xE8, 0xFE, 0xF0, 0x8A),
            Color.FromArgb(0xE0, 0xBA, 0xE6, 0xFD),
            Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xD2, 0xDD, 0xD6, 0xFE)
        ],
        TopGlowLight: Color.FromArgb(0x30, 0x38, 0xBD, 0xF8),
        TopGlowDark: Color.FromArgb(0x5A, 0x38, 0xBD, 0xF8),
        SidebarGlowTopLight: Color.FromArgb(0x1C, 0x38, 0xBD, 0xF8),
        SidebarGlowBottomLight: Color.FromArgb(0x1E, 0xD9, 0x9B, 0x16),
        SidebarGlowTopDark: Color.FromArgb(0x34, 0x38, 0xBD, 0xF8),
        SidebarGlowBottomDark: Color.FromArgb(0x30, 0x7C, 0x3A, 0xED),
        BackgroundGlowPrimaryLight: Color.FromArgb(0x28, 0x38, 0xBD, 0xF8),
        BackgroundGlowSecondaryLight: Color.FromArgb(0x2A, 0xFA, 0xCC, 0x15),
        BackgroundGlowPrimaryDark: Color.FromArgb(0x4E, 0x25, 0x63, 0xEB),
        BackgroundGlowSecondaryDark: Color.FromArgb(0x42, 0xFB, 0xBF, 0x24),
        MotifStrokeLight: Color.FromArgb(0x40, 0x25, 0x63, 0xEB),
        MotifStrokeDark: Color.FromArgb(0x52, 0xFD, 0xE0, 0x47),
        // Neutral frosted glass surfaces so the full-window aurora glides cleanly beneath
        CardFillLight: Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF),
        CardFillDark: Color.FromArgb(0xBA, 0x1B, 0x20, 0x2C),
        CardSecondaryFillLight: Color.FromArgb(0xE4, 0xF7, 0xF9, 0xFD),
        CardSecondaryFillDark: Color.FromArgb(0xC2, 0x23, 0x29, 0x38),
        LayerFillLight: Color.FromArgb(0x9A, 0xFF, 0xFF, 0xFF),
        LayerFillDark: Color.FromArgb(0x6E, 0x12, 0x16, 0x20),
        CardStrokeLight: Color.FromArgb(0x16, 0x0F, 0x17, 0x2A),
        CardStrokeDark: Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF),
        DividerStrokeLight: Color.FromArgb(0x14, 0x0F, 0x17, 0x2A),
        DividerStrokeDark: Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF),
        BackdropTintLight: Color.FromArgb(0xFF, 0xF3, 0xF6, 0xFB),
        BackdropTintDark: Color.FromArgb(0xFF, 0x10, 0x14, 0x1E),
        BackdropFallbackLight: Color.FromArgb(0xFF, 0xF0, 0xF4, 0xFA),
        BackdropFallbackDark: Color.FromArgb(0xFF, 0x0E, 0x12, 0x1B),
        SolidBaseLight: Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFB),
        SolidBaseDark: Color.FromArgb(0xFF, 0x11, 0x15, 0x1F),
        ControlFillLight: Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF),
        ControlFillDark: Color.FromArgb(0xB8, 0x22, 0x28, 0x37),
        ControlFillSecondaryLight: Color.FromArgb(0xE6, 0xF1, 0xF5, 0xFC),
        ControlFillSecondaryDark: Color.FromArgb(0xC8, 0x2C, 0x33, 0x46),
        ControlFillTertiaryLight: Color.FromArgb(0xDE, 0xE7, 0xEE, 0xF8),
        ControlFillTertiaryDark: Color.FromArgb(0xBA, 0x19, 0x1E, 0x2A),
        ControlStrokeLight: Color.FromArgb(0x20, 0x0F, 0x17, 0x2A),
        ControlStrokeDark: Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
        FlyoutSurfaceLight: Color.FromArgb(0xF8, 0xFC, 0xFD, 0xFF),
        FlyoutSurfaceDark: Color.FromArgb(0xF5, 0x17, 0x1B, 0x26));

    private static readonly SeasonalVisualSpec LunarNewYearSpec = new(
        Kind: SeasonalThemeKind.LunarNewYear,
        PrimaryAccent: Color.FromArgb(0xFF, 0xC8, 0x10, 0x2E),    // Vietnamese Lacquer Vermilion (Đỏ Son)
        SecondaryAccent: Color.FromArgb(0xFF, 0xE0, 0x9F, 0x14),  // 24K Apricot Gold (Vàng Mai)
        HighlightAccent: Color.FromArgb(0xFF, 0xFB, 0x71, 0x85),  // Silk Peach Blossom (Hồng Đào)
        RibbonColors:
        [
            Color.FromArgb(0xFF, 0xB9, 0x1C, 0x1C),
            Color.FromArgb(0xFF, 0xF5, 0x9E, 0x0B),
            Color.FromArgb(0xFF, 0xFB, 0x71, 0x85)
        ],
        ParticleColorsLight:
        [
            Color.FromArgb(0xA4, 0xD9, 0x77, 0x06),
            Color.FromArgb(0x9A, 0xE1, 0x1D, 0x48),
            Color.FromArgb(0x90, 0xEA, 0x58, 0x0C),
            Color.FromArgb(0x92, 0xF5, 0x9E, 0x0B)
        ],
        ParticleColorsDark:
        [
            Color.FromArgb(0xE8, 0xFE, 0xF0, 0x8A),
            Color.FromArgb(0xE0, 0xFD, 0xA4, 0xAF),
            Color.FromArgb(0xDC, 0xFB, 0xBF, 0x24),
            Color.FromArgb(0xCE, 0xFC, 0xA5, 0xA5)
        ],
        TopGlowLight: Color.FromArgb(0x32, 0xFB, 0x71, 0x85),
        TopGlowDark: Color.FromArgb(0x62, 0xC8, 0x10, 0x2E),
        SidebarGlowTopLight: Color.FromArgb(0x1C, 0xC8, 0x10, 0x2E),
        SidebarGlowBottomLight: Color.FromArgb(0x20, 0xF5, 0x9E, 0x0B),
        SidebarGlowTopDark: Color.FromArgb(0x36, 0xC8, 0x10, 0x2E),
        SidebarGlowBottomDark: Color.FromArgb(0x36, 0xF5, 0x9E, 0x0B),
        BackgroundGlowPrimaryLight: Color.FromArgb(0x2C, 0xFB, 0x71, 0x85),
        BackgroundGlowSecondaryLight: Color.FromArgb(0x30, 0xFB, 0xBF, 0x24),
        BackgroundGlowPrimaryDark: Color.FromArgb(0x54, 0xC8, 0x10, 0x2E),
        BackgroundGlowSecondaryDark: Color.FromArgb(0x4A, 0xF5, 0x9E, 0x0B),
        MotifStrokeLight: Color.FromArgb(0x42, 0xB4, 0x53, 0x09),
        MotifStrokeDark: Color.FromArgb(0x56, 0xFB, 0xBF, 0x24),
        // Neutral warm charcoal glass (Dark) & crisp snow-white (Light) - zero painted red mud!
        CardFillLight: Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF),
        CardFillDark: Color.FromArgb(0xBA, 0x22, 0x1D, 0x1E),
        CardSecondaryFillLight: Color.FromArgb(0xE6, 0xFD, 0xFA, 0xF4),
        CardSecondaryFillDark: Color.FromArgb(0xC2, 0x2B, 0x24, 0x25),
        LayerFillLight: Color.FromArgb(0x9A, 0xFF, 0xFE, 0xFB),
        LayerFillDark: Color.FromArgb(0x6E, 0x17, 0x13, 0x14),
        CardStrokeLight: Color.FromArgb(0x16, 0x1C, 0x19, 0x17),
        CardStrokeDark: Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF),
        DividerStrokeLight: Color.FromArgb(0x14, 0x1C, 0x19, 0x17),
        DividerStrokeDark: Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF),
        BackdropTintLight: Color.FromArgb(0xFF, 0xFA, 0xF7, 0xF2),
        BackdropTintDark: Color.FromArgb(0xFF, 0x16, 0x12, 0x13),
        BackdropFallbackLight: Color.FromArgb(0xFF, 0xF7, 0xF3, 0xEC),
        BackdropFallbackDark: Color.FromArgb(0xFF, 0x13, 0x0F, 0x10),
        SolidBaseLight: Color.FromArgb(0xFF, 0xFA, 0xF7, 0xF2),
        SolidBaseDark: Color.FromArgb(0xFF, 0x16, 0x12, 0x13),
        ControlFillLight: Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF),
        ControlFillDark: Color.FromArgb(0xB8, 0x2A, 0x23, 0x24),
        ControlFillSecondaryLight: Color.FromArgb(0xE6, 0xFA, 0xF4, 0xEA),
        ControlFillSecondaryDark: Color.FromArgb(0xC8, 0x35, 0x2B, 0x2C),
        ControlFillTertiaryLight: Color.FromArgb(0xDE, 0xF3, 0xEA, 0xDC),
        ControlFillTertiaryDark: Color.FromArgb(0xBA, 0x20, 0x1A, 0x1B),
        ControlStrokeLight: Color.FromArgb(0x20, 0x1C, 0x19, 0x17),
        ControlStrokeDark: Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
        FlyoutSurfaceLight: Color.FromArgb(0xF8, 0xFF, 0xFD, 0xFA),
        FlyoutSurfaceDark: Color.FromArgb(0xF5, 0x1D, 0x17, 0x18));

    public static SeasonalVisualSpec? GetSpec(SeasonalThemeKind kind) => kind switch
    {
        SeasonalThemeKind.NewYear => NewYearSpec,
        SeasonalThemeKind.LunarNewYear => LunarNewYearSpec,
        _ => null
    };

    public static Color GetPrimaryAccentColor(SeasonalThemeKind kind) =>
        GetSpec(kind)?.PrimaryAccent ?? Color.FromArgb(0xFF, 0x00, 0x78, 0xD4);
}

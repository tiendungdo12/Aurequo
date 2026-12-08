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
/// Provides harmonious Fluent 2 palettes for Christmas, Gregorian New Year (1/1), and Vietnamese Lunar New Year.
/// </summary>
public static class SeasonalThemePalette
{
    private static readonly SeasonalVisualSpec ChristmasSpec = new(
        Kind: SeasonalThemeKind.Christmas,
        PrimaryAccent: Color.FromArgb(0xFF, 0xC4, 0x1E, 0x3A),    // Festive Crimson
        SecondaryAccent: Color.FromArgb(0xFF, 0x1B, 0x6B, 0x4A),  // Evergreen Pine
        HighlightAccent: Color.FromArgb(0xFF, 0xD4, 0xA0, 0x17),  // Warm Gold
        RibbonColors:
        [
            Color.FromArgb(0xFF, 0xC4, 0x1E, 0x3A),
            Color.FromArgb(0xFF, 0x1B, 0x6B, 0x4A),
            Color.FromArgb(0xFF, 0xD4, 0xA0, 0x17)
        ],
        ParticleColorsLight:
        [
            Color.FromArgb(0x98, 0x5B, 0x86, 0xB8),
            Color.FromArgb(0x88, 0x1B, 0x6B, 0x4A),
            Color.FromArgb(0x8C, 0xC4, 0x1E, 0x3A)
        ],
        ParticleColorsDark:
        [
            Color.FromArgb(0xCC, 0xF8, 0xFA, 0xFC),
            Color.FromArgb(0xAA, 0xBA, 0xE6, 0xFD),
            Color.FromArgb(0xA4, 0xFD, 0xE6, 0x8A)
        ],
        TopGlowLight: Color.FromArgb(0x22, 0xC4, 0x1E, 0x3A),
        TopGlowDark: Color.FromArgb(0x34, 0xC4, 0x1E, 0x3A),
        SidebarGlowTopLight: Color.FromArgb(0x20, 0xC4, 0x1E, 0x3A),
        SidebarGlowBottomLight: Color.FromArgb(0x22, 0x1B, 0x6B, 0x4A),
        SidebarGlowTopDark: Color.FromArgb(0x32, 0xC4, 0x1E, 0x3A),
        SidebarGlowBottomDark: Color.FromArgb(0x2E, 0x1B, 0x6B, 0x4A),
        BackgroundGlowPrimaryLight: Color.FromArgb(0x18, 0xC4, 0x1E, 0x3A),
        BackgroundGlowSecondaryLight: Color.FromArgb(0x17, 0x1B, 0x6B, 0x4A),
        BackgroundGlowPrimaryDark: Color.FromArgb(0x24, 0xC4, 0x1E, 0x3A),
        BackgroundGlowSecondaryDark: Color.FromArgb(0x22, 0x1B, 0x6B, 0x4A),
        MotifStrokeLight: Color.FromArgb(0x36, 0x1B, 0x6B, 0x4A),
        MotifStrokeDark: Color.FromArgb(0x40, 0xF8, 0xFA, 0xFC),
        CardFillLight: Color.FromArgb(0xEB, 0xFD, 0xF7, 0xF7),
        CardFillDark: Color.FromArgb(0xD9, 0x29, 0x1B, 0x1E),
        CardSecondaryFillLight: Color.FromArgb(0xE6, 0xF8, 0xEE, 0xEF),
        CardSecondaryFillDark: Color.FromArgb(0xD9, 0x33, 0x22, 0x26),
        LayerFillLight: Color.FromArgb(0xE0, 0xFD, 0xF9, 0xF8),
        LayerFillDark: Color.FromArgb(0xCC, 0x24, 0x18, 0x1B),
        CardStrokeLight: Color.FromArgb(0x38, 0xC4, 0x1E, 0x3A),
        CardStrokeDark: Color.FromArgb(0x48, 0xE0, 0x63, 0x78),
        DividerStrokeLight: Color.FromArgb(0x24, 0x1B, 0x6B, 0x4A),
        DividerStrokeDark: Color.FromArgb(0x30, 0x3E, 0x8E, 0x6E),
        BackdropTintLight: Color.FromArgb(0xFF, 0xF8, 0xEC, 0xEE),
        BackdropTintDark: Color.FromArgb(0xFF, 0x28, 0x13, 0x18),
        BackdropFallbackLight: Color.FromArgb(0xFF, 0xF4, 0xE5, 0xE8),
        BackdropFallbackDark: Color.FromArgb(0xFF, 0x1E, 0x0F, 0x13),
        SolidBaseLight: Color.FromArgb(0xFF, 0xFA, 0xF2, 0xF3),
        SolidBaseDark: Color.FromArgb(0xFF, 0x1D, 0x10, 0x14),
        ControlFillLight: Color.FromArgb(0xE6, 0xFF, 0xF9, 0xF9),
        ControlFillDark: Color.FromArgb(0xCC, 0x3A, 0x22, 0x28),
        ControlFillSecondaryLight: Color.FromArgb(0xEB, 0xF7, 0xE8, 0xEA),
        ControlFillSecondaryDark: Color.FromArgb(0xD9, 0x48, 0x2B, 0x32),
        ControlFillTertiaryLight: Color.FromArgb(0xE0, 0xEF, 0xDC, 0xE0),
        ControlFillTertiaryDark: Color.FromArgb(0xCC, 0x2F, 0x1B, 0x20),
        ControlStrokeLight: Color.FromArgb(0x48, 0xC4, 0x1E, 0x3A),
        ControlStrokeDark: Color.FromArgb(0x55, 0xE0, 0x63, 0x78),
        FlyoutSurfaceLight: Color.FromArgb(0xF7, 0xFD, 0xF7, 0xF8),
        FlyoutSurfaceDark: Color.FromArgb(0xF2, 0x2A, 0x18, 0x1D));

    private static readonly SeasonalVisualSpec NewYearSpec = new(
        Kind: SeasonalThemeKind.NewYear,
        PrimaryAccent: Color.FromArgb(0xFF, 0x25, 0x63, 0xEB),    // Celebration Royal Blue
        SecondaryAccent: Color.FromArgb(0xFF, 0xD9, 0x9B, 0x16),  // Champagne Gold
        HighlightAccent: Color.FromArgb(0xFF, 0x7C, 0x3A, 0xED),  // Midnight Violet
        RibbonColors:
        [
            Color.FromArgb(0xFF, 0x25, 0x63, 0xEB),
            Color.FromArgb(0xFF, 0x7C, 0x3A, 0xED),
            Color.FromArgb(0xFF, 0xD9, 0x9B, 0x16)
        ],
        ParticleColorsLight:
        [
            Color.FromArgb(0x9E, 0xD9, 0x77, 0x06),
            Color.FromArgb(0x92, 0x25, 0x63, 0xEB),
            Color.FromArgb(0x8E, 0x7C, 0x3A, 0xED),
            Color.FromArgb(0x8C, 0xE1, 0x1D, 0x48)
        ],
        ParticleColorsDark:
        [
            Color.FromArgb(0xCC, 0xFC, 0xD3, 0x4D),
            Color.FromArgb(0xB8, 0x60, 0xA5, 0xFA),
            Color.FromArgb(0xB8, 0xF4, 0x72, 0xB6),
            Color.FromArgb(0xB4, 0x34, 0xD3, 0x99)
        ],
        TopGlowLight: Color.FromArgb(0x22, 0x25, 0x63, 0xEB),
        TopGlowDark: Color.FromArgb(0x36, 0x25, 0x63, 0xEB),
        SidebarGlowTopLight: Color.FromArgb(0x20, 0x25, 0x63, 0xEB),
        SidebarGlowBottomLight: Color.FromArgb(0x20, 0xD9, 0x9B, 0x16),
        SidebarGlowTopDark: Color.FromArgb(0x32, 0x25, 0x63, 0xEB),
        SidebarGlowBottomDark: Color.FromArgb(0x2E, 0x7C, 0x3A, 0xED),
        BackgroundGlowPrimaryLight: Color.FromArgb(0x18, 0x25, 0x63, 0xEB),
        BackgroundGlowSecondaryLight: Color.FromArgb(0x18, 0xD9, 0x9B, 0x16),
        BackgroundGlowPrimaryDark: Color.FromArgb(0x26, 0x25, 0x63, 0xEB),
        BackgroundGlowSecondaryDark: Color.FromArgb(0x22, 0x7C, 0x3A, 0xED),
        MotifStrokeLight: Color.FromArgb(0x34, 0x25, 0x63, 0xEB),
        MotifStrokeDark: Color.FromArgb(0x42, 0xFC, 0xD3, 0x4D),
        CardFillLight: Color.FromArgb(0xEB, 0xF6, 0xF9, 0xFE),
        CardFillDark: Color.FromArgb(0xD9, 0x19, 0x20, 0x30),
        CardSecondaryFillLight: Color.FromArgb(0xE6, 0xEE, 0xF4, 0xFD),
        CardSecondaryFillDark: Color.FromArgb(0xD9, 0x21, 0x2A, 0x3E),
        LayerFillLight: Color.FromArgb(0xE0, 0xF8, 0xFA, 0xFE),
        LayerFillDark: Color.FromArgb(0xCC, 0x15, 0x1B, 0x29),
        CardStrokeLight: Color.FromArgb(0x38, 0x25, 0x63, 0xEB),
        CardStrokeDark: Color.FromArgb(0x48, 0x60, 0xA5, 0xFA),
        DividerStrokeLight: Color.FromArgb(0x24, 0xD9, 0x9B, 0x16),
        DividerStrokeDark: Color.FromArgb(0x30, 0xFC, 0xD3, 0x4D),
        BackdropTintLight: Color.FromArgb(0xFF, 0xEA, 0xF2, 0xFE),
        BackdropTintDark: Color.FromArgb(0xFF, 0x11, 0x1A, 0x2E),
        BackdropFallbackLight: Color.FromArgb(0xFF, 0xE3, 0xEC, 0xFA),
        BackdropFallbackDark: Color.FromArgb(0xFF, 0x0E, 0x15, 0x26),
        SolidBaseLight: Color.FromArgb(0xFF, 0xF2, 0xF7, 0xFE),
        SolidBaseDark: Color.FromArgb(0xFF, 0x10, 0x17, 0x27),
        ControlFillLight: Color.FromArgb(0xE6, 0xF8, 0xFB, 0xFF),
        ControlFillDark: Color.FromArgb(0xCC, 0x1E, 0x2C, 0x47),
        ControlFillSecondaryLight: Color.FromArgb(0xEB, 0xE7, 0xF0, 0xFD),
        ControlFillSecondaryDark: Color.FromArgb(0xD9, 0x27, 0x38, 0x59),
        ControlFillTertiaryLight: Color.FromArgb(0xE0, 0xDD, 0xE8, 0xFB),
        ControlFillTertiaryDark: Color.FromArgb(0xCC, 0x18, 0x23, 0x39),
        ControlStrokeLight: Color.FromArgb(0x48, 0x25, 0x63, 0xEB),
        ControlStrokeDark: Color.FromArgb(0x55, 0x60, 0xA5, 0xFA),
        FlyoutSurfaceLight: Color.FromArgb(0xF7, 0xF6, 0xFA, 0xFF),
        FlyoutSurfaceDark: Color.FromArgb(0xF2, 0x16, 0x20, 0x36));

    private static readonly SeasonalVisualSpec LunarNewYearSpec = new(
        Kind: SeasonalThemeKind.LunarNewYear,
        PrimaryAccent: Color.FromArgb(0xFF, 0xC8, 0x10, 0x2E),    // Imperial Vermilion
        SecondaryAccent: Color.FromArgb(0xFF, 0xE0, 0x9F, 0x14),  // Apricot Blossom Gold (Hoa Mai)
        HighlightAccent: Color.FromArgb(0xFF, 0xE1, 0x5B, 0x7B),  // Peach Blossom Pink (Hoa Đào)
        RibbonColors:
        [
            Color.FromArgb(0xFF, 0xC8, 0x10, 0x2E),
            Color.FromArgb(0xFF, 0xE0, 0x9F, 0x14),
            Color.FromArgb(0xFF, 0xE1, 0x5B, 0x7B)
        ],
        ParticleColorsLight:
        [
            Color.FromArgb(0xA4, 0xD9, 0x77, 0x06),
            Color.FromArgb(0x98, 0xE1, 0x1D, 0x48),
            Color.FromArgb(0x92, 0xEA, 0x58, 0x0C)
        ],
        ParticleColorsDark:
        [
            Color.FromArgb(0xCC, 0xFB, 0xBF, 0x24),
            Color.FromArgb(0xBE, 0xFB, 0x71, 0x85),
            Color.FromArgb(0xB4, 0xFD, 0xE0, 0x47)
        ],
        TopGlowLight: Color.FromArgb(0x22, 0xC8, 0x10, 0x2E),
        TopGlowDark: Color.FromArgb(0x36, 0xC8, 0x10, 0x2E),
        SidebarGlowTopLight: Color.FromArgb(0x22, 0xC8, 0x10, 0x2E),
        SidebarGlowBottomLight: Color.FromArgb(0x22, 0xE0, 0x9F, 0x14),
        SidebarGlowTopDark: Color.FromArgb(0x34, 0xC8, 0x10, 0x2E),
        SidebarGlowBottomDark: Color.FromArgb(0x2E, 0xE0, 0x9F, 0x14),
        BackgroundGlowPrimaryLight: Color.FromArgb(0x18, 0xC8, 0x10, 0x2E),
        BackgroundGlowSecondaryLight: Color.FromArgb(0x18, 0xE0, 0x9F, 0x14),
        BackgroundGlowPrimaryDark: Color.FromArgb(0x26, 0xC8, 0x10, 0x2E),
        BackgroundGlowSecondaryDark: Color.FromArgb(0x22, 0xE0, 0x9F, 0x14),
        MotifStrokeLight: Color.FromArgb(0x38, 0xC8, 0x10, 0x2E),
        MotifStrokeDark: Color.FromArgb(0x42, 0xFB, 0xBF, 0x24),
        CardFillLight: Color.FromArgb(0xEB, 0xFE, 0xF9, 0xF2),
        CardFillDark: Color.FromArgb(0xD9, 0x2B, 0x1B, 0x1A),
        CardSecondaryFillLight: Color.FromArgb(0xE6, 0xFD, 0xF1, 0xE6),
        CardSecondaryFillDark: Color.FromArgb(0xD9, 0x36, 0x22, 0x1F),
        LayerFillLight: Color.FromArgb(0xE0, 0xFF, 0xFA, 0xF4),
        LayerFillDark: Color.FromArgb(0xCC, 0x24, 0x17, 0x16),
        CardStrokeLight: Color.FromArgb(0x38, 0xC8, 0x10, 0x2E),
        CardStrokeDark: Color.FromArgb(0x48, 0xF5, 0x9E, 0x0B),
        DividerStrokeLight: Color.FromArgb(0x28, 0xE0, 0x9F, 0x14),
        DividerStrokeDark: Color.FromArgb(0x30, 0xFB, 0x71, 0x85),
        BackdropTintLight: Color.FromArgb(0xFF, 0xFC, 0xF1, 0xE4),
        BackdropTintDark: Color.FromArgb(0xFF, 0x2B, 0x14, 0x12),
        BackdropFallbackLight: Color.FromArgb(0xFF, 0xF8, 0xE9, 0xD8),
        BackdropFallbackDark: Color.FromArgb(0xFF, 0x21, 0x0F, 0x0E),
        SolidBaseLight: Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEE),
        SolidBaseDark: Color.FromArgb(0xFF, 0x21, 0x11, 0x10),
        ControlFillLight: Color.FromArgb(0xE6, 0xFF, 0xFA, 0xF4),
        ControlFillDark: Color.FromArgb(0xCC, 0x3E, 0x20, 0x1C),
        ControlFillSecondaryLight: Color.FromArgb(0xEB, 0xFA, 0xEC, 0xD9),
        ControlFillSecondaryDark: Color.FromArgb(0xD9, 0x4E, 0x29, 0x24),
        ControlFillTertiaryLight: Color.FromArgb(0xE0, 0xF4, 0xE2, 0xCB),
        ControlFillTertiaryDark: Color.FromArgb(0xCC, 0x33, 0x19, 0x16),
        ControlStrokeLight: Color.FromArgb(0x48, 0xC8, 0x10, 0x2E),
        ControlStrokeDark: Color.FromArgb(0x58, 0xF5, 0x9E, 0x0B),
        FlyoutSurfaceLight: Color.FromArgb(0xF7, 0xFF, 0xFB, 0xF6),
        FlyoutSurfaceDark: Color.FromArgb(0xF2, 0x2C, 0x17, 0x15));

    public static SeasonalVisualSpec? GetSpec(SeasonalThemeKind kind) => kind switch
    {
        SeasonalThemeKind.Christmas => ChristmasSpec,
        SeasonalThemeKind.NewYear => NewYearSpec,
        SeasonalThemeKind.LunarNewYear => LunarNewYearSpec,
        _ => null
    };

    public static Color GetPrimaryAccentColor(SeasonalThemeKind kind) =>
        GetSpec(kind)?.PrimaryAccent ?? Color.FromArgb(0xFF, 0x00, 0x78, 0xD4);
}
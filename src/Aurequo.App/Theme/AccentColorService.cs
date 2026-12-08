using System.Globalization;
using Aurequo.App.Components;
using Aurequo.Core.Models;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Aurequo.App.Styling;

/// <summary>
/// Full Fluent 2 accent color ramp computed from a base RGB color or read from Windows <see cref="UISettings"/>.
/// </summary>
public sealed record AccentRamp(
    Color Base,
    Color Light1,
    Color Light2,
    Color Light3,
    Color Dark1,
    Color Dark2,
    Color Dark3,
    Color TextOnAccentPrimary,
    Color TextOnAccentSecondary);

/// <summary>
/// Applies Windows system accent color or user-chosen custom accent color across WinUI 3 Fluent 2 resources
/// immediately at runtime without requiring an application restart.
/// </summary>
public static class AccentColorService
{
    public static readonly string[] PresetSwatches =
    [
        "#0078D4", // Windows Blue
        "#4F46E5", // Indigo
        "#7C3AED", // Violet
        "#C239B3", // Plum Magenta
        "#E11D48", // Rose
        "#D13438", // Crimson
        "#EA580C", // Sunset Orange
        "#D97706", // Amber Gold
        "#107C10", // Forest Green
        "#008272", // Deep Teal
        "#0EA5E9", // Azure Cyan
        "#475569"  // Slate
    ];

    /// <summary>
    /// Parses a <c>#RRGGBB</c> or <c>#AARRGGBB</c> string into an opaque WinUI <see cref="Color"/>.
    /// </summary>
    public static bool TryParseHex(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string trimmed = hex.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length == 6 && uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = Color.FromArgb(0xFF, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }

        if (trimmed.Length == 8 && uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            color = Color.FromArgb(0xFF, (byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
            return true;
        }

        return false;
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// Generates a perceptually balanced WinUI 3 Fluent 2 ramp (Light1..3, Dark1..3, and WCAG-accessible
    /// TextOnAccent foregrounds) from any arbitrary base accent color.
    /// </summary>
    public static AccentRamp ComputeRamp(Color baseColor)
    {
        Color opaque = Color.FromArgb(0xFF, baseColor.R, baseColor.G, baseColor.B);
        RgbToHsl(opaque, out double h, out double s, out double l);

        Color light1 = HslToRgb(h, Clamp(s * 0.96, 0, 1), Clamp(l + (1.0 - l) * 0.18, 0, 1));
        Color light2 = HslToRgb(h, Clamp(s * 0.92, 0, 1), Clamp(l + (1.0 - l) * 0.34, 0, 1));
        Color light3 = HslToRgb(h, Clamp(s * 0.88, 0, 1), Clamp(l + (1.0 - l) * 0.50, 0, 1));
        Color dark1 = HslToRgb(h, Clamp(s * 1.02, 0, 1), Clamp(l * 0.84, 0, 1));
        Color dark2 = HslToRgb(h, Clamp(s * 1.04, 0, 1), Clamp(l * 0.68, 0, 1));
        Color dark3 = HslToRgb(h, Clamp(s * 1.05, 0, 1), Clamp(l * 0.52, 0, 1));

        bool useBlackText = RelativeLuminance(opaque) > 0.36;
        Color textPrimary = useBlackText
            ? Color.FromArgb(0xFF, 0x00, 0x00, 0x00)
            : Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
        Color textSecondary = useBlackText
            ? Color.FromArgb(0xB3, 0x00, 0x00, 0x00)
            : Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);

        return new AccentRamp(opaque, light1, light2, light3, dark1, dark2, dark3, textPrimary, textSecondary);
    }

    /// <summary>Reads the active Windows accent palette from <see cref="UISettings"/>.</summary>
    public static AccentRamp ReadSystemRamp()
    {
        try
        {
            var ui = new UISettings();
            Color baseCol = ui.GetColorValue(UIColorType.Accent);
            Color light1 = ui.GetColorValue(UIColorType.AccentLight1);
            Color light2 = ui.GetColorValue(UIColorType.AccentLight2);
            Color light3 = ui.GetColorValue(UIColorType.AccentLight3);
            Color dark1 = ui.GetColorValue(UIColorType.AccentDark1);
            Color dark2 = ui.GetColorValue(UIColorType.AccentDark2);
            Color dark3 = ui.GetColorValue(UIColorType.AccentDark3);
            bool useBlackText = RelativeLuminance(baseCol) > 0.36;
            Color textPrimary = useBlackText
                ? Color.FromArgb(0xFF, 0x00, 0x00, 0x00)
                : Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
            Color textSecondary = useBlackText
                ? Color.FromArgb(0xB3, 0x00, 0x00, 0x00)
                : Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);
            return new AccentRamp(baseCol, light1, light2, light3, dark1, dark2, dark3, textPrimary, textSecondary);
        }
        catch
        {
            return ComputeRamp(Color.FromArgb(0xFF, 0x00, 0x78, 0xD4));
        }
    }

    public static AccentRamp ResolveRamp(AppSettings? settings)
    {
        if (settings is not null && !settings.UseSystemAccentColor)
        {
            return TryParseHex(settings.CustomAccentColor, out Color custom)
                ? ComputeRamp(custom)
                : ComputeRamp(Color.FromArgb(0xFF, 0x00, 0x78, 0xD4));
        }

        if (settings is not null)
        {
            SeasonalThemeKind seasonal = SeasonalThemeResolver.Resolve(settings.SeasonalTheme);
            if (seasonal != SeasonalThemeKind.None)
            {
                return ComputeRamp(SeasonalThemePalette.GetPrimaryAccentColor(seasonal));
            }
        }

        return ReadSystemRamp();
    }

    private static ResourceDictionary? s_customAccentDictionary;
    private static bool s_baselineCaptured;
    private static readonly Dictionary<string, Color> s_baselineLight = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Color> s_baselineDark = new(StringComparer.Ordinal);

    private static readonly (string Key, Color Light, Color Dark)[] SeasonalSurfaceFallbacks =
    [
        ("SolidBackgroundFillColorBaseBrush", Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3), Color.FromArgb(0xFF, 0x20, 0x20, 0x20)),
        ("SolidBackgroundFillColorSecondaryBrush", Color.FromArgb(0xFF, 0xEE, 0xEE, 0xEE), Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1C)),
        ("SolidBackgroundFillColorTertiaryBrush", Color.FromArgb(0xFF, 0xF9, 0xF9, 0xF9), Color.FromArgb(0xFF, 0x28, 0x28, 0x28)),
        ("LayerFillColorDefaultBrush", Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x4C, 0x3A, 0x3A, 0x3A)),
        ("LayerOnMicaBaseAltFillColorDefaultBrush", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x73, 0x3A, 0x3A, 0x3A)),
        ("LayerOnAcrylicFillColorDefaultBrush", Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF)),
        (AurequoTokens.GlassContentSurfaceBrushKey, Color.FromArgb(0x68, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x2E, 0x16, 0x18, 0x1E)),
        ("CardBackgroundFillColorDefaultBrush", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF)),
        ("CardBackgroundFillColorSecondaryBrush", Color.FromArgb(0x80, 0xF6, 0xF6, 0xF6), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)),
        ("CardStrokeColorDefaultBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x19, 0x00, 0x00, 0x00)),
        ("DividerStrokeColorDefaultBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),
        ("ControlFillColorDefaultBrush", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("ControlFillColorSecondaryBrush", Color.FromArgb(0x80, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),
        ("ControlFillColorTertiaryBrush", Color.FromArgb(0x4D, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)),
        ("ControlFillColorInputActiveBrush", Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0xB3, 0x1E, 0x1E, 0x1E)),
        ("ControlStrokeColorDefaultBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        ("ControlStrokeColorSecondaryBrush", Color.FromArgb(0x29, 0x00, 0x00, 0x00), Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
        ("SubtleFillColorSecondaryBrush", Color.FromArgb(0x09, 0x00, 0x00, 0x00), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("SubtleFillColorTertiaryBrush", Color.FromArgb(0x06, 0x00, 0x00, 0x00), Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)),
        ("ButtonBackground", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("ButtonBackgroundPointerOver", Color.FromArgb(0x80, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),
        ("ButtonBackgroundPressed", Color.FromArgb(0x4D, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)),
        ("ButtonBorderBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        ("ComboBoxBackground", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("ComboBoxBackgroundPointerOver", Color.FromArgb(0x80, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),
        ("ComboBoxBackgroundPressed", Color.FromArgb(0x4D, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)),
        ("ComboBoxBorderBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        ("ComboBoxDropDownBackground", Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC), Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),
        ("TextControlBackground", Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("TextControlBackgroundPointerOver", Color.FromArgb(0x80, 0xF9, 0xF9, 0xF9), Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),
        ("TextControlBackgroundFocused", Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0xB3, 0x1E, 0x1E, 0x1E)),
        ("TextControlBorderBrush", Color.FromArgb(0x0F, 0x00, 0x00, 0x00), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        ("MenuFlyoutPresenterBackground", Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC), Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),
        ("FlyoutPresenterBackground", Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC), Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),
        ("ContentDialogBackground", Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC), Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),
        ("NavigationViewItemBackgroundPointerOver", Color.FromArgb(0x09, 0x00, 0x00, 0x00), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("NavigationViewItemBackgroundSelected", Color.FromArgb(0x09, 0x00, 0x00, 0x00), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("NavigationViewItemBackgroundSelectedPointerOver", Color.FromArgb(0x09, 0x00, 0x00, 0x00), Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
        ("NavigationViewItemBackgroundPressed", Color.FromArgb(0x06, 0x00, 0x00, 0x00), Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF))
    ];

    private static readonly string[] SeasonalSurfaceBrushKeys =
        SeasonalSurfaceFallbacks.Select(static x => x.Key).ToArray();

    /// <summary>
    /// Updates WinUI 3 accent color keys and <see cref="SolidColorBrush"/> instances using an isolated
    /// <see cref="ResourceDictionary"/> merged into <see cref="Application.Current"/> resources without mutating
    /// WinUI's internal <c>XamlControlsResources</c> dictionaries.
    /// </summary>
    public static AccentRamp Apply(AppSettings? settings, ElementTheme activeTheme = ElementTheme.Default)
    {
        AccentRamp ramp = ResolveRamp(settings);
        if (Application.Current?.Resources is not { } appResources)
        {
            return ramp;
        }

        CaptureBaselineColors(appResources);

        SeasonalThemeKind activeSeasonal = settings is not null
            ? SeasonalThemeResolver.Resolve(settings.SeasonalTheme)
            : SeasonalThemeKind.None;
        SeasonalVisualSpec? seasonalSpec = SeasonalThemePalette.GetSpec(activeSeasonal);

        bool useSystemWithoutSeason = settings is null
            || (settings.UseSystemAccentColor && activeSeasonal == SeasonalThemeKind.None);
        if (useSystemWithoutSeason)
        {
            if (s_customAccentDictionary is not null)
            {
                ResetDictionaryToSystemBaseline(s_customAccentDictionary, ramp, activeTheme);
                if (appResources.MergedDictionaries.Contains(s_customAccentDictionary))
                {
                    appResources.MergedDictionaries.Remove(s_customAccentDictionary);
                }
            }

            return ramp;
        }

        if (s_customAccentDictionary is null)
        {
            s_customAccentDictionary = new ResourceDictionary();
            s_customAccentDictionary.ThemeDictionaries["Light"] = new ResourceDictionary();
            s_customAccentDictionary.ThemeDictionaries["Dark"] = new ResourceDictionary();
            s_customAccentDictionary.ThemeDictionaries["Default"] = new ResourceDictionary();
            s_customAccentDictionary.ThemeDictionaries["HighContrast"] = new ResourceDictionary();
        }
        else if (!s_customAccentDictionary.ThemeDictionaries.ContainsKey("Default"))
        {
            s_customAccentDictionary.ThemeDictionaries["Default"] = new ResourceDictionary();
        }

        if (s_customAccentDictionary.ThemeDictionaries.TryGetValue("Light", out object? lightObj)
            && lightObj is ResourceDictionary lightDict)
        {
            ApplyRampColors(lightDict, ramp, isDark: false);
            ApplySeasonalSurfaces(lightDict, seasonalSpec, isDark: false);
        }

        if (s_customAccentDictionary.ThemeDictionaries.TryGetValue("Dark", out object? darkObj)
            && darkObj is ResourceDictionary darkDict)
        {
            ApplyRampColors(darkDict, ramp, isDark: true);
            ApplySeasonalSurfaces(darkDict, seasonalSpec, isDark: true);
        }

        if (s_customAccentDictionary.ThemeDictionaries.TryGetValue("Default", out object? defaultObj)
            && defaultObj is ResourceDictionary defaultDict)
        {
            bool defaultIsDark = activeTheme != ElementTheme.Light;
            ApplyRampColors(defaultDict, ramp, isDark: defaultIsDark);
            ApplySeasonalSurfaces(defaultDict, seasonalSpec, isDark: defaultIsDark);
        }

        if (!appResources.MergedDictionaries.Contains(s_customAccentDictionary))
        {
            appResources.MergedDictionaries.Add(s_customAccentDictionary);
        }

        return ramp;
    }

    private static void ResetDictionaryToSystemBaseline(
        ResourceDictionary dictRoot,
        AccentRamp ramp,
        ElementTheme activeTheme)
    {
        if (dictRoot.ThemeDictionaries.TryGetValue("Light", out object? lightObj)
            && lightObj is ResourceDictionary lightDict)
        {
            ApplyRampColors(lightDict, ramp, isDark: false);
            ApplySeasonalSurfaces(lightDict, null, isDark: false);
        }

        if (dictRoot.ThemeDictionaries.TryGetValue("Dark", out object? darkObj)
            && darkObj is ResourceDictionary darkDict)
        {
            ApplyRampColors(darkDict, ramp, isDark: true);
            ApplySeasonalSurfaces(darkDict, null, isDark: true);
        }

        if (dictRoot.ThemeDictionaries.TryGetValue("Default", out object? defaultObj)
            && defaultObj is ResourceDictionary defaultDict)
        {
            bool defaultIsDark = activeTheme != ElementTheme.Light;
            ApplyRampColors(defaultDict, ramp, isDark: defaultIsDark);
            ApplySeasonalSurfaces(defaultDict, null, isDark: defaultIsDark);
        }
    }

    private static void CaptureBaselineColors(ResourceDictionary appResources)
    {
        if (s_baselineCaptured)
        {
            return;
        }

        s_baselineCaptured = true;
        foreach (var (key, fallbackLight, fallbackDark) in SeasonalSurfaceFallbacks)
        {
            s_baselineLight[key] = TryResolveNativeBrushColor(appResources, key, isDark: false, out Color lightColor)
                ? lightColor
                : fallbackLight;
            s_baselineDark[key] = TryResolveNativeBrushColor(appResources, key, isDark: true, out Color darkColor)
                ? darkColor
                : fallbackDark;
        }
    }

    private static bool TryResolveNativeBrushColor(
        ResourceDictionary root,
        string key,
        bool isDark,
        out Color color)
    {
        if (TryFindThemeBrushColorRecursive(root, key, isDark, out color))
        {
            return true;
        }

        color = default;
        return false;
    }

    private static bool TryFindThemeBrushColorRecursive(
        ResourceDictionary dict,
        string key,
        bool isDark,
        out Color color)
    {
        if (ReferenceEquals(dict, s_customAccentDictionary))
        {
            color = default;
            return false;
        }

        for (int i = dict.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (TryFindThemeBrushColorRecursive(dict.MergedDictionaries[i], key, isDark, out color))
            {
                return true;
            }
        }

        string primaryTheme = isDark ? "Dark" : "Light";
        if (TryReadBrushColorFromThemeDict(dict, primaryTheme, key, out color))
        {
            return true;
        }

        if (isDark && TryReadBrushColorFromThemeDict(dict, "Default", key, out color))
        {
            return true;
        }

        if (dict.TryGetValue(key, out object? topObj) && topObj is SolidColorBrush topBrush)
        {
            color = topBrush.Color;
            return true;
        }

        color = default;
        return false;
    }

    private static bool TryReadBrushColorFromThemeDict(
        ResourceDictionary dict,
        string themeKey,
        string key,
        out Color color)
    {
        try
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out object? themeObj)
                && themeObj is ResourceDictionary themeDict
                && themeDict.TryGetValue(key, out object? val)
                && val is SolidColorBrush brush)
            {
                color = brush.Color;
                return true;
            }
        }
        catch
        {
        }

        color = default;
        return false;
    }

    private static Color GetBaselineColor(string key, bool isDark)
    {
        Dictionary<string, Color> map = isDark ? s_baselineDark : s_baselineLight;
        if (map.TryGetValue(key, out Color color))
        {
            return color;
        }

        return isDark ? Color.FromArgb(0xFF, 0x20, 0x20, 0x20) : Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3);
    }

    private static void ApplySeasonalSurfaces(ResourceDictionary dict, SeasonalVisualSpec? spec, bool isDark)
    {
        if (spec is null)
        {
            foreach (string key in SeasonalSurfaceBrushKeys)
            {
                // Mutate live SolidColorBrush instances first so already-mounted templates/controls repaint immediately.
                if (dict.TryGetValue(key, out object? existing) && existing is SolidColorBrush brush)
                {
                    brush.Color = GetBaselineColor(key, isDark);
                }
                dict.Remove(key);
            }
            return;
        }

        Color solidBase = isDark ? spec.SolidBaseDark : spec.SolidBaseLight;
        Color cardFill = isDark ? spec.CardFillDark : spec.CardFillLight;
        Color cardSecondaryFill = isDark ? spec.CardSecondaryFillDark : spec.CardSecondaryFillLight;
        Color layerFill = isDark ? spec.LayerFillDark : spec.LayerFillLight;
        Color cardStroke = isDark ? spec.CardStrokeDark : spec.CardStrokeLight;
        Color dividerStroke = isDark ? spec.DividerStrokeDark : spec.DividerStrokeLight;
        Color controlFill = isDark ? spec.ControlFillDark : spec.ControlFillLight;
        Color controlSecondary = isDark ? spec.ControlFillSecondaryDark : spec.ControlFillSecondaryLight;
        Color controlTertiary = isDark ? spec.ControlFillTertiaryDark : spec.ControlFillTertiaryLight;
        Color controlStroke = isDark ? spec.ControlStrokeDark : spec.ControlStrokeLight;
        Color flyoutSurface = isDark ? spec.FlyoutSurfaceDark : spec.FlyoutSurfaceLight;

        Color navHover = WithAlpha(spec.PrimaryAccent, (byte)(isDark ? 0x2C : 0x1A));
        Color navSelected = WithAlpha(spec.PrimaryAccent, (byte)(isDark ? 0x3A : 0x22));
        Color navSelectedHover = WithAlpha(spec.PrimaryAccent, (byte)(isDark ? 0x46 : 0x2B));
        Color navPressed = WithAlpha(spec.PrimaryAccent, (byte)(isDark ? 0x24 : 0x14));

        // Base layers & cards
        SetBrushColor(dict, "SolidBackgroundFillColorBaseBrush", solidBase);
        SetBrushColor(dict, "SolidBackgroundFillColorSecondaryBrush", layerFill);
        SetBrushColor(dict, "SolidBackgroundFillColorTertiaryBrush", cardFill);
        SetBrushColor(dict, "LayerFillColorDefaultBrush", layerFill);
        SetBrushColor(dict, "LayerOnMicaBaseAltFillColorDefaultBrush", layerFill);
        SetBrushColor(dict, "LayerOnAcrylicFillColorDefaultBrush", layerFill);
        SetBrushColor(dict, AurequoTokens.GlassContentSurfaceBrushKey, WithAlpha(cardFill, (byte)(isDark ? 0x48 : 0x6E)));
        SetBrushColor(dict, "CardBackgroundFillColorDefaultBrush", cardFill);
        SetBrushColor(dict, "CardBackgroundFillColorSecondaryBrush", cardSecondaryFill);
        SetBrushColor(dict, "CardStrokeColorDefaultBrush", cardStroke);
        SetBrushColor(dict, "DividerStrokeColorDefaultBrush", dividerStroke);

        // Shared Fluent controls (buttons, inputs, ComboBoxes, search bars, nav pills)
        SetBrushColor(dict, "ControlFillColorDefaultBrush", controlFill);
        SetBrushColor(dict, "ControlFillColorSecondaryBrush", controlSecondary);
        SetBrushColor(dict, "ControlFillColorTertiaryBrush", controlTertiary);
        SetBrushColor(dict, "ControlFillColorInputActiveBrush", flyoutSurface);
        SetBrushColor(dict, "ControlStrokeColorDefaultBrush", controlStroke);
        SetBrushColor(dict, "ControlStrokeColorSecondaryBrush", dividerStroke);
        SetBrushColor(dict, "SubtleFillColorSecondaryBrush", navHover);
        SetBrushColor(dict, "SubtleFillColorTertiaryBrush", navPressed);

        // Explicit WinUI control template brushes
        SetBrushColor(dict, "ButtonBackground", controlFill);
        SetBrushColor(dict, "ButtonBackgroundPointerOver", controlSecondary);
        SetBrushColor(dict, "ButtonBackgroundPressed", controlTertiary);
        SetBrushColor(dict, "ButtonBorderBrush", controlStroke);

        SetBrushColor(dict, "ComboBoxBackground", controlFill);
        SetBrushColor(dict, "ComboBoxBackgroundPointerOver", controlSecondary);
        SetBrushColor(dict, "ComboBoxBackgroundPressed", controlTertiary);
        SetBrushColor(dict, "ComboBoxBorderBrush", controlStroke);
        SetBrushColor(dict, "ComboBoxDropDownBackground", flyoutSurface);

        SetBrushColor(dict, "TextControlBackground", controlFill);
        SetBrushColor(dict, "TextControlBackgroundPointerOver", controlSecondary);
        SetBrushColor(dict, "TextControlBackgroundFocused", flyoutSurface);
        SetBrushColor(dict, "TextControlBorderBrush", controlStroke);

        SetBrushColor(dict, "MenuFlyoutPresenterBackground", flyoutSurface);
        SetBrushColor(dict, "FlyoutPresenterBackground", flyoutSurface);
        SetBrushColor(dict, "ContentDialogBackground", flyoutSurface);

        SetBrushColor(dict, "NavigationViewItemBackgroundPointerOver", navHover);
        SetBrushColor(dict, "NavigationViewItemBackgroundSelected", navSelected);
        SetBrushColor(dict, "NavigationViewItemBackgroundSelectedPointerOver", navSelectedHover);
        SetBrushColor(dict, "NavigationViewItemBackgroundPressed", navPressed);
    }

    private static void ApplyRampColors(ResourceDictionary dict, AccentRamp ramp, bool isDark)
    {
        Color fillDefault = isDark ? ramp.Light2 : ramp.Dark1;
        Color fillSecondary = WithAlpha(fillDefault, 0xE6); // 90%
        Color fillTertiary = WithAlpha(fillDefault, 0xCC);  // 80%
        Color textPrimary = isDark ? ramp.Light3 : ramp.Dark2;
        Color textSecondary = isDark ? ramp.Light3 : ramp.Dark3;
        Color textTertiary = isDark ? ramp.Light2 : ramp.Dark1;

        SetColor(dict, "SystemAccentColor", ramp.Base);
        SetColor(dict, "SystemAccentColorLight1", ramp.Light1);
        SetColor(dict, "SystemAccentColorLight2", ramp.Light2);
        SetColor(dict, "SystemAccentColorLight3", ramp.Light3);
        SetColor(dict, "SystemAccentColorDark1", ramp.Dark1);
        SetColor(dict, "SystemAccentColorDark2", ramp.Dark2);
        SetColor(dict, "SystemAccentColorDark3", ramp.Dark3);

        SetBrushColor(dict, "AccentFillColorDefaultBrush", fillDefault);
        SetBrushColor(dict, "AccentFillColorSecondaryBrush", fillSecondary);
        SetBrushColor(dict, "AccentFillColorTertiaryBrush", fillTertiary);
        SetBrushColor(dict, "AccentTextFillColorPrimaryBrush", textPrimary);
        SetBrushColor(dict, "AccentTextFillColorSecondaryBrush", textSecondary);
        SetBrushColor(dict, "AccentTextFillColorTertiaryBrush", textTertiary);
        SetBrushColor(dict, "TextOnAccentFillColorPrimaryBrush", ramp.TextOnAccentPrimary);
        SetBrushColor(dict, "TextOnAccentFillColorSecondaryBrush", ramp.TextOnAccentSecondary);

        SetBrushColor(dict, "AccentButtonBackground", fillDefault);
        SetBrushColor(dict, "AccentButtonBackgroundPointerOver", fillSecondary);
        SetBrushColor(dict, "AccentButtonBackgroundPressed", fillTertiary);
        SetBrushColor(dict, "AccentButtonForeground", ramp.TextOnAccentPrimary);
        SetBrushColor(dict, "AccentButtonForegroundPointerOver", ramp.TextOnAccentPrimary);
        SetBrushColor(dict, "AccentButtonForegroundPressed", ramp.TextOnAccentSecondary);

        SetBrushColor(dict, "ToggleSwitchFillOn", fillDefault);
        SetBrushColor(dict, "ToggleSwitchFillOnPointerOver", fillSecondary);
        SetBrushColor(dict, "ToggleSwitchFillOnPressed", fillTertiary);
        SetBrushColor(dict, "ToggleSwitchKnobFillOn", ramp.TextOnAccentPrimary);
        SetBrushColor(dict, "ToggleSwitchKnobFillOnPointerOver", ramp.TextOnAccentPrimary);
        SetBrushColor(dict, "ToggleSwitchKnobFillOnPressed", ramp.TextOnAccentPrimary);

        SetBrushColor(dict, "CheckBoxCheckBackgroundFillChecked", fillDefault);
        SetBrushColor(dict, "CheckBoxCheckBackgroundFillCheckedPointerOver", fillSecondary);
        SetBrushColor(dict, "CheckBoxCheckBackgroundFillCheckedPressed", fillTertiary);

        SetBrushColor(dict, "SystemControlHighlightAccentBrush", ramp.Base);
        SetBrushColor(dict, "SystemControlBackgroundAccentBrush", ramp.Base);
        SetBrushColor(dict, "SystemControlForegroundAccentBrush", ramp.Base);
        SetBrushColor(dict, "SystemControlHighlightListAccentLowBrush", WithAlpha(ramp.Base, 0x66));
        SetBrushColor(dict, "SystemControlHighlightListAccentMediumBrush", WithAlpha(ramp.Base, 0x99));
        SetBrushColor(dict, "SystemControlHighlightListAccentHighBrush", WithAlpha(ramp.Base, 0xB3));
        SetBrushColor(dict, "SelectorBarItemPillFill", fillDefault);
    }

    private static void SetColor(ResourceDictionary dict, string key, Color value)
    {
        try
        {
            dict[key] = value;
        }
        catch
        {
        }
    }

    private static void SetBrushColor(ResourceDictionary dict, string key, Color value)
    {
        try
        {
            if (dict.TryGetValue(key, out object? existing) && existing is SolidColorBrush brush)
            {
                brush.Color = value;
                return;
            }

            dict[key] = new SolidColorBrush(value);
        }
        catch
        {
        }
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static double RelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.03928 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(c.R)) + (0.7152 * Linearize(c.G)) + (0.0722 * Linearize(c.B));
    }

    private static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

        if (max == r)
        {
            h = (g - b) / d + (g < b ? 6.0 : 0.0);
        }
        else if (max == g)
        {
            h = (b - r) / d + 2.0;
        }
        else
        {
            h = (r - g) / d + 4.0;
        }

        h /= 6.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1.0;
            if (t > 1) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        double r, g, b;
        if (s <= 1e-6)
        {
            r = g = b = l;
        }
        else
        {
            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3.0);
            g = HueToRgb(p, q, h);
            b = HueToRgb(p, q, h - 1.0 / 3.0);
        }

        return Color.FromArgb(
            0xFF,
            (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255));
    }

    private static double Clamp(double val, double min, double max) =>
        val < min ? min : (val > max ? max : val);
}

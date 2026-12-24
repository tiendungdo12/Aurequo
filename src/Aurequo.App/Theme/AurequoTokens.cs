using System.Collections.Generic;
using System.Linq;
using Aurequo.Core.Models;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Styling;

/// <summary>Semantic color intent for a Fluent status badge.</summary>
public enum BadgeTone
{
    Neutral,
    Accent,
    Success,
    Caution,
    Critical
}

/// <summary>
/// Design tokens, backdrop preset factories, and theme helpers for Aurequo.
/// Conforms to WinUI 3 Fluent 2 standards across Light, Dark, and High Contrast.
/// </summary>
public static class AurequoTokens
{
    public const double PageMaxWidth = 1840;
    public const double WorkspaceMaxWidth = 1840;
    public const double SettingsMaxWidth = 1160;
    public const double SettingsControlWidth = 260;
    public const double ListPaneWidth = 420;
    public const double MediumListPaneWidth = 376;
    public const double PageHorizontalMargin = 24;
    public const double PageVerticalMargin = 24;
    public const double ListDetailBreakpointWidth = 1000;
    public const string BackdropNoneLabel = "None (Solid)";
    public const string BackdropMicaLabel = "Mica";
    public const string BackdropMicaAltLabel = "Mica Alt";
    public const string BackdropAcrylicBaseLabel = "Acrylic (Base)";
    public const string BackdropAcrylicThinLabel = "Acrylic (Thin)";
    public const string BackdropGlassLabel = "Glass (Clear Acrylic)";

    /// <summary>
    /// Display labels for the 6 supported backdrop presets shown in Settings.
    /// </summary>
    public static readonly string[] BackdropPresets =
    [
        BackdropNoneLabel,
        BackdropMicaLabel,
        BackdropMicaAltLabel,
        BackdropAcrylicBaseLabel,
        BackdropAcrylicThinLabel,
        BackdropGlassLabel
    ];

    /// <summary>
    /// Static cached factory delegates keyed by (BackdropPreset, KeepLitWhenInactive, ElementTheme).
    /// Reactor's <see cref="BackdropChoice.Equals(BackdropChoice?)"/> compares factory delegates
    /// by reference equality, so static caching prevents unnecessary backdrop recreation on re-renders.
    /// </summary>
    private static readonly IReadOnlyDictionary<(BackdropPreset Preset, bool KeepLit, ElementTheme Theme), Func<SystemBackdrop>> BackdropFactories =
        new Dictionary<(BackdropPreset, bool, ElementTheme), Func<SystemBackdrop>>
        {
            [(BackdropPreset.Mica, false, ElementTheme.Default)]        = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: false, themeOverride: ElementTheme.Default),
            [(BackdropPreset.Mica, true, ElementTheme.Default)]         = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: true, themeOverride: ElementTheme.Default),
            [(BackdropPreset.Mica, false, ElementTheme.Light)]          = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: false, themeOverride: ElementTheme.Light),
            [(BackdropPreset.Mica, true, ElementTheme.Light)]           = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: true, themeOverride: ElementTheme.Light),
            [(BackdropPreset.Mica, false, ElementTheme.Dark)]           = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: false, themeOverride: ElementTheme.Dark),
            [(BackdropPreset.Mica, true, ElementTheme.Dark)]            = static () => new AurequoSystemBackdrop(BackdropPreset.Mica, keepLitWhenInactive: true, themeOverride: ElementTheme.Dark),

            [(BackdropPreset.MicaAlt, false, ElementTheme.Default)]     = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: false, themeOverride: ElementTheme.Default),
            [(BackdropPreset.MicaAlt, true, ElementTheme.Default)]      = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: true, themeOverride: ElementTheme.Default),
            [(BackdropPreset.MicaAlt, false, ElementTheme.Light)]       = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: false, themeOverride: ElementTheme.Light),
            [(BackdropPreset.MicaAlt, true, ElementTheme.Light)]        = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: true, themeOverride: ElementTheme.Light),
            [(BackdropPreset.MicaAlt, false, ElementTheme.Dark)]        = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: false, themeOverride: ElementTheme.Dark),
            [(BackdropPreset.MicaAlt, true, ElementTheme.Dark)]         = static () => new AurequoSystemBackdrop(BackdropPreset.MicaAlt, keepLitWhenInactive: true, themeOverride: ElementTheme.Dark),

            [(BackdropPreset.AcrylicBase, false, ElementTheme.Default)] = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: false, themeOverride: ElementTheme.Default),
            [(BackdropPreset.AcrylicBase, true, ElementTheme.Default)]  = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: true, themeOverride: ElementTheme.Default),
            [(BackdropPreset.AcrylicBase, false, ElementTheme.Light)]   = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: false, themeOverride: ElementTheme.Light),
            [(BackdropPreset.AcrylicBase, true, ElementTheme.Light)]    = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: true, themeOverride: ElementTheme.Light),
            [(BackdropPreset.AcrylicBase, false, ElementTheme.Dark)]    = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: false, themeOverride: ElementTheme.Dark),
            [(BackdropPreset.AcrylicBase, true, ElementTheme.Dark)]     = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicBase, keepLitWhenInactive: true, themeOverride: ElementTheme.Dark),

            [(BackdropPreset.AcrylicThin, false, ElementTheme.Default)] = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: false, themeOverride: ElementTheme.Default),
            [(BackdropPreset.AcrylicThin, true, ElementTheme.Default)]  = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: true, themeOverride: ElementTheme.Default),
            [(BackdropPreset.AcrylicThin, false, ElementTheme.Light)]   = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: false, themeOverride: ElementTheme.Light),
            [(BackdropPreset.AcrylicThin, true, ElementTheme.Light)]    = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: true, themeOverride: ElementTheme.Light),
            [(BackdropPreset.AcrylicThin, false, ElementTheme.Dark)]    = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: false, themeOverride: ElementTheme.Dark),
            [(BackdropPreset.AcrylicThin, true, ElementTheme.Dark)]     = static () => new AurequoSystemBackdrop(BackdropPreset.AcrylicThin, keepLitWhenInactive: true, themeOverride: ElementTheme.Dark),

            [(BackdropPreset.Glass, false, ElementTheme.Default)]       = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: false, themeOverride: ElementTheme.Default),
            [(BackdropPreset.Glass, true, ElementTheme.Default)]        = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: true, themeOverride: ElementTheme.Default),
            [(BackdropPreset.Glass, false, ElementTheme.Light)]         = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: false, themeOverride: ElementTheme.Light),
            [(BackdropPreset.Glass, true, ElementTheme.Light)]          = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: true, themeOverride: ElementTheme.Light),
            [(BackdropPreset.Glass, false, ElementTheme.Dark)]          = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: false, themeOverride: ElementTheme.Dark),
            [(BackdropPreset.Glass, true, ElementTheme.Dark)]           = static () => new AurequoSystemBackdrop(BackdropPreset.Glass, keepLitWhenInactive: true, themeOverride: ElementTheme.Dark)
        };

    public const string GlassContentSurfaceBrushKey = "AurequoGlassContentSurfaceBrush";

    /// <summary>
    /// Registers Aurequo's semantic glass surface dictionary brushes in <see cref="Application.Current"/> resources
    /// so Light, Dark, and HighContrast themes receive crisp Clear Frosted Glass contrast without overriding WinUI 3's default theme dictionaries.
    /// </summary>
    public static void InitializeResources()
    {
        var resources = Application.Current.Resources;
        if (!resources.MergedDictionaries.OfType<Microsoft.UI.Xaml.Controls.XamlControlsResources>().Any())
        {
            resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        }

        EnsureThemeBrush(
            resources,
            GlassContentSurfaceBrushKey,
            lightColor: Windows.UI.Color.FromArgb(0x68, 0xFF, 0xFF, 0xFF),
            darkColor: Windows.UI.Color.FromArgb(0x2E, 0x16, 0x18, 0x1E),
            highContrastColor: Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00));
    }

    private static void EnsureThemeBrush(
        ResourceDictionary resources,
        string key,
        Windows.UI.Color lightColor,
        Windows.UI.Color darkColor,
        Windows.UI.Color highContrastColor)
    {
        UpdateThemeDictBrush(resources, "Light", key, lightColor);
        UpdateThemeDictBrush(resources, "Dark", key, darkColor);
        UpdateThemeDictBrush(resources, "HighContrast", key, highContrastColor);
    }

    private static void UpdateThemeDictBrush(
        ResourceDictionary resources,
        string themeKey,
        string brushKey,
        Windows.UI.Color color)
    {
        if (!resources.ThemeDictionaries.TryGetValue(themeKey, out object? existingObj)
            || existingObj is not ResourceDictionary dict)
        {
            dict = new ResourceDictionary();
            resources.ThemeDictionaries[themeKey] = dict;
        }

        if (dict.TryGetValue(brushKey, out object? val) && val is SolidColorBrush existingBrush)
        {
            existingBrush.Color = color;
        }
        else
        {
            dict[brushKey] = new SolidColorBrush(color);
        }
    }

    /// <summary>
    /// Compatibility alias forwarding to <see cref="InitializeResources"/>.
    /// </summary>
    public static void InitializeProviderResources() => InitializeResources();

    /// <summary>
    /// Brush for text, icons, and glyphs drawn directly on top of Theme.Accent filled surfaces.
    /// In WinUI 3, this maps to TextOnAccentFillColorPrimaryBrush (ensuring readable white/high-contrast text).
    /// </summary>
    public static ThemeRef TextOnAccent => Theme.Ref("TextOnAccentFillColorPrimaryBrush");

    /// <summary>
    /// Brush for subtle card borders.
    /// </summary>
    public static ThemeRef SurfaceStroke => Theme.SurfaceStroke;

    /// <summary>
    /// Brush for secondary/caption text.
    /// </summary>
    public static ThemeRef SecondaryText => Theme.SecondaryText;

    /// <summary>
    /// Brush for subtle dividers.
    /// </summary>
    public static ThemeRef DividerStroke => Theme.DividerStroke;

    /// <summary>
    /// Brush for card background surface.
    /// </summary>
    public static ThemeRef CardBackground => Theme.CardBackground;

    /// <summary>
    /// Brush for layer fill surface.
    /// </summary>
    public static ThemeRef LayerFill => Theme.LayerFill;

    /// <summary>
    /// Brush for subtle button hover/rest fills.
    /// </summary>
    public static ThemeRef SubtleFill => Theme.SubtleFill;

    /// <summary>
    /// Brush for secondary control backgrounds (badges, pill tracks, subtle inputs).
    /// </summary>
    public static ThemeRef ControlFillSecondary => Theme.ControlFillSecondary;

    /// <summary>Creates a theme-aware Fluent badge using its semantic tone.</summary>
    public static Element FluentBadge(string text, BadgeTone tone)
    {
        (ThemeRef foreground, ThemeRef background) = tone switch
        {
            BadgeTone.Accent => (Theme.AccentText, Theme.ControlFillSecondary),
            BadgeTone.Success => (Theme.SystemSuccess, Theme.SystemSuccessBackground),
            BadgeTone.Caution => (Theme.SystemCaution, Theme.SystemCautionBackground),
            BadgeTone.Critical => (Theme.SystemCritical, Theme.SystemCriticalBackground),
            _ => (Theme.SecondaryText, Theme.ControlFillSecondary)
        };

        return Border(Caption(text).SemiBold().Foreground(foreground).VAlign(VerticalAlignment.Center))
            .Padding(8, 2)
            .CornerRadius(4)
            .Background(background)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .VAlign(VerticalAlignment.Center);
    }

    public static Element FluentBadge(string text) => FluentBadge(text, BadgeTone.Neutral);

    /// <summary>Compatibility overload forwarding legacy badge flags to <see cref="BadgeTone"/>.</summary>
    public static Element FluentBadge(string text, bool isAccent = false, bool isSuccess = false, bool isCaution = false) =>
        FluentBadge(text, isSuccess
            ? BadgeTone.Success
            : isCaution
                ? BadgeTone.Caution
                : isAccent
                    ? BadgeTone.Accent
                    : BadgeTone.Neutral);

    /// <summary>
    /// Converts <see cref="AppSettings.Theme"/> ("System", "Light", "Dark") to WinUI <see cref="ElementTheme"/>.
    /// </summary>
    public static ElementTheme ToElementTheme(this AppSettings? settings) =>
        settings?.Theme?.ToLowerInvariant() switch
        {
            "light" => ElementTheme.Light,
            "dark"  => ElementTheme.Dark,
            _       => ElementTheme.Default
        };

    /// <summary>
    /// Returns the canonical Settings display label for a <see cref="BackdropPreset"/>.
    /// </summary>
    public static string GetBackdropLabel(BackdropPreset preset) => preset switch
    {
        BackdropPreset.None        => BackdropNoneLabel,
        BackdropPreset.MicaAlt     => BackdropMicaAltLabel,
        BackdropPreset.AcrylicBase => BackdropAcrylicBaseLabel,
        BackdropPreset.AcrylicThin => BackdropAcrylicThinLabel,
        BackdropPreset.Glass       => BackdropGlassLabel,
        _                          => BackdropMicaLabel
    };

    /// <summary>
    /// Parses a backdrop setting label into a <see cref="BackdropPreset"/>.
    /// Maintains backward compatibility with legacy setting strings.
    /// </summary>
    public static BackdropPreset ParseBackdropPreset(string? label, BackdropPreset fallback = BackdropPreset.Mica)
    {
        var key = label?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(key))
        {
            return fallback;
        }

        return key switch
        {
            "none" or "none (solid)" or "none(solid)" or "solid" => BackdropPreset.None,
            "mica" => BackdropPreset.Mica,
            "mica alt" or "micaalt" or "mica-alt" => BackdropPreset.MicaAlt,
            "acrylic (base)" or "acrylic(base)" or "acrylic" or "desktopacrylic" or "desktop-acrylic" or "acrylic-base" or "acrylicbase" => BackdropPreset.AcrylicBase,
            "acrylic (thin)" or "acrylic(thin)" or "acrylicthin" or "acrylic-thin" => BackdropPreset.AcrylicThin,
            "glass (clear acrylic)" or "glass(clear acrylic)" or "glass" or "clear acrylic" or "clear-acrylic" or "clearacrylic" => BackdropPreset.Glass,
            _ => fallback
        };
    }

    /// <summary>
    /// Returns the cached static <see cref="SystemBackdrop"/> factory for <paramref name="preset"/>, <paramref name="keepLit"/>, and <paramref name="theme"/>,
    /// or <see langword="null"/> when <paramref name="preset"/> is <see cref="BackdropPreset.None"/>.
    /// </summary>
    public static Func<SystemBackdrop>? GetBackdropFactory(
        BackdropPreset preset,
        bool keepLit,
        ElementTheme theme = ElementTheme.Default)
    {
        if (preset == BackdropPreset.None)
        {
            return null;
        }

        ElementTheme normalizedTheme = theme is ElementTheme.Light or ElementTheme.Dark ? theme : ElementTheme.Default;
        return BackdropFactories.TryGetValue((preset, keepLit, normalizedTheme), out var factory)
            ? factory
            : BackdropFactories[(BackdropPreset.Mica, keepLit, normalizedTheme)];
    }

    /// <summary>
    /// Builds a Reactor <see cref="BackdropChoice"/> using either <see cref="BackdropKind.None"/>
    /// or a static cached <see cref="AurequoSystemBackdrop"/> factory delegate.
    /// </summary>
    public static BackdropChoice ToBackdropChoice(
        BackdropPreset preset,
        bool keepLit,
        ElementTheme theme = ElementTheme.Default) =>
        GetBackdropFactory(preset, keepLit, theme) is { } factory
            ? BackdropChoice.Of(factory)
            : BackdropChoice.Of(BackdropKind.None);

    /// <summary>
    /// Builds a Reactor <see cref="BackdropChoice"/> from a backdrop label, <paramref name="keepLit"/> state, and optional <paramref name="theme"/>.
    /// </summary>
    public static BackdropChoice ToBackdropChoice(
        string? backdropLabel,
        bool keepLit,
        BackdropPreset fallback = BackdropPreset.Mica,
        ElementTheme theme = ElementTheme.Default) =>
        ToBackdropChoice(ParseBackdropPreset(backdropLabel, fallback), keepLit, theme);

    /// <summary>
    /// Applies the backdrop to a Reactor root element via the official <c>.Backdrop(...)</c> pipeline
    /// using either <see cref="BackdropKind.None"/> or a static cached factory delegate.
    /// </summary>
    public static T ApplyBackdrop<T>(
        this T element,
        BackdropPreset preset,
        bool keepLit,
        ElementTheme theme = ElementTheme.Default) where T : Element =>
        GetBackdropFactory(preset, keepLit, theme) is { } factory
            ? element.Backdrop(factory)
            : element.Backdrop(BackdropKind.None);

    /// <summary>
    /// Applies the backdrop to a Reactor root element from a backdrop label, <paramref name="keepLit"/> state, and optional <paramref name="theme"/>.
    /// </summary>
    public static T ApplyBackdrop<T>(
        this T element,
        string? backdropLabel,
        bool keepLit,
        BackdropPreset fallback = BackdropPreset.Mica,
        ElementTheme theme = ElementTheme.Default) where T : Element =>
        element.ApplyBackdrop(ParseBackdropPreset(backdropLabel, fallback), keepLit, theme);

    /// <summary>
    /// Returns the single live-reactive Fluent 2 content surface brush for the inner content <c>Border</c>,
    /// while TitleBar and NavigationView pane remain seamlessly transparent over the window backdrop.
    /// </summary>
    public static ThemeRef ContentSurfaceBrush(BackdropPreset preset) => preset switch
    {
        BackdropPreset.MicaAlt => Theme.Ref("LayerOnMicaBaseAltFillColorDefaultBrush"),
        BackdropPreset.Glass => Theme.Ref(GlassContentSurfaceBrushKey),
        BackdropPreset.AcrylicBase or BackdropPreset.AcrylicThin => Theme.Ref("LayerOnAcrylicFillColorDefaultBrush"),
        _ => Theme.Ref("LayerFillColorDefaultBrush")
    };

    /// <summary>
    /// Returns the single live-reactive Fluent 2 content surface brush for the inner content <c>Border</c>.
    /// </summary>
    public static ThemeRef ContentSurfaceBrush(string? backdropLabel, BackdropPreset fallback = BackdropPreset.Mica) =>
        ContentSurfaceBrush(ParseBackdropPreset(backdropLabel, fallback));

    /// <summary>
    /// Returns <c>SolidBackgroundFillColorBaseBrush</c> only when <paramref name="preset"/> is <see cref="BackdropPreset.None"/>;
    /// otherwise <see langword="null"/> so the root container stays transparent over the system backdrop.
    /// </summary>
    public static ThemeRef? RootSolidBackground(BackdropPreset preset) =>
        preset == BackdropPreset.None
            ? Theme.Ref("SolidBackgroundFillColorBaseBrush")
            : null;

    /// <summary>
    /// Returns <c>SolidBackgroundFillColorBaseBrush</c> only when <paramref name="backdropLabel"/> resolves to <see cref="BackdropPreset.None"/>;
    /// otherwise <see langword="null"/>.
    /// </summary>
    public static ThemeRef? RootSolidBackground(string? backdropLabel, BackdropPreset fallback = BackdropPreset.Mica) =>
        RootSolidBackground(ParseBackdropPreset(backdropLabel, fallback));

    // --- Settings convenience overloads (updated to use KeepBackdropLitWhenInactive once AppSettings lands) ---

    /// <summary>
    /// Maps a backdrop label to a legacy Reactor <see cref="BackdropKind"/>.
    /// </summary>
    public static BackdropKind ParseBackdropKind(string? value, BackdropKind fallback = BackdropKind.Mica) =>
        ParseBackdropPreset(value, fallback switch
        {
            BackdropKind.None           => BackdropPreset.None,
            BackdropKind.MicaAlt        => BackdropPreset.MicaAlt,
            BackdropKind.DesktopAcrylic => BackdropPreset.AcrylicBase,
            BackdropKind.AcrylicThin    => BackdropPreset.AcrylicThin,
            _                           => BackdropPreset.Mica
        }) switch
        {
            BackdropPreset.None        => BackdropKind.None,
            BackdropPreset.MicaAlt     => BackdropKind.MicaAlt,
            BackdropPreset.AcrylicBase => BackdropKind.DesktopAcrylic,
            BackdropPreset.AcrylicThin => BackdropKind.AcrylicThin,
            BackdropPreset.Glass       => BackdropKind.AcrylicThin,
            _                          => BackdropKind.Mica
        };

    /// <summary>Main window backdrop kind helper.</summary>
    public static BackdropKind ToBackdropKind(this AppSettings? settings) =>
        ParseBackdropKind(settings?.Backdrop, BackdropKind.Mica);

    /// <summary>Tray widget backdrop kind helper.</summary>
    public static BackdropKind ToWidgetBackdropKind(this AppSettings? settings) =>
        ParseBackdropKind(settings?.WidgetBackdrop, BackdropKind.DesktopAcrylic);

    /// <summary>Main window backdrop choice for first-frame <see cref="WindowSpec.Backdrop"/>.</summary>
    public static BackdropChoice ToBackdropChoice(this AppSettings? settings) =>
        ToBackdropChoice(
            settings?.Backdrop,
            keepLit: settings?.KeepBackdropLitWhenInactive ?? true,
            fallback: BackdropPreset.Mica,
            theme: settings.ToElementTheme());

    /// <summary>Tray widget backdrop choice for first-frame <see cref="WindowSpec.Backdrop"/>.</summary>
    public static BackdropChoice ToWidgetBackdropChoice(this AppSettings? settings) =>
        ToBackdropChoice(
            settings?.WidgetBackdrop,
            keepLit: settings?.KeepBackdropLitWhenInactive ?? true,
            fallback: BackdropPreset.AcrylicBase,
            theme: settings.ToElementTheme());

    /// <summary>Compatibility alias forwarding to <see cref="ContentSurfaceBrush(string?, BackdropPreset)"/>.</summary>
    public static ThemeRef ChromeLayerBrush(this AppSettings? settings) =>
        ContentSurfaceBrush(settings?.Backdrop, BackdropPreset.Mica);

    /// <summary>Applies the main window material to a Reactor root element.</summary>
    public static T ApplyBackdrop<T>(this T el, AppSettings? settings) where T : Element =>
        el.ApplyBackdrop(
            settings?.Backdrop,
            keepLit: settings?.KeepBackdropLitWhenInactive ?? true,
            fallback: BackdropPreset.Mica,
            theme: settings.ToElementTheme());

    /// <summary>Applies the tray widget material to a Reactor root element.</summary>
    public static T ApplyWidgetBackdrop<T>(this T el, AppSettings? settings) where T : Element =>
        el.ApplyBackdrop(
            settings?.WidgetBackdrop,
            keepLit: settings?.KeepBackdropLitWhenInactive ?? true,
            fallback: BackdropPreset.AcrylicBase,
            theme: settings.ToElementTheme());
}

using Aurequo.Core.Models;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Aurequo.App.Styling;

/// <summary>
/// Supported window and tray widget backdrop presets for Aurequo.
/// </summary>
public enum BackdropPreset
{
    /// <summary>No system backdrop material; uses a solid Fluent surface fill.</summary>
    None = 0,

    /// <summary>Windows 11 Mica Base material.</summary>
    Mica = 1,

    /// <summary>Windows 11 Mica Alt material with deeper contrast for tabbed/shell chrome.</summary>
    MicaAlt = 2,

    /// <summary>Desktop Acrylic Base material.</summary>
    AcrylicBase = 3,

    /// <summary>True Desktop Acrylic Thin material (<see cref="DesktopAcrylicKind.Thin"/>).</summary>
    AcrylicThin = 4,

    /// <summary>Clear glass Desktop Acrylic Thin with low tint and luminosity opacities.</summary>
    Glass = 5
}

/// <summary>
/// Pure-WinUI <see cref="SystemBackdrop"/> implementation plugged into Microsoft.UI.Reactor's
/// official <c>BackdropChoice.Of(Func&lt;SystemBackdrop&gt;)</c> and <c>.Backdrop(Func&lt;SystemBackdrop&gt;)</c> pipeline.
/// Provides real <see cref="DesktopAcrylicKind.Thin"/>, tuned clear-glass acrylic,
/// Light/Dark fallback colors, and optional <see cref="KeepLitWhenInactive"/> behavior.
/// </summary>
public sealed partial class AurequoSystemBackdrop : SystemBackdrop
{
    private static readonly Color AcrylicBaseTintDark = Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C);
    private static readonly Color AcrylicBaseFallbackDark = Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C);
    private const float AcrylicBaseTintOpacityDark = 0.15f;
    private const float AcrylicBaseLuminosityOpacityDark = 0.96f;

    private static readonly Color AcrylicBaseTintLight = Color.FromArgb(0xFF, 0xFC, 0xFC, 0xFC);
    private static readonly Color AcrylicBaseFallbackLight = Color.FromArgb(0xFF, 0xEE, 0xEE, 0xEE);
    private const float AcrylicBaseTintOpacityLight = 0.0f;
    private const float AcrylicBaseLuminosityOpacityLight = 0.85f;

    private static readonly Color AcrylicThinTintDark = Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C);
    private static readonly Color AcrylicThinFallbackDark = Color.FromArgb(0xFF, 0x2C, 0x2C, 0x2C);
    private const float AcrylicThinTintOpacityDark = 0.15f;
    private const float AcrylicThinLuminosityOpacityDark = 0.78f;

    private static readonly Color AcrylicThinTintLight = Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3);
    private static readonly Color AcrylicThinFallbackLight = Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3);
    private const float AcrylicThinTintOpacityLight = 0.0f;
    private const float AcrylicThinLuminosityOpacityLight = 0.72f;

    private static readonly Color GlassTintDark = Color.FromArgb(0xFF, 0x12, 0x14, 0x1A);
    private static readonly Color GlassFallbackDark = Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F);
    private const float GlassTintOpacityDark = 0.22f;
    private const float GlassLuminosityOpacityDark = 0.30f;

    private static readonly Color GlassTintLight = Color.FromArgb(0xFF, 0xF8, 0xFA, 0xFC);
    private static readonly Color GlassFallbackLight = Color.FromArgb(0xFF, 0xF5, 0xF5, 0xF5);
    private const float GlassTintOpacityLight = 0.28f;
    private const float GlassLuminosityOpacityLight = 0.54f;

    private static readonly Color SolidBridgeDark = Color.FromArgb(0xFF, 0x20, 0x20, 0x20);
    private static readonly Color SolidBridgeLight = Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3);

    private MicaController? _micaController;
    private DesktopAcrylicController? _acrylicController;
    private SystemBackdropConfiguration? _configuration;
    private ICompositionSupportsSystemBackdrop? _target;
    private XamlRoot? _xamlRoot;
    private SystemBackdropTheme? _appliedTheme;
    private bool? _appliedInputActive;
    private bool? _appliedHighContrast;
    private Color? _appliedHighContrastColor;
    private BackdropPreset? _appliedPreset;
    private bool? _appliedIsDark;
    private SeasonalThemeKind? _appliedSeasonal;

    internal int ConfigurationApplyCount { get; private set; }

    /// <summary>
    /// Creates a new <see cref="AurequoSystemBackdrop"/> for the given preset, inactive-lit mode, optional theme override, and optional seasonal theme tint.
    /// </summary>
    public AurequoSystemBackdrop(
        BackdropPreset preset,
        bool keepLitWhenInactive = true,
        ElementTheme themeOverride = ElementTheme.Default,
        SeasonalThemeKind seasonalTheme = SeasonalThemeKind.None)
    {
        Preset = preset;
        KeepLitWhenInactive = keepLitWhenInactive;
        ThemeOverride = themeOverride;
        SeasonalTheme = seasonalTheme;
    }

    /// <summary>The active backdrop material preset.</summary>
    public BackdropPreset Preset { get; private set; }

    /// <summary>
    /// When <see langword="true"/>, keeps the backdrop active and lit even when the hosting window loses focus.
    /// </summary>
    public bool KeepLitWhenInactive { get; private set; }

    /// <summary>
    /// Optional explicit <see cref="ElementTheme"/> override so Dark/Light app settings override the OS theme.
    /// </summary>
    public ElementTheme ThemeOverride { get; private set; }

    /// <summary>Active seasonal theme tinting the backdrop material.</summary>
    public SeasonalThemeKind SeasonalTheme { get; private set; }

    /// <summary>
    /// Updates the material in place on the already-connected window. Changes inside the same material
    /// family (Mica ↔ MicaAlt, Acrylic ↔ Thin ↔ Glass) and theme / inactive-lit / seasonal changes reuse the live
    /// controller, so the window never drops back to its solid fallback (no flicker). Switching between
    /// families or clearing a tinted Mica controller back to system defaults recreates cleanly.
    /// </summary>
    public void Update(
        BackdropPreset preset,
        bool keepLitWhenInactive,
        ElementTheme themeOverride,
        SeasonalThemeKind seasonalTheme = SeasonalThemeKind.None)
    {
        if (preset == Preset
            && keepLitWhenInactive == KeepLitWhenInactive
            && themeOverride == ThemeOverride
            && seasonalTheme == SeasonalTheme)
        {
            return;
        }

        var previousFamily = GetFamily(Preset);
        SeasonalThemeKind previousSeasonal = SeasonalTheme;
        Preset = preset;
        KeepLitWhenInactive = keepLitWhenInactive;
        ThemeOverride = themeOverride;
        SeasonalTheme = seasonalTheme;

        if (_target is null || _xamlRoot is null)
        {
            return;
        }

        bool micaNeedsResetToSystem = _micaController is not null
            && previousSeasonal != SeasonalThemeKind.None
            && seasonalTheme == SeasonalThemeKind.None;

        bool hasController = _micaController is not null || _acrylicController is not null;
        if (!micaNeedsResetToSystem && hasController && previousFamily == GetFamily(preset) && TryUpdateInPlace())
        {
            return;
        }

        RebuildControllers();
    }

    internal static int GetFamily(BackdropPreset preset) => preset switch
    {
        BackdropPreset.Mica or BackdropPreset.MicaAlt => 1,
        BackdropPreset.AcrylicBase or BackdropPreset.AcrylicThin or BackdropPreset.Glass => 2,
        _ => 0
    };

    internal static bool IsFamilyChange(BackdropPreset previous, BackdropPreset next) =>
        GetFamily(previous) != GetFamily(next);

    internal static Color GetSolidBridgeColor(bool isDark, SeasonalThemeKind seasonalTheme = SeasonalThemeKind.None)
    {
        if (seasonalTheme != SeasonalThemeKind.None
            && SeasonalThemePalette.GetSpec(seasonalTheme) is { } spec)
        {
            return isDark ? spec.SolidBaseDark : spec.SolidBaseLight;
        }

        return isDark ? SolidBridgeDark : SolidBridgeLight;
    }

    protected override void OnTargetConnected(
        ICompositionSupportsSystemBackdrop connectedTarget,
        XamlRoot xamlRoot)
    {
        if (connectedTarget is null || xamlRoot is null)
        {
            return;
        }

        // Note: SystemBackdrop (unlike MicaBackdrop / DesktopAcrylicBackdrop) does not create
        // any internal controller; calling base.OnTargetConnected only initializes default
        // SystemBackdropConfiguration tracking so theme/activation updates fire reliably.
        try
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
            return;
        }

        DisposeControllers(_target);
        _target = connectedTarget;
        _xamlRoot = xamlRoot;
        RebuildControllers();
    }

    private void RebuildControllers()
    {
        var target = _target;
        var xamlRoot = _xamlRoot;

        if (target is null || xamlRoot is null || Preset == BackdropPreset.None)
        {
            DisposeControllers(target);
            _configuration = null;
            return;
        }

        SystemBackdropConfiguration defaultConfig;
        try
        {
            defaultConfig = GetDefaultSystemBackdropConfiguration(target, xamlRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
            return;
        }

        var configuration = CreateEffectiveConfiguration(defaultConfig);
        bool isDark = ResolveIsDarkTheme(configuration.Theme, xamlRoot);

        switch (Preset)
        {
            case BackdropPreset.Mica or BackdropPreset.MicaAlt when MicaController.IsSupported():
                var mica = new MicaController
                {
                    Kind = Preset == BackdropPreset.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base
                };
                ApplyMicaThemeProperties(mica, SeasonalTheme, isDark);
                mica.SetSystemBackdropConfiguration(configuration);
                SwapControllersCleanly(target, newMica: mica, newAcrylic: null, configuration, isDark);
                return;

            case BackdropPreset.AcrylicBase or BackdropPreset.AcrylicThin or BackdropPreset.Glass
                when DesktopAcrylicController.IsSupported():
                var acrylic = new DesktopAcrylicController
                {
                    Kind = Preset == BackdropPreset.AcrylicBase
                        ? DesktopAcrylicKind.Base
                        : DesktopAcrylicKind.Thin
                };
                ApplyAcrylicThemeProperties(acrylic, Preset, isDark, SeasonalTheme);
                acrylic.SetSystemBackdropConfiguration(configuration);
                SwapControllersCleanly(target, newMica: null, newAcrylic: acrylic, configuration, isDark);
                return;

            default:
                DisposeControllers(target);
                _configuration = null;
                return;
        }
    }

    private void SwapControllersCleanly(
        ICompositionSupportsSystemBackdrop target,
        MicaController? newMica,
        DesktopAcrylicController? newAcrylic,
        SystemBackdropConfiguration configuration,
        bool isDark)
    {
        var oldMica = _micaController;
        var oldAcrylic = _acrylicController;

        DisposeSpecificControllers(target, oldMica, oldAcrylic);

        if (newMica is not null)
        {
            newMica.AddSystemBackdropTarget(target);
        }
        else if (newAcrylic is not null)
        {
            newAcrylic.AddSystemBackdropTarget(target);
        }

        _micaController = newMica;
        _acrylicController = newAcrylic;
        _configuration = configuration;
        RecordAppliedState(configuration, isDark);
        ConfigurationApplyCount++;
    }

    private bool TryUpdateInPlace()
    {
        try
        {
            if (_micaController is not null)
            {
                var kind = Preset == BackdropPreset.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base;
                if (_micaController.Kind != kind)
                {
                    _micaController.Kind = kind;
                }
            }

            if (_acrylicController is not null)
            {
                var kind = Preset == BackdropPreset.AcrylicBase ? DesktopAcrylicKind.Base : DesktopAcrylicKind.Thin;
                if (_acrylicController.Kind != kind)
                {
                    _acrylicController.Kind = kind;
                }
            }

            RefreshConfiguration(_target!, _xamlRoot!);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        try
        {
            if (disconnectedTarget is not null)
            {
                base.OnTargetDisconnected(disconnectedTarget);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
        }
        finally
        {
            DisposeControllers(disconnectedTarget);
            _configuration = null;
            if (ReferenceEquals(_target, disconnectedTarget))
            {
                _target = null;
                _xamlRoot = null;
            }
        }
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(
        ICompositionSupportsSystemBackdrop target,
        XamlRoot xamlRoot)
    {
        if (target is null || xamlRoot is null || (_micaController is null && _acrylicController is null))
        {
            return;
        }

        try
        {
            base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
            RefreshConfiguration(target, xamlRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
        }
    }

    private void RefreshConfiguration(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        var defaultConfig = GetDefaultSystemBackdropConfiguration(target, xamlRoot);
        SystemBackdropTheme effectiveTheme = ResolveEffectiveBackdropTheme(defaultConfig);
        bool effectiveInputActive = KeepLitWhenInactive || defaultConfig.IsInputActive;
        bool isHighContrast = defaultConfig.IsHighContrast;
        Color? hcColor = defaultConfig.HighContrastBackgroundColor;
        bool isDark = ResolveIsDarkTheme(effectiveTheme, xamlRoot);

        // Idempotent guard: popup open/close, hover, focus changes, and no-op theme selection
        // all trigger OnDefaultSystemBackdropConfigurationChanged even when nothing visually changed.
        if (_configuration is not null
            && _appliedTheme == effectiveTheme
            && _appliedInputActive == effectiveInputActive
            && _appliedHighContrast == isHighContrast
            && _appliedHighContrastColor == hcColor
            && _appliedPreset == Preset
            && _appliedIsDark == isDark
            && _appliedSeasonal == SeasonalTheme)
        {
            return;
        }

        bool needsFreshConfig = _configuration is null
            || _appliedTheme != effectiveTheme
            || _appliedHighContrast != isHighContrast
            || _appliedHighContrastColor != hcColor;

        if (needsFreshConfig)
        {
            // Allocate a fresh SystemBackdropConfiguration instance when theme/HC actually changes
            // so Windows App SDK controllers reliably re-evaluate Light <-> Dark transitions.
            _configuration = CreateEffectiveConfiguration(defaultConfig);
        }
        else
        {
            _configuration!.IsInputActive = effectiveInputActive;
        }

        if (_micaController is not null)
        {
            ApplyMicaThemeProperties(_micaController, SeasonalTheme, isDark);
            _micaController.SetSystemBackdropConfiguration(_configuration);
        }

        if (_acrylicController is not null)
        {
            ApplyAcrylicThemeProperties(_acrylicController, Preset, isDark, SeasonalTheme);
            _acrylicController.SetSystemBackdropConfiguration(_configuration);
        }

        RecordAppliedState(_configuration, isDark);
        ConfigurationApplyCount++;
    }

    private void RecordAppliedState(SystemBackdropConfiguration configuration, bool isDark)
    {
        _appliedTheme = configuration.Theme;
        _appliedInputActive = configuration.IsInputActive;
        _appliedHighContrast = configuration.IsHighContrast;
        _appliedHighContrastColor = configuration.HighContrastBackgroundColor;
        _appliedPreset = Preset;
        _appliedIsDark = isDark;
        _appliedSeasonal = SeasonalTheme;
    }

    private SystemBackdropTheme ResolveEffectiveBackdropTheme(SystemBackdropConfiguration defaultConfig) =>
        ThemeOverride switch
        {
            ElementTheme.Dark => SystemBackdropTheme.Dark,
            ElementTheme.Light => SystemBackdropTheme.Light,
            _ => defaultConfig.Theme
        };
    private SystemBackdropConfiguration CreateEffectiveConfiguration(SystemBackdropConfiguration defaultConfig) =>
        ApplyEffectiveConfiguration(new SystemBackdropConfiguration(), defaultConfig);

    private SystemBackdropConfiguration ApplyEffectiveConfiguration(
        SystemBackdropConfiguration? targetConfig,
        SystemBackdropConfiguration defaultConfig)
    {
        var config = targetConfig ?? new SystemBackdropConfiguration();
        config.IsHighContrast = defaultConfig.IsHighContrast;
        config.HighContrastBackgroundColor = defaultConfig.HighContrastBackgroundColor;
        config.Theme = ThemeOverride switch
        {
            ElementTheme.Dark => SystemBackdropTheme.Dark,
            ElementTheme.Light => SystemBackdropTheme.Light,
            _ => defaultConfig.Theme
        };
        config.IsInputActive = KeepLitWhenInactive || defaultConfig.IsInputActive;
        return config;
    }

    private bool ResolveIsDarkTheme(SystemBackdropTheme backdropTheme, XamlRoot? xamlRoot) =>
        ThemeOverride switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => backdropTheme switch
            {
                SystemBackdropTheme.Dark => true,
                SystemBackdropTheme.Light => false,
                _ => xamlRoot?.Content is FrameworkElement fe && fe.ActualTheme != ElementTheme.Default
                    ? fe.ActualTheme == ElementTheme.Dark
                    : Application.Current?.RequestedTheme == ApplicationTheme.Dark
            }
        };

    private static void ApplyMicaThemeProperties(MicaController controller, SeasonalThemeKind seasonalTheme, bool isDark)
    {
        if (seasonalTheme == SeasonalThemeKind.None
            || SeasonalThemePalette.GetSpec(seasonalTheme) is not { } spec)
        {
            return;
        }

        controller.TintColor = isDark ? spec.BackdropTintDark : spec.BackdropTintLight;
        controller.FallbackColor = isDark ? spec.BackdropFallbackDark : spec.BackdropFallbackLight;
        controller.TintOpacity = isDark ? 0.84f : 0.64f;
        controller.LuminosityOpacity = isDark ? 0.94f : 0.96f;
    }

    private static void ApplyAcrylicThemeProperties(
        DesktopAcrylicController controller,
        BackdropPreset preset,
        bool isDark,
        SeasonalThemeKind seasonalTheme)
    {
        SeasonalVisualSpec? spec = seasonalTheme != SeasonalThemeKind.None
            ? SeasonalThemePalette.GetSpec(seasonalTheme)
            : null;

        switch (preset)
        {
            case BackdropPreset.AcrylicBase:
                controller.TintColor = spec is not null
                    ? (isDark ? spec.BackdropTintDark : spec.BackdropTintLight)
                    : (isDark ? AcrylicBaseTintDark : AcrylicBaseTintLight);
                controller.TintOpacity = spec is not null
                    ? (isDark ? 0.34f : 0.24f)
                    : (isDark ? AcrylicBaseTintOpacityDark : AcrylicBaseTintOpacityLight);
                controller.LuminosityOpacity = isDark ? AcrylicBaseLuminosityOpacityDark : AcrylicBaseLuminosityOpacityLight;
                controller.FallbackColor = spec is not null
                    ? (isDark ? spec.BackdropFallbackDark : spec.BackdropFallbackLight)
                    : (isDark ? AcrylicBaseFallbackDark : AcrylicBaseFallbackLight);
                break;

            case BackdropPreset.AcrylicThin:
                controller.TintColor = spec is not null
                    ? (isDark ? spec.BackdropTintDark : spec.BackdropTintLight)
                    : (isDark ? AcrylicThinTintDark : AcrylicThinTintLight);
                controller.TintOpacity = spec is not null
                    ? (isDark ? 0.30f : 0.22f)
                    : (isDark ? AcrylicThinTintOpacityDark : AcrylicThinTintOpacityLight);
                controller.LuminosityOpacity = isDark ? AcrylicThinLuminosityOpacityDark : AcrylicThinLuminosityOpacityLight;
                controller.FallbackColor = spec is not null
                    ? (isDark ? spec.BackdropFallbackDark : spec.BackdropFallbackLight)
                    : (isDark ? AcrylicThinFallbackDark : AcrylicThinFallbackLight);
                break;

            case BackdropPreset.Glass:
                controller.TintColor = spec is not null
                    ? (isDark ? spec.BackdropTintDark : spec.BackdropTintLight)
                    : (isDark ? GlassTintDark : GlassTintLight);
                controller.TintOpacity = spec is not null
                    ? (isDark ? 0.28f : 0.24f)
                    : (isDark ? GlassTintOpacityDark : GlassTintOpacityLight);
                controller.LuminosityOpacity = isDark ? GlassLuminosityOpacityDark : GlassLuminosityOpacityLight;
                controller.FallbackColor = spec is not null
                    ? (isDark ? spec.BackdropFallbackDark : spec.BackdropFallbackLight)
                    : (isDark ? GlassFallbackDark : GlassFallbackLight);
                break;
        }
    }

    private void DisposeControllers(ICompositionSupportsSystemBackdrop? target)
    {
        DisposeSpecificControllers(target, _micaController, _acrylicController);
        _micaController = null;
        _acrylicController = null;
        _appliedTheme = null;
        _appliedInputActive = null;
        _appliedHighContrast = null;
        _appliedHighContrastColor = null;
        _appliedPreset = null;
        _appliedIsDark = null;
        _appliedSeasonal = null;
    }

    private static void DisposeSpecificControllers(
        ICompositionSupportsSystemBackdrop? target,
        MicaController? micaController,
        DesktopAcrylicController? acrylicController)
    {
        if (micaController is not null)
        {
            if (target is not null)
            {
                try { micaController.RemoveSystemBackdropTarget(target); } catch { }
            }
            micaController.Dispose();
        }

        if (acrylicController is not null)
        {
            if (target is not null)
            {
                try { acrylicController.RemoveSystemBackdropTarget(target); } catch { }
            }
            acrylicController.Dispose();
        }
    }
}

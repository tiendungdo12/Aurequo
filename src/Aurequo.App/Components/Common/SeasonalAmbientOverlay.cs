using System.Numerics;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using static Microsoft.UI.Reactor.Factories;
using XamlCanvas = Microsoft.UI.Xaml.Controls.Canvas;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Renders Osaurus-inspired, full-window atmospheric seasonal lighting and 3-depth camera bokeh
/// (100% pure WinUI vectors + GPU Composition, zero flat clip-art, zero hit-testing interference):
/// 1) <see cref="RenderFullWindowAurora"/>: seamless multi-cloud atmospheric glow across the entire window.
/// 2) <see cref="RenderTopEditorialScene"/>: wide-window TitleBar sky art (silk Mai/Đào branch or soft-exposure fireworks + shooting star).
/// 3) <see cref="RenderSidebarFiligree"/>: safe-zone lower Sidebar filigree (hairline rotating Đông Sơn bronze drum or soft firework bloom).
/// 4) <see cref="RenderFullWindowBokehVeil"/>: full-window 3-depth soft radial bokeh orbs &amp; organic teardrop petals/stardust.
/// </summary>
public static class SeasonalAmbientOverlay
{
    private const double TopOverlayHeight = 56;
    private const int FullWindowParticleCount = 22;
    private const int WidgetParticleCount = 10;

    /// <summary>
    /// Renders a crisp holiday-specific micro-icon for the frosted TitleBar seasonal pill badge.
    /// </summary>
    public static Element RenderBadgeIcon(SeasonalThemeKind kind, bool isDark) =>
        Border(Empty())
            .Size(12, 12)
            .VAlign(VerticalAlignment.Center)
            .IsHitTestVisible(false)
            .WithKey($"seasonal-badge-icon:{kind}:{isDark}")
            .OnMount(el =>
            {
                var host = (Border)el;
                host.Child = kind == SeasonalThemeKind.LunarNewYear
                    ? BuildSilkBlossom(12, isMai: isDark, isDark, withHalo: false)
                    : BuildMiniStarburstIcon(12, isDark);
            });

    /// <summary>
    /// Layer 1 (behind shellMain): Full-window multi-cloud atmospheric aurora wash
    /// cascading smoothly across TitleBar, Sidebar, and translucent ContentSurface.
    /// </summary>
    public static Element RenderFullWindowAurora(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!enableEffects || !TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        _ = animationsEnabled;

        // Keep full-window aurora clouds as static GPU radial washes (no per-frame full-viewport opacity animation)
        // so DWM avoids unnecessary full-window dirty-rect recomposition while scrolling.
        return Grid([GridSize.Star()], [GridSize.Star()],
                Border(Empty())
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 0))
                    .Grid(0, 0),
                Border(Empty())
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 1))
                    .Grid(0, 0),
                Border(Empty())
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 2))
                    .Grid(0, 0),
                Border(Empty())
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 3))
                    .Grid(0, 0))
            .WithKey($"seasonal-aurora:{kind}:{isDark}")
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(static el =>
            {
                try
                {
                    var v = ElementCompositionPreview.GetElementVisual(el);
                    v.Clip = v.Compositor.CreateInsetClip();
                }
                catch
                {
                }
            })
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalAurora");
    }

    /// <summary>
    /// Layer 4 (TitleBar sky zone): Subtle editorial artwork visible only when the window is wide enough
    /// (<paramref name="showEditorialArt"/> = width &gt;= 900) so compact windows stay completely uncluttered.
    /// </summary>
    public static Element RenderTopEditorialScene(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled,
        bool showEditorialArt)
    {
        if (!enableEffects || !TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = animationsEnabled;

        return Border(showEditorialArt ? BuildTopSkyArtwork(spec!, isDark, runAnimations) : Empty())
            .WithKey($"seasonal-top:{kind}:{isDark}:{runAnimations}:{showEditorialArt}")
            .Height(TopOverlayHeight)
            .VAlign(VerticalAlignment.Top)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalOverlay");
    }

    /// <summary>
    /// Layer 3 (lower Sidebar safe zone): Renders hairline rotating Đông Sơn gold filigree (Tết)
    /// or soft-exposure firework bloom (New Year) strictly in the unobstructed space above Settings
    /// when the sidebar is expanded and window height &gt;= 540.
    /// </summary>
    public static Element RenderSidebarFiligree(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled,
        bool isPaneOpen,
        bool isTallWindow)
    {
        if (!enableEffects || !TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = animationsEnabled;
        bool showFiligree = isPaneOpen && isTallWindow;
        double paneWidth = isPaneOpen ? 220 : 48;

        return Border(
                showFiligree
                    ? Border(Empty())
                        .Size(172, 172)
                        .Margin(6, 0, 0, 48)
                        .HAlign(HorizontalAlignment.Left)
                        .VAlign(VerticalAlignment.Bottom)
                        .OnMount(el => ((Border)el).Child = BuildSidebarFiligreeCanvas(spec!, isDark, runAnimations))
                    : Empty())
            .WithKey($"seasonal-sidebar:{kind}:{isDark}:{runAnimations}:{isPaneOpen}:{isTallWindow}")
            .Width(paneWidth)
            .Margin(0, 48, 0, 0)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(el => ApplySidebarSoftWash((Border)el, spec!, isDark))
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalSidebarOverlay");
    }

    /// <summary>
    /// Layer 5 (full-window foreground veil): 3-depth camera out-of-focus bokeh orbs, organic soft teardrop petals (Tết),
    /// and rising champagne stardust (New Year) floating seamlessly across the entire window at any size.
    /// Click-through 100% via <c>IsHitTestVisible(false)</c>.
    /// </summary>
    public static Element RenderFullWindowBokehVeil(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec) || !enableEffects)
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = animationsEnabled;

        return Border(Empty())
            .WithKey($"seasonal-bokeh-veil:{kind}:{isDark}:{runAnimations}")
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(el =>
            {
                var host = (Border)el;
                host.Child = BuildBokehSurface(spec!, isDark, FullWindowParticleCount, animate: runAnimations, initialWidthHint: 1120, initialHeightHint: 760);
            })
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalBokehVeil");
    }

    /// <summary>
    /// Renders matching atmospheric aurora + soft bokeh inside the System Tray Quick Switcher widget.
    /// </summary>
    public static Element RenderWidgetBackground(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!enableEffects || !TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = animationsEnabled;

        return Border(
                Grid([GridSize.Star()], [GridSize.Star()],
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 0))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyAuroraCloud((Border)el, spec!, isDark, cloudIndex: 1))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el =>
                        {
                            var host = (Border)el;
                            host.Child = enableEffects
                                ? BuildBokehSurface(spec!, isDark, WidgetParticleCount, animate: runAnimations, initialWidthHint: 400, initialHeightHint: 520)
                                : null;
                        })
                        .Grid(0, 0)))
            .WithKey($"tray-seasonal-bg:{kind}:{isDark}:{runAnimations}")
            .CornerRadius(8)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Tray_SeasonalBackgroundOverlay");
    }

    /// <summary>
    /// Creates a crisp micro-charm canvas overlaid at the top-right corner of the main Aurequo logo
    /// (golden 5-petal Hoa Mai for Tết; 4-point champagne sparkle star for New Year 2027).
    /// </summary>
    public static XamlCanvas BuildMainLogoCharmCanvas(SeasonalThemeKind kind, bool isDark, double charmSize)
    {
        var canvas = new XamlCanvas { Width = charmSize, Height = charmSize, IsHitTestVisible = false };
        if (kind == SeasonalThemeKind.LunarNewYear)
        {
            XamlCanvas mai = BuildSilkBlossom(charmSize, isMai: true, isDark, withHalo: true);
            canvas.Children.Add(mai);
        }
        else if (kind == SeasonalThemeKind.NewYear)
        {
            var halo = new Ellipse
            {
                Width = charmSize * 1.35,
                Height = charmSize * 1.35,
                Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0x88 : (byte)0x55, 0xFB, 0xBF, 0x24))
            };
            XamlCanvas.SetLeft(halo, -charmSize * 0.175);
            XamlCanvas.SetTop(halo, -charmSize * 0.175);
            canvas.Children.Add(halo);
            canvas.Children.Add(BuildMiniStarburstIcon(charmSize, isDark));
        }

        return canvas;
    }

    private static Element BuildTopSkyArtwork(SeasonalVisualSpec spec, bool isDark, bool animate) =>
        Border(Empty())
            .Height(TopOverlayHeight)
            .VAlign(VerticalAlignment.Top)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false)
            .OnMount(el =>
            {
                var host = (Border)el;
                var canvas = new XamlCanvas
                {
                    Height = TopOverlayHeight,
                    IsHitTestVisible = false
                };
                try
                {
                    var v = ElementCompositionPreview.GetElementVisual(canvas);
                    v.Clip = v.Compositor.CreateInsetClip();
                }
                catch
                {
                }

                if (spec.Kind == SeasonalThemeKind.NewYear)
                {
                    // Luminous gliding shooting star + 2 photographic soft-exposure firework blooms in TitleBar sky
                    XamlCanvas star = BuildLuminousShootingStar(isDark, scale: 0.90);
                    AutomationProperties.SetAutomationId(star, "Seasonal_NewYear_ShootingStar");
                    XamlCanvas.SetLeft(star, 200);
                    XamlCanvas.SetTop(star, 13);
                    canvas.Children.Add(star);

                    var fireworksGroup = new XamlCanvas { Width = 280, Height = TopOverlayHeight, IsHitTestVisible = false };
                    AutomationProperties.SetAutomationId(fireworksGroup, "Seasonal_NewYear_Fireworks");
                    AddSoftExposureFirework(fireworksGroup, x: 74, y: 18, radius: 26, isGold: true, isDark, animate, index: 0);
                    AddSoftExposureFirework(fireworksGroup, x: 186, y: 20, radius: 22, isGold: false, isDark, animate, index: 1);
                    XamlCanvas.SetLeft(fireworksGroup, 360);
                    XamlCanvas.SetTop(fireworksGroup, 0);
                    canvas.Children.Add(fireworksGroup);

                    canvas.SizeChanged += (_, args) =>
                    {
                        double w = args.NewSize.Width;
                        if (w <= 1) return;
                        XamlCanvas.SetLeft(star, Math.Clamp(w * 0.25, 190, 380));
                        XamlCanvas.SetLeft(fireworksGroup, Math.Clamp(w * 0.44, 340, Math.Max(360, w - 420)));
                    };

                    if (animate)
                    {
                        StartShootingStarGlide(star, travelDistance: 130f, durationSeconds: 8.5);
                    }
                }
                else
                {
                    // Vietnamese Tết: Translucent silk Mai & Đào branch draping softly across top sky
                    XamlCanvas silkBranch = BuildSilkBlossomBranch(isDark);
                    AutomationProperties.SetAutomationId(silkBranch, "Seasonal_Tet_SilkBranch");
                    XamlCanvas.SetLeft(silkBranch, 300);
                    XamlCanvas.SetTop(silkBranch, 0);
                    canvas.Children.Add(silkBranch);

                    canvas.SizeChanged += (_, args) =>
                    {
                        double w = args.NewSize.Width;
                        if (w <= 1) return;
                        XamlCanvas.SetLeft(silkBranch, Math.Clamp(w * 0.42, 260, Math.Max(280, w - 420)));
                    };

                    if (animate)
                    {
                        StartSoftBreathing(silkBranch, minOpacity: 0.80f, maxOpacity: 1.0f, durationSeconds: 6.5);
                    }
                }

                host.Child = canvas;
            });

    private static XamlCanvas BuildSidebarFiligreeCanvas(SeasonalVisualSpec spec, bool isDark, bool animate)
    {
        var canvas = new XamlCanvas { Width = 172, Height = 172, IsHitTestVisible = false };
        if (spec.Kind == SeasonalThemeKind.LunarNewYear)
        {
            XamlCanvas drum = BuildHairlineDongSonDrum(164, isDark);
            AutomationProperties.SetAutomationId(drum, "Seasonal_Tet_DongSonDrum");
            XamlCanvas.SetLeft(drum, 0);
            XamlCanvas.SetTop(drum, 4);
            canvas.Children.Add(drum);

            if (animate)
            {
                StartSlowSpin(drum, durationSeconds: 48.0);
            }
        }
        else
        {
            var bloomHost = new XamlCanvas { Width = 152, Height = 152, IsHitTestVisible = false };
            AutomationProperties.SetAutomationId(bloomHost, "Seasonal_NewYear_SidebarBloom");
            AddSoftExposureFirework(bloomHost, x: 76, y: 76, radius: 54, isGold: true, isDark, animate, index: 2);
            XamlCanvas.SetLeft(bloomHost, 6);
            XamlCanvas.SetTop(bloomHost, 10);
            canvas.Children.Add(bloomHost);
        }

        return canvas;
    }

    private static XamlCanvas BuildSilkBlossomBranch(bool isDark)
    {
        const double w = 272;
        const double h = 52;
        var canvas = new XamlCanvas { Width = w, Height = h, IsHitTestVisible = false };

        var twigColor = isDark
            ? Color.FromArgb(0x78, 0xD9, 0x77, 0x06)
            : Color.FromArgb(0x66, 0x92, 0x40, 0x0E);
        var twigBrush = new SolidColorBrush(twigColor);

        // Graceful tapered curved branch segments
        canvas.Children.Add(new Line { X1 = w - 6, Y1 = 2, X2 = w - 82, Y2 = 17, Stroke = twigBrush, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        canvas.Children.Add(new Line { X1 = w - 82, Y1 = 17, X2 = w - 164, Y2 = 15, Stroke = twigBrush, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        canvas.Children.Add(new Line { X1 = w - 164, Y1 = 15, X2 = w - 236, Y2 = 28, Stroke = twigBrush, StrokeThickness = 1.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        canvas.Children.Add(new Line { X1 = w - 96, Y1 = 17, X2 = w - 134, Y2 = 33, Stroke = twigBrush, StrokeThickness = 1.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });

        // Translucent silk-style blossoms (no cartoon outlines)
        XamlCanvas mai1 = BuildSilkBlossom(28, isMai: true, isDark, withHalo: true);
        XamlCanvas.SetLeft(mai1, w - 82);
        XamlCanvas.SetTop(mai1, 2);
        canvas.Children.Add(mai1);

        XamlCanvas dao1 = BuildSilkBlossom(24, isMai: false, isDark, withHalo: true);
        XamlCanvas.SetLeft(dao1, w - 144);
        XamlCanvas.SetTop(dao1, 6);
        canvas.Children.Add(dao1);

        XamlCanvas mai2 = BuildSilkBlossom(20, isMai: true, isDark, withHalo: true);
        XamlCanvas.SetLeft(mai2, w - 204);
        XamlCanvas.SetTop(mai2, 12);
        canvas.Children.Add(mai2);

        XamlCanvas dao2 = BuildSilkBlossom(19, isMai: false, isDark, withHalo: true);
        XamlCanvas.SetLeft(dao2, w - 42);
        XamlCanvas.SetTop(dao2, 5);
        canvas.Children.Add(dao2);

        // Delicate buds
        var bud1 = new Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = new SolidColorBrush(Color.FromArgb(0xB8, 0xFD, 0xA4, 0xAF))
        };
        XamlCanvas.SetLeft(bud1, w - 236);
        XamlCanvas.SetTop(bud1, 23);
        canvas.Children.Add(bud1);

        var bud2 = new Ellipse
        {
            Width = 4.5,
            Height = 4.5,
            Fill = new SolidColorBrush(Color.FromArgb(0xB8, 0xFD, 0xE0, 0x47))
        };
        XamlCanvas.SetLeft(bud2, w - 138);
        XamlCanvas.SetTop(bud2, 30);
        canvas.Children.Add(bud2);

        return canvas;
    }

    private static XamlCanvas BuildSilkBlossom(double size, bool isMai, bool isDark, bool withHalo)
    {
        var canvas = new XamlCanvas { Width = size, Height = size, IsHitTestVisible = false };
        double cx = size / 2.0;
        double cy = size / 2.0;

        if (withHalo)
        {
            Color haloColor = isMai
                ? Color.FromArgb(isDark ? (byte)0x68 : (byte)0x42, 0xFB, 0xBF, 0x24)
                : Color.FromArgb(isDark ? (byte)0x62 : (byte)0x3E, 0xFB, 0x71, 0x85);
            double haloD = size * 1.45;
            var halo = new Ellipse { Width = haloD, Height = haloD, Fill = CreateSoftRadialBrush(haloColor) };
            XamlCanvas.SetLeft(halo, cx - haloD / 2.0);
            XamlCanvas.SetTop(halo, cy - haloD / 2.0);
            canvas.Children.Add(halo);
        }

        Color petalColor = isMai
            ? (isDark ? Color.FromArgb(0xCC, 0xFD, 0xE0, 0x47) : Color.FromArgb(0xC8, 0xEA, 0xB3, 0x08))
            : (isDark ? Color.FromArgb(0xCC, 0xFD, 0xA4, 0xAF) : Color.FromArgb(0xC0, 0xF4, 0x3F, 0x5E));
        Color coreColor = isMai
            ? Color.FromArgb(0xE8, 0xEA, 0x58, 0x0C)
            : Color.FromArgb(0xEC, 0xFE, 0xF0, 0x8A);

        var petalBrush = new SolidColorBrush(petalColor);
        double petalW = size * 0.30;
        double petalH = size * 0.44;
        double orbit = size * 0.25;

        for (int i = 0; i < 5; i++)
        {
            double rad = (i * 72 - 90) * Math.PI / 180.0;
            double px = cx + Math.Cos(rad) * orbit - petalW / 2.0;
            double py = cy + Math.Sin(rad) * orbit - petalH / 2.0;
            var petal = new Ellipse
            {
                Width = petalW,
                Height = petalH,
                Fill = petalBrush,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform { Angle = i * 72 }
            };
            XamlCanvas.SetLeft(petal, px);
            XamlCanvas.SetTop(petal, py);
            canvas.Children.Add(petal);
        }

        double coreD = Math.Max(2.4, size * 0.22);
        var core = new Ellipse { Width = coreD, Height = coreD, Fill = new SolidColorBrush(coreColor) };
        XamlCanvas.SetLeft(core, cx - coreD / 2.0);
        XamlCanvas.SetTop(core, cy - coreD / 2.0);
        canvas.Children.Add(core);

        return canvas;
    }

    private static XamlCanvas BuildHairlineDongSonDrum(double size, bool isDark)
    {
        var canvas = new XamlCanvas
        {
            Width = size,
            Height = size,
            Opacity = isDark ? 0.28 : 0.22,
            IsHitTestVisible = false
        };

        Color gold = isDark
            ? Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24)
            : Color.FromArgb(0xFF, 0xB4, 0x53, 0x09);
        var strokeBrush = new SolidColorBrush(gold);
        var fillBrush = new SolidColorBrush(Color.FromArgb(0xA6, gold.R, gold.G, gold.B));

        double cx = size / 2.0;
        double cy = size / 2.0;

        // Soft warm ambient glow behind the filigree sun
        var glow = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0x48 : (byte)0x30, gold.R, gold.G, gold.B))
        };
        canvas.Children.Add(glow);

        // Ultra-fine concentric Đông Sơn rings with fading outer opacity
        (double Ratio, double Thickness, double Opacity, bool Dashed)[] rings =
        [
            (0.90, 0.8, 0.36, false),
            (0.78, 0.75, 0.48, true),
            (0.62, 0.9, 0.68, false),
            (0.48, 0.7, 0.62, true),
            (0.22, 0.9, 0.82, false)
        ];
        foreach (var (ratio, thickness, op, dashed) in rings)
        {
            double d = size * ratio;
            var ring = new Ellipse
            {
                Width = d,
                Height = d,
                Stroke = strokeBrush,
                StrokeThickness = thickness,
                Opacity = op,
                IsHitTestVisible = false
            };
            if (dashed)
            {
                ring.StrokeDashArray = new DoubleCollection { 3, 4 };
            }
            XamlCanvas.SetLeft(ring, cx - d / 2.0);
            XamlCanvas.SetTop(ring, cy - d / 2.0);
            canvas.Children.Add(ring);
        }

        // Authentic 12-ray Đông Sơn Sun Star
        const int rays = 12;
        double innerR = size * 0.12;
        double outerR = size * 0.42;
        double halfBaseAngle = Math.PI / 30.0;
        for (int i = 0; i < rays; i++)
        {
            double angle = i * (2 * Math.PI / rays);
            double tipX = cx + Math.Cos(angle) * outerR;
            double tipY = cy + Math.Sin(angle) * outerR;
            double leftX = cx + Math.Cos(angle - halfBaseAngle) * innerR;
            double leftY = cy + Math.Sin(angle - halfBaseAngle) * innerR;
            double rightX = cx + Math.Cos(angle + halfBaseAngle) * innerR;
            double rightY = cy + Math.Sin(angle + halfBaseAngle) * innerR;

            canvas.Children.Add(CreateTriangle(tipX, tipY, leftX, leftY, rightX, rightY, fillBrush));
        }

        double centerD = size * 0.13;
        var core = new Ellipse { Width = centerD, Height = centerD, Fill = fillBrush };
        XamlCanvas.SetLeft(core, cx - centerD / 2.0);
        XamlCanvas.SetTop(core, cy - centerD / 2.0);
        canvas.Children.Add(core);

        return canvas;
    }

    private static XamlCanvas AddSoftExposureFirework(
        XamlCanvas host,
        double x,
        double y,
        double radius,
        bool isGold,
        bool isDark,
        bool animate,
        int index)
    {
        double size = radius * 2.4;
        var burst = new XamlCanvas { Width = size, Height = size, IsHitTestVisible = false };
        double cx = size / 2.0;
        double cy = size / 2.0;

        Color primary = isGold
            ? (isDark ? Color.FromArgb(0xFF, 0xFD, 0xE0, 0x47) : Color.FromArgb(0xFF, 0xD9, 0x77, 0x06))
            : (isDark ? Color.FromArgb(0xFF, 0x7D, 0xD3, 0xFC) : Color.FromArgb(0xFF, 0x25, 0x63, 0xEB));
        Color tipColor = isDark ? Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF) : primary;

        // Soft radial bloom halo behind firework rays
        var halo = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0x5C : (byte)0x38, primary.R, primary.G, primary.B))
        };
        burst.Children.Add(halo);

        // Tapered photographic long-exposure light rays (transparent at center -> luminous at outer tips)
        const int rayCount = 14;
        for (int i = 0; i < rayCount; i++)
        {
            double angle = i * (2 * Math.PI / rayCount);
            double inner = radius * 0.16;
            double outer = radius * (i % 2 == 0 ? 0.96 : 0.74);
            double x1 = cx + Math.Cos(angle) * inner;
            double y1 = cy + Math.Sin(angle) * inner;
            double x2 = cx + Math.Cos(angle) * outer;
            double y2 = cy + Math.Sin(angle) * outer;

            var rayBrush = new LinearGradientBrush
            {
                StartPoint = new Point(x1 < x2 ? 0 : 1, y1 < y2 ? 0 : 1),
                EndPoint = new Point(x1 < x2 ? 1 : 0, y1 < y2 ? 1 : 0)
            };
            rayBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, primary.R, primary.G, primary.B), Offset = 0.0 });
            rayBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(isDark ? (byte)0xA8 : (byte)0x78, primary.R, primary.G, primary.B), Offset = 0.68 });
            rayBrush.GradientStops.Add(new GradientStop { Color = tipColor, Offset = 1.0 });

            burst.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = rayBrush,
                StrokeThickness = Math.Max(1.1, radius * 0.045),
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        double coreD = Math.Max(5, radius * 0.28);
        var core = new Ellipse
        {
            Width = coreD,
            Height = coreD,
            Fill = CreateSoftRadialBrush(tipColor)
        };
        XamlCanvas.SetLeft(core, cx - coreD / 2.0);
        XamlCanvas.SetTop(core, cy - coreD / 2.0);
        burst.Children.Add(core);

        XamlCanvas.SetLeft(burst, x - cx);
        XamlCanvas.SetTop(burst, y - cy);
        host.Children.Add(burst);

        if (animate)
        {
            StartSoftFireworkPulse(burst, index);
        }

        return burst;
    }

    private static XamlCanvas BuildLuminousShootingStar(bool isDark, double scale)
    {
        double w = 128 * scale;
        double h = 26 * scale;
        var canvas = new XamlCanvas { Width = w, Height = h, IsHitTestVisible = false };

        Color gold = isDark ? Color.FromArgb(0xD8, 0xFD, 0xE0, 0x47) : Color.FromArgb(0xB8, 0xD9, 0x77, 0x06);
        var trailBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        trailBrush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, gold.R, gold.G, gold.B), Offset = 0.0 });
        trailBrush.GradientStops.Add(new GradientStop { Color = gold, Offset = 1.0 });

        canvas.Children.Add(new Line
        {
            X1 = 4 * scale,
            Y1 = 19 * scale,
            X2 = 104 * scale,
            Y2 = 7 * scale,
            Stroke = trailBrush,
            StrokeThickness = Math.Max(1.2, 1.6 * scale),
            StrokeEndLineCap = PenLineCap.Round
        });

        double headD = 10 * scale;
        var head = new Ellipse
        {
            Width = headD,
            Height = headD,
            Fill = CreateSoftRadialBrush(isDark ? Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF) : gold)
        };
        XamlCanvas.SetLeft(head, 100 * scale);
        XamlCanvas.SetTop(head, 2 * scale);
        canvas.Children.Add(head);

        return canvas;
    }

    private static XamlCanvas BuildMiniStarburstIcon(double size, bool isDark)
    {
        var canvas = new XamlCanvas { Width = size, Height = size, IsHitTestVisible = false };
        Color primary = isDark ? Color.FromArgb(0xFF, 0xFD, 0xE0, 0x47) : Color.FromArgb(0xFF, 0xD9, 0x77, 0x06);
        Color accent = isDark ? Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8) : Color.FromArgb(0xFF, 0x25, 0x63, 0xEB);
        double c = size / 2.0;

        var star = new Polygon
        {
            Fill = new SolidColorBrush(primary),
            Points = new PointCollection
            {
                new Point(c, 0.5),
                new Point(c + size * 0.14, c - size * 0.14),
                new Point(size - 0.5, c),
                new Point(c + size * 0.14, c + size * 0.14),
                new Point(c, size - 0.5),
                new Point(c - size * 0.14, c + size * 0.14),
                new Point(0.5, c),
                new Point(c - size * 0.14, c - size * 0.14)
            }
        };
        canvas.Children.Add(star);

        var dot = new Ellipse { Width = Math.Max(2.2, size * 0.22), Height = Math.Max(2.2, size * 0.22), Fill = new SolidColorBrush(accent) };
        XamlCanvas.SetLeft(dot, size - dot.Width - 0.5);
        XamlCanvas.SetTop(dot, 0.5);
        canvas.Children.Add(dot);

        return canvas;
    }

    private static XamlCanvas BuildBokehSurface(
        SeasonalVisualSpec spec,
        bool isDark,
        int particleCount,
        bool animate,
        double initialWidthHint,
        double initialHeightHint)
    {
        var canvas = new XamlCanvas { IsHitTestVisible = false };
        try
        {
            var v = ElementCompositionPreview.GetElementVisual(canvas);
            v.Clip = v.Compositor.CreateInsetClip();
        }
        catch
        {
        }

        Color[] palette = isDark ? spec.ParticleColorsDark : spec.ParticleColorsLight;
        var specs = new List<(FrameworkElement Shape, double XFrac, double YFrac, int DepthTier, int Index)>(particleCount);

        // Deterministic golden-ratio scatter for even full-window distribution without clumping
        const double phi = 0.61803398875;
        for (int i = 0; i < particleCount; i++)
        {
            Color color = palette[i % palette.Length];
            int depthTier = i % 3; // 0 = far pinprick, 1 = mid soft bokeh / petal, 2 = foreground large out-of-focus bokeh
            FrameworkElement shape = CreateBokehParticle(spec.Kind, color, depthTier, i, isDark);

            double xFrac = ((i * phi) + 0.08) % 0.94 + 0.03;
            double yFrac = (((i * 0.37) + 0.11) % 0.88) + 0.04;
            XamlCanvas.SetLeft(shape, xFrac * initialWidthHint);
            XamlCanvas.SetTop(shape, yFrac * initialHeightHint);
            canvas.Children.Add(shape);
            specs.Add((shape, xFrac, yFrac, depthTier, i));
        }

        void StartAnimations()
        {
            if (!animate) return;
            foreach (var (shape, _, _, tier, idx) in specs)
            {
                StartBokehDrift(shape, spec.Kind, tier, idx);
            }
        }

        void StopAnimations()
        {
            foreach (var (shape, _, _, _, _) in specs)
            {
                try
                {
                    var visual = ElementCompositionPreview.GetElementVisual(shape);
                    visual.StopAnimation("Offset");
                    visual.StopAnimation("Opacity");
                    visual.StopAnimation("RotationAngleInDegrees");
                }
                catch
                {
                }
            }
        }

        canvas.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            double height = args.NewSize.Height;
            if (width <= 1 || height <= 1) return;
            foreach (var (shape, xFrac, yFrac, _, _) in specs)
            {
                XamlCanvas.SetLeft(shape, xFrac * width);
                XamlCanvas.SetTop(shape, yFrac * height);
            }
        };

        canvas.Loaded += (_, _) => StartAnimations();
        canvas.Unloaded += (_, _) => StopAnimations();

        return canvas;
    }

    private static FrameworkElement CreateBokehParticle(
        SeasonalThemeKind kind,
        Color color,
        int depthTier,
        int index,
        bool isDark)
    {
        if (depthTier == 2)
        {
            // Large out-of-focus foreground lens bokeh (soft radial falloff -> 0% edge, like Osaurus)
            double d = 22 + (index % 3) * 6;
            return new Ellipse
            {
                Width = d,
                Height = d,
                Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0x42 : (byte)0x30, color.R, color.G, color.B)),
                IsHitTestVisible = false
            };
        }

        if (depthTier == 1)
        {
            if (kind == SeasonalThemeKind.LunarNewYear && index % 2 == 1)
            {
                // Soft organic teardrop Mai/Đào petal (translucent oval, zero hard corners)
                return new Ellipse
                {
                    Width = 5.5 + (index % 2) * 1.5,
                    Height = 9.5 + (index % 2) * 2.0,
                    Fill = new SolidColorBrush(Color.FromArgb(isDark ? (byte)0x84 : (byte)0x78, color.R, color.G, color.B)),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform { Angle = (index * 37) % 180 },
                    IsHitTestVisible = false
                };
            }

            // Mid-depth glowing soft bokeh orb
            double d = 10 + (index % 3) * 2.5;
            return new Ellipse
            {
                Width = d,
                Height = d,
                Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0x72 : (byte)0x54, color.R, color.G, color.B)),
                IsHitTestVisible = false
            };
        }

        // Far crisp luminous pinprick stardust
        double smallD = 4.2 + (index % 2) * 1.4;
        return new Ellipse
        {
            Width = smallD,
            Height = smallD,
            Fill = CreateSoftRadialBrush(Color.FromArgb(isDark ? (byte)0xB8 : (byte)0x84, color.R, color.G, color.B)),
            IsHitTestVisible = false
        };
    }

    private static RadialGradientBrush CreateSoftRadialBrush(Color centerColor)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        brush.GradientStops.Add(new GradientStop { Color = centerColor, Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(centerColor.A * 0.42), centerColor.R, centerColor.G, centerColor.B), Offset = 0.48 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, centerColor.R, centerColor.G, centerColor.B), Offset = 1.0 });
        return brush;
    }

    private static void ApplyAuroraCloud(Border border, SeasonalVisualSpec spec, bool isDark, int cloudIndex)
    {
        (Point center, double rx, double ry, Color color) = (spec.Kind, cloudIndex) switch
        {
            (SeasonalThemeKind.LunarNewYear, 0) => (
                new Point(0.20, 0.0), 0.64, 0.54,
                isDark ? Color.FromArgb(0x66, 0xC8, 0x10, 0x2E) : Color.FromArgb(0x36, 0xFB, 0x71, 0x85)),
            (SeasonalThemeKind.LunarNewYear, 1) => (
                new Point(0.76, 0.04), 0.60, 0.52,
                isDark ? Color.FromArgb(0x54, 0xF5, 0x9E, 0x0B) : Color.FromArgb(0x3A, 0xFB, 0xBF, 0x24)),
            (SeasonalThemeKind.LunarNewYear, 2) => (
                new Point(0.12, 0.94), 0.46, 0.44,
                isDark ? Color.FromArgb(0x2C, 0xF5, 0x9E, 0x0B) : Color.FromArgb(0x18, 0xF5, 0x9E, 0x0B)),
            (SeasonalThemeKind.LunarNewYear, _) => (
                new Point(0.88, 0.94), 0.46, 0.42,
                isDark ? Color.FromArgb(0x26, 0xDC, 0x26, 0x26) : Color.FromArgb(0x16, 0xFB, 0x71, 0x85)),
            (_, 0) => (
                new Point(0.22, 0.0), 0.66, 0.54,
                isDark ? Color.FromArgb(0x5E, 0x38, 0xBD, 0xF8) : Color.FromArgb(0x34, 0x38, 0xBD, 0xF8)),
            (_, 1) => (
                new Point(0.76, 0.04), 0.60, 0.52,
                isDark ? Color.FromArgb(0x4C, 0xFB, 0xBF, 0x24) : Color.FromArgb(0x34, 0xFA, 0xCC, 0x15)),
            (_, 2) => (
                new Point(0.12, 0.94), 0.46, 0.44,
                isDark ? Color.FromArgb(0x28, 0x25, 0x63, 0xEB) : Color.FromArgb(0x16, 0x38, 0xBD, 0xF8)),
            _ => (
                new Point(0.88, 0.94), 0.46, 0.42,
                isDark ? Color.FromArgb(0x28, 0x8B, 0x5C, 0xF6) : Color.FromArgb(0x16, 0xA7, 0x8B, 0xFA))
        };

        var radial = new RadialGradientBrush
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = rx,
            RadiusY = ry,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        radial.GradientStops.Add(new GradientStop { Color = color, Offset = 0.0 });
        radial.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(color.A * 0.36), color.R, color.G, color.B), Offset = 0.48 });
        radial.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, color.R, color.G, color.B), Offset = 1.0 });

        border.Background = radial;
    }

    private static void ApplySidebarSoftWash(Border border, SeasonalVisualSpec spec, bool isDark)
    {
        Color bottomColor = isDark ? spec.SidebarGlowBottomDark : spec.SidebarGlowBottomLight;
        var radial = new RadialGradientBrush
        {
            Center = new Point(0.32, 0.92),
            GradientOrigin = new Point(0.28, 0.94),
            RadiusX = 0.85,
            RadiusY = 0.48,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        radial.GradientStops.Add(new GradientStop { Color = bottomColor, Offset = 0.0 });
        radial.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(bottomColor.A / 2), bottomColor.R, bottomColor.G, bottomColor.B), Offset = 0.52 });
        radial.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, bottomColor.R, bottomColor.G, bottomColor.B), Offset = 1.0 });
        border.Background = radial;
    }

    private static Polygon CreateTriangle(
        double x1, double y1,
        double x2, double y2,
        double x3, double y3,
        Brush fill) =>
        new()
        {
            Points = new PointCollection
            {
                new Point(x1, y1),
                new Point(x2, y2),
                new Point(x3, y3)
            },
            Fill = fill,
            IsHitTestVisible = false
        };

    private static bool TryResolveActiveSpec(SeasonalThemeKind kind, bool highContrast, out SeasonalVisualSpec? spec)
    {
        if (kind == SeasonalThemeKind.None || highContrast)
        {
            spec = null;
            return false;
        }

        spec = SeasonalThemePalette.GetSpec(kind);
        return spec is not null;
    }

    private static void StartSoftBreathing(FrameworkElement element, float minOpacity, float maxOpacity, double durationSeconds)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
                anim.InsertKeyFrame(0.0f, maxOpacity);
                anim.InsertKeyFrame(0.5f, minOpacity);
                anim.InsertKeyFrame(1.0f, maxOpacity);
                anim.Duration = TimeSpan.FromSeconds(durationSeconds);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", anim);
            }
            catch
            {
            }
        };
        element.Unloaded += (_, _) =>
        {
            try { ElementCompositionPreview.GetElementVisual(element).StopAnimation("Opacity"); } catch { }
        };
    }

    private static void StartSlowSpin(FrameworkElement element, double durationSeconds)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0f);
                var linear = visual.Compositor.CreateLinearEasingFunction();
                var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
                anim.InsertKeyFrame(0.0f, 0f, linear);
                anim.InsertKeyFrame(1.0f, 360f, linear);
                anim.Duration = TimeSpan.FromSeconds(durationSeconds);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("RotationAngleInDegrees", anim);
            }
            catch
            {
            }
        };
        element.Unloaded += (_, _) =>
        {
            try { ElementCompositionPreview.GetElementVisual(element).StopAnimation("RotationAngleInDegrees"); } catch { }
        };
    }

    private static void StartShootingStarGlide(FrameworkElement element, float travelDistance, double durationSeconds)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var compositor = visual.Compositor;

                var offsetAnim = compositor.CreateVector3KeyFrameAnimation();
                offsetAnim.InsertKeyFrame(0.0f, new Vector3(-24f, 5f, 0f));
                offsetAnim.InsertKeyFrame(0.45f, new Vector3(travelDistance, -6f, 0f));
                offsetAnim.InsertKeyFrame(1.0f, new Vector3(travelDistance + 18f, -8f, 0f));
                offsetAnim.Duration = TimeSpan.FromSeconds(durationSeconds);
                offsetAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Offset", offsetAnim);

                var opAnim = compositor.CreateScalarKeyFrameAnimation();
                opAnim.InsertKeyFrame(0.0f, 0.0f);
                opAnim.InsertKeyFrame(0.14f, 0.88f);
                opAnim.InsertKeyFrame(0.40f, 0.72f);
                opAnim.InsertKeyFrame(0.54f, 0.0f);
                opAnim.InsertKeyFrame(1.0f, 0.0f);
                opAnim.Duration = TimeSpan.FromSeconds(durationSeconds);
                opAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", opAnim);
            }
            catch
            {
            }
        };
        element.Unloaded += (_, _) =>
        {
            try
            {
                var v = ElementCompositionPreview.GetElementVisual(element);
                v.StopAnimation("Offset");
                v.StopAnimation("Opacity");
            }
            catch
            {
            }
        };
    }

    private static void StartSoftFireworkPulse(FrameworkElement element, int index)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var compositor = visual.Compositor;
                visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0f);

                double duration = 4.6 + (index % 3) * 1.1;
                TimeSpan delay = TimeSpan.FromMilliseconds(index * 750);

                var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0.0f, new Vector3(0.48f, 0.48f, 1f));
                scaleAnim.InsertKeyFrame(0.55f, new Vector3(1.06f, 1.06f, 1f));
                scaleAnim.InsertKeyFrame(1.0f, new Vector3(0.52f, 0.52f, 1f));
                scaleAnim.Duration = TimeSpan.FromSeconds(duration);
                scaleAnim.DelayTime = delay;
                scaleAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Scale", scaleAnim);

                var opAnim = compositor.CreateScalarKeyFrameAnimation();
                opAnim.InsertKeyFrame(0.0f, 0.16f);
                opAnim.InsertKeyFrame(0.42f, 0.92f);
                opAnim.InsertKeyFrame(0.76f, 0.64f);
                opAnim.InsertKeyFrame(1.0f, 0.14f);
                opAnim.Duration = TimeSpan.FromSeconds(duration);
                opAnim.DelayTime = delay;
                opAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", opAnim);
            }
            catch
            {
            }
        };
        element.Unloaded += (_, _) =>
        {
            try
            {
                var v = ElementCompositionPreview.GetElementVisual(element);
                v.StopAnimation("Scale");
                v.StopAnimation("Opacity");
            }
            catch
            {
            }
        };
    }

    private static void StartBokehDrift(FrameworkElement element, SeasonalThemeKind kind, int depthTier, int index)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            visual.StopAnimation("Offset");
            visual.StopAnimation("Opacity");
            visual.StopAnimation("RotationAngleInDegrees");
            visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0f);

            // Slower, dreamier cinematic float (like Osaurus)
            double duration = (depthTier switch { 2 => 11.5, 1 => 9.0, _ => 7.2 }) + (index % 4) * 1.1;
            TimeSpan delay = TimeSpan.FromMilliseconds(index * 260);
            float swayX = (index % 2 == 0 ? 1f : -1f) * (depthTier == 2 ? 22f : 15f);
            float deltaY = kind == SeasonalThemeKind.NewYear
                ? -(depthTier == 2 ? 62f : 94f)   // Gentle rising champagne bokeh
                : (depthTier == 2 ? 68f : 108f);  // Gentle spring breeze drift

            var offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.InsertKeyFrame(0.0f, new Vector3(0f, 0f, 0f));
            offsetAnim.InsertKeyFrame(0.5f, new Vector3(swayX, deltaY * 0.5f, 0f));
            offsetAnim.InsertKeyFrame(1.0f, new Vector3(swayX * 0.35f, deltaY, 0f));
            offsetAnim.Duration = TimeSpan.FromSeconds(duration);
            offsetAnim.DelayTime = delay;
            offsetAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Offset", offsetAnim);

            float peakOpacity = depthTier switch { 2 => 0.85f, 1 => 0.90f, _ => 0.95f };
            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.InsertKeyFrame(0.0f, 0.0f);
            fadeAnim.InsertKeyFrame(0.24f, peakOpacity);
            fadeAnim.InsertKeyFrame(0.76f, peakOpacity * 0.82f);
            fadeAnim.InsertKeyFrame(1.0f, 0.0f);
            fadeAnim.Duration = TimeSpan.FromSeconds(duration);
            fadeAnim.DelayTime = delay;
            fadeAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", fadeAnim);

            if (kind == SeasonalThemeKind.LunarNewYear && depthTier == 1 && index % 2 == 1)
            {
                var spinAnim = compositor.CreateScalarKeyFrameAnimation();
                spinAnim.InsertKeyFrame(0.0f, (index * 30) % 360);
                spinAnim.InsertKeyFrame(1.0f, ((index * 30) % 360) + 150f);
                spinAnim.Duration = TimeSpan.FromSeconds(duration);
                spinAnim.DelayTime = delay;
                spinAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("RotationAngleInDegrees", spinAnim);
            }
        }
        catch
        {
        }
    }
}

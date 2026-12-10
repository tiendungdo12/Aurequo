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
/// Renders rich, non-interactive festive vector illustrations and GPU-composited animations
/// for Christmas (snowfall, Santa sleigh + reindeer, decorated pine tree), New Year 1/1
/// (multi-color animated fireworks &amp; confetti), and Lunar New Year (Bánh Chưng &amp; Bánh Tẻ,
/// Hoa Mai &amp; Hoa Đào blossoms, and lucky Lì Xì envelopes) across the main shell AND Tray widget.
/// </summary>
public static class SeasonalAmbientOverlay
{
    private const double TopOverlayHeight = 54;
    private const int TopParticleCount = 14;
    private const int SidebarParticleCount = 9;
    private const int BackgroundParticleCount = 16;
    private const int WidgetParticleCount = 10;

    /// <summary>
    /// Renders the top-edge ribbon, festive banner accent (gliding Santa sleigh, fireworks, or blossoms),
    /// and ambient particles across the TitleBar region.
    /// </summary>
    public static Element Render(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = enableEffects && animationsEnabled;

        return Border(
                Grid([GridSize.Star()], [GridSize.Px(TopOverlayHeight)],
                    Border(Empty())
                        .Height(2.5)
                        .VAlign(VerticalAlignment.Top)
                        .HAlign(HorizontalAlignment.Stretch)
                        .OnMount(el => ApplyLinearBrush((Border)el, spec!.RibbonColors, horizontal: true))
                        .Grid(0, 0),
                    Border(Empty())
                        .Height(TopOverlayHeight)
                        .VAlign(VerticalAlignment.Top)
                        .HAlign(HorizontalAlignment.Stretch)
                        .OnMount(el => ApplyTopGlowBrush((Border)el, spec!, isDark))
                        .Grid(0, 0),
                    Border(Empty())
                        .Height(TopOverlayHeight)
                        .VAlign(VerticalAlignment.Top)
                        .HAlign(HorizontalAlignment.Stretch)
                        .OnMount(el =>
                        {
                            var host = (Border)el;
                            host.Child = enableEffects
                                ? BuildAnimatedSurface(spec!, isDark, TopParticleCount, TopOverlayHeight, verticalFlow: false, animate: runAnimations)
                                : null;
                        })
                        .Grid(0, 0),
                    BuildTopHeaderScene(spec!, isDark, runAnimations)
                        .Grid(0, 0)))
            .WithKey($"seasonal-overlay:{kind}:{isDark}:{runAnimations}")
            .Height(TopOverlayHeight)
            .VAlign(VerticalAlignment.Top)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalOverlay");
    }

    /// <summary>
    /// Renders festive accent edge, sidebar glow, seasonal vignette at bottom of pane, and drifting particles.
    /// </summary>
    public static Element RenderSidebarOverlay(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled,
        bool isPaneOpen)
    {
        if (!TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = enableEffects && animationsEnabled;
        double paneWidth = isPaneOpen ? 220 : 48;

        return Border(
                Grid([GridSize.Star()], [GridSize.Star()],
                    isPaneOpen
                        ? Border(Empty())
                            .Size(124, 108)
                            .Margin(0, 0, 10, 52)
                            .HAlign(HorizontalAlignment.Right)
                            .VAlign(VerticalAlignment.Bottom)
                            .OnMount(el => ((Border)el).Child = BuildCornerFestiveScene(
                                spec!, isDark, width: 124, height: 108, opacity: isDark ? 0.56 : 0.48, animate: runAnimations, tagIds: false))
                            .Grid(0, 0)
                        : null,
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el =>
                        {
                            var host = (Border)el;
                            host.Child = enableEffects
                                ? BuildAnimatedSurface(spec!, isDark, SidebarParticleCount, 420, verticalFlow: true, animate: runAnimations, initialWidthHint: paneWidth)
                                : null;
                        })
                        .Grid(0, 0)))
            .WithKey($"seasonal-sidebar:{kind}:{isDark}:{runAnimations}:{isPaneOpen}")
            .Width(paneWidth)
            .Margin(0, 48, 0, 0)
            .CornerRadius(0, 0, 0, 8)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(el => ApplySidebarWashBrush((Border)el, spec!, isDark))
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalSidebarOverlay");
    }

    /// <summary>
    /// Renders ambient diagonal glows, detailed corner festive illustration (Christmas tree, fireworks,
    /// or Bánh Chưng + Bánh Tẻ + Hoa Mai/Đào + Lì Xì), and drifting particles behind main page content.
    /// </summary>
    public static Element RenderBackgroundOverlay(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = enableEffects && animationsEnabled;

        return Border(
                Grid([GridSize.Star()], [GridSize.Star()],
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyBackgroundDiagonalGlow((Border)el, spec!, isDark, secondary: false))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyBackgroundDiagonalGlow((Border)el, spec!, isDark, secondary: true))
                        .Grid(0, 0),
                    Border(Empty())
                        .Size(210, 170)
                        .Margin(0, 0, 24, 18)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Bottom)
                        .OnMount(el => ((Border)el).Child = BuildCornerFestiveScene(
                            spec!, isDark, width: 210, height: 170, opacity: isDark ? 0.52 : 0.44, animate: runAnimations, tagIds: true))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el =>
                        {
                            var host = (Border)el;
                            host.Child = enableEffects
                                ? BuildAnimatedSurface(spec!, isDark, BackgroundParticleCount, 540, verticalFlow: true, animate: runAnimations, initialWidthHint: 960)
                                : null;
                        })
                        .Grid(0, 0)))
            .WithKey($"seasonal-bg:{kind}:{isDark}:{runAnimations}")
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(static el =>
            {
                var v = ElementCompositionPreview.GetElementVisual(el);
                v.Clip = v.Compositor.CreateInsetClip();
            })
            .IsHitTestVisible(false)
            .AccessibilityHidden()
            .AutomationId("Shell_SeasonalBackgroundOverlay");
    }

    /// <summary>
    /// Renders the full seasonal background glow, corner festive illustration, and animated particles inside the Tray quick widget.
    /// </summary>
    public static Element RenderWidgetBackground(
        SeasonalThemeKind kind,
        ElementTheme resolvedTheme,
        bool enableEffects,
        bool highContrast,
        bool animationsEnabled)
    {
        if (!TryResolveActiveSpec(kind, highContrast, out SeasonalVisualSpec? spec))
        {
            return Empty();
        }

        bool isDark = resolvedTheme == ElementTheme.Dark;
        bool runAnimations = enableEffects && animationsEnabled;

        return Border(
                Grid([GridSize.Star()], [GridSize.Star()],
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyBackgroundDiagonalGlow((Border)el, spec!, isDark, secondary: false))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el => ApplyBackgroundDiagonalGlow((Border)el, spec!, isDark, secondary: true))
                        .Grid(0, 0),
                    Border(Empty())
                        .Size(148, 120)
                        .Margin(0, 0, 12, 54)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Bottom)
                        .OnMount(el => ((Border)el).Child = BuildCornerFestiveScene(
                            spec!, isDark, width: 148, height: 120, opacity: isDark ? 0.50 : 0.42, animate: runAnimations, tagIds: false))
                        .Grid(0, 0),
                    Border(Empty())
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(el =>
                        {
                            var host = (Border)el;
                            host.Child = enableEffects
                                ? BuildAnimatedSurface(spec!, isDark, WidgetParticleCount, 460, verticalFlow: true, animate: runAnimations, initialWidthHint: 400)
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

    private static Element BuildTopHeaderScene(SeasonalVisualSpec spec, bool isDark, bool animate) =>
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
                    var compositor = ElementCompositionPreview.GetElementVisual(canvas).Compositor;
                    ElementCompositionPreview.GetElementVisual(canvas).Clip = compositor.CreateInsetClip();
                }
                catch
                {
                }

                if (spec.Kind == SeasonalThemeKind.Christmas)
                {
                    XamlCanvas sleigh = BuildSantaSleighScene(isDark, scale: 0.72);
                    AutomationProperties.SetAutomationId(sleigh, "Seasonal_Christmas_SantaSleigh");
                    XamlCanvas.SetLeft(sleigh, 180);
                    XamlCanvas.SetTop(sleigh, 4);
                    canvas.Children.Add(sleigh);

                    canvas.SizeChanged += (_, args) =>
                    {
                        if (args.NewSize.Width > 1)
                        {
                            XamlCanvas.SetLeft(sleigh, Math.Clamp(args.NewSize.Width * 0.28, 120, 320));
                        }
                    };

                    if (animate)
                    {
                        StartHorizontalGlide(sleigh, travelDistance: 120f, durationSeconds: 12.0);
                    }
                }
                else if (spec.Kind == SeasonalThemeKind.NewYear)
                {
                    var fw1 = AddFireworkCluster(canvas, x: 200, y: 14, radius: 15, Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15), animate, 0);
                    var fw2 = AddFireworkCluster(canvas, x: 310, y: 10, radius: 14, Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8), animate, 1);
                    var fw3 = AddFireworkCluster(canvas, x: 460, y: 14, radius: 15, Color.FromArgb(0xFF, 0xF4, 0x3F, 0x5E), animate, 2);
                    canvas.SizeChanged += (_, args) =>
                    {
                        double w = args.NewSize.Width;
                        if (w <= 1) return;
                        XamlCanvas.SetLeft(fw1, Math.Max(140, w * 0.34) - fw1.Width / 2);
                        XamlCanvas.SetLeft(fw2, Math.Max(200, w * 0.50) - fw2.Width / 2);
                        XamlCanvas.SetLeft(fw3, Math.Max(250, w * 0.66) - fw3.Width / 2);
                    };
                }
                else
                {
                    XamlCanvas mai = BuildBlossom(size: 24, isMai: true, isDark);
                    XamlCanvas.SetLeft(mai, 210);
                    XamlCanvas.SetTop(mai, 8);
                    canvas.Children.Add(mai);

                    XamlCanvas lixi = BuildLiXiEnvelope(width: 18, height: 24, tiltDeg: -10);
                    XamlCanvas.SetLeft(lixi, 255);
                    XamlCanvas.SetTop(lixi, 9);
                    canvas.Children.Add(lixi);

                    XamlCanvas dao = BuildBlossom(size: 22, isMai: false, isDark);
                    XamlCanvas.SetLeft(dao, 315);
                    XamlCanvas.SetTop(dao, 10);
                    canvas.Children.Add(dao);

                    canvas.SizeChanged += (_, args) =>
                    {
                        double w = args.NewSize.Width;
                        if (w <= 1) return;
                        XamlCanvas.SetLeft(mai, Math.Max(150, w * 0.36));
                        XamlCanvas.SetLeft(lixi, Math.Max(190, w * 0.48));
                        XamlCanvas.SetLeft(dao, Math.Max(230, w * 0.60));
                    };

                    if (animate)
                    {
                        StartGentleSway(lixi, angleAmplitude: 6f, durationSeconds: 3.4);
                    }
                }

                host.Child = canvas;
            });

    private static XamlCanvas BuildCornerFestiveScene(
        SeasonalVisualSpec spec,
        bool isDark,
        double width,
        double height,
        double opacity,
        bool animate,
        bool tagIds)
    {
        var canvas = new XamlCanvas
        {
            Width = width,
            Height = height,
            Opacity = opacity,
            IsHitTestVisible = false
        };

        if (spec.Kind == SeasonalThemeKind.Christmas)
        {
            // Decorated pine tree on bottom-right + miniature Santa sleigh flying above it
            double treeScale = Math.Min(width / 160.0, height / 145.0);
            XamlCanvas tree = BuildChristmasTree(treeScale);
            if (tagIds)
            {
                AutomationProperties.SetAutomationId(tree, "Seasonal_Christmas_Tree");
            }
            XamlCanvas.SetLeft(tree, width - tree.Width - 6);
            XamlCanvas.SetTop(tree, height - tree.Height - 4);
            canvas.Children.Add(tree);

            XamlCanvas miniSleigh = BuildSantaSleighScene(isDark, scale: treeScale * 0.68);
            XamlCanvas.SetLeft(miniSleigh, Math.Max(4, width - tree.Width - miniSleigh.Width * 0.85));
            XamlCanvas.SetTop(miniSleigh, 6);
            canvas.Children.Add(miniSleigh);

            if (animate)
            {
                StartHorizontalGlide(miniSleigh, travelDistance: 22f, durationSeconds: 5.5);
                StartSoftTwinkle(tree, minOpacity: 0.78f, maxOpacity: 1.0f, durationSeconds: 2.8);
            }
        }
        else if (spec.Kind == SeasonalThemeKind.NewYear)
        {
            double s = Math.Min(width / 180.0, height / 150.0);
            var fireworksGroup = new XamlCanvas
            {
                Width = width,
                Height = height,
                IsHitTestVisible = false
            };
            if (tagIds)
            {
                AutomationProperties.SetAutomationId(fireworksGroup, "Seasonal_NewYear_Fireworks");
            }

            AddFireworkCluster(fireworksGroup, x: width * 0.30, y: height * 0.32, radius: 28 * s, Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15), animate, 0);
            AddFireworkCluster(fireworksGroup, x: width * 0.68, y: height * 0.24, radius: 34 * s, Color.FromArgb(0xFF, 0xF4, 0x3F, 0x5E), animate, 1);
            AddFireworkCluster(fireworksGroup, x: width * 0.50, y: height * 0.64, radius: 26 * s, Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8), animate, 2);
            AddFireworkCluster(fireworksGroup, x: width * 0.82, y: height * 0.66, radius: 22 * s, Color.FromArgb(0xFF, 0x34, 0xD3, 0x99), animate, 3);
            canvas.Children.Add(fireworksGroup);
        }
        else
        {
            // Lunar New Year: Hoa Mai & Hoa Đào branches + Bánh Chưng & Bánh Tẻ + Bao Lì Xì
            double s = Math.Min(width / 195.0, height / 155.0);

            var blossoms = new XamlCanvas { Width = width, Height = height, IsHitTestVisible = false };
            if (tagIds)
            {
                AutomationProperties.SetAutomationId(blossoms, "Seasonal_Tet_Blossoms");
            }
            XamlCanvas mai1 = BuildBlossom(34 * s, isMai: true, isDark);
            XamlCanvas.SetLeft(mai1, width - 58 * s);
            XamlCanvas.SetTop(mai1, 6 * s);
            blossoms.Children.Add(mai1);

            XamlCanvas dao1 = BuildBlossom(30 * s, isMai: false, isDark);
            XamlCanvas.SetLeft(dao1, width - 98 * s);
            XamlCanvas.SetTop(dao1, 18 * s);
            blossoms.Children.Add(dao1);

            XamlCanvas mai2 = BuildBlossom(24 * s, isMai: true, isDark);
            XamlCanvas.SetLeft(mai2, width - 32 * s);
            XamlCanvas.SetTop(mai2, 42 * s);
            blossoms.Children.Add(mai2);
            canvas.Children.Add(blossoms);

            // Bao Lì Xì hanging beside blossoms
            XamlCanvas lixi = BuildLiXiEnvelope(32 * s, 44 * s, tiltDeg: -10);
            if (tagIds)
            {
                AutomationProperties.SetAutomationId(lixi, "Seasonal_Tet_LiXi");
            }
            XamlCanvas.SetLeft(lixi, 12 * s);
            XamlCanvas.SetTop(lixi, height - 88 * s);
            canvas.Children.Add(lixi);

            // Bánh Chưng & Bánh Tẻ nestled together at bottom-right
            XamlCanvas cakes = BuildBanhChungAndBanhTe(s);
            if (tagIds)
            {
                AutomationProperties.SetAutomationId(cakes, "Seasonal_Tet_BanhChung");
            }
            XamlCanvas.SetLeft(cakes, width - cakes.Width - 6 * s);
            XamlCanvas.SetTop(cakes, height - cakes.Height - 4 * s);
            canvas.Children.Add(cakes);

            if (animate)
            {
                StartGentleSway(lixi, angleAmplitude: 7f, durationSeconds: 3.6);
                StartSoftTwinkle(blossoms, minOpacity: 0.78f, maxOpacity: 1.0f, durationSeconds: 3.2);
            }
        }

        return canvas;
    }

    private static XamlCanvas BuildChristmasTree(double scale)
    {
        double w = 104 * scale;
        double h = 128 * scale;
        var tree = new XamlCanvas { Width = w, Height = h, IsHitTestVisible = false };

        var darkPine = new SolidColorBrush(Color.FromArgb(0xFF, 0x16, 0x65, 0x34));
        var midPine = new SolidColorBrush(Color.FromArgb(0xFF, 0x15, 0x80, 0x3D));
        var brightPine = new SolidColorBrush(Color.FromArgb(0xFF, 0x22, 0xC5, 0x5E));
        var trunkBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x78, 0x35, 0x0F));
        var starBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15));

        // Trunk
        var trunk = new Rectangle
        {
            Width = 18 * scale,
            Height = 20 * scale,
            RadiusX = 2,
            RadiusY = 2,
            Fill = trunkBrush
        };
        XamlCanvas.SetLeft(trunk, (w - trunk.Width) / 2);
        XamlCanvas.SetTop(trunk, h - trunk.Height);
        tree.Children.Add(trunk);

        // 3 Pine triangle tiers (Bottom, Middle, Top)
        tree.Children.Add(CreateTriangle(w * 0.5, 44 * scale, w * 0.04, 108 * scale, w * 0.96, 108 * scale, darkPine));
        tree.Children.Add(CreateTriangle(w * 0.5, 28 * scale, w * 0.14, 78 * scale, w * 0.86, 78 * scale, midPine));
        tree.Children.Add(CreateTriangle(w * 0.5, 14 * scale, w * 0.25, 50 * scale, w * 0.75, 50 * scale, brightPine));

        // Golden Star topper (two overlapping diamonds/triangles)
        double starSize = 14 * scale;
        var star = CreateTriangle(w * 0.5, 2 * scale, w * 0.5 - starSize * 0.5, 16 * scale, w * 0.5 + starSize * 0.5, 16 * scale, starBrush);
        tree.Children.Add(star);
        var starDown = CreateTriangle(w * 0.5, 19 * scale, w * 0.5 - starSize * 0.5, 7 * scale, w * 0.5 + starSize * 0.5, 7 * scale, starBrush);
        tree.Children.Add(starDown);

        // Colorful ornaments
        Color[] ornamentColors =
        [
            Color.FromArgb(0xFF, 0xEF, 0x44, 0x44),
            Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15),
            Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8),
            Color.FromArgb(0xFF, 0xFB, 0x71, 0x85)
        ];
        (double ox, double oy)[] ornamentCoords =
        [
            (0.46, 0.34), (0.58, 0.42), (0.36, 0.54), (0.64, 0.56), (0.28, 0.74), (0.50, 0.72), (0.72, 0.76)
        ];
        for (int i = 0; i < ornamentCoords.Length; i++)
        {
            double orbSize = 7 * scale;
            var orb = new Ellipse
            {
                Width = orbSize,
                Height = orbSize,
                Fill = new SolidColorBrush(ornamentColors[i % ornamentColors.Length])
            };
            XamlCanvas.SetLeft(orb, ornamentCoords[i].ox * w - orbSize / 2);
            XamlCanvas.SetTop(orb, ornamentCoords[i].oy * h - orbSize / 2);
            tree.Children.Add(orb);
        }

        return tree;
    }

    private static XamlCanvas BuildSantaSleighScene(bool isDark, double scale)
    {
        double w = 138 * scale;
        double h = 44 * scale;
        var canvas = new XamlCanvas { Width = w, Height = h, IsHitTestVisible = false };

        var sleighRed = new SolidColorBrush(Color.FromArgb(0xFF, 0xDC, 0x26, 0x26));
        var goldBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24));
        var skinBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFE, 0xD7, 0xAA));
        var whiteBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
        var reindeerBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x92, 0x40, 0x0E));
        var reinLineBrush = new SolidColorBrush(isDark ? Color.FromArgb(0xCC, 0xFD, 0xE6, 0x8A) : Color.FromArgb(0xCC, 0xB4, 0x53, 0x09));

        // Golden sleigh runner
        var runner = new Rectangle
        {
            Width = 52 * scale,
            Height = 3 * scale,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Fill = goldBrush
        };
        XamlCanvas.SetLeft(runner, 8 * scale);
        XamlCanvas.SetTop(runner, 36 * scale);
        canvas.Children.Add(runner);

        // Sleigh body
        var sleighBody = new Rectangle
        {
            Width = 44 * scale,
            Height = 16 * scale,
            RadiusX = 5 * scale,
            RadiusY = 5 * scale,
            Fill = sleighRed
        };
        XamlCanvas.SetLeft(sleighBody, 10 * scale);
        XamlCanvas.SetTop(sleighBody, 19 * scale);
        canvas.Children.Add(sleighBody);

        // Santa torso + head + beard + hat + pom-pom
        var santaHead = new Ellipse { Width = 10 * scale, Height = 10 * scale, Fill = skinBrush };
        XamlCanvas.SetLeft(santaHead, 30 * scale);
        XamlCanvas.SetTop(santaHead, 10 * scale);
        canvas.Children.Add(santaHead);

        var santaBeard = new Ellipse { Width = 10 * scale, Height = 7 * scale, Fill = whiteBrush };
        XamlCanvas.SetLeft(santaBeard, 30 * scale);
        XamlCanvas.SetTop(santaBeard, 15 * scale);
        canvas.Children.Add(santaBeard);

        var santaHat = CreateTriangle(34 * scale, 2 * scale, 29 * scale, 12 * scale, 41 * scale, 12 * scale, sleighRed);
        canvas.Children.Add(santaHat);

        var pom = new Ellipse { Width = 4 * scale, Height = 4 * scale, Fill = whiteBrush };
        XamlCanvas.SetLeft(pom, 32 * scale);
        XamlCanvas.SetTop(pom, 1 * scale);
        canvas.Children.Add(pom);

        // Rein line to reindeer
        var rein = new Line
        {
            X1 = 52 * scale,
            Y1 = 23 * scale,
            X2 = 88 * scale,
            Y2 = 22 * scale,
            Stroke = reinLineBrush,
            StrokeThickness = Math.Max(1.2, 1.5 * scale)
        };
        canvas.Children.Add(rein);

        // Reindeer body, legs, neck/head, antlers, glowing Rudolph nose
        var deerBody = new Rectangle { Width = 24 * scale, Height = 11 * scale, RadiusX = 5 * scale, RadiusY = 5 * scale, Fill = reindeerBrush };
        XamlCanvas.SetLeft(deerBody, 82 * scale);
        XamlCanvas.SetTop(deerBody, 20 * scale);
        canvas.Children.Add(deerBody);

        var backLeg = new Line { X1 = 85 * scale, Y1 = 29 * scale, X2 = 81 * scale, Y2 = 38 * scale, Stroke = reindeerBrush, StrokeThickness = Math.Max(1.8, 2.2 * scale) };
        var frontLeg = new Line { X1 = 103 * scale, Y1 = 29 * scale, X2 = 108 * scale, Y2 = 38 * scale, Stroke = reindeerBrush, StrokeThickness = Math.Max(1.8, 2.2 * scale) };
        canvas.Children.Add(backLeg);
        canvas.Children.Add(frontLeg);

        var deerHead = new Ellipse { Width = 11 * scale, Height = 8 * scale, Fill = reindeerBrush };
        XamlCanvas.SetLeft(deerHead, 102 * scale);
        XamlCanvas.SetTop(deerHead, 13 * scale);
        canvas.Children.Add(deerHead);

        var antler1 = new Line { X1 = 106 * scale, Y1 = 14 * scale, X2 = 101 * scale, Y2 = 5 * scale, Stroke = goldBrush, StrokeThickness = Math.Max(1.2, 1.6 * scale) };
        var antler2 = new Line { X1 = 108 * scale, Y1 = 14 * scale, X2 = 112 * scale, Y2 = 5 * scale, Stroke = goldBrush, StrokeThickness = Math.Max(1.2, 1.6 * scale) };
        canvas.Children.Add(antler1);
        canvas.Children.Add(antler2);

        var rudolphNose = new Ellipse { Width = 4.5 * scale, Height = 4.5 * scale, Fill = sleighRed };
        XamlCanvas.SetLeft(rudolphNose, 111 * scale);
        XamlCanvas.SetTop(rudolphNose, 14.5 * scale);
        canvas.Children.Add(rudolphNose);

        return canvas;
    }

    private static XamlCanvas AddFireworkCluster(
        XamlCanvas host,
        double x,
        double y,
        double radius,
        Color color,
        bool animate,
        int index)
    {
        double size = radius * 2;
        var burst = new XamlCanvas { Width = size, Height = size, IsHitTestVisible = false };
        var brush = new SolidColorBrush(color);
        var secondary = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));

        double cx = radius;
        double cy = radius;
        const int rayCount = 12;
        for (int i = 0; i < rayCount; i++)
        {
            double angle = i * (2 * Math.PI / rayCount);
            double inner = radius * 0.20;
            double outer = radius * (i % 2 == 0 ? 0.92 : 0.72);
            var ray = new Line
            {
                X1 = cx + Math.Cos(angle) * inner,
                Y1 = cy + Math.Sin(angle) * inner,
                X2 = cx + Math.Cos(angle) * outer,
                Y2 = cy + Math.Sin(angle) * outer,
                Stroke = brush,
                StrokeThickness = Math.Max(1.5, radius * 0.08),
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            burst.Children.Add(ray);

            double dotSize = Math.Max(2.8, radius * 0.14);
            var spark = new Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = i % 3 == 0 ? secondary : brush
            };
            XamlCanvas.SetLeft(spark, cx + Math.Cos(angle) * radius * 0.98 - dotSize / 2);
            XamlCanvas.SetTop(spark, cy + Math.Sin(angle) * radius * 0.98 - dotSize / 2);
            burst.Children.Add(spark);
        }

        double coreSize = Math.Max(4, radius * 0.24);
        var core = new Ellipse { Width = coreSize, Height = coreSize, Fill = secondary };
        XamlCanvas.SetLeft(core, cx - coreSize / 2);
        XamlCanvas.SetTop(core, cy - coreSize / 2);
        burst.Children.Add(core);

        XamlCanvas.SetLeft(burst, x - radius);
        XamlCanvas.SetTop(burst, y - radius);
        host.Children.Add(burst);

        if (animate)
        {
            StartFireworkBloom(burst, index);
        }

        return burst;
    }

    private static XamlCanvas BuildBanhChungAndBanhTe(double scale)
    {
        double w = 124 * scale;
        double h = 68 * scale;
        var canvas = new XamlCanvas { Width = w, Height = h, IsHitTestVisible = false };

        var leafDark = new SolidColorBrush(Color.FromArgb(0xFF, 0x16, 0x65, 0x34));
        var leafBase = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0x7D, 0x32));
        var leafHighlight = new SolidColorBrush(Color.FromArgb(0xFF, 0x4C, 0xAF, 0x50));
        var latGold = new SolidColorBrush(Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15));

        // 1. Bánh Chưng (square green sticky rice cake with crossed golden bamboo lạt strips)
        double bcSize = 52 * scale;
        double bcLeft = 4 * scale;
        double bcTop = 10 * scale;
        var bcOuter = new Rectangle
        {
            Width = bcSize,
            Height = bcSize,
            RadiusX = 6 * scale,
            RadiusY = 6 * scale,
            Fill = leafBase,
            Stroke = leafDark,
            StrokeThickness = Math.Max(1.4, 2 * scale)
        };
        XamlCanvas.SetLeft(bcOuter, bcLeft);
        XamlCanvas.SetTop(bcOuter, bcTop);
        canvas.Children.Add(bcOuter);

        var bcInner = new Rectangle
        {
            Width = bcSize - 10 * scale,
            Height = bcSize - 10 * scale,
            RadiusX = 4 * scale,
            RadiusY = 4 * scale,
            Fill = leafHighlight
        };
        XamlCanvas.SetLeft(bcInner, bcLeft + 5 * scale);
        XamlCanvas.SetTop(bcInner, bcTop + 5 * scale);
        canvas.Children.Add(bcInner);

        // Two horizontal + two vertical golden lạt bands
        for (int i = 0; i < 2; i++)
        {
            double bandPos = (i == 0 ? 0.34 : 0.66) * bcSize;
            var hBand = new Rectangle { Width = bcSize, Height = Math.Max(2, 3 * scale), Fill = latGold };
            XamlCanvas.SetLeft(hBand, bcLeft);
            XamlCanvas.SetTop(hBand, bcTop + bandPos - hBand.Height / 2);
            canvas.Children.Add(hBand);

            var vBand = new Rectangle { Width = Math.Max(2, 3 * scale), Height = bcSize, Fill = latGold };
            XamlCanvas.SetLeft(vBand, bcLeft + bandPos - vBand.Width / 2);
            XamlCanvas.SetTop(vBand, bcTop);
            canvas.Children.Add(vBand);
        }

        // 2. Bánh Tẻ / Bánh Tét (cylindrical leaf-wrapped rice cake beside Bánh Chưng)
        double btWidth = 54 * scale;
        double btHeight = 26 * scale;
        double btLeft = 62 * scale;
        double btTop = 32 * scale;
        var btBody = new Rectangle
        {
            Width = btWidth,
            Height = btHeight,
            RadiusX = 12 * scale,
            RadiusY = 12 * scale,
            Fill = leafBase,
            Stroke = leafDark,
            StrokeThickness = Math.Max(1.4, 2 * scale)
        };
        XamlCanvas.SetLeft(btBody, btLeft);
        XamlCanvas.SetTop(btBody, btTop);
        canvas.Children.Add(btBody);

        // Golden lạt ties along Bánh Tẻ
        for (int i = 0; i < 3; i++)
        {
            double tieX = btLeft + (0.25 + i * 0.25) * btWidth;
            var tie = new Rectangle
            {
                Width = Math.Max(2, 2.6 * scale),
                Height = btHeight,
                Fill = latGold
            };
            XamlCanvas.SetLeft(tie, tieX - tie.Width / 2);
            XamlCanvas.SetTop(tie, btTop);
            canvas.Children.Add(tie);
        }

        return canvas;
    }

    private static XamlCanvas BuildBlossom(double size, bool isMai, bool isDark)
    {
        var canvas = new XamlCanvas { Width = size, Height = size, IsHitTestVisible = false };
        Color petalColor = isMai
            ? (isDark ? Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15) : Color.FromArgb(0xFF, 0xEA, 0xB3, 0x08))
            : (isDark ? Color.FromArgb(0xFF, 0xFB, 0x71, 0x85) : Color.FromArgb(0xFF, 0xE1, 0x1D, 0x48));
        Color stamenColor = isMai
            ? Color.FromArgb(0xFF, 0xEA, 0x58, 0x0C)
            : Color.FromArgb(0xFF, 0xFD, 0xE0, 0x47);

        var petalBrush = new SolidColorBrush(petalColor);
        var coreBrush = new SolidColorBrush(stamenColor);

        double cx = size / 2.0;
        double cy = size / 2.0;
        double petalW = size * 0.34;
        double petalH = size * 0.42;
        double orbit = size * 0.24;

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

        double coreSize = size * 0.22;
        var core = new Ellipse { Width = coreSize, Height = coreSize, Fill = coreBrush };
        XamlCanvas.SetLeft(core, cx - coreSize / 2.0);
        XamlCanvas.SetTop(core, cy - coreSize / 2.0);
        canvas.Children.Add(core);

        return canvas;
    }

    private static XamlCanvas BuildLiXiEnvelope(double width, double height, double tiltDeg)
    {
        var canvas = new XamlCanvas
        {
            Width = width,
            Height = height,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.2),
            RenderTransform = new RotateTransform { Angle = tiltDeg }
        };

        var crimson = new SolidColorBrush(Color.FromArgb(0xFF, 0xDC, 0x26, 0x26));
        var gold = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24));

        var body = new Rectangle
        {
            Width = width,
            Height = height,
            RadiusX = 4,
            RadiusY = 4,
            Fill = crimson,
            Stroke = gold,
            StrokeThickness = 1.6
        };
        canvas.Children.Add(body);

        // Top gold V-flap
        var flap = CreateTriangle(width * 0.5, height * 0.36, 1, 2, width - 1, 2, gold);
        canvas.Children.Add(flap);

        // Gold diamond coin seal
        double coinSize = width * 0.34;
        var seal = new Rectangle
        {
            Width = coinSize,
            Height = coinSize,
            Fill = crimson,
            Stroke = gold,
            StrokeThickness = 1.4,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform { Angle = 45 }
        };
        XamlCanvas.SetLeft(seal, (width - coinSize) / 2);
        XamlCanvas.SetTop(seal, height * 0.44 - coinSize / 2);
        canvas.Children.Add(seal);

        return canvas;
    }

    private static Polygon CreateTriangle(
        double x1,
        double y1,
        double x2,
        double y2,
        double x3,
        double y3,
        Brush fill)
    {
        var points = new PointCollection
        {
            new Point(x1, y1),
            new Point(x2, y2),
            new Point(x3, y3)
        };
        return new Polygon
        {
            Points = points,
            Fill = fill,
            IsHitTestVisible = false
        };
    }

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

    private static void ApplyLinearBrush(Border border, Color[] colors, bool horizontal)
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Length; i++)
        {
            double offset = colors.Length == 1 ? 0 : (double)i / (colors.Length - 1);
            stops.Add(new GradientStop { Color = colors[i], Offset = offset });
        }

        border.Background = new LinearGradientBrush(stops, horizontal ? 0 : 90)
        {
            StartPoint = horizontal ? new Point(0, 0.5) : new Point(0.5, 0),
            EndPoint = horizontal ? new Point(1, 0.5) : new Point(0.5, 1)
        };
    }

    private static void ApplyTopGlowBrush(Border border, SeasonalVisualSpec spec, bool isDark)
    {
        Color topColor = isDark ? spec.TopGlowDark : spec.TopGlowLight;
        Color transparent = Color.FromArgb(0x00, topColor.R, topColor.G, topColor.B);
        var stops = new GradientStopCollection
        {
            new GradientStop { Color = topColor, Offset = 0.0 },
            new GradientStop { Color = transparent, Offset = 1.0 }
        };

        border.Background = new LinearGradientBrush(stops, 90)
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1)
        };
    }

    private static void ApplySidebarWashBrush(Border border, SeasonalVisualSpec spec, bool isDark)
    {
        Color bottomColor = isDark ? spec.SidebarGlowBottomDark : spec.SidebarGlowBottomLight;
        Color midColor = Color.FromArgb((byte)(bottomColor.A / 2), bottomColor.R, bottomColor.G, bottomColor.B);
        Color transparent = Color.FromArgb(0x00, bottomColor.R, bottomColor.G, bottomColor.B);

        var radial = new RadialGradientBrush
        {
            Center = new Point(0.28, 0.94),
            GradientOrigin = new Point(0.22, 0.96),
            RadiusX = 0.85,
            RadiusY = 0.52,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        radial.GradientStops.Add(new GradientStop { Color = bottomColor, Offset = 0.0 });
        radial.GradientStops.Add(new GradientStop { Color = midColor, Offset = 0.55 });
        radial.GradientStops.Add(new GradientStop { Color = transparent, Offset = 1.0 });

        border.Background = radial;
    }

    private static void ApplyBackgroundDiagonalGlow(Border border, SeasonalVisualSpec spec, bool isDark, bool secondary)
    {
        Color tint = secondary
            ? (isDark ? spec.BackgroundGlowSecondaryDark : spec.BackgroundGlowSecondaryLight)
            : (isDark ? spec.BackgroundGlowPrimaryDark : spec.BackgroundGlowPrimaryLight);
        Color transparent = Color.FromArgb(0x00, tint.R, tint.G, tint.B);

        var stops = secondary
            ? new GradientStopCollection
            {
                new GradientStop { Color = transparent, Offset = 0.42 },
                new GradientStop { Color = tint, Offset = 1.0 }
            }
            : new GradientStopCollection
            {
                new GradientStop { Color = tint, Offset = 0.0 },
                new GradientStop { Color = transparent, Offset = 0.56 }
            };

        border.Background = new LinearGradientBrush(stops, secondary ? 45 : 315)
        {
            StartPoint = secondary ? new Point(0.95, 0.05) : new Point(0.95, 0.0),
            EndPoint = secondary ? new Point(0.05, 0.95) : new Point(0.15, 0.95)
        };
    }

    private static XamlCanvas BuildAnimatedSurface(
        SeasonalVisualSpec spec,
        bool isDark,
        int particleCount,
        double verticalExtent,
        bool verticalFlow,
        bool animate,
        double initialWidthHint = 960)
    {
        var canvas = new XamlCanvas
        {
            IsHitTestVisible = false
        };
        if (!verticalFlow)
        {
            canvas.Height = verticalExtent;
        }

        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(canvas).Compositor;
            ElementCompositionPreview.GetElementVisual(canvas).Clip = compositor.CreateInsetClip();
        }
        catch
        {
        }

        Color[] palette = isDark ? spec.ParticleColorsDark : spec.ParticleColorsLight;
        var specs = new List<(FrameworkElement Shape, double XFraction, double TopOffset, int Index)>(particleCount);

        for (int i = 0; i < particleCount; i++)
        {
            Color color = palette[i % palette.Length];
            FrameworkElement particle = CreateParticleShape(spec.Kind, color, i);
            double xFrac = (i + 0.5) / particleCount;
            double topOffset = verticalFlow
                ? ((i * 73) % Math.Max(120, (int)(verticalExtent * 0.65)))
                : (i % 3) * 7 + 4;
            XamlCanvas.SetTop(particle, topOffset);
            XamlCanvas.SetLeft(particle, xFrac * initialWidthHint);
            canvas.Children.Add(particle);
            specs.Add((particle, xFrac, topOffset, i));
        }

        double dropDistance = verticalFlow ? Math.Min(180, Math.Max(75, verticalExtent * 0.36)) : 46;

        void StartAnimations()
        {
            if (!animate) return;
            foreach (var (shape, _, _, idx) in specs)
            {
                StartParticleAnimation(shape, spec.Kind, idx, dropDistance, isSurfaceSlow: verticalFlow);
            }
        }

        void StopAnimations()
        {
            foreach (var (shape, _, _, _) in specs)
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
            if (width <= 1) return;
            foreach (var (shape, xFrac, topOffset, idx) in specs)
            {
                XamlCanvas.SetLeft(shape, xFrac * width);
                if (verticalFlow && height > 20)
                {
                    XamlCanvas.SetTop(shape, ((idx * 97) % Math.Max(40, (int)(height * 0.72))));
                }
                else
                {
                    XamlCanvas.SetTop(shape, topOffset);
                }
            }
        };

        canvas.Loaded += (_, _) => StartAnimations();
        canvas.Unloaded += (_, _) => StopAnimations();

        return canvas;
    }

    private static FrameworkElement CreateParticleShape(SeasonalThemeKind kind, Color color, int index)
    {
        var brush = new SolidColorBrush(color);
        if (kind == SeasonalThemeKind.Christmas)
        {
            if (index % 2 == 0)
            {
                // Crisp 6-pointed snowflake crystal
                double s = 8 + (index % 3) * 2;
                var flake = new XamlCanvas { Width = s, Height = s, IsHitTestVisible = false };
                for (int r = 0; r < 3; r++)
                {
                    var bar = new Rectangle
                    {
                        Width = s,
                        Height = 1.6,
                        RadiusX = 0.8,
                        RadiusY = 0.8,
                        Fill = brush,
                        RenderTransformOrigin = new Point(0.5, 0.5),
                        RenderTransform = new RotateTransform { Angle = r * 60 }
                    };
                    XamlCanvas.SetLeft(bar, 0);
                    XamlCanvas.SetTop(bar, s / 2 - 0.8);
                    flake.Children.Add(bar);
                }
                return flake;
            }

            return new Ellipse
            {
                Width = 5 + (index % 3) * 2,
                Height = 5 + (index % 3) * 2,
                Fill = brush,
                IsHitTestVisible = false
            };
        }

        if (kind == SeasonalThemeKind.NewYear)
        {
            return new Rectangle
            {
                Width = 5 + (index % 2) * 2,
                Height = 5 + (index % 2) * 2,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = brush,
                IsHitTestVisible = false
            };
        }

        return new Rectangle // Lunar New Year blossom petal
        {
            Width = 8 + (index % 2) * 2,
            Height = 4 + (index % 2),
            RadiusX = 2.5,
            RadiusY = 2.5,
            Fill = brush,
            IsHitTestVisible = false
        };
    }

    private static void StartHorizontalGlide(FrameworkElement element, float travelDistance, double durationSeconds)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var anim = visual.Compositor.CreateVector3KeyFrameAnimation();
                anim.InsertKeyFrame(0.0f, new Vector3(0f, 0f, 0f));
                anim.InsertKeyFrame(0.5f, new Vector3(travelDistance, -2f, 0f));
                anim.InsertKeyFrame(1.0f, new Vector3(0f, 0f, 0f));
                anim.Duration = TimeSpan.FromSeconds(durationSeconds);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Offset", anim);
            }
            catch
            {
            }
        };
    }

    private static void StartGentleSway(FrameworkElement element, float angleAmplitude, double durationSeconds)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                visual.CenterPoint = new Vector3((float)(element.Width / 2), 0f, 0f);
                var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
                anim.InsertKeyFrame(0.0f, -angleAmplitude);
                anim.InsertKeyFrame(0.5f, angleAmplitude);
                anim.InsertKeyFrame(1.0f, -angleAmplitude);
                anim.Duration = TimeSpan.FromSeconds(durationSeconds);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("RotationAngleInDegrees", anim);
            }
            catch
            {
            }
        };
    }

    private static void StartSoftTwinkle(FrameworkElement element, float minOpacity, float maxOpacity, double durationSeconds)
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
    }

    private static void StartFireworkBloom(FrameworkElement element, int index)
    {
        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var compositor = visual.Compositor;
                visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0f);

                double duration = 2.6 + (index % 3) * 0.65;
                TimeSpan delay = TimeSpan.FromMilliseconds(index * 420);

                var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0.0f, new Vector3(0.22f, 0.22f, 1f));
                scaleAnim.InsertKeyFrame(0.55f, new Vector3(1.12f, 1.12f, 1f));
                scaleAnim.InsertKeyFrame(1.0f, new Vector3(0.28f, 0.28f, 1f));
                scaleAnim.Duration = TimeSpan.FromSeconds(duration);
                scaleAnim.DelayTime = delay;
                scaleAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Scale", scaleAnim);

                var opAnim = compositor.CreateScalarKeyFrameAnimation();
                opAnim.InsertKeyFrame(0.0f, 0.15f);
                opAnim.InsertKeyFrame(0.35f, 1.0f);
                opAnim.InsertKeyFrame(0.75f, 0.72f);
                opAnim.InsertKeyFrame(1.0f, 0.10f);
                opAnim.Duration = TimeSpan.FromSeconds(duration);
                opAnim.DelayTime = delay;
                opAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", opAnim);
            }
            catch
            {
            }
        };
    }

    private static void StartParticleAnimation(
        FrameworkElement element,
        SeasonalThemeKind kind,
        int index,
        double dropDistance,
        bool isSurfaceSlow)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            visual.StopAnimation("Offset");
            visual.StopAnimation("Opacity");
            visual.StopAnimation("RotationAngleInDegrees");

            visual.CenterPoint = new Vector3((float)(element.Width / 2), (float)(element.Height / 2), 0f);

            if (kind == SeasonalThemeKind.NewYear)
            {
                double cycleSeconds = (isSurfaceSlow ? 3.8 : 2.8) + (index % 4) * 0.75;
                var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
                opacityAnim.InsertKeyFrame(0.0f, 0.14f);
                opacityAnim.InsertKeyFrame(0.45f, isSurfaceSlow ? 0.72f : 0.95f);
                opacityAnim.InsertKeyFrame(1.0f, 0.14f);
                opacityAnim.Duration = TimeSpan.FromSeconds(cycleSeconds);
                opacityAnim.DelayTime = TimeSpan.FromMilliseconds(index * 240);
                opacityAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("Opacity", opacityAnim);

                var rotAnim = compositor.CreateScalarKeyFrameAnimation();
                rotAnim.InsertKeyFrame(0.0f, 45f);
                rotAnim.InsertKeyFrame(1.0f, 225f);
                rotAnim.Duration = TimeSpan.FromSeconds(cycleSeconds * 2);
                rotAnim.IterationBehavior = AnimationIterationBehavior.Forever;
                visual.StartAnimation("RotationAngleInDegrees", rotAnim);
                return;
            }

            double driftSeconds = (isSurfaceSlow ? 6.2 : 4.4) + (index % 4) * 0.85;
            float swayX = (index % 2 == 0 ? 1f : -1f) * (kind == SeasonalThemeKind.Christmas ? 12f : 16f);
            float midY = (float)(dropDistance * 0.45);
            float endY = (float)dropDistance;

            var offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.InsertKeyFrame(0.0f, new Vector3(0f, -12f, 0f));
            offsetAnim.InsertKeyFrame(0.5f, new Vector3(swayX, midY, 0f));
            offsetAnim.InsertKeyFrame(1.0f, new Vector3(-swayX * 0.6f, endY, 0f));
            offsetAnim.Duration = TimeSpan.FromSeconds(driftSeconds);
            offsetAnim.DelayTime = TimeSpan.FromMilliseconds(index * 300);
            offsetAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Offset", offsetAnim);

            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.InsertKeyFrame(0.0f, 0.0f);
            fadeAnim.InsertKeyFrame(0.25f, isSurfaceSlow ? 0.68f : 0.88f);
            fadeAnim.InsertKeyFrame(0.8f, isSurfaceSlow ? 0.56f : 0.78f);
            fadeAnim.InsertKeyFrame(1.0f, 0.0f);
            fadeAnim.Duration = TimeSpan.FromSeconds(driftSeconds);
            fadeAnim.DelayTime = TimeSpan.FromMilliseconds(index * 300);
            fadeAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", fadeAnim);

            var spinAnim = compositor.CreateScalarKeyFrameAnimation();
            spinAnim.InsertKeyFrame(0.0f, (index * 30) % 360);
            spinAnim.InsertKeyFrame(1.0f, ((index * 30) % 360) + 180f);
            spinAnim.Duration = TimeSpan.FromSeconds(driftSeconds);
            spinAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("RotationAngleInDegrees", spinAnim);
        }
        catch
        {
        }
    }
}
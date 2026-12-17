using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Renders official, theme-aware brand SVG icons for supported AI coding agents, Model Context Protocol (MCP), and the unified Aurequo mark.
/// Loads SVG assets via <see cref="SvgImageSource"/> from <see cref="AppContext.BaseDirectory"/>
/// and automatically switches Light/Dark variants for monochrome marks (MCP, Aurequo).
/// </summary>
public static class AgentBrandIcon
{
    private readonly record struct BrandSpec(string BaseName, bool HasLightDarkPair, bool InvertLightDark = false);

    private static readonly ConcurrentDictionary<string, Uri?> IconUriCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConditionalWeakTable<Microsoft.UI.Dispatching.DispatcherQueue, ConcurrentDictionary<string, SvgImageSource>> SvgSourceCache = new();
    private static readonly ConditionalWeakTable<Image, BrandSpecBox> ImageBindings = new();
    private static readonly ConditionalWeakTable<FrameworkElement, LogoHostState> ThemeHookedHosts = new();

    private sealed class BrandSpecBox
    {
        public BrandSpec Spec;
        public bool Hooked;
        public string? AppliedFile;
    }

    private sealed class LogoHostState
    {
        public bool Hooked;
        public ImageIcon? Icon;
        public ElementTheme? AppliedTheme;
    }

    /// <summary>Renders the adaptive Aurequo brand prism logo (Light/Dark aware, matching Assets/Icons/aurequo-*.svg).</summary>
    public static Element RenderAppLogo(double size = 20) =>
        BuildSvgImage(new BrandSpec("aurequo", HasLightDarkPair: true), size);

    /// <summary>Renders the official Model Context Protocol (MCP) mark (Light/Dark aware, matching Assets/Icons/mcp-*.svg).</summary>
    public static Element RenderMcpIcon(double size = 16, bool invertOnAccent = false) =>
        BuildSvgImage(new BrandSpec("mcp", HasLightDarkPair: true, InvertLightDark: invertOnAccent), size);

    /// <summary>Tries to resolve or reuse a cached <see cref="SvgImageSource"/> for the official MCP mark.</summary>
    public static bool TryCreateMcpIconSource(ElementTheme theme, out SvgImageSource? source)
    {
        string fileName = theme == ElementTheme.Light ? "mcp-light.svg" : "mcp-dark.svg";
        source = GetOrCreateSvgSource(fileName);
        return source is not null;
    }

    /// <summary>Keeps a <see cref="NavigationViewItem"/> icon synchronized with the Light/Dark official MCP SVG mark without flicker.</summary>
    public static void BindThemeAwareMcpNavIcon(NavigationViewItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        BindThemeAwareSvgIconHost(
            item,
            theme => TryCreateMcpIconSource(theme, out SvgImageSource? src) ? src : null,
            () => item.Icon as ImageIcon,
            icon => item.Icon = icon);
    }

    /// <summary>Renders the Aurequo brand prism logo inverted for Fluent Accent button surfaces.</summary>
    public static Element RenderAppLogoOnAccent(double size = 18) =>
        BuildSvgImage(new BrandSpec("aurequo", HasLightDarkPair: true, InvertLightDark: true), size);

    /// <summary>Tries to resolve or reuse a cached <see cref="SvgImageSource"/> for the Aurequo brand mark.</summary>
    public static bool TryCreateAppLogoSource(ElementTheme theme, out SvgImageSource? source)
    {
        string fileName = theme == ElementTheme.Light ? "aurequo-light.svg" : "aurequo-dark.svg";
        source = GetOrCreateSvgSource(fileName);
        return source is not null;
    }

    /// <summary>Tries to create an <see cref="SvgImageSource"/> for the Aurequo brand mark.</summary>
    public static bool TryCreateAppLogoSource(out SvgImageSource? source) =>
        TryCreateAppLogoSource(ElementTheme.Dark, out source);

    /// <summary>Keeps an <see cref="ImageIcon"/> host element synchronized with the Aurequo Light/Dark logo mark without flicker on re-render.</summary>
    public static void BindThemeAwareAppLogo(FrameworkElement host, Func<ImageIcon?> getCurrentIcon, Action<ImageIcon> setIcon)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(getCurrentIcon);
        ArgumentNullException.ThrowIfNull(setIcon);

        BindThemeAwareSvgIconHost(
            host,
            theme => TryCreateAppLogoSource(theme, out SvgImageSource? src) ? src : null,
            getCurrentIcon,
            setIcon);
    }

    private static void BindThemeAwareSvgIconHost(
        FrameworkElement host,
        Func<ElementTheme, SvgImageSource?> resolveSource,
        Func<ImageIcon?> getCurrentIcon,
        Action<ImageIcon> setIcon)
    {
        LogoHostState state = ThemeHookedHosts.GetOrCreateValue(host);

        void Apply()
        {
            ElementTheme effective = host.ActualTheme == ElementTheme.Default ? ElementTheme.Dark : host.ActualTheme;
            if (state.Icon is null)
            {
                state.Icon = new ImageIcon();
            }

            if (!ReferenceEquals(getCurrentIcon(), state.Icon))
            {
                setIcon(state.Icon);
            }

            if (state.AppliedTheme != effective && resolveSource(effective) is { } svgSource)
            {
                state.AppliedTheme = effective;
                if (!ReferenceEquals(state.Icon.Source, svgSource))
                {
                    state.Icon.Source = svgSource;
                }
            }
        }

        if (!state.Hooked)
        {
            state.Hooked = true;
            host.ActualThemeChanged += (_, _) => Apply();
        }

        Apply();
    }

    /// <summary>Compatibility overload keeping callers that supply a callback functioning cleanly without flicker.</summary>
    public static void BindThemeAwareAppLogo(FrameworkElement host, Action<SvgImageSource> applySource)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(applySource);

        LogoHostState state = ThemeHookedHosts.GetOrCreateValue(host);

        void Apply()
        {
            ElementTheme effective = host.ActualTheme == ElementTheme.Default ? ElementTheme.Dark : host.ActualTheme;
            if (state.AppliedTheme == effective)
            {
                return;
            }

            if (TryCreateAppLogoSource(effective, out SvgImageSource? logoSource) && logoSource is not null)
            {
                state.AppliedTheme = effective;
                applySource(logoSource);
            }
        }

        if (!state.Hooked)
        {
            state.Hooked = true;
            host.ActualThemeChanged += (_, _) => Apply();
        }

        Apply();
    }

    /// <summary>Returns whether a real SVG brand asset exists for <paramref name="targetId"/>.</summary>
    public static bool HasBrandSvg(string? targetId) =>
        TryResolveBrand((targetId ?? string.Empty).ToLowerInvariant(), out _);

    /// <summary>Formats a concise human-readable agent name for tooltips and table cells.</summary>
    public static string FormatShortTargetName(string targetId)
    {
        string lower = targetId.ToLowerInvariant();
        if (lower.Contains("antigravity", StringComparison.Ordinal)) return "Antigravity";
        if (lower.Contains("codex", StringComparison.Ordinal)) return "OpenAI Codex";
        if (lower.Contains("copilot", StringComparison.Ordinal)) return "GitHub Copilot";
        if (lower.Contains("claude-desktop", StringComparison.Ordinal)) return "Claude Desktop";
        if (lower.Contains("claude", StringComparison.Ordinal)) return "Claude Code";
        if (lower.Contains("cursor", StringComparison.Ordinal) || lower.Contains("grok", StringComparison.Ordinal)) return "Grok Build";
        if (lower.Contains("vscode", StringComparison.Ordinal) || lower.Contains("vs-code", StringComparison.Ordinal)) return "VS Code";
        if (lower.Contains(":agents", StringComparison.Ordinal) || lower.Contains(".agents", StringComparison.Ordinal) || lower.Contains("universal", StringComparison.Ordinal)) return "Agents (.agents)";
        if (lower.StartsWith("workspace:", StringComparison.Ordinal)) return "Workspace";
        return targetId;
    }

    /// <summary>Renders a compact bare brand icon (no outer tile border) for tables, checkboxes, and chips.</summary>
    public static Element RenderMini(string? targetId, double size = 16)
    {
        string normalized = (targetId ?? string.Empty).ToLowerInvariant();
        if (TryResolveBrand(normalized, out BrandSpec spec))
        {
            return BuildSvgImage(spec, size);
        }

        string glyph = normalized.StartsWith("workspace:", StringComparison.Ordinal)
            ? FluentIcons.Folder
            : FluentIcons.Bot;
        return FluentGlyph(glyph, size, Theme.PrimaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center);
    }

    /// <summary>Renders an agent brand icon inside a theme-aware Fluent tile container.</summary>
    public static Element Render(string? targetId, double boxSize = 32, double iconSize = 18)
    {
        string normalized = (targetId ?? string.Empty).ToLowerInvariant();
        Element mark = RenderMini(normalized, iconSize);
        double radius = boxSize >= 36 ? 8 : 4;

        return Border(mark)
            .Size(boxSize, boxSize)
            .CornerRadius(radius)
            .Background(Theme.ControlFillSecondary)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .AccessibilityHidden();
    }

    /// <summary>Renders a compact horizontal strip of mini agent brand icons with an overflow count.</summary>
    public static Element RenderStrip(
        IReadOnlyList<string> targetIds,
        double iconSize = 14,
        int maxVisible = 4,
        string? automationId = null,
        string? fallbackBadgeLabel = null)
    {
        var items = new List<Element>();
        int shown = Math.Min(maxVisible, targetIds.Count);
        for (int i = 0; i < shown; i++)
        {
            string targetId = targetIds[i];
            if (!string.IsNullOrWhiteSpace(fallbackBadgeLabel) && !HasBrandSvg(targetId))
            {
                items.Add(AurequoTokens.FluentBadge(fallbackBadgeLabel, BadgeTone.Neutral)
                    .ToolTip(FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
            else
            {
                items.Add(RenderMini(targetId, iconSize)
                    .ToolTip(FormatShortTargetName(targetId))
                    .VAlign(VerticalAlignment.Center));
            }
        }

        if (targetIds.Count > maxVisible)
        {
            items.Add(Caption($"+{targetIds.Count - maxVisible}")
                .SemiBold()
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center));
        }

        Element strip = HStack(4, items.ToArray())
            .VAlign(VerticalAlignment.Center);
        return string.IsNullOrWhiteSpace(automationId)
            ? strip
            : strip.AutomationId(automationId);
    }

    /// <summary>Creates a native WinUI <see cref="Microsoft.UI.Xaml.Controls.IconElement"/> for <see cref="MenuFlyoutItem"/> rows.</summary>
    public static Microsoft.UI.Xaml.Controls.IconElement? TryCreateMenuIcon(string? targetId, ElementTheme theme)
    {
        string normalized = (targetId ?? string.Empty).ToLowerInvariant();
        if (TryResolveBrand(normalized, out BrandSpec spec))
        {
            bool isDark = theme == ElementTheme.Dark;
            bool useDarkAsset = spec.InvertLightDark ? !isDark : isDark;
            string fileName = spec.HasLightDarkPair
                ? $"{spec.BaseName}-{(useDarkAsset ? "dark" : "light")}.svg"
                : $"{spec.BaseName}.svg";

            if (GetOrCreateSvgSource(fileName) is { } svgSource)
            {
                return new ImageIcon { Source = svgSource };
            }
        }

        string glyph = normalized.StartsWith("workspace:", StringComparison.Ordinal)
            ? FluentIcons.Folder
            : FluentIcons.Bot;
        return new FontIcon { Glyph = glyph, FontSize = 14 };
    }

    private static bool TryResolveBrand(string normalized, out BrandSpec spec)
    {
        if (normalized.Contains("antigravity", StringComparison.Ordinal))
        {
            spec = new BrandSpec("antigravity", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("codex", StringComparison.Ordinal) || normalized.Contains("openai", StringComparison.Ordinal))
        {
            spec = new BrandSpec("openai", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("copilot", StringComparison.Ordinal))
        {
            spec = new BrandSpec("copilot", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("claude-desktop", StringComparison.Ordinal))
        {
            spec = new BrandSpec("claude-desktop", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("claude", StringComparison.Ordinal))
        {
            spec = new BrandSpec("claude-code", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("cursor", StringComparison.Ordinal) || normalized.Contains("grok", StringComparison.Ordinal))
        {
            spec = new BrandSpec("grok-build", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains("vscode", StringComparison.Ordinal) || normalized.Contains("vs-code", StringComparison.Ordinal))
        {
            spec = new BrandSpec("vscode", HasLightDarkPair: false);
            return true;
        }
        if (normalized.Contains(":agents", StringComparison.Ordinal)
            || normalized.Contains(".agents", StringComparison.Ordinal)
            || normalized.Contains("universal", StringComparison.Ordinal))
        {
            spec = new BrandSpec("universal-agents", HasLightDarkPair: false);
            return true;
        }

        spec = default;
        return false;
    }

    private static Element BuildSvgImage(BrandSpec spec, double iconSize)
    {
        bool initialUseDark = spec.HasLightDarkPair && !spec.InvertLightDark;
        string initialFile = spec.HasLightDarkPair
            ? $"{spec.BaseName}-{(initialUseDark ? "dark" : "light")}.svg"
            : $"{spec.BaseName}.svg";
        string initialSource = ResolveIconUri(initialFile)?.AbsoluteUri ?? string.Empty;

        return Image(initialSource)
            .AccessibilityHidden()
            .Set(img =>
            {
                img.Stretch = Stretch.Uniform;
                var box = ImageBindings.GetOrCreateValue(img);
                box.Spec = spec;
                if (!box.Hooked)
                {
                    box.Hooked = true;
                    img.ActualThemeChanged += (sender, _) =>
                    {
                        if (sender is Image targetImage && ImageBindings.TryGetValue(targetImage, out BrandSpecBox? state))
                        {
                            ApplySvgSource(targetImage, state);
                        }
                    };
                }
                ApplySvgSource(img, box);
            })
            .Size(iconSize, iconSize)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center);
    }

    private static void ApplySvgSource(Image image, BrandSpecBox state)
    {
        bool isDark = image.ActualTheme == ElementTheme.Dark;
        bool useDarkAsset = state.Spec.InvertLightDark ? !isDark : isDark;
        string fileName = state.Spec.HasLightDarkPair
            ? $"{state.Spec.BaseName}-{(useDarkAsset ? "dark" : "light")}.svg"
            : $"{state.Spec.BaseName}.svg";

        if (string.Equals(state.AppliedFile, fileName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SvgImageSource? cachedSource = GetOrCreateSvgSource(fileName);
        if (cachedSource is null)
        {
            return;
        }

        state.AppliedFile = fileName;
        if (!ReferenceEquals(image.Source, cachedSource))
        {
            image.Source = cachedSource;
        }
    }

    private static SvgImageSource? GetOrCreateSvgSource(string fileName)
    {
        Uri? uri = ResolveIconUri(fileName);
        if (uri is null)
        {
            return null;
        }

        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (dispatcher is null)
        {
            return new SvgImageSource(uri)
            {
                RasterizePixelWidth = 64,
                RasterizePixelHeight = 64
            };
        }

        var map = SvgSourceCache.GetOrCreateValue(dispatcher);
        return map.GetOrAdd(fileName, _ => new SvgImageSource(uri)
        {
            RasterizePixelWidth = 64,
            RasterizePixelHeight = 64
        });
    }

    private static Uri? ResolveIconUri(string fileName) =>
        IconUriCache.GetOrAdd(fileName, static name =>
        {
            string fullPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name);
            return File.Exists(fullPath) ? new Uri(fullPath, UriKind.Absolute) : null;
        });
}

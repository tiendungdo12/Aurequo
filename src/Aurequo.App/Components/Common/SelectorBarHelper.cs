using System.Runtime.CompilerServices;
using Aurequo.App.Styling;
using Microsoft.UI;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Wraps native WinUI 3 <see cref="SelectorBar"/> controls in a clearly recessed Fluent 2 segmented track
/// and applies an elevated, crisp bordered pill behind the active <see cref="SelectorBarItem"/> so selected
/// and unselected tabs are unmistakably distinct across Solid, Mica, Mica Alt, Acrylic, and Glass backdrops.
/// </summary>
public static class SelectorBarHelper
{
    private sealed class HookState
    {
        public bool IsHooked;
    }

    private static readonly ConditionalWeakTable<SelectorBar, HookState> HookedBars = new();
    private static readonly ConditionalWeakTable<Border, HookState> HookedTracks = new();
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    /// <summary>
    /// Renders a uniform WinUI 3 segmented button row matching native platform button styles:
    /// selected mode uses <c>AccentButton</c>, unselected modes use standard default <c>Button</c>,
    /// separated cleanly with consistent 6px spacing.
    /// </summary>
    public static Element SegmentedButtons(
        (string Label, string Glyph)[] items,
        int selectedIndex,
        Action<int> onSelectedIndexChanged,
        string automationId,
        string? automationName = null) =>
        SegmentedButtons(
            items.Select(i => (i.Label, (string?)i.Glyph, (Func<bool, Element>?)null)).ToArray(),
            selectedIndex,
            onSelectedIndexChanged,
            automationId,
            automationName);

    /// <summary>
    /// Renders a uniform WinUI 3 segmented button row with optional custom icon factory per tab
    /// (receiving whether the tab is currently selected).
    /// </summary>
    public static Element SegmentedButtons(
        (string Label, string? Glyph, Func<bool, Element>? IconFactory)[] items,
        int selectedIndex,
        Action<int> onSelectedIndexChanged,
        string automationId,
        string? automationName = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(onSelectedIndexChanged);

        var buttons = new Element[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            int idx = i;
            var (label, glyph, iconFactory) = items[i];
            bool isSelected = idx == selectedIndex;

            Element iconElement = iconFactory is not null
                ? iconFactory(isSelected).VAlign(VerticalAlignment.Center)
                : Icon(FontIcon(glyph ?? string.Empty, 12)).VAlign(VerticalAlignment.Center);

            ButtonElement btn = Button(
                HStack(6,
                    iconElement,
                    Caption(label).SemiBold().VAlign(VerticalAlignment.Center))
                    .VAlign(VerticalAlignment.Center),
                () =>
                {
                    if (idx != selectedIndex)
                    {
                        onSelectedIndexChanged(idx);
                    }
                })
                .AutomationId($"{automationId}_Tab_{i}")
                .AutomationName(label);

            if (isSelected)
            {
                btn = btn.AccentButton();
            }

            buttons[i] = btn
                .Padding(12, 6)
                .MinHeight(32)
                .WithKey($"seg:{i}:{(isSelected ? 1 : 0)}");
        }

        var row = HStack(6, buttons)
            .VAlign(VerticalAlignment.Center)
            .AutomationId(automationId);

        if (!string.IsNullOrWhiteSpace(automationName))
        {
            row = row.AutomationName(automationName);
        }

        return row;
    }

    /// <summary>
    /// Wraps <paramref name="selectorBar"/> inside a recessed segmented track container and styles
    /// selected vs unselected <see cref="SelectorBarItem"/>s with crisp visual separation.
    /// </summary>
    public static Element WrapWithFluentTrack(this SelectorBarElement selectorBar)
    {
        ArgumentNullException.ThrowIfNull(selectorBar);

        Element styledBar = selectorBar
            .Padding(0)
            .Set(ApplySelectedItemPill);

        return Border(styledBar)
            .Padding(3)
            .CornerRadius(8)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .Set(ApplyTrackBackground);
    }

    private static void ApplyTrackBackground(Border track)
    {
        var state = HookedTracks.GetOrCreateValue(track);
        if (!state.IsHooked)
        {
            state.IsHooked = true;
            track.Loaded += static (s, _) => UpdateTrackVisuals((Border)s);
            track.ActualThemeChanged += static (s, _) => UpdateTrackVisuals((Border)s);
        }

        UpdateTrackVisuals(track);
    }

    private static void UpdateTrackVisuals(Border track)
    {
        bool isDark = track.ActualTheme == ElementTheme.Dark;
        // High-clarity recessed track well: unmistakably distinct from elevated selected tab pill across Glass/Acrylic/Mica
        track.Background = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(0x28, 0x00, 0x00, 0x00)
            : Windows.UI.Color.FromArgb(0x14, 0x00, 0x00, 0x00));
        track.BorderBrush = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)
            : Windows.UI.Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
    }

    private static void ApplySelectedItemPill(SelectorBar bar)
    {
        var state = HookedBars.GetOrCreateValue(bar);
        if (!state.IsHooked)
        {
            state.IsHooked = true;
            InstallThemeDictionaries(bar);
            bar.Loaded += static (s, _) => UpdateItemVisuals((SelectorBar)s);
            bar.SelectionChanged += static (s, _) => UpdateItemVisuals(s);
            bar.ActualThemeChanged += static (s, _) => UpdateItemVisuals((SelectorBar)s);
        }

        UpdateItemVisuals(bar);
    }

    private static void InstallThemeDictionaries(SelectorBar bar)
    {
        // Note: PART_CommonVisual sits ABOVE text/icon in WinUI 3 SelectorBarItem template and binds
        // SelectorBarItemBackground — keep that key transparent so it NEVER obscures text, while
        // SelectorBarItemBackgroundSelected paints PART_ContainerRoot behind the content.
        var light = new ResourceDictionary
        {
            ["SelectorBarItemBackground"] = TransparentBrush,
            ["SelectorBarItemBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x10, 0x00, 0x00, 0x00)),
            ["SelectorBarItemBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x0A, 0x00, 0x00, 0x00)),
            ["SelectorBarItemBackgroundSelected"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFA, 0xFF, 0xFF, 0xFF)),
            ["SelectorBarItemForeground"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x9E, 0x00, 0x00, 0x00)),
            ["SelectorBarItemForegroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xE4, 0x00, 0x00, 0x00)),
            ["SelectorBarItemForegroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x9E, 0x00, 0x00, 0x00)),
            ["SelectorBarItemForegroundSelected"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xE4, 0x00, 0x00, 0x00)),
            ["SelectorBarItemBorderBrush"] = TransparentBrush,
            ["SelectorBarItemBorderBrushPointerOver"] = TransparentBrush,
            ["SelectorBarItemBorderBrushSelected"] = TransparentBrush,
            ["SelectorBarItemBorderBrushPressed"] = TransparentBrush
        };

        var dark = new ResourceDictionary
        {
            ["SelectorBarItemBackground"] = TransparentBrush,
            ["SelectorBarItemBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
            ["SelectorBarItemBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF)),
            ["SelectorBarItemBackgroundSelected"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x3A, 0x3E)),
            ["SelectorBarItemForeground"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)),
            ["SelectorBarItemForegroundPointerOver"] = new SolidColorBrush(Colors.White),
            ["SelectorBarItemForegroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
            ["SelectorBarItemForegroundSelected"] = new SolidColorBrush(Colors.White),
            ["SelectorBarItemBorderBrush"] = TransparentBrush,
            ["SelectorBarItemBorderBrushPointerOver"] = TransparentBrush,
            ["SelectorBarItemBorderBrushSelected"] = TransparentBrush,
            ["SelectorBarItemBorderBrushPressed"] = TransparentBrush
        };

        bar.Resources.ThemeDictionaries["Light"] = light;
        bar.Resources.ThemeDictionaries["Dark"] = dark;
    }

    private static void UpdateItemVisuals(SelectorBar bar)
    {
        bool isDark = bar.ActualTheme == ElementTheme.Dark;
        Brush selectedFill = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x3A, 0x3E)
            : Windows.UI.Color.FromArgb(0xFA, 0xFF, 0xFF, 0xFF));
        Brush selectedStroke = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF)
            : Windows.UI.Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        Brush primaryFg = new SolidColorBrush(isDark
            ? Colors.White
            : Windows.UI.Color.FromArgb(0xE4, 0x00, 0x00, 0x00));
        Brush secondaryFg = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)
            : Windows.UI.Color.FromArgb(0x9E, 0x00, 0x00, 0x00));

        SelectorBarItem? selected = bar.SelectedItem;
        int count = bar.Items.Count;
        for (int i = 0; i < count; i++)
        {
            SelectorBarItem item = bar.Items[i];
            bool isSelected = ReferenceEquals(item, selected) || item.IsSelected;

            item.CornerRadius = new CornerRadius(6);
            item.Padding = new Thickness(12, 6, 12, 6);
            item.Margin = new Thickness(
                left: i == 0 ? 0 : 2,
                top: 0,
                right: i == count - 1 ? 0 : 2,
                bottom: 0);
            item.BorderThickness = new Thickness(1);

            if (isSelected)
            {
                item.Background = selectedFill;
                item.BorderBrush = selectedStroke;
                item.Foreground = primaryFg;
            }
            else
            {
                item.Background = TransparentBrush;
                item.BorderBrush = TransparentBrush;
                item.Foreground = secondaryFg;
            }
        }
    }
}

using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;
using Windows.UI.ViewManagement;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Alignment mode for trailing content inside a pure-Reactor <see cref="FluentSettingsControls.FluentCard"/>.</summary>
public enum FluentContentAlignment
{
    /// <summary>Places content on the right side of the header/description row.</summary>
    Right,

    /// <summary>Places content below the header/description row, stretched horizontally.</summary>
    Vertical
}

/// <summary>
/// Lightweight, 100% pure <c>Microsoft.UI.Reactor</c> Fluent Settings cards and lazy expanders.
/// Replaces heavy third-party <c>CommunityToolkit.WinUI.Controls.SettingsControls</c> templates
/// so non-clickable cards use plain <see cref="Microsoft.UI.Xaml.Controls.Border"/> hosts (zero
/// hover VisualState churn during wheel scrolling) and collapsed expanders mount zero hidden children.
/// </summary>
public static class FluentSettingsControls
{
    /// <summary>Creates a lightweight Fluent settings card.</summary>
    public static Element FluentCard(
        string header,
        string? description = null,
        Element? headerIcon = null,
        Element? content = null,
        FluentContentAlignment contentAlignment = FluentContentAlignment.Right,
        bool isClickEnabled = false,
        Action? onClick = null,
        string? actionIconToolTip = null,
        bool isEnabled = true,
        bool embedded = false,
        string? automationId = null,
        string? key = null)
    {
        Element titleStack = VStack(2,
            Body(header),
            string.IsNullOrWhiteSpace(description)
                ? null
                : Caption(description)
                    .Foreground(Theme.SecondaryText)
                    .TextWrapping(TextWrapping.Wrap))
            .VAlign(VerticalAlignment.Center);

        Element innerBody;
        if (contentAlignment == FluentContentAlignment.Vertical)
        {
            Element headerRow = headerIcon is not null
                ? Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                    Border(headerIcon)
                        .Width(20)
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 16, 0)
                        .Grid(0, 0),
                    titleStack.Grid(0, 1))
                : titleStack;

            innerBody = VStack(10,
                headerRow,
                content?.HAlign(HorizontalAlignment.Stretch))
                .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            Element? trailing = isClickEnabled
                ? HStack(8,
                    content,
                    FluentGlyph(FluentIcons.OpenWindow, 14, Theme.SecondaryText))
                    .VAlign(VerticalAlignment.Center)
                : content?.VAlign(VerticalAlignment.Center);

            Element textBlock = trailing is not null
                ? titleStack.Margin(0, 0, 16, 0)
                : titleStack;

            if (headerIcon is not null)
            {
                innerBody = Grid(
                    [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    [GridSize.Auto],
                    Border(headerIcon)
                        .Width(20)
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center)
                        .Margin(0, 0, 16, 0)
                        .Grid(0, 0),
                    textBlock.Grid(0, 1),
                    trailing?.Grid(0, 2));
            }
            else
            {
                innerBody = Grid(
                    [GridSize.Star(), GridSize.Auto],
                    [GridSize.Auto],
                    textBlock.Grid(0, 0),
                    trailing?.Grid(0, 1));
            }
        }

        Element host;
        if (isClickEnabled && onClick is not null)
        {
            var button = Button(innerBody, onClick)
                .Padding(16, 14)
                .MinHeight(66)
                .CornerRadius(4)
                .Background(Theme.CardBackground)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .IsEnabled(isEnabled)
                .Opacity(isEnabled ? 1.0 : 0.55)
                .Set(static b => b.UseLayoutRounding = true)
                .AutomationName(header);

            if (!string.IsNullOrWhiteSpace(actionIconToolTip))
            {
                button = button.ToolTip(actionIconToolTip);
            }

            host = button;
        }
        else
        {
            var border = embedded
                ? Border(innerBody)
                    .Padding(16, 12)
                    .MinHeight(52)
                    .Background(Theme.Ref("SystemControlTransparentBrush"))
                : Border(innerBody)
                    .Padding(16, 14)
                    .MinHeight(66)
                    .CornerRadius(4)
                    .Background(Theme.CardBackground)
                    .BorderBrush(Theme.CardStroke)
                    .BorderThickness(1);

            host = border
                .HAlign(HorizontalAlignment.Stretch)
                .Opacity(isEnabled ? 1.0 : 0.55)
                .IsHitTestVisible(isEnabled)
                .Set(static b => b.UseLayoutRounding = true);
        }

        if (!string.IsNullOrWhiteSpace(automationId))
        {
            host = host.AutomationId(automationId);
        }

        if (!string.IsNullOrWhiteSpace(key))
        {
            host = host.WithKey(key);
        }

        return host;
    }

    /// <summary>
    /// Creates a lightweight Fluent settings expander that lazily mounts its child items
    /// only when <paramref name="isExpanded"/> is <see langword="true"/>.
    /// </summary>
    public static Element FluentExpander(
        string header,
        string? description = null,
        Element? headerIcon = null,
        Element? content = null,
        bool isExpanded = false,
        Action<bool>? onExpandedChanged = null,
        Element?[]? items = null,
        string? toolTip = null,
        string? automationId = null)
    {
        Element[] activeItems = items?.Where(static x => x is not null).Select(static x => x!).ToArray() ?? [];
        void Toggle() => onExpandedChanged?.Invoke(!isExpanded);

        Element titleStack = VStack(2,
            Body(header),
            string.IsNullOrWhiteSpace(description)
                ? null
                : Caption(description)
                    .Foreground(Theme.SecondaryText)
                    .TextWrapping(TextWrapping.Wrap))
            .VAlign(VerticalAlignment.Center);

        Element headerAndIcon = headerIcon is not null
            ? Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                Border(headerIcon)
                    .Width(20)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(0, 0, 16, 0)
                    .Grid(0, 0),
                titleStack.Grid(0, 1))
            : titleStack;

        var headerButton = Button(headerAndIcon, Toggle)
            .SubtleButton()
            .Set(ApplyNeutralExpanderFeedback)
            .BorderThickness(0)
            .CornerRadius(0)
            .Padding(16, 14)
            .MinHeight(66)
            .HAlign(HorizontalAlignment.Stretch)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .AutomationName(header);

        if (!string.IsNullOrWhiteSpace(automationId))
        {
            headerButton = headerButton.AutomationId($"{automationId}_HeaderButton");
        }

        var chevronButton = Button(
                FluentGlyph(isExpanded ? FluentIcons.ChevronUp : FluentIcons.ChevronDown, 12, Theme.SecondaryText)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center),
                Toggle)
            .SubtleButton()
            .Set(ApplyNeutralExpanderFeedback)
            .BorderThickness(0)
            .CornerRadius(4)
            .Padding(10, 8)
            .Margin(0, 0, 8, 0)
            .VAlign(VerticalAlignment.Center)
            .AutomationName(header);

        if (!string.IsNullOrWhiteSpace(automationId))
        {
            chevronButton = chevronButton.AutomationId($"{automationId}_Toggle");
        }

        // One hit-test surface across the whole header, including gaps and independent actions.
        // The first layer paints behind all children and never participates in hit testing.
        var headerRow = Grid([GridSize.Star()], [GridSize.Star()],
                Border().IsHitTestVisible(false).Grid(0, 0),
                Grid(
            [GridSize.Star(), GridSize.Auto, GridSize.Auto],
            [GridSize.Auto],
            headerButton.Grid(0, 0),
            content is not null
                ? Border(content)
                    .VAlign(VerticalAlignment.Center)
                    .Margin(8, 0, 4, 0)
                    .Grid(0, 1)
                : null,
            chevronButton.Grid(0, 2)).Grid(0, 0))
            .Background(Theme.Ref("SystemControlTransparentBrush"))
            .OnMount(static element => AttachHeaderHover((Grid)element));

        Element? body = null;
        if (isExpanded && activeItems.Length > 0)
        {
            var bodyChildren = new List<Element>(activeItems.Length * 2);
            foreach (var item in activeItems)
            {
                bodyChildren.Add(Border().Height(1).Background(Theme.DividerStroke).HAlign(HorizontalAlignment.Stretch));
                bodyChildren.Add(item);
            }

            body = Border(VStack(0, bodyChildren.ToArray()).HAlign(HorizontalAlignment.Stretch))
                .Background(Theme.Ref("CardBackgroundFillColorSecondaryBrush"))
                .CornerRadius(0, 0, 4, 4)
                .HAlign(HorizontalAlignment.Stretch);
        }

        // Keep the header (including focus) and transition host stable. Only the body
        // enters the native tree on expansion; collapsed content still costs no layout.
        var bodyHost = Grid([GridSize.Star()], [GridSize.Auto], body)
            .OnMount(static panel => ((Grid)panel).ChildrenTransitions = new TransitionCollection
            {
                new EntranceThemeTransition { FromVerticalOffset = 8, IsStaggeringEnabled = false }
            });

        var container = Border(VStack(0, headerRow, bodyHost).HAlign(HorizontalAlignment.Stretch))
            .CornerRadius(4)
            .Background(Theme.CardBackground)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(static b => b.UseLayoutRounding = true);

        if (!string.IsNullOrWhiteSpace(toolTip))
        {
            container = container.ToolTip(toolTip);
        }

        if (!string.IsNullOrWhiteSpace(automationId))
        {
            container = container.AutomationId(automationId);
        }

        return container;
    }

    private static readonly AccessibilitySettings Accessibility = new();
    private static readonly UISettings SystemColors = new();

    private static void AttachHeaderHover(Grid header)
    {
        bool hovered = false;
        void Paint()
        {
            if (header.Children.Count == 0 || header.Children[0] is not Border surface)
                return;

            bool highContrast = Accessibility.HighContrast;
            bool dark = header.ActualTheme == ElementTheme.Dark;
            surface.CornerRadius = new CornerRadius(3, 3, 0, 0);
            // Use a system foreground outline in High Contrast rather than putting
            // a selection fill behind controls whose foregrounds have not changed.
            surface.Background = hovered && !highContrast
                ? new SolidColorBrush(dark ? Color.FromArgb(0x0F, 255, 255, 255) : Color.FromArgb(0x09, 0, 0, 0))
                : null;
            surface.BorderBrush = hovered && highContrast
                ? new SolidColorBrush(SystemColors.GetColorValue(UIColorType.Foreground))
                : null;
        }

        // Keep the stroke geometry fixed so moving the pointer never triggers layout.
        header.Loaded += (_, _) =>
        {
            if (header.Children[0] is Border surface)
                surface.BorderThickness = new Thickness(1);
            Paint();
        };
        header.Unloaded += (_, _) => { hovered = false; Paint(); };
        header.ActualThemeChanged += (_, _) => Paint();
        header.PointerEntered += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
                return;
            hovered = true;
            Paint();
        };
        header.PointerExited += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
                return;
            hovered = false;
            Paint();
        };
    }

    private static void ApplyNeutralExpanderFeedback(Button button)
    {
        // The row owns hover; the native buttons still own pressed and keyboard focus feedback.
        var themes = button.Resources.ThemeDictionaries;
        if (themes.ContainsKey("Light"))
        {
            return;
        }

        themes["Light"] = CreateFeedback(0x00, 0x06);
        themes["Dark"] = CreateFeedback(0xFF, 0x0A);
        themes["HighContrast"] = new ResourceDictionary
        {
            ["SubtleButtonBackgroundPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };

        static ResourceDictionary CreateFeedback(byte gray, byte pressAlpha) => new()
        {
            ["SubtleButtonBackgroundPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            ["SubtleButtonBackgroundPressed"] = new SolidColorBrush(Color.FromArgb(pressAlpha, gray, gray, gray))
        };
    }
}

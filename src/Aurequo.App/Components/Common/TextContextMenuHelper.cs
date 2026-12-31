using System.Runtime.CompilerServices;
using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Replaces WinUI's default non-animated <c>TextCommandBarFlyout</c> on selectable <see cref="TextBlock"/>
/// and <see cref="RichTextBlock"/> controls with a native Windows 11 <see cref="MenuFlyout"/> that plays
/// the standard Fluent slide-open entrance animation (both with and without text selection) and stays
/// synchronized with live EN/VI localization.
/// </summary>
public static class TextContextMenuHelper
{
    private sealed class MenuConfig
    {
        public bool IsHooked;
        public string? Language;
        public Func<string> GetSelectedText = static () => string.Empty;
        public Action SelectAll = static () => { };
        public string? CopyFullLabel;
        public Action? OnCopyFull;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, MenuConfig> Configs = new();

    /// <summary>
    /// Attaches a smooth WinUI 11 <see cref="MenuFlyout"/> to a selectable <see cref="RichTextBlock"/>.
    /// </summary>
    public static void Attach(
        RichTextBlock richTextBlock,
        string? language,
        string? copyFullLabel = null,
        Action? onCopyFull = null)
    {
        ArgumentNullException.ThrowIfNull(richTextBlock);

        // Disable WinUI's built-in non-animated TextCommandBarFlyout for both right-click and selection popups.
        richTextBlock.ContextFlyout = null;
        richTextBlock.SelectionFlyout = null;

        AttachCore(
            richTextBlock,
            language,
            () => richTextBlock.SelectedText ?? string.Empty,
            () => richTextBlock.SelectAll(),
            copyFullLabel,
            onCopyFull);
    }

    /// <summary>
    /// Attaches a smooth WinUI 11 <see cref="MenuFlyout"/> to a selectable <see cref="TextBlock"/>.
    /// </summary>
    public static void Attach(
        TextBlock textBlock,
        string? language,
        string? copyFullLabel = null,
        Action? onCopyFull = null)
    {
        ArgumentNullException.ThrowIfNull(textBlock);

        // Disable WinUI's built-in non-animated TextCommandBarFlyout for both right-click and selection popups.
        textBlock.ContextFlyout = null;
        textBlock.SelectionFlyout = null;

        AttachCore(
            textBlock,
            language,
            () => textBlock.SelectedText ?? string.Empty,
            () => textBlock.SelectAll(),
            copyFullLabel,
            onCopyFull);
    }

    /// <summary>
    /// Builds the current localized WinUI 11 <see cref="MenuFlyout"/> for <paramref name="element"/>.
    /// Exposed internally for UI tests to verify menu structure and actions deterministically.
    /// </summary>
    internal static MenuFlyout? TryBuildFlyout(FrameworkElement element)
    {
        if (!Configs.TryGetValue(element, out MenuConfig? config))
        {
            return null;
        }

        return BuildFlyout(element, config);
    }

    private static void AttachCore(
        FrameworkElement element,
        string? language,
        Func<string> getSelectedText,
        Action selectAll,
        string? copyFullLabel,
        Action? onCopyFull)
    {
        MenuConfig config = Configs.GetOrCreateValue(element);
        config.Language = language;
        config.GetSelectedText = getSelectedText;
        config.SelectAll = selectAll;
        config.CopyFullLabel = copyFullLabel;
        config.OnCopyFull = onCopyFull;

        if (!config.IsHooked)
        {
            config.IsHooked = true;
            element.ContextRequested += OnContextRequested;
        }
    }

    private static void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement fe || !Configs.TryGetValue(fe, out MenuConfig? config))
        {
            return;
        }

        args.Handled = true;
        MenuFlyout flyout = BuildFlyout(fe, config);

        var options = new FlyoutShowOptions
        {
            ShowMode = FlyoutShowMode.Standard
        };

        if (args.TryGetPosition(fe, out Point point))
        {
            options.Position = point;
        }

        flyout.ShowAt(fe, options);
    }

    private static MenuFlyout BuildFlyout(FrameworkElement host, MenuConfig config)
    {
        string? lang = config.Language;
        string selectedText = config.GetSelectedText();

        var flyout = new MenuFlyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft
        };

        if (!string.IsNullOrEmpty(selectedText))
        {
            string copyLabel = AppStrings.Get(lang, "Common.Copy");
            var copyItem = new MenuFlyoutItem
            {
                Text = copyLabel,
                Icon = new FontIcon { Glyph = FluentIcons.Copy, FontSize = 14 },
                KeyboardAcceleratorTextOverride = "Ctrl+C"
            };
            AutomationProperties.SetAutomationId(copyItem, "TextCtx_Copy");
            AutomationProperties.SetName(copyItem, copyLabel);
            string capturedSelection = selectedText;
            copyItem.Click += (_, _) => TryCopyToClipboard(capturedSelection);
            flyout.Items.Add(copyItem);
        }

        string selectAllLabel = AppStrings.Get(lang, "Common.SelectAll");
        var selectAllItem = new MenuFlyoutItem
        {
            Text = selectAllLabel,
            Icon = new FontIcon { Glyph = FluentIcons.SelectAll, FontSize = 14 },
            KeyboardAcceleratorTextOverride = "Ctrl+A"
        };
        AutomationProperties.SetAutomationId(selectAllItem, "TextCtx_SelectAll");
        AutomationProperties.SetName(selectAllItem, selectAllLabel);
        selectAllItem.Click += (_, _) =>
        {
            try
            {
                config.SelectAll();
            }
            catch
            {
                // Best-effort text selection
            }
        };
        flyout.Items.Add(selectAllItem);

        if (config.OnCopyFull is { } onCopyFull && !string.IsNullOrWhiteSpace(config.CopyFullLabel))
        {
            flyout.Items.Add(new MenuFlyoutSeparator());

            var copyFullItem = new MenuFlyoutItem
            {
                Text = config.CopyFullLabel,
                Icon = new FontIcon { Glyph = FluentIcons.Document, FontSize = 14 }
            };
            AutomationProperties.SetAutomationId(copyFullItem, "TextCtx_CopyFull");
            AutomationProperties.SetName(copyFullItem, config.CopyFullLabel);
            copyFullItem.Click += (_, _) => onCopyFull();
            flyout.Items.Add(copyFullItem);
        }

        return flyout;
    }

    private static void TryCopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch
        {
        }
    }
}

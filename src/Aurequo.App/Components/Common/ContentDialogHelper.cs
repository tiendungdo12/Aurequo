using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Helpers for pure WinUI 3 <see cref="ContentDialog"/> instances rendered via Reactor:
/// safely wires native <see cref="ContentDialog.PrimaryButtonClick"/> exactly once per dialog
/// instance, tags native primary/close buttons with stable <c>AutomationId</c>s, and applies
/// clean maximum dialog width overrides.
/// </summary>
public static class ContentDialogHelper
{
    private sealed class HookState
    {
        public bool IsHooked;
        public Action<ContentDialogButtonClickEventArgs>? OnPrimaryClick;
        public string? PrimaryAutomationId;
        public double? MinWidth;
        public double? MaxWidth;
        public double? MaxHeight;
    }

    private static readonly ConditionalWeakTable<ContentDialog, HookState> HookedDialogs = new();

    /// <summary>
    /// Attaches native primary-button handling, optional dialog width/height overrides, and button AutomationIds
    /// idempotently on a Reactor <see cref="ContentDialogElement"/>.
    /// </summary>
    public static ContentDialogElement ConfigureNativeFooter(
        this ContentDialogElement dialogElement,
        Action<ContentDialogButtonClickEventArgs> onPrimaryButtonClick,
        string? primaryButtonAutomationId = null,
        double? maxWidth = 660,
        double? maxHeight = 860,
        double? minWidth = null)
    {
        ArgumentNullException.ThrowIfNull(dialogElement);
        ArgumentNullException.ThrowIfNull(onPrimaryButtonClick);

        return dialogElement.Set(dialog =>
        {
            var state = HookedDialogs.GetOrCreateValue(dialog);
            state.OnPrimaryClick = onPrimaryButtonClick;
            state.PrimaryAutomationId = primaryButtonAutomationId;

            if (minWidth is { } minW && state.MinWidth != minW)
            {
                state.MinWidth = minW;
                dialog.Resources["ContentDialogMinWidth"] = minW;
                dialog.MinWidth = minW;
            }

            if (maxWidth is { } width && state.MaxWidth != width)
            {
                state.MaxWidth = width;
                dialog.Resources["ContentDialogMaxWidth"] = width;
            }

            if (maxHeight is { } height && state.MaxHeight != height)
            {
                state.MaxHeight = height;
                dialog.Resources["ContentDialogMaxHeight"] = height;
            }

            if (!state.IsHooked)
            {
                state.IsHooked = true;
                dialog.PrimaryButtonClick += (sender, args) =>
                {
                    if (HookedDialogs.TryGetValue(sender, out HookState? current))
                    {
                        current.OnPrimaryClick?.Invoke(args);
                    }
                };
                dialog.Opened += (sender, _) =>
                {
                    SyncDialogTheme(sender);
                    if (HookedDialogs.TryGetValue(sender, out HookState? current))
                    {
                        TagNativeButtons(sender, current.PrimaryAutomationId);
                    }
                };
            }

            SyncDialogTheme(dialog);
            TagNativeButtons(dialog, state.PrimaryAutomationId);
        });
    }

    private static void SyncDialogTheme(ContentDialog dialog)
    {
        if (dialog.XamlRoot?.Content is FrameworkElement host && host.ActualTheme != ElementTheme.Default)
        {
            if (dialog.RequestedTheme != host.ActualTheme)
            {
                dialog.RequestedTheme = host.ActualTheme;
            }
        }
    }

    private static void TagNativeButtons(ContentDialog dialog, string? primaryAutomationId)
    {
        if (string.IsNullOrWhiteSpace(primaryAutomationId))
        {
            return;
        }

        if (FindDescendantByName<Button>(dialog, "PrimaryButton") is { } primaryButton)
        {
            AutomationProperties.SetAutomationId(primaryButton, primaryAutomationId);
            if (!string.IsNullOrEmpty(primaryButton.Content?.ToString()))
            {
                AutomationProperties.SetName(primaryButton, primaryButton.Content.ToString());
            }
        }
    }

    private static T? FindDescendantByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            if (FindDescendantByName<T>(child, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}

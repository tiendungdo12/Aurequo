using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

/// <summary>Inputs for a compact flat overflow menu.</summary>
/// <param name="AutomationId">Stable automation identifier for the menu button.</param>
/// <param name="AccessibleName">Accessible name and tooltip for the button.</param>
/// <param name="Items">The menu commands to display.</param>
/// <param name="ItemAutomationIds">Optional automation identifiers applied to each native MenuFlyoutItem.</param>
/// <param name="Subtle">Renders the overflow trigger with the Subtle button style.</param>
/// <param name="ItemAgentIconTargetIds">Optional agent target IDs per MenuFlyoutItem to render real brand icons inside the flyout.</param>
public sealed record OverflowMenuProps(
    string AutomationId,
    string AccessibleName,
    IReadOnlyList<Microsoft.UI.Reactor.Core.MenuFlyoutItemBase> Items,
    IReadOnlyList<string>? ItemAutomationIds = null,
    bool Subtle = false,
    IReadOnlyList<string?>? ItemAgentIconTargetIds = null);

/// <summary>Base descriptor for hierarchical 1- or 2-level WinUI overflow menus.</summary>
public abstract record OverflowMenuEntry;

/// <summary>Leaf command inside a hierarchical <see cref="OverflowMenu"/> or submenu.</summary>
public sealed record OverflowMenuAction(
    string Text,
    Action OnClick,
    string? AutomationId = null,
    string? Glyph = null,
    string? AgentIconTargetId = null,
    bool IsEnabled = true,
    bool IsDestructive = false) : OverflowMenuEntry;

/// <summary>Cascading 2nd-level <see cref="MenuFlyoutSubItem"/> inside a hierarchical <see cref="OverflowMenu"/>.</summary>
public sealed record OverflowMenuSubMenu(
    string Text,
    IReadOnlyList<OverflowMenuAction> Children,
    string? AutomationId = null,
    string? Glyph = null,
    bool IsEnabled = true) : OverflowMenuEntry;

/// <summary>Visual separator inside a hierarchical <see cref="OverflowMenu"/>.</summary>
public sealed record OverflowMenuSeparator() : OverflowMenuEntry;

/// <summary>Renders a shared ellipsis button backed by a native WinUI 1- or 2-level menu flyout.</summary>
public static class OverflowMenu
{
    private sealed record FlyoutMetadata(
        IReadOnlyList<string>? ItemAutomationIds,
        IReadOnlyList<string?>? ItemAgentIconTargetIds);

    private sealed class HierarchicalFlyoutState(IReadOnlyList<OverflowMenuEntry> entries)
    {
        public IReadOnlyList<OverflowMenuEntry> Entries { get; set; } = entries;
        public ElementTheme? LastTheme { get; set; }
    }

    private static readonly ConditionalWeakTable<FlyoutBase, Button> HookedFlyouts = new();
    private static readonly ConditionalWeakTable<MenuFlyout, Button> HookedHierarchicalFlyouts = new();

    /// <summary>Creates a labelled overflow menu using a consistent standard WinUI button.</summary>
    public static Element Render(OverflowMenuProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        var metadata = new FlyoutMetadata(props.ItemAutomationIds, props.ItemAgentIconTargetIds);
        var buttonElement = (props.Subtle ? Button("…").SubtleButton() : Button("…"))
            .Set(button =>
            {
                button.Tag = metadata;
                EnsureFlyoutHooked(button);
                ApplyMenuAccessibility(button);
            })
            .ToolTip(props.AccessibleName)
            .AutomationName(props.AccessibleName)
            .AutomationId(props.AutomationId);

        return buttonElement
            .WithFlyout(MenuItems(props.Items.ToArray()))
            .OnMount(element =>
            {
                if (element is Button button)
                {
                    button.Loaded += (_, _) =>
                    {
                        EnsureFlyoutHooked(button);
                        ApplyMenuAccessibility(button);
                    };
                    button.Click += (_, _) =>
                    {
                        EnsureFlyoutHooked(button);
                        ApplyMenuAccessibility(button);
                    };
                    EnsureFlyoutHooked(button);
                    ApplyMenuAccessibility(button);
                }
            });
    }

    /// <summary>Creates a compact overflow menu supporting 2-level <see cref="MenuFlyoutSubItem"/> cascades in pure Reactor.</summary>
    public static Element RenderHierarchical(
        string automationId,
        string accessibleName,
        IReadOnlyList<OverflowMenuEntry> entries,
        bool subtle = false,
        bool useCenteredIcon = false)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var trigger = useCenteredIcon
            ? Button(Icon(FontIcon("\uE712"))) // Fluent More glyph, not a baseline-aligned text ellipsis.
                .MinWidth(36).MinHeight(36).Padding(0)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .VerticalContentAlignment(VerticalAlignment.Center)
            : Button("…");

        return (subtle ? trigger.SubtleButton() : trigger)
            .Set(button =>
            {
                if (button.Flyout is not MenuFlyout menuFlyout)
                {
                    menuFlyout = new MenuFlyout();
                    button.Flyout = menuFlyout;
                }

                if (button.Tag is HierarchicalFlyoutState state)
                {
                    state.Entries = entries;
                }
                else
                {
                    state = new HierarchicalFlyoutState(entries);
                    button.Tag = state;
                }

                if (!HookedHierarchicalFlyouts.TryGetValue(menuFlyout, out _))
                {
                    HookedHierarchicalFlyouts.Add(menuFlyout, button);
                    menuFlyout.Opening += (sender, _) =>
                    {
                        if (sender is MenuFlyout flyout
                            && HookedHierarchicalFlyouts.TryGetValue(flyout, out Button? owner)
                            && owner.Tag is HierarchicalFlyoutState currentState)
                        {
                            PopulateHierarchicalMenu(flyout, currentState, owner.ActualTheme, forceRebuild: false);
                        }
                    };
                }

                PopulateHierarchicalMenu(menuFlyout, state, button.ActualTheme, forceRebuild: true);
            })
            .ToolTip(accessibleName)
            .AutomationName(accessibleName)
            .AutomationId(automationId);
    }

    private static void PopulateHierarchicalMenu(
        MenuFlyout flyout,
        HierarchicalFlyoutState state,
        ElementTheme theme,
        bool forceRebuild)
    {
        if (!forceRebuild && state.LastTheme == theme && flyout.Items.Count > 0)
        {
            return;
        }

        state.LastTheme = theme;
        flyout.Items.Clear();

        foreach (OverflowMenuEntry entry in state.Entries)
        {
            switch (entry)
            {
                case OverflowMenuSeparator:
                    flyout.Items.Add(new MenuFlyoutSeparator());
                    break;

                case OverflowMenuSubMenu sub:
                    var subItem = new MenuFlyoutSubItem
                    {
                        Text = sub.Text,
                        IsEnabled = sub.IsEnabled && sub.Children.Count > 0
                    };
                    if (!string.IsNullOrWhiteSpace(sub.Glyph))
                    {
                        subItem.Icon = new FontIcon { Glyph = sub.Glyph, FontSize = 14 };
                    }
                    if (!string.IsNullOrWhiteSpace(sub.AutomationId))
                    {
                        AutomationProperties.SetAutomationId(subItem, sub.AutomationId);
                    }
                    AutomationProperties.SetName(subItem, sub.Text);

                    foreach (OverflowMenuAction child in sub.Children)
                    {
                        subItem.Items.Add(BuildNativeMenuItem(child, theme));
                    }

                    flyout.Items.Add(subItem);
                    break;

                case OverflowMenuAction action:
                    flyout.Items.Add(BuildNativeMenuItem(action, theme));
                    break;
            }
        }
    }

    private static MenuFlyoutItem BuildNativeMenuItem(OverflowMenuAction action, ElementTheme theme)
    {
        var item = new MenuFlyoutItem
        {
            Text = action.Text,
            IsEnabled = action.IsEnabled
        };

        if (!string.IsNullOrWhiteSpace(action.AgentIconTargetId)
            && AgentBrandIcon.TryCreateMenuIcon(action.AgentIconTargetId, theme) is { } brandIcon)
        {
            item.Icon = brandIcon;
        }
        else if (!string.IsNullOrWhiteSpace(action.Glyph))
        {
            item.Icon = new FontIcon { Glyph = action.Glyph, FontSize = 14 };
        }

        if (!string.IsNullOrWhiteSpace(action.AutomationId))
        {
            AutomationProperties.SetAutomationId(item, action.AutomationId);
        }
        AutomationProperties.SetName(item, action.Text);

        if (action.IsDestructive)
        {
            ApplyCriticalForeground(item);
        }

        item.Click += (_, _) => action.OnClick();
        return item;
    }

    private static void EnsureFlyoutHooked(Button button)
    {
        if (button.Flyout is FlyoutBase flyout && !HookedFlyouts.TryGetValue(flyout, out _))
        {
            HookedFlyouts.Add(flyout, button);
            flyout.Opened += (sender, _) =>
            {
                if (sender is FlyoutBase f && HookedFlyouts.TryGetValue(f, out Button? owner))
                {
                    ApplyMenuAccessibility(owner);
                }
            };
        }
    }

    private static void ApplyMenuAccessibility(Button button)
    {
        if (button.Flyout is not MenuFlyout menuFlyout
            || button.Tag is not FlyoutMetadata metadata)
        {
            return;
        }

        var nativeItems = menuFlyout.Items.OfType<MenuFlyoutItem>().ToArray();
        IReadOnlyList<string>? itemAutomationIds = metadata.ItemAutomationIds;
        IReadOnlyList<string?>? iconTargets = metadata.ItemAgentIconTargetIds;
        int limit = itemAutomationIds is not null
            ? Math.Min(nativeItems.Length, itemAutomationIds.Count)
            : nativeItems.Length;

        for (int index = 0; index < limit; index++)
        {
            var menuItem = nativeItems[index];
            string? autoId = itemAutomationIds is not null && index < itemAutomationIds.Count
                ? itemAutomationIds[index]
                : null;
            if (!string.IsNullOrWhiteSpace(autoId))
            {
                AutomationProperties.SetAutomationId(menuItem, autoId);
            }

            AutomationProperties.SetName(menuItem, menuItem.Text);

            if (iconTargets is not null
                && index < iconTargets.Count
                && !string.IsNullOrWhiteSpace(iconTargets[index])
                && AgentBrandIcon.TryCreateMenuIcon(iconTargets[index], button.ActualTheme) is { } brandIcon)
            {
                menuItem.Icon = brandIcon;
            }

            bool isRemove = (autoId?.Contains("_Remove_", StringComparison.OrdinalIgnoreCase) ?? false)
                || string.Equals(menuItem.Text, "Remove", StringComparison.Ordinal)
                || string.Equals(menuItem.Text, "Gỡ bỏ", StringComparison.Ordinal)
                || string.Equals(menuItem.Text, "Delete", StringComparison.Ordinal)
                || string.Equals(menuItem.Text, "Xóa", StringComparison.Ordinal);
            if (isRemove)
            {
                ApplyCriticalForeground(menuItem);
            }
        }
    }

    private static void ApplyCriticalForeground(MenuFlyoutItem menuItem)
    {
        if (Application.Current.Resources.TryGetValue("SystemFillColorCriticalBrush", out object? criticalResource)
            && criticalResource is Brush criticalBrush)
        {
            menuItem.Foreground = criticalBrush;
        }
    }
}
using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Describes a context-menu action constructed lazily only when the user invokes the menu.
/// </summary>
public readonly record struct LazyContextMenuItem(
    string Text,
    Action OnInvoke,
    string? IconGlyph = null,
    bool IsEnabled = true,
    bool IsDestructive = false);

/// <summary>
/// Ensures right-clicking a selectable list row selects that row before its context flyout opens,
/// handling both pointer <c>RightTapped</c> and keyboard context-menu invocation, and supports
/// zero-overhead lazy <see cref="MenuFlyout"/> creation on <c>ContextRequested</c>.
/// </summary>
public static class RightClickSelectHelper
{
    private sealed class ActionHolder
    {
        public bool IsRightTapHooked;
        public bool IsContextRequestedHooked;
        public Action? OnSelect;
        public Func<IReadOnlyList<LazyContextMenuItem>>? ItemsFactory;
    }

    private sealed class FlyoutHookMarker;

    private static readonly ConditionalWeakTable<Button, ActionHolder> HookedButtons = new();
    private static readonly ConditionalWeakTable<FlyoutBase, FlyoutHookMarker> HookedFlyouts = new();

    /// <summary>
    /// Attaches right-click/context-menu auto-selection onto <paramref name="buttonElement"/>.
    /// </summary>
    public static ButtonElement SelectOnRightClick(this ButtonElement buttonElement, Action onSelect)
    {
        ArgumentNullException.ThrowIfNull(buttonElement);
        ArgumentNullException.ThrowIfNull(onSelect);
        return buttonElement.Set(button => Attach(button, onSelect));
    }

    /// <summary>
    /// Selects the row on right-click or context-menu key and builds the <see cref="MenuFlyout"/>
    /// lazily inside <see cref="UIElement.ContextRequested"/> instead of eagerly per row mount.
    /// </summary>
    public static ButtonElement LazyContextMenu(
        this ButtonElement buttonElement,
        Action onSelect,
        Func<IReadOnlyList<LazyContextMenuItem>>? itemsFactory)
    {
        ArgumentNullException.ThrowIfNull(buttonElement);
        ArgumentNullException.ThrowIfNull(onSelect);
        return buttonElement.Set(button => AttachLazyContextMenu(button, onSelect, itemsFactory));
    }

    private static void Attach(Button button, Action onSelect)
    {
        var holder = HookedButtons.GetOrCreateValue(button);
        holder.OnSelect = onSelect;

        if (!holder.IsRightTapHooked)
        {
            holder.IsRightTapHooked = true;
            button.RightTapped += static (sender, _) =>
            {
                if (sender is Button btn && HookedButtons.TryGetValue(btn, out ActionHolder? current))
                {
                    current.OnSelect?.Invoke();
                }
            };
        }

        if (button.ContextFlyout is { } flyout && !HookedFlyouts.TryGetValue(flyout, out _))
        {
            HookedFlyouts.Add(flyout, new FlyoutHookMarker());
            flyout.Opening += static (sender, _) =>
            {
                if (sender is FlyoutBase f && f.Target is Button btn && HookedButtons.TryGetValue(btn, out ActionHolder? current))
                {
                    current.OnSelect?.Invoke();
                }
            };
        }
    }

    private static void AttachLazyContextMenu(
        Button button,
        Action onSelect,
        Func<IReadOnlyList<LazyContextMenuItem>>? itemsFactory)
    {
        var holder = HookedButtons.GetOrCreateValue(button);
        holder.OnSelect = onSelect;
        holder.ItemsFactory = itemsFactory;

        if (holder.IsContextRequestedHooked)
        {
            return;
        }

        holder.IsContextRequestedHooked = true;
        button.ContextRequested += static (sender, args) =>
        {
            if (sender is not Button btn || !HookedButtons.TryGetValue(btn, out ActionHolder? current))
            {
                return;
            }

            current.OnSelect?.Invoke();

            if (current.ItemsFactory is not { } factory)
            {
                return;
            }

            IReadOnlyList<LazyContextMenuItem> items = factory();
            if (items.Count == 0)
            {
                return;
            }

            var flyout = new MenuFlyout();
            Brush? criticalBrush = null;
            for (int i = 0; i < items.Count; i++)
            {
                LazyContextMenuItem entry = items[i];
                var menuItem = new MenuFlyoutItem
                {
                    Text = entry.Text,
                    IsEnabled = entry.IsEnabled,
                    Icon = string.IsNullOrEmpty(entry.IconGlyph)
                        ? null
                        : new FontIcon { Glyph = entry.IconGlyph, FontSize = 14 }
                };

                if (entry.IsDestructive)
                {
                    if (criticalBrush is null
                        && Application.Current.Resources.TryGetValue("SystemFillColorCriticalBrush", out object? res)
                        && res is Brush brush)
                    {
                        criticalBrush = brush;
                    }

                    if (criticalBrush is not null)
                    {
                        menuItem.Foreground = criticalBrush;
                    }
                }

                Action invoke = entry.OnInvoke;
                menuItem.Click += (_, _) => invoke();
                flyout.Items.Add(menuItem);
            }

            args.Handled = true;
            if (args.TryGetPosition(btn, out Windows.Foundation.Point pt))
            {
                flyout.ShowAt(btn, new FlyoutShowOptions { Position = pt });
            }
            else
            {
                flyout.ShowAt(btn);
            }
        };
    }
}

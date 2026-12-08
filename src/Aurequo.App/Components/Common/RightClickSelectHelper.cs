using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Ensures right-clicking a selectable list row selects that row before its context flyout opens,
/// handling both pointer <c>RightTapped</c> and keyboard context-menu invocation.
/// </summary>
public static class RightClickSelectHelper
{
    private sealed class ActionHolder
    {
        public bool IsHooked;
        public Action? OnSelect;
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

    private static void Attach(Button button, Action onSelect)
    {
        var holder = HookedButtons.GetOrCreateValue(button);
        holder.OnSelect = onSelect;

        if (!holder.IsHooked)
        {
            holder.IsHooked = true;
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
}

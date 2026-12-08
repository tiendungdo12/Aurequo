using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Mcp;

/// <summary>Inputs for a named MCP binding toggle.</summary>
/// <param name="AutomationId">Stable automation identifier for the toggle.</param>
/// <param name="AgentName">The agent label shown beside the switch.</param>
/// <param name="StateName">Accessible state description for the binding.</param>
/// <param name="IsOn">Whether the binding is enabled.</param>
/// <param name="IsEnabled">Whether the binding can be changed.</param>
/// <param name="OnChanged">Called when the binding state changes.</param>
public sealed record AgentBindingChipProps(
    string AutomationId,
    string AgentName,
    string StateName,
    bool IsOn,
    bool IsEnabled,
    Action<bool> OnChanged);

/// <summary>Renders an agent label separately from a compact, text-free native toggle switch.</summary>
public static class AgentBindingChip
{
    /// <summary>Creates a compact, stable-width binding control without the switch's default 154 DIP minimum width.</summary>
    public static Element Render(AgentBindingChipProps props)
    {
        ArgumentNullException.ThrowIfNull(props);

        return Border(FlexRow(
            Caption(props.AgentName).SemiBold(),
            ToggleSwitch(
                props.IsOn,
                props.OnChanged,
                onContent: string.Empty,
                offContent: string.Empty)
                .MinWidth(0)
                .IsEnabled(props.IsEnabled)
                .AutomationId(props.AutomationId)
                .AutomationName(props.StateName)
                .ToolTip(props.StateName)) with
        {
            ColumnGap = 8,
            AlignItems = FlexAlign.Center
        })
        .Padding(12, 4, 8, 4)
        .CornerRadius(4)
        .Background(Theme.ControlFillSecondary)
        .BorderBrush(Theme.CardStroke)
        .BorderThickness(1)
        .AutomationId($"{props.AutomationId}_Chip")
        .HAlign(HorizontalAlignment.Left);
    }
}

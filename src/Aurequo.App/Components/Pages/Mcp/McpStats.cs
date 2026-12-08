using Aurequo.App.Localization;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Mcp;

/// <summary>Renders explicit MCP server, binding, and disabled totals.</summary>
public static class McpStats
{
    /// <summary>Creates a compact stats row that distinguishes servers from target bindings.</summary>
    public static Element Render(
        int serverCount,
        int bindingCount,
        int disabledCount,
        int builtInCount = 0,
        bool showBindings = true,
        string? language = null)
    {
        string serversText = serverCount == 1
            ? AppStrings.Get(language, "Mcp.Stats.OneServer")
            : AppStrings.Format(language, "Mcp.Stats.ManyServers", serverCount);
        string bindingsText = bindingCount == 1
            ? AppStrings.Get(language, "Mcp.Stats.OneBinding")
            : AppStrings.Format(language, "Mcp.Stats.ManyBindings", bindingCount);
        string disabledText = AppStrings.Format(language, "Mcp.Stats.Disabled", disabledCount);

        var stats = new List<Element>
        {
            AurequoTokens.FluentBadge(serversText, BadgeTone.Neutral)
        };

        if (showBindings)
        {
            stats.Add(AurequoTokens.FluentBadge(
                bindingsText,
                bindingCount == 0 ? BadgeTone.Neutral : BadgeTone.Success));
        }

        stats.Add(AurequoTokens.FluentBadge(
            disabledText,
            disabledCount == 0 ? BadgeTone.Neutral : BadgeTone.Caution));

        if (builtInCount > 0)
        {
            stats.Add(AurequoTokens.FluentBadge(
                AppStrings.Format(language, "Mcp.Stats.BuiltIn", builtInCount),
                BadgeTone.Neutral));
        }

        string accessibleSummary = showBindings
            ? $"{serversText}, {bindingsText}, {disabledText}"
            : $"{serversText}, {disabledText}";

        return (FlexRow(stats.ToArray()) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 4
        })
        .AutomationId("Mcp_Stats")
        .AutomationName(accessibleSummary);
    }
}

using Aurequo.App.Localization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages.Skills;

/// <summary>Renders a non-dismissable warning for installed skills missing from their upstream source.</summary>
public static class MissingSourceInfoBar
{
    /// <summary>Creates an InfoBar that explains the local keep/remove options.</summary>
    public static Element Render(int count, string? language = null)
    {
        if (count <= 0)
        {
            return Empty();
        }

        string title = AppStrings.Get(language, "Skills.MissingBar.Title");
        string message = count == 1
            ? AppStrings.Get(language, "Skills.MissingBar.One")
            : AppStrings.Format(language, "Skills.MissingBar.Many", count);
        return (InfoBar(title, message).Warning() with
        {
            IsOpen = true,
            IsClosable = false
        })
        .AutomationId("Skills_MissingSourceInfoBar")
        .AutomationName(message);
    }
}

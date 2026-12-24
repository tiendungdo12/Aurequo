using Aurequo.App.Styling;
using Aurequo.App.Localization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages;

/// <summary>Lets the first Skills navigation paint before mounting the inventory page.</summary>
internal sealed class SkillsEntryPage : Component<string>
{
    public override Element Render()
    {
        var (ready, setReady) = UseState(false);
        return ready ? Component<SkillsPage>() : Loading(Props).OnMount(element =>
        {
            bool sawFrame = false;
            void OnRendering(object? sender, object args)
            {
                if (!sawFrame)
                {
                    sawFrame = true;
                    return;
                }

                CompositionTarget.Rendering -= OnRendering;
                setReady(true);
            }

            element.Loaded += (_, _) =>
            {
                sawFrame = false;
                CompositionTarget.Rendering += OnRendering;
            };
            element.Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
        });
    }

    internal static Element Loading(string language) => Grid(
            [GridSize.Star()], [GridSize.Star()],
            VStack(12,
                    ProgressRing().IsActive(true).Size(32, 32).HAlign(HorizontalAlignment.Center),
                    Caption(AppStrings.Get(language, "Skills.Scanning")).Foreground(Theme.SecondaryText))
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .Grid(0, 0))
        .AutomationId("Skills_Loading");
}

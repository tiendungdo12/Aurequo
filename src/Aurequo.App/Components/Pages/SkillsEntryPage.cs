using Aurequo.App.Components.Common;
using Aurequo.App.State;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Pages;

/// <summary>
/// Lets the first Skills navigation paint smoothly before mounting the full inventory page.
/// When a disk snapshot or pre-warmed Skills inventory is already available in <see cref="AppStore"/>,
/// mounts <see cref="SkillsPage"/> immediately with zero loading frame.
/// </summary>
internal sealed class SkillsEntryPage : Component<string>
{
    public override Element Render()
    {
        bool alreadyHydrated = AppStore.Current?.GetSnapshot().SkillsInventory is not null;
        var (ready, setReady) = UseState(alreadyHydrated);
        if (ready || alreadyHydrated)
        {
            return Component<SkillsPage>();
        }

        return Loading(Props).OnMount(element =>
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
            ScanProgressViews.RenderInitialLoadingView(
                    isSkills: true,
                    progress: AppStore.Current?.GetSnapshot().SkillsScanProgress,
                    lang: language,
                    automationPrefix: "Skills")
                .Padding(28, 24)
                .Grid(0, 0))
        .AutomationId("Skills_Loading");
}

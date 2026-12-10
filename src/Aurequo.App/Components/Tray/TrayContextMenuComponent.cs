using Aurequo.App.Components.Common;
using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Models;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Tray;

/// <summary>
/// Lightweight real-Thin-Acrylic context menu for the Windows System Tray icon.
/// </summary>
public class TrayContextMenuComponent : AurequoThemedComponent
{
    private readonly record struct TrayMenuSlice(
        string ThemeMode,
        string Language,
        bool IsScanning,
        bool UseSystemAccent,
        string CustomAccentColor,
        string SeasonalTheme);

    private readonly AppStore _store;
    private readonly Action _onOpenMcp;
    private readonly Action _onOpenSkills;
    private readonly Action _onRescan;
    private readonly Action _onOpenSettings;
    private readonly Action _onExit;

    public TrayContextMenuComponent(
        AppStore store,
        Action onOpenMcp,
        Action onRescan,
        Action onOpenSettings,
        Action onExit,
        Action? onOpenSkills = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _onOpenMcp = onOpenMcp ?? throw new ArgumentNullException(nameof(onOpenMcp));
        _onRescan = onRescan ?? throw new ArgumentNullException(nameof(onRescan));
        _onOpenSettings = onOpenSettings ?? throw new ArgumentNullException(nameof(onOpenSettings));
        _onExit = onExit ?? throw new ArgumentNullException(nameof(onExit));
        _onOpenSkills = onOpenSkills ?? (() =>
        {
            _onOpenMcp();
            _store.RequestNavigate(AppRoute.Skills);
        });
    }

    private static Element MenuItem(
        string text,
        string iconGlyph,
        Action onClick,
        string automationId,
        bool isEnabled = true,
        ThemeRef? iconBrush = null) =>
        MenuItem(text, FluentGlyph(iconGlyph, 16, iconBrush), onClick, automationId, isEnabled);

    private static Element MenuItem(
        string text,
        Element iconElement,
        Action onClick,
        string automationId,
        bool isEnabled = true)
    {
        return Button(
            HStack(12,
                Border(iconElement)
                .Width(20)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center),

                Body(text)
                    .VAlign(VerticalAlignment.Center)
            ).VAlign(VerticalAlignment.Center),
            onClick
        )
        .SubtleButton()
        .BorderThickness(0)
        .MinHeight(32)
        .CornerRadius(4)
        .Padding(8, 6)
        .HorizontalContentAlignment(HorizontalAlignment.Left)
        .HAlign(HorizontalAlignment.Stretch)
        .IsEnabled(isEnabled)
        .AutomationName(text)
        .AutomationId(automationId);
    }

    public override Element Render()
    {
        var slice = UseExternalStore(_store.Subscribe, () =>
        {
            var s = _store.GetSnapshot();
            return new TrayMenuSlice(
                s.Settings.Theme,
                s.Settings.Language,
                s.IsScanning,
                s.Settings.UseSystemAccentColor,
                s.Settings.CustomAccentColor,
                s.Settings.SeasonalTheme);
        });
        var theme = UseAurequoTheme(slice.ThemeMode);
        UseAurequoAccent(
            new AppSettings
            {
                UseSystemAccentColor = slice.UseSystemAccent,
                CustomAccentColor = slice.CustomAccentColor,
                SeasonalTheme = slice.SeasonalTheme
            },
            theme);
        bool highContrast = UseHighContrast();
        BackdropRenderState backdropState = UseAurequoBackdrop(
            highContrast ? BackdropPreset.None : BackdropPreset.AcrylicThin,
            keepLitWhenInactive: true,
            theme);

        string lang = slice.Language;

        return Border(
            VStack(2,
                MenuItem(AppStrings.Get(lang, "Tray.Menu.OpenMcp"), AgentBrandIcon.RenderMcpIcon(16), _onOpenMcp, "TrayMenu_OpenMcp"),
                MenuItem(AppStrings.Get(lang, "Tray.Menu.OpenSkills"), FluentIcons.Tool, _onOpenSkills, "TrayMenu_OpenSkills"),
                MenuItem(AppStrings.Get(lang, "Tray.Menu.Rescan"), FluentIcons.Refresh, _onRescan, "TrayMenu_Rescan", isEnabled: !slice.IsScanning),
                MenuItem(AppStrings.Get(lang, "Tray.Menu.Settings"), FluentIcons.Settings, _onOpenSettings, "TrayMenu_Settings"),
                Border(Empty()).Height(1).Background(Theme.DividerStroke).Margin(8, 4),
                MenuItem(AppStrings.Get(lang, "Tray.Menu.Exit"), FluentIcons.Power, _onExit, "TrayMenu_Exit", iconBrush: Theme.SystemCritical)
            )
        )
        .CornerRadius(8)
        .Padding(6)
        .VAlign(VerticalAlignment.Top)
        .BorderBrush(Theme.Ref("SurfaceStrokeColorFlyoutBrush"))
        .BorderThickness(1)
        .Backdrop(backdropState.BackdropFactory)
        .RequestedTheme(theme)
        .AutomationId("TrayContextMenu");
    }
}

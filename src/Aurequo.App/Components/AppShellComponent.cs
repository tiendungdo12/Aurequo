using Aurequo.App.Components.Common;
using Aurequo.App.Components.Pages;
using Aurequo.App.Localization;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Reactor.Navigation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components;

/// <summary>
/// Top-level shell component for Aurequo (100% Pure Microsoft.UI.Reactor).
/// Uses Reactor's <c>NavigationHost</c> with <c>NavigationTransition.Default</c> and <c>NavigationCacheMode.Enabled</c>,
/// zero-flash backdrop family transitions, live custom/system accent color, and zero-restart localization.
/// </summary>
public class AppShellComponent : AurequoThemedComponent
{
    private readonly record struct ShellSlice(
        string Theme,
        string Backdrop,
        bool KeepBackdropLitWhenInactive,
        string Language,
        bool UseSystemAccentColor,
        string CustomAccentColor,
        string SeasonalTheme,
        bool EnableSeasonalEffects,
        bool IsScanning,
        int SkillUpdatesAvailableCount,
        int McpUpdatesAvailableCount,
        int MissingSourceCount);

    private readonly record struct NotificationsSlice(
        string Language,
        bool IsScanning,
        int SkillUpdatesAvailableCount,
        int McpUpdatesAvailableCount,
        int MissingSourceCount,
        McpScanResult? McpInventory,
        SkillsScanResult? SkillsInventory,
        IReadOnlyDictionary<string, McpUpdateCheckResult>? McpUpdateResults,
        IReadOnlySet<string>? ReadNotificationIds,
        IReadOnlySet<string>? DismissedNotificationIds,
        AppUpdateCheckResult? AppUpdateResult);

    private sealed record NotificationsBellProps(AppStore Store, Action<AppRoute> OnNavigate);

    private sealed record NotificationEntry(
        string Id,
        string RowAutomationId,
        string IconGlyph,
        BadgeTone Tone,
        string Title,
        string Description,
        string BadgeLabel,
        int CountWeight,
        Action OnOpen);

    private static readonly object[] EmptyDeps = [];
    private static readonly IReadOnlySet<string> EmptyNotifIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly AppStore _store;
    private readonly Func<Element>? _renderMcpPage;
    private readonly Func<Element>? _renderSkillsPage;
    private readonly Func<Element>? _renderSettingsPage;
    private readonly Func<AppRoute, Element?>? _testRouteOverride;

    public AppShellComponent(AppStore store)
        : this(store, null, null, null, null)
    {
    }

    public AppShellComponent(
        AppStore store,
        Func<Element>? renderMcpPage,
        Func<Element>? renderSkillsPage = null,
        Func<Element>? renderSettingsPage = null,
        Func<AppRoute, Element?>? testRouteOverride = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _renderMcpPage = renderMcpPage;
        _renderSkillsPage = renderSkillsPage;
        _renderSettingsPage = renderSettingsPage;
        _testRouteOverride = testRouteOverride;
    }

    private ShellSlice ReadShellSlice()
    {
        AppState s = _store.GetSnapshot();
        return new ShellSlice(
            s.Settings.Theme,
            s.Settings.Backdrop,
            s.Settings.KeepBackdropLitWhenInactive,
            s.Settings.Language,
            s.Settings.UseSystemAccentColor,
            s.Settings.CustomAccentColor,
            s.Settings.SeasonalTheme,
            s.Settings.EnableSeasonalEffects,
            s.IsScanning,
            s.SkillUpdatesAvailableCount,
            s.McpUpdatesAvailableCount,
            s.MissingSourceCount);
    }

    public override Element Render()
    {
        var initialRouteRef = UseRef<AppRoute?>(null);
        initialRouteRef.Current ??= _store.ConsumePendingNavigation() ?? AppRoute.Mcp;
        AppRoute startRoute = initialRouteRef.Current.Value;

        var nav = UseNavigation(startRoute);
        var window = UseWindow();
        bool wideHeader = UseExternalStore(
            WindowBreakpoints.GetSubscribe(window),
            () => WindowBreakpoints.Matches(window, 900));
        bool showSidebar = UseExternalStore(
            WindowBreakpoints.GetSubscribe(window),
            () => WindowBreakpoints.Matches(window, 640));
        bool tallWindow = UseExternalStore(
            WindowBreakpoints.GetSubscribe(window),
            () => WindowBreakpoints.MatchesHeight(window, 540));
        var (paneOpen, setPaneOpen) = UseState(WindowBreakpoints.Matches(window, 960));
        var state = UseExternalStore(_store.Subscribe, ReadShellSlice);
        string lang = state.Language;
        UseSystemBackButton(nav, window?.NativeWindow!);
        var announce = UseAnnounce();
        var navViewRef = this.UseElementRef<Microsoft.UI.Xaml.Controls.NavigationView>();
        var (errorRetryNonce, setErrorRetryNonce) = UseState(0);
        var (quickSetupOpen, setQuickSetupOpen) = UseState(false);
        var quickSetupAutoCheckedRef = UseRef(false);
        var mountedRouteRef = UseRef<AppRoute?>(null);
        var prevScanningRef = UseRef(state.IsScanning);

        ElementTheme resolvedTheme = UseAurequoTheme(state.Theme);
        var accentSettings = new AppSettings
        {
            UseSystemAccentColor = state.UseSystemAccentColor,
            CustomAccentColor = state.CustomAccentColor,
            SeasonalTheme = state.SeasonalTheme
        };
        UseAurequoAccent(accentSettings, resolvedTheme);

        bool highContrast = UseHighContrast();
        SeasonalThemeKind activeSeasonal = highContrast
            ? SeasonalThemeKind.None
            : SeasonalThemeResolver.Resolve(state.SeasonalTheme);
        BackdropPreset backdropPreset = highContrast
            ? BackdropPreset.None
            : AurequoTokens.ParseBackdropPreset(state.Backdrop, BackdropPreset.Mica);

        BackdropRenderState backdropState = UseAurequoBackdrop(
            backdropPreset,
            state.KeepBackdropLitWhenInactive,
            resolvedTheme,
            activeSeasonal);

        // Listen for navigation requests from other windows / System Tray / IPC / Toast activation
        UseEffect(() =>
        {
            var pending = _store.ConsumePendingNavigation();
            if (pending.HasValue && nav.CurrentRoute != pending.Value)
            {
                nav.Navigate(pending.Value);
            }

            return _store.SubscribeNavigation(r =>
            {
                if (nav.CurrentRoute != r)
                {
                    nav.Navigate(r);
                }
            });
        }, EmptyDeps);

        // Open one-step Quick Setup Dialog on truly fresh installs and when requested from Settings.
        UseEffect(() =>
        {
            void OnQuickSetupRequested() => setQuickSetupOpen(true);
            _store.QuickSetupRequested += OnQuickSetupRequested;

            if (!quickSetupAutoCheckedRef.Current)
            {
                quickSetupAutoCheckedRef.Current = true;
                AppSettings currentSettings = _store.GetSnapshot().Settings;
                if (_store.IsFreshInstall && !currentSettings.HasCompletedInitialSetup)
                {
                    setQuickSetupOpen(true);
                }
            }

            return () => _store.QuickSetupRequested -= OnQuickSetupRequested;
        }, EmptyDeps);

        // Background pre-warm of Agent Skills on cold start when no disk snapshot exists yet,
        // yielding 200ms first so MCP Servers gets full CPU priority on initial paint.
        UseEffect(() =>
        {
            if (_renderSkillsPage is not null || _testRouteOverride is not null)
            {
                return static () => { };
            }

            if (_store.GetSnapshot().SkillsInventory is not null)
            {
                return static () => { };
            }

            var cts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(200, cts.Token).ConfigureAwait(false);
                    if (cts.Token.IsCancellationRequested || _store.GetSnapshot().SkillsInventory is not null)
                    {
                        return;
                    }

                    AppSettings currentSettings = _store.GetSnapshot().Settings;
                    var scanner = new SkillsScannerService();
                    SkillsScanResult result = await scanner.ScanAsync(
                        currentSettings,
                        forceRefresh: false,
                        progress: null,
                        onLocalReady: localPreview =>
                        {
                            if (!cts.Token.IsCancellationRequested && _store.GetSnapshot().SkillsInventory is null)
                            {
                                _store.SetSkillsInventory(localPreview, persistSnapshot: false);
                            }
                        },
                        cancellationToken: cts.Token).ConfigureAwait(false);

                    if (!cts.Token.IsCancellationRequested)
                    {
                        _store.SetSkillsInventory(result, persistSnapshot: true);
                        _store.SetSkillUpdatesAvailableCount(result.UpdateAvailableCount);
                        _store.SetMissingSourceSkills(result.Skills);
                    }
                }
                catch
                {
                    // Best-effort cold-start pre-warm; SkillsPage will scan on demand if skipped.
                }
            }, cts.Token);

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, EmptyDeps);

        // Announce route transitions for screen readers
        UseEffect(() =>
        {
            if (mountedRouteRef.Current is { } previous && previous != nav.CurrentRoute)
            {
                announce.Announce(AppStrings.Format(lang, "Shell.NavigatedTo", RouteDisplayName(lang, nav.CurrentRoute)));
            }
            mountedRouteRef.Current = nav.CurrentRoute;
        }, nav.CurrentRoute);

        // Announce scan completion for screen readers
        UseEffect(() =>
        {
            if (prevScanningRef.Current && !state.IsScanning)
            {
                announce.Announce(AppStrings.Get(lang, "Shell.ScanCompleted"));
            }
            prevScanningRef.Current = state.IsScanning;
        }, state.IsScanning);

        // Keep NavigationViewItem labels and badges synchronized across live language / update count changes
        UseEffect(() =>
        {
            SyncNavItemsLocalization(navViewRef.Current, lang);
            UpdateNavBadges(navViewRef.Current, lang, state.McpUpdatesAvailableCount, state.SkillUpdatesAvailableCount, state.MissingSourceCount);
            if (window?.AppWindow is { } appWindow)
            {
                try { appWindow.Title = AppStrings.Get(lang, "Shell.WindowTitle"); } catch { }
            }
        }, lang, state.McpUpdatesAvailableCount, state.SkillUpdatesAvailableCount, state.MissingSourceCount);

        // Transparent caption button backgrounds for seamless backdrop pass-through.
        UseEffect(() =>
        {
            if (window?.AppWindow?.TitleBar is { } titleBar)
            {
                titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonForegroundColor = null;
                titleBar.ButtonHoverForegroundColor = null;
                titleBar.ButtonHoverBackgroundColor = null;
                titleBar.ButtonPressedBackgroundColor = null;
                titleBar.ButtonPressedForegroundColor = null;
                titleBar.ButtonInactiveForegroundColor = null;
            }
        }, resolvedTheme, window);

        // Sync Taskbar and Alt-Tab window icon live with the active App Theme (Dark/Light) and Seasonal Theme.
        UseEffect(() =>
        {
            if (window?.AppWindow is { } appWindow)
            {
                try
                {
                    string defaultIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
                    bool isDarkIcon = resolvedTheme == ElementTheme.Dark;
                    string resolvedIconPath = IconGenerator.ResolveSeasonalIconPath(activeSeasonal, isDarkIcon, defaultIconPath);
                    if (File.Exists(resolvedIconPath))
                    {
                        appWindow.SetIcon(resolvedIconPath);
                    }
                }
                catch
                {
                    // Best-effort live Taskbar & Alt-Tab icon sync
                }
            }
        }, activeSeasonal, resolvedTheme, window);

        var rescanCommand = UseMemo(() => new Command
        {
            Label = AppStrings.Get(lang, "Shell.Command.Rescan"),
            Execute = () => _store.TriggerRescan(),
            CanExecute = !state.IsScanning,
            Accelerator = Accelerator(VirtualKey.R, VirtualKeyModifiers.Control)
        }, lang, state.IsScanning);

        var navMcpCommand = UseMemo(() => new Command
        {
            Label = AppStrings.Get(lang, "Shell.Nav.Mcp"),
            Execute = () => nav.Navigate(AppRoute.Mcp),
            Accelerator = Accelerator(VirtualKey.Number1, VirtualKeyModifiers.Control)
        }, lang);

        var navSkillsCommand = UseMemo(() => new Command
        {
            Label = AppStrings.Get(lang, "Shell.Nav.Skills"),
            Execute = () => nav.Navigate(AppRoute.Skills),
            Accelerator = Accelerator(VirtualKey.Number2, VirtualKeyModifiers.Control)
        }, lang);

        var navSettingsCommand = UseMemo(() => new Command
        {
            Label = AppStrings.Get(lang, "Shell.Nav.Settings"),
            Execute = () => nav.Navigate(AppRoute.Settings),
            Accelerator = Accelerator((VirtualKey)188, VirtualKeyModifiers.Control)
        }, lang);

        var searchCommand = UseMemo(() => new Command
        {
            Label = AppStrings.Get(lang, "Shell.Command.Search"),
            Execute = () =>
            {
                if (nav.CurrentRoute == AppRoute.Settings)
                {
                    nav.Navigate(AppRoute.Mcp);
                }
                _store.RequestFocusSearch();
            },
            Accelerator = Accelerator(VirtualKey.F, VirtualKeyModifiers.Control)
        }, lang);

        Element scanStatusBadge = wideHeader && state.IsScanning
            ? AurequoTokens.FluentBadge(AppStrings.Get(lang, "Shell.Scanning"), isCaution: true)
                .VAlign(VerticalAlignment.Center)
            : Empty();

        Element seasonalBadge = wideHeader && activeSeasonal != SeasonalThemeKind.None
            ? BuildSeasonalTitleBarBadge(lang, activeSeasonal, resolvedTheme == ElementTheme.Dark, () => nav.Navigate(AppRoute.Settings))
            : Empty();

        Element notificationsBell = Component<NotificationsBell, NotificationsBellProps>(
            new NotificationsBellProps(_store, route => nav.Navigate(route)));

        WindowTitleBarTheme effectiveTitleBarTheme = resolvedTheme == ElementTheme.Dark
            ? WindowTitleBarTheme.Dark
            : WindowTitleBarTheme.Light;

        ThemeRef rootBackground = AurequoTokens.RootSolidBackground(backdropState.VisualPreset)
            ?? Theme.Ref("SystemControlTransparentBrush");
        ThemeRef contentSurface = highContrast
            ? Theme.Ref("LayerFillColorDefaultBrush")
            : AurequoTokens.ContentSurfaceBrush(backdropState.VisualPreset);

        Element WrapRouteErrorBoundary(Element pageElement) =>
            ErrorBoundary(
                pageElement,
                ex => Component<ErrorFallbackView, ErrorFallbackProps>(
                    new ErrorFallbackProps(
                        ex,
                        lang,
                        () => setErrorRetryNonce(errorRetryNonce + 1),
                        msg => announce.Announce(msg, assertive: true))));

        Element routeContent = WrapRouteErrorBoundary(
            NavigationHost(nav, route =>
                _testRouteOverride?.Invoke(route)
                ?? route switch
                {
                    AppRoute.Skills   => _renderSkillsPage?.Invoke() ?? Component<SkillsEntryPage, string>(lang),
                    AppRoute.Settings => _renderSettingsPage?.Invoke() ?? Component<SettingsPage>(),
                    _                 => _renderMcpPage?.Invoke() ?? Component<McpPage>()
                }) with
            {
                CacheMode = NavigationCacheMode.Enabled,
                CacheSize = 3,
                Transition = NavigationTransition.Entrance()
            });

        bool animationsEnabled = AreAnimationsEnabled();

        Element shellMain = FlexColumn(
            // 1. Seamless Windows 11 DWM TitleBar directly over Window.SystemBackdrop
            TitleBar("Aurequo")
                .Subtitle(wideHeader ? AppStrings.Get(lang, "Shell.TitleBarSubtitle") : "")
                .Tall()
                .NoIcon()
                .LeftHeader(
                    HStack(8,
                        AgentBrandIcon.RenderAppLogoWithSeasonalCharm(20, activeSeasonal, resolvedTheme == ElementTheme.Dark)
                            .VAlign(VerticalAlignment.Center)
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Margin(0, 0, 4, 0)
                    .AutomationName(AppStrings.Get(lang, "Shell.BrandLogo"))
                    .AutomationId("AppTitleBar_Logo")
                    .IsDragRegion(false)
                )
                .BackButtonVisible(true)
                .BackButtonEnabled(nav.CanGoBack || nav.CurrentRoute != AppRoute.Mcp)
                .BackRequested(() =>
                {
                    if (nav.CanGoBack)
                    {
                        nav.GoBack();
                    }
                    else if (nav.CurrentRoute != AppRoute.Mcp)
                    {
                        nav.Navigate(AppRoute.Mcp);
                    }
                })
                .PreferredTheme(effectiveTitleBarTheme)
                .PaneToggleButtonVisible(true)
                .PaneToggleRequested(() => setPaneOpen(!paneOpen))
                .AutomationId("AppTitleBar")
                .OnMount(element =>
                {
                    element.Loaded += (_, _) =>
                    {
                        foreach (var child in Descendants(element))
                            if (child is Button && child.Name == "PART_PaneToggleButton")
                                AutomationProperties.SetAutomationId(child, "SidebarToggle");
                    };
                })
                .RightHeader(
                    HStack(8,
                        seasonalBadge,
                        notificationsBell,
                        scanStatusBadge
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Margin(0, 0, 12, 0)
                    .IsDragRegion(false)
                )
                .AutoRefreshDragRegions()
                .Flex(shrink: 0),

            // 2. NavigationView with transparent expanded pane and single live-reactive content surface
            (NavigationView(
                [
                    NavItem(AppStrings.Get(lang, "Shell.Nav.Mcp"), tag: "mcp"),
                    NavItem(AppStrings.Get(lang, "Shell.Nav.Skills"), icon: FluentIcons.Tool, tag: "skills")
                ],
                Grid([GridSize.Star()], [GridSize.Star()],
                    // Visual rounded surface & stroke sit as a sibling BEHIND routeContent so WinUI/DComp
                    // never attaches a full-viewport CompositionGeometricClip over ScrollViewer (PowerToys pattern).
                    Border(Empty())
                        .Background(contentSurface)
                        .CornerRadius(8, 0, 0, 0)
                        .BorderBrush(Theme.CardStroke)
                        .BorderThickness(1, 1, 0, 0)
                        .IsHitTestVisible(false)
                        .AccessibilityHidden()
                        .OnMount(static el => el.UseLayoutRounding = true)
                        .AutomationId("Shell_ContentSurface")
                        .Grid(0, 0),
                    routeContent
                        .Margin(1, 1, 0, 0)
                        .Grid(0, 0))
                    .Margin(0, showSidebar ? 6 : 0, 0, 0)
                    .Landmark(Microsoft.UI.Xaml.Automation.Peers.AutomationLandmarkType.Main)
                    .AutomationId("Shell_ContentHost")
            )
            .Ref(navViewRef)
            .PaneDisplayMode(NavigationViewPaneDisplayMode.Auto)
            .IsPaneOpen(paneOpen, setPaneOpen)
            .AutomationId("MainNavigation")
            .OnMount(element =>
            {
                var navigation = (Microsoft.UI.Xaml.Controls.NavigationView)element;
                var transparentBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                navigation.Resources["NavigationViewContentBackground"] = transparentBrush;
                navigation.Resources["NavigationViewContentGridBorderBrush"] = transparentBrush;
                navigation.Resources["NavigationViewContentGridBorderThickness"] = new Thickness(0);
                navigation.Resources["NavigationViewContentGridCornerRadius"] = new CornerRadius(0);

                navigation.Loaded += (_, _) =>
                {
                    if (Descendants(navigation).OfType<Grid>().FirstOrDefault(g => g.Name == "ContentGrid") is { } contentGrid)
                    {
                        contentGrid.Background = transparentBrush;
                        contentGrid.BorderBrush = transparentBrush;
                        contentGrid.BorderThickness = new Thickness(0);
                        contentGrid.CornerRadius = new CornerRadius(0);
                    }

                    foreach (var item in navigation.MenuItems.OfType<NavigationViewItem>())
                    {
                        if ((string?)item.Tag == "mcp")
                        {
                            AutomationProperties.SetAutomationId(item, "NavMcp");
                            AgentBrandIcon.BindThemeAwareMcpNavIcon(item);
                        }
                        if ((string?)item.Tag == "skills") AutomationProperties.SetAutomationId(item, "NavSkills");
                    }
                    if (navigation.SettingsItem is NavigationViewItem settingsItem)
                    {
                        AutomationProperties.SetAutomationId(settingsItem, "NavSettings");
                    }

                    AppState mountedState = _store.GetSnapshot();
                    SyncNavItemsLocalization(navigation, mountedState.Settings.Language);
                    UpdateNavBadges(navigation, mountedState.Settings.Language, mountedState.McpUpdatesAvailableCount, mountedState.SkillUpdatesAvailableCount, mountedState.MissingSourceCount);
                };
            })
            .PaneToggleButtonVisible(false)
            .BackButtonVisible(false)
            .TitleBarAutoPadding(false)
            .CompactModeThresholdWidth(640)
            .ExpandedModeThresholdWidth(960)
            .OpenPaneLength(220) with
            {
                SelectedTag = nav.CurrentRoute switch
                {
                    AppRoute.Skills   => "skills",
                    AppRoute.Settings => NavigationViewElement.SettingsTag,
                    _                 => "mcp"
                },
                OnSelectedTagChanged = tag =>
                {
                    if (string.IsNullOrEmpty(tag) || tag == NavigationViewElement.SettingsTag)
                    {
                        return;
                    }

                    AppRoute nextRoute = tag == "skills" ? AppRoute.Skills : AppRoute.Mcp;
                    if (nav.CurrentRoute != nextRoute)
                    {
                        nav.Navigate(nextRoute);
                    }
                },
                OnSettingsSelected = () =>
                {
                    if (nav.CurrentRoute != AppRoute.Settings)
                    {
                        nav.Navigate(AppRoute.Settings);
                    }
                }
            })
            .Flex(grow: 1, basis: 0),

            // Screen-reader live announcement region (must remain mounted in visual tree)
            announce.Region
        );

        Element backdropVeil = RenderBackdropVeil(backdropState, "Shell_BackdropTransitionVeil");

        Element seasonalAurora = SeasonalAmbientOverlay.RenderFullWindowAurora(
            activeSeasonal,
            resolvedTheme,
            state.EnableSeasonalEffects,
            highContrast,
            animationsEnabled);

        Element seasonalSidebarFiligree = SeasonalAmbientOverlay.RenderSidebarFiligree(
            activeSeasonal,
            resolvedTheme,
            state.EnableSeasonalEffects,
            highContrast,
            animationsEnabled,
            paneOpen,
            tallWindow);

        Element seasonalTopScene = SeasonalAmbientOverlay.RenderTopEditorialScene(
            activeSeasonal,
            resolvedTheme,
            state.EnableSeasonalEffects,
            highContrast,
            animationsEnabled,
            wideHeader);

        Element seasonalBokehVeil = SeasonalAmbientOverlay.RenderFullWindowBokehVeil(
            activeSeasonal,
            resolvedTheme,
            state.EnableSeasonalEffects,
            highContrast,
            animationsEnabled);

        Element toastOverlay = Component<ToastOverlayHost, ToastOverlayHostProps>(
            new ToastOverlayHostProps(_store));

        Element? quickSetupOverlay = quickSetupOpen
            ? Component<QuickSetupDialog, QuickSetupDialogProps>(
                new QuickSetupDialogProps(_store, () => setQuickSetupOpen(false)))
            : null;

        return CommandHost(
            [rescanCommand, navMcpCommand, navSkillsCommand, navSettingsCommand, searchCommand],
            Grid([GridSize.Star()], [GridSize.Star()],
                backdropVeil.Grid(0, 0),
                seasonalAurora.Grid(0, 0),
                shellMain.Grid(0, 0),
                seasonalSidebarFiligree.Grid(0, 0),
                seasonalTopScene.Grid(0, 0),
                seasonalBokehVeil.Grid(0, 0),
                toastOverlay.Grid(0, 0),
                quickSetupOverlay?.Grid(0, 0))
            .Background(rootBackground)
            .Set(static g => g.UseLayoutRounding = true))
        .RequestedTheme(resolvedTheme)
        .Backdrop(backdropState.BackdropFactory);
    }

    private static string SafeNotifId(string value) =>
        new(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    private static string NotificationsStatusAccessibleName(
        string? lang,
        int skillUpdates,
        int skillMissing,
        int mcpUpdates,
        int mcpIssues)
    {
        var parts = new List<string>();
        string skillsPart = SkillsStatusAccessibleName(lang, skillUpdates, skillMissing);
        if (!string.IsNullOrWhiteSpace(skillsPart))
        {
            parts.Add(skillsPart);
        }
        if (mcpUpdates > 0)
        {
            parts.Add(mcpUpdates == 1
                ? AppStrings.Get(lang, "Shell.McpStatus.OneUpdate")
                : AppStrings.Format(lang, "Shell.McpStatus.ManyUpdates", mcpUpdates));
        }
        if (mcpIssues > 0)
        {
            parts.Add(AppStrings.Format(lang, "Mcp.CheckSummary.IssuePart", mcpIssues));
        }
        return string.Join(", ", parts);
    }

    private sealed class NotificationsBell : Component<NotificationsBellProps>
    {
        private NotificationsSlice ReadNotificationsSlice()
        {
            AppState s = Props.Store.GetSnapshot();
            return new NotificationsSlice(
                s.Settings.Language,
                s.IsScanning,
                s.SkillUpdatesAvailableCount,
                s.McpUpdatesAvailableCount,
                s.MissingSourceCount,
                s.McpInventory,
                s.SkillsInventory,
                s.McpUpdateResults,
                s.ReadNotificationIds,
                s.DismissedNotificationIds,
                s.AppUpdateResult);
        }

        public override Element Render()
        {
            var state = UseExternalStore(Props.Store.Subscribe, ReadNotificationsSlice);
            string lang = state.Language;
            var (notificationsOpen, setNotificationsOpen) = UseState(false);
            var (notifSelectMode, setNotifSelectMode) = UseState(false);
            var (selectedNotifIds, setSelectedNotifIds) = UseState(EmptyNotifIds);

            void OpenSkillNotification(string? catalogKey)
            {
                setNotificationsOpen(false);
                if (!string.IsNullOrWhiteSpace(catalogKey))
                {
                    Props.Store.RequestOpenSkill(catalogKey);
                }
                Props.OnNavigate(AppRoute.Skills);
            }

            void OpenMcpNotification(string? canonicalId)
            {
                setNotificationsOpen(false);
                if (!string.IsNullOrWhiteSpace(canonicalId))
                {
                    Props.Store.RequestOpenMcpServer(canonicalId);
                }
                Props.OnNavigate(AppRoute.Mcp);
            }

            void OpenSettingsNotification()
            {
                setNotificationsOpen(false);
                Props.OnNavigate(AppRoute.Settings);
            }

            List<NotificationEntry> allNotificationEntries = UseMemo(
                () => BuildNotificationEntries(
                    lang,
                    state,
                    OpenSkillNotification,
                    OpenMcpNotification,
                    OpenSettingsNotification),
                lang,
                state.SkillsInventory!,
                state.McpInventory!,
                state.McpUpdateResults!,
                state.AppUpdateResult!,
                state.SkillUpdatesAvailableCount,
                state.McpUpdatesAvailableCount,
                state.MissingSourceCount);

            IReadOnlySet<string> dismissedIds = state.DismissedNotificationIds ?? EmptyNotifIds;
            IReadOnlySet<string> readIds = state.ReadNotificationIds ?? EmptyNotifIds;
            List<NotificationEntry> visibleNotifications = allNotificationEntries
                .Where(entry => !dismissedIds.Contains(entry.Id))
                .ToList();
            NotificationEntry[] unreadNotifications = visibleNotifications
                .Where(entry => !readIds.Contains(entry.Id))
                .ToArray();

            int unreadNotificationCount = unreadNotifications.Sum(entry => entry.CountWeight);
            int visibleSkillUpdates = unreadNotifications.Where(n => n.Id.StartsWith("skill-update", StringComparison.Ordinal)).Sum(n => n.CountWeight);
            int visibleSkillMissing = unreadNotifications.Where(n => n.Id.StartsWith("skill-missing", StringComparison.Ordinal)).Sum(n => n.CountWeight);
            int visibleMcpUpdates = unreadNotifications.Where(n => n.Id.StartsWith("mcp-update", StringComparison.Ordinal)).Sum(n => n.CountWeight);
            int visibleMcpIssues = unreadNotifications.Where(n => n.Id.StartsWith("mcp-issue", StringComparison.Ordinal)).Sum(n => n.CountWeight);

            string notificationsAccessibleName = NotificationsStatusAccessibleName(
                lang,
                visibleSkillUpdates,
                visibleSkillMissing,
                visibleMcpUpdates,
                visibleMcpIssues);

            Element bellButtonTrigger = Button(
                    Grid([GridSize.Auto], [GridSize.Auto],
                        FluentGlyph(FluentIcons.Notification, 15)
                            .Margin(4, 2)
                            .VAlign(VerticalAlignment.Center)
                            .HAlign(HorizontalAlignment.Center)
                            .Grid(0, 0),
                        unreadNotificationCount > 0
                            ? InfoBadge(unreadNotificationCount)
                                .AutomationId("Shell_SkillsUpdateBadge")
                                .AutomationName(notificationsAccessibleName)
                                .HAlign(HorizontalAlignment.Right)
                                .VAlign(VerticalAlignment.Top)
                                .Margin(0, -4, -5, 0)
                                .Grid(0, 0)
                            : null),
                    () => setNotificationsOpen(true))
                .SubtleButton()
                .Padding(6, 4)
                .MinWidth(32)
                .MinHeight(30)
                .VAlign(VerticalAlignment.Center)
                .ToolTip(string.IsNullOrWhiteSpace(notificationsAccessibleName)
                    ? AppStrings.Get(lang, "Shell.Notifications.ButtonTip")
                    : $"{AppStrings.Get(lang, "Shell.Notifications.ButtonTip")} ({notificationsAccessibleName})")
                .AutomationId("Shell_NotificationsButton")
                .AutomationName(string.IsNullOrWhiteSpace(notificationsAccessibleName)
                    ? AppStrings.Get(lang, "Shell.Notifications.ButtonTip")
                    : $"{AppStrings.Get(lang, "Shell.Notifications.ButtonTip")}: {notificationsAccessibleName}");

            void SetNotifSelected(string notifId, bool isChecked)
            {
                var next = new HashSet<string>(selectedNotifIds, StringComparer.OrdinalIgnoreCase);
                if (isChecked)
                {
                    next.Add(notifId);
                }
                else
                {
                    next.Remove(notifId);
                }
                setSelectedNotifIds(next);
            }

            void ToggleNotifSelected(string notifId) =>
                SetNotifSelected(notifId, !selectedNotifIds.Contains(notifId));

            return Flyout(
                bellButtonTrigger,
                notificationsOpen
                    ? BuildNotificationsFlyoutContent(
                        lang,
                        state,
                        visibleNotifications,
                        readIds,
                        unreadNotificationCount,
                        notifSelectMode,
                        selectedNotifIds,
                        onCheckUpdates: () => Props.Store.TriggerRescan(),
                        onEnterSelectMode: () =>
                        {
                            setSelectedNotifIds(EmptyNotifIds);
                            setNotifSelectMode(true);
                        },
                        onCancelSelectMode: () =>
                        {
                            setSelectedNotifIds(EmptyNotifIds);
                            setNotifSelectMode(false);
                        },
                        onToggleSelectAll: () =>
                        {
                            bool allSelected = visibleNotifications.Count > 0
                                && visibleNotifications.All(entry => selectedNotifIds.Contains(entry.Id));
                            setSelectedNotifIds(allSelected
                                ? EmptyNotifIds
                                : visibleNotifications.Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
                        },
                        onToggleItemSelect: ToggleNotifSelected,
                        onSetItemSelected: SetNotifSelected,
                        onMarkRead: (ids, markRead) =>
                        {
                            Props.Store.MarkNotificationsRead(ids, markRead);
                            if (notifSelectMode)
                            {
                                setSelectedNotifIds(EmptyNotifIds);
                                setNotifSelectMode(false);
                            }
                        },
                        onDelete: ids =>
                        {
                            Props.Store.DeleteNotifications(ids);
                            if (notifSelectMode)
                            {
                                setSelectedNotifIds(EmptyNotifIds);
                                setNotifSelectMode(false);
                            }
                        })
                    : Empty()) with
            {
                IsOpen = notificationsOpen,
                Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
                OnClosed = () =>
                {
                    setNotificationsOpen(false);
                    setNotifSelectMode(false);
                    setSelectedNotifIds(EmptyNotifIds);
                }
            };
        }
    }

    private static List<NotificationEntry> BuildNotificationEntries(
        string lang,
        NotificationsSlice state,
        Action<string?> onOpenSkill,
        Action<string?> onOpenMcp,
        Action? onOpenSettings = null)
    {
        var entries = new List<NotificationEntry>();

        if (AppBuildInfo.DistributionChannel != AppDistributionChannel.MicrosoftStore
            && state.AppUpdateResult is { Status: AppUpdateStatus.UpdateAvailable, LatestVersion: { Length: > 0 } latestAppVersion })
        {
            string descKey = AppBuildInfo.DistributionChannel == AppDistributionChannel.MicrosoftStore
                ? "Shell.Notifications.AppUpdateStoreDesc"
                : "Shell.Notifications.AppUpdateGitHubDesc";
            entries.Add(new NotificationEntry(
                Id: $"app-update:{latestAppVersion}",
                RowAutomationId: "Shell_Notif_AppUpdate",
                IconGlyph: FluentIcons.Download,
                Tone: BadgeTone.Accent,
                Title: AppStrings.Format(lang, "Shell.Notifications.AppUpdateTitle", latestAppVersion),
                Description: AppStrings.Get(lang, descKey),
                BadgeLabel: latestAppVersion,
                CountWeight: 1,
                OnOpen: () => onOpenSettings?.Invoke()));
        }

        if (state.SkillsInventory is { Skills.Count: > 0 } skillsInv)
        {
            SkillItem[] updatableSkills = skillsInv.Skills
                .Where(s => s.InstanceStatuses.Values.Contains(SkillUpdateStatus.UpdateAvailable))
                .ToArray();
            foreach (SkillItem skill in updatableSkills)
            {
                string subtitle = string.IsNullOrWhiteSpace(skill.SourceRepo)
                    ? AppStrings.Get(lang, "Shell.Notifications.SkillUpdateDesc")
                    : $"{skill.SourceRepo} · {AppStrings.Get(lang, "Shell.Notifications.SkillUpdateDesc")}";
                entries.Add(new NotificationEntry(
                    Id: $"skill-update:{skill.CatalogKey}",
                    RowAutomationId: $"Shell_Notif_SkillUpdate_{SafeNotifId(skill.Id)}",
                    IconGlyph: FluentIcons.Download,
                    Tone: BadgeTone.Caution,
                    Title: AppStrings.Format(lang, "Shell.Notifications.SkillUpdateTitle", skill.Name),
                    Description: subtitle,
                    BadgeLabel: AppStrings.Get(lang, "Skills.Status.UpdateAvailable"),
                    CountWeight: 1,
                    OnOpen: () => onOpenSkill(skill.CatalogKey)));
            }

            SkillItem[] missingSkills = skillsInv.Skills
                .Where(s => s.InstanceStatuses.Values.Contains(SkillUpdateStatus.MissingSource))
                .ToArray();
            foreach (SkillItem skill in missingSkills)
            {
                entries.Add(new NotificationEntry(
                    Id: $"skill-missing:{skill.CatalogKey}",
                    RowAutomationId: $"Shell_Notif_SkillMissing_{SafeNotifId(skill.Id)}",
                    IconGlyph: FluentIcons.Warning,
                    Tone: BadgeTone.Critical,
                    Title: AppStrings.Format(lang, "Shell.Notifications.SkillMissingTitle", skill.Name),
                    Description: AppStrings.Get(lang, "Shell.Notifications.SkillMissingDesc"),
                    BadgeLabel: AppStrings.Get(lang, "Skills.Status.MissingSource"),
                    CountWeight: 1,
                    OnOpen: () => onOpenSkill(skill.CatalogKey)));
            }
        }
        else
        {
            if (state.SkillUpdatesAvailableCount > 0)
            {
                entries.Add(new NotificationEntry(
                    Id: "skill-update-summary",
                    RowAutomationId: "Shell_Notif_SkillUpdatesSummary",
                    IconGlyph: FluentIcons.Download,
                    Tone: BadgeTone.Caution,
                    Title: AppStrings.Format(lang, "Shell.Notifications.SkillUpdateSummaryTitle", state.SkillUpdatesAvailableCount),
                    Description: AppStrings.Get(lang, "Shell.Notifications.SkillUpdateDesc"),
                    BadgeLabel: AppStrings.Get(lang, "Skills.Status.UpdateAvailable"),
                    CountWeight: state.SkillUpdatesAvailableCount,
                    OnOpen: () => onOpenSkill(null)));
            }

            if (state.MissingSourceCount > 0)
            {
                entries.Add(new NotificationEntry(
                    Id: "skill-missing-summary",
                    RowAutomationId: "Shell_Notif_SkillMissingSummary",
                    IconGlyph: FluentIcons.Warning,
                    Tone: BadgeTone.Critical,
                    Title: AppStrings.Format(lang, "Shell.Notifications.SkillMissingSummaryTitle", state.MissingSourceCount),
                    Description: AppStrings.Get(lang, "Shell.Notifications.SkillMissingDesc"),
                    BadgeLabel: AppStrings.Get(lang, "Skills.Status.MissingSource"),
                    CountWeight: state.MissingSourceCount,
                    OnOpen: () => onOpenSkill(null)));
            }
        }

        if (state.McpUpdateResults is { Count: > 0 } mcpResults)
        {
            Dictionary<string, McpInventoryItem> mcpById = (state.McpInventory?.Items ?? [])
                .ToDictionary(i => i.CanonicalId, i => i, StringComparer.OrdinalIgnoreCase);

            foreach (McpUpdateCheckResult res in mcpResults.Values.Where(u => u.Status == McpUpdateStatus.UpdateAvailable))
            {
                string displayName = mcpById.TryGetValue(res.CanonicalId, out McpInventoryItem? item)
                    ? item.DisplayName
                    : res.CanonicalId;
                string desc = !string.IsNullOrWhiteSpace(res.LatestVersion)
                    ? AppStrings.Format(lang, "Shell.Notifications.McpUpdateVersionDesc", res.LatestVersion)
                    : AppStrings.Get(lang, "Shell.Notifications.McpUpdateDesc");
                string badgeText = !string.IsNullOrWhiteSpace(res.LatestVersion)
                    ? AppStrings.Format(lang, "Mcp.Row.UpdateBadge", res.LatestVersion)
                    : res.Summary;
                entries.Add(new NotificationEntry(
                    Id: $"mcp-update:{res.CanonicalId}",
                    RowAutomationId: $"Shell_Notif_McpUpdate_{SafeNotifId(res.CanonicalId)}",
                    IconGlyph: FluentIcons.Download,
                    Tone: BadgeTone.Caution,
                    Title: AppStrings.Format(lang, "Shell.Notifications.McpUpdateTitle", displayName),
                    Description: desc,
                    BadgeLabel: badgeText,
                    CountWeight: 1,
                    OnOpen: () => onOpenMcp(res.CanonicalId)));
            }

            foreach (McpUpdateCheckResult res in mcpResults.Values.Where(u => u.Status == McpUpdateStatus.Error))
            {
                string displayName = mcpById.TryGetValue(res.CanonicalId, out McpInventoryItem? item)
                    ? item.DisplayName
                    : res.CanonicalId;
                entries.Add(new NotificationEntry(
                    Id: $"mcp-issue:{res.CanonicalId}",
                    RowAutomationId: $"Shell_Notif_McpIssue_{SafeNotifId(res.CanonicalId)}",
                    IconGlyph: FluentIcons.Warning,
                    Tone: BadgeTone.Critical,
                    Title: AppStrings.Format(lang, "Shell.Notifications.McpIssueTitle", displayName),
                    Description: !string.IsNullOrWhiteSpace(res.Detail) ? res.Detail : res.Summary,
                    BadgeLabel: res.Summary,
                    CountWeight: 1,
                    OnOpen: () => onOpenMcp(res.CanonicalId)));
            }
        }
        else if (state.McpUpdatesAvailableCount > 0)
        {
            entries.Add(new NotificationEntry(
                Id: "mcp-update-summary",
                RowAutomationId: "Shell_Notif_McpUpdatesSummary",
                IconGlyph: FluentIcons.Download,
                Tone: BadgeTone.Caution,
                Title: AppStrings.Format(lang, "Shell.Notifications.McpUpdateSummaryTitle", state.McpUpdatesAvailableCount),
                Description: AppStrings.Get(lang, "Shell.Notifications.McpUpdateDesc"),
                BadgeLabel: AppStrings.Get(lang, "Mcp.Filter.StatusUpdates"),
                CountWeight: state.McpUpdatesAvailableCount,
                OnOpen: () => onOpenMcp(null)));
        }

        return entries;
    }

    private static Element BuildNotificationsFlyoutContent(
        string lang,
        NotificationsSlice state,
        IReadOnlyList<NotificationEntry> entries,
        IReadOnlySet<string> readIds,
        int unreadCount,
        bool selectMode,
        IReadOnlySet<string> selectedIds,
        Action onCheckUpdates,
        Action onEnterSelectMode,
        Action onCancelSelectMode,
        Action onToggleSelectAll,
        Action<string> onToggleItemSelect,
        Action<string, bool> onSetItemSelected,
        Action<IReadOnlyList<string>, bool> onMarkRead,
        Action<IReadOnlyList<string>> onDelete)
    {
        var selectedVisibleIds = entries
            .Where(e => selectedIds.Contains(e.Id))
            .Select(e => e.Id)
            .ToArray();
        bool allSelected = entries.Count > 0 && selectedVisibleIds.Length == entries.Count;

        var rows = new List<Element>(entries.Count);
        foreach (NotificationEntry entry in entries)
        {
            bool isRead = readIds.Contains(entry.Id);
            bool isSelected = selectedIds.Contains(entry.Id);
            rows.Add(BuildNotificationItemRow(
                entry,
                lang,
                isRead,
                selectMode,
                isSelected,
                onClick: selectMode ? () => onToggleItemSelect(entry.Id) : entry.OnOpen,
                onSetSelected: nextChecked => onSetItemSelected(entry.Id, nextChecked),
                onMarkRead: () => onMarkRead((string[])[entry.Id], !isRead),
                onDelete: () => onDelete((string[])[entry.Id])));
        }

        Element body = rows.Count == 0
            ? VStack(6,
                    FluentGlyph(FluentIcons.CheckMark, 20, Theme.SystemSuccess)
                        .HAlign(HorizontalAlignment.Center),
                    BodyStrong(AppStrings.Get(lang, "Shell.Notifications.EmptyTitle"))
                        .HAlign(HorizontalAlignment.Center),
                    Caption(AppStrings.Get(lang, "Shell.Notifications.EmptyDesc"))
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.Wrap)
                        .HAlign(HorizontalAlignment.Center))
                .Padding(12, 20)
                .AutomationId("Shell_NotificationsEmpty")
            : ScrollView(
                    VStack(6, rows.ToArray()).HAlign(HorizontalAlignment.Stretch))
                .MaxHeight(320)
                .HAlign(HorizontalAlignment.Stretch);

        Element headerActions = selectMode
            ? HStack(4,
                Button(
                        Caption(allSelected ? AppStrings.Get(lang, "Shell.Notifications.UnselectAll") : AppStrings.Get(lang, "Shell.Notifications.SelectAll")),
                        onToggleSelectAll)
                    .SubtleButton()
                    .Padding(8, 4)
                    .AutomationId("Shell_NotificationsSelectAll")
                    .AutomationName(allSelected ? AppStrings.Get(lang, "Shell.Notifications.UnselectAll") : AppStrings.Get(lang, "Shell.Notifications.SelectAll")),
                Button(
                        Caption(AppStrings.Get(lang, "Common.Cancel")),
                        onCancelSelectMode)
                    .SubtleButton()
                    .Padding(8, 4)
                    .AutomationId("Shell_NotificationsCancelSelect")
                    .AutomationName(AppStrings.Get(lang, "Common.Cancel")))
            : HStack(4,
                entries.Count > 0
                    ? Button(
                            Caption(AppStrings.Get(lang, "Shell.Notifications.Select")),
                            onEnterSelectMode)
                        .SubtleButton()
                        .Padding(8, 4)
                        .AutomationId("Shell_NotificationsSelect")
                        .AutomationName(AppStrings.Get(lang, "Shell.Notifications.Select"))
                    : null,
                Button(
                        HStack(6, Icon(FontIcon(FluentIcons.Refresh, 12)), Caption(AppStrings.Get(lang, "Shell.Notifications.CheckAll"))),
                        onCheckUpdates)
                    .SubtleButton()
                    .Padding(8, 4)
                    .IsEnabled(!state.IsScanning)
                    .ToolTip(AppStrings.Get(lang, "Common.CheckUpdatesTooltip"))
                    .AutomationName(AppStrings.Get(lang, "Shell.Notifications.CheckAll"))
                    .AutomationId("Shell_NotificationsCheckUpdates"));

        Element header = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            HStack(8,
                BodyStrong(AppStrings.Get(lang, "Shell.Notifications.Title")).VAlign(VerticalAlignment.Center),
                unreadCount > 0 ? AurequoTokens.FluentBadge(unreadCount.ToString(), BadgeTone.Accent).VAlign(VerticalAlignment.Center) : null)
                .Grid(0, 0),
            headerActions.Grid(0, 1));

        Element? selectionBar = selectMode && selectedVisibleIds.Length > 0
            ? Border(
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Caption(AppStrings.Format(lang, "Shell.Notifications.SelectedCount", selectedVisibleIds.Length))
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(0, 0),
                    HStack(6,
                        Button(
                                HStack(5, Icon(FontIcon(FluentIcons.CheckMark, 12)), Caption(AppStrings.Get(lang, "Shell.Notifications.MarkAsRead"))),
                                () => onMarkRead(selectedVisibleIds, true))
                            .Padding(8, 4)
                            .AutomationId("Shell_NotificationsMarkRead")
                            .AutomationName(AppStrings.Get(lang, "Shell.Notifications.MarkAsRead")),
                        Button(
                                HStack(5, Icon(FontIcon(FluentIcons.Delete, 12)), Caption(AppStrings.Get(lang, "Shell.Notifications.Delete"))),
                                () => onDelete(selectedVisibleIds))
                            .Padding(8, 4)
                            .AutomationId("Shell_NotificationsDelete")
                            .AutomationName(AppStrings.Get(lang, "Shell.Notifications.Delete")))
                        .Grid(0, 1)))
                .Padding(8, 6)
                .CornerRadius(6)
                .Background(Theme.LayerFill)
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .AutomationId("Shell_NotificationsSelectionBar")
            : null;

        return VStack(10,
                header,
                Border().Height(1).Background(Theme.DividerStroke),
                selectionBar,
                body)
            .Width(372)
            .Padding(4)
            .AutomationId("Shell_NotificationsFlyout");
    }

    private static Element BuildNotificationItemRow(
        NotificationEntry entry,
        string lang,
        bool isRead,
        bool selectMode,
        bool isSelected,
        Action onClick,
        Action<bool> onSetSelected,
        Action onMarkRead,
        Action onDelete)
    {
        ThemeRef iconBrush = entry.Tone == BadgeTone.Critical ? Theme.SystemCritical : Theme.Accent;
        string safeSuffix = SafeNotifId(entry.Id);

        Element? checkColumn = selectMode
            ? CheckBox(isSelected, isChecked => onSetSelected(isChecked == true))
                .MinWidth(0)
                .Padding(0)
                .VAlign(VerticalAlignment.Center)
                .AutomationId($"Shell_NotifCheck_{safeSuffix}")
                .AutomationName(entry.Title)
                .Grid(0, 0)
            : null;

        Element titleBlock = isRead
            ? Body(entry.Title).TextWrapping(TextWrapping.Wrap).MaxLines(2)
            : BodyStrong(entry.Title).TextWrapping(TextWrapping.Wrap).MaxLines(2);

        Element badgeStack = isRead
            ? VStack(4,
                AurequoTokens.FluentBadge(AppStrings.Get(lang, "Shell.Notifications.ReadBadge"), BadgeTone.Neutral)
                    .HAlign(HorizontalAlignment.Right))
            : AurequoTokens.FluentBadge(entry.BadgeLabel, entry.Tone);

        Element rowContent = Grid(
            selectMode
                ? [GridSize.Auto, GridSize.Auto, GridSize.Star(), GridSize.Auto]
                : [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            [GridSize.Auto],
            checkColumn,
            FluentGlyph(entry.IconGlyph, 14, iconBrush)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, 2, 0, 0)
                .Grid(0, selectMode ? 1 : 0),
            VStack(2,
                titleBlock,
                Caption(entry.Description)
                    .TextWrapping(TextWrapping.Wrap)
                    .MaxLines(2)
                    .Foreground(Theme.SecondaryText))
                .Grid(0, selectMode ? 2 : 1),
            badgeStack
                .VAlign(VerticalAlignment.Center)
                .Grid(0, selectMode ? 3 : 2)) with
        {
            ColumnSpacing = 10
        };

        string markReadLabel = isRead
            ? AppStrings.Get(lang, "Shell.Notifications.MarkAsUnread")
            : AppStrings.Get(lang, "Shell.Notifications.MarkAsRead");
        string deleteLabel = AppStrings.Get(lang, "Shell.Notifications.Delete");

        return Button(rowContent, onClick)
            .SubtleButton()
            .Opacity(isRead ? 0.65 : 1.0)
            .HAlign(HorizontalAlignment.Stretch)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .Padding(10, 8)
            .CornerRadius(6)
            .AutomationId(entry.RowAutomationId)
            .AutomationName(entry.Title)
            .Set(btn =>
            {
                var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
                var markItem = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
                {
                    Text = markReadLabel,
                    Icon = new Microsoft.UI.Xaml.Controls.FontIcon { Glyph = FluentIcons.CheckMark, FontSize = 14 }
                };
                AutomationProperties.SetAutomationId(markItem, $"Shell_NotifCtx_MarkRead_{safeSuffix}");
                AutomationProperties.SetName(markItem, markReadLabel);
                markItem.Click += (_, _) => onMarkRead();
                flyout.Items.Add(markItem);

                var deleteItem = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
                {
                    Text = deleteLabel,
                    Icon = new Microsoft.UI.Xaml.Controls.FontIcon { Glyph = FluentIcons.Delete, FontSize = 14 }
                };
                if (Application.Current.Resources.TryGetValue("SystemFillColorCriticalBrush", out object? criticalResource)
                    && criticalResource is Brush criticalBrush)
                {
                    deleteItem.Foreground = criticalBrush;
                }
                AutomationProperties.SetAutomationId(deleteItem, $"Shell_NotifCtx_Delete_{safeSuffix}");
                AutomationProperties.SetName(deleteItem, deleteLabel);
                deleteItem.Click += (_, _) => onDelete();
                flyout.Items.Add(deleteItem);

                btn.ContextFlyout = flyout;
            });
    }

    private static Element BuildSeasonalTitleBarBadge(string lang, SeasonalThemeKind kind, bool isDark, Action onOpenSettings)
    {
        SeasonalHolidaySchedule schedule = SeasonalThemeResolver.GetSchedule(SeasonalThemeResolver.AutoMode);
        string label = kind switch
        {
            SeasonalThemeKind.NewYear => AppStrings.Format(lang, "Seasonal.Badge.NewYear", schedule.NewYearDate.Year),
            SeasonalThemeKind.LunarNewYear => AppStrings.Format(lang, "Seasonal.Badge.LunarNewYear", schedule.LunarCanChiYear),
            _ => string.Empty
        };
        string greeting = kind switch
        {
            SeasonalThemeKind.NewYear => AppStrings.Format(lang, "Seasonal.Greeting.NewYear", schedule.NewYearDate.Year),
            SeasonalThemeKind.LunarNewYear => AppStrings.Format(lang, "Seasonal.Greeting.LunarNewYear", schedule.LunarCanChiYear),
            _ => string.Empty
        };

        return Button(
                HStack(6,
                    SeasonalAmbientOverlay.RenderBadgeIcon(kind, isDark),
                    Caption(label).SemiBold().Foreground(Theme.AccentText).VAlign(VerticalAlignment.Center)),
                onOpenSettings)
            .Padding(10, 4)
            .CornerRadius(12)
            .Background(Theme.ControlFillSecondary)
            .BorderBrush(Theme.CardStroke)
            .BorderThickness(1)
            .VAlign(VerticalAlignment.Center)
            .ToolTip(greeting)
            .AutomationId("Shell_SeasonalBadge")
            .AutomationName(greeting);
    }

    private static void SyncNavItemsLocalization(Microsoft.UI.Xaml.Controls.NavigationView? navigation, string? lang)
    {
        if (navigation is null)
        {
            return;
        }

        string mcpLabel = AppStrings.Get(lang, "Shell.Nav.Mcp");
        string skillsLabel = AppStrings.Get(lang, "Shell.Nav.Skills");
        string settingsLabel = AppStrings.Get(lang, "Shell.Nav.Settings");

        foreach (var item in navigation.MenuItems.OfType<NavigationViewItem>())
        {
            string? tag = item.Tag as string;
            string label = tag == "skills" ? skillsLabel : mcpLabel;
            item.Content = label;
            AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, label);
            if (tag == "mcp")
            {
                AgentBrandIcon.BindThemeAwareMcpNavIcon(item);
            }
        }

        if (navigation.SettingsItem is NavigationViewItem settingsItem)
        {
            settingsItem.Content = settingsLabel;
            AutomationProperties.SetName(settingsItem, settingsLabel);
            ToolTipService.SetToolTip(settingsItem, settingsLabel);
        }
    }

    private static string RouteDisplayName(string? lang, AppRoute route) => route switch
    {
        AppRoute.Skills   => AppStrings.Get(lang, "Shell.Nav.Skills"),
        AppRoute.Settings => AppStrings.Get(lang, "Shell.Nav.Settings"),
        _                 => AppStrings.Get(lang, "Shell.Nav.Mcp")
    };

    private static string SkillsStatusAccessibleName(string? lang, int updates, int missing)
    {
        var labels = new List<string>();
        if (updates > 0)
        {
            labels.Add(updates == 1
                ? AppStrings.Get(lang, "Shell.SkillsStatus.OneUpdate")
                : AppStrings.Format(lang, "Shell.SkillsStatus.ManyUpdates", updates));
        }
        if (missing > 0)
        {
            labels.Add(missing == 1
                ? AppStrings.Get(lang, "Shell.SkillsStatus.OneMissing")
                : AppStrings.Format(lang, "Shell.SkillsStatus.ManyMissing", missing));
        }
        return string.Join(", ", labels);
    }

    private static void UpdateNavBadges(
        Microsoft.UI.Xaml.Controls.NavigationView? navigation,
        string? lang,
        int mcpUpdateCount,
        int skillUpdateCount,
        int missingSourceCount)
    {
        if (navigation is null)
        {
            return;
        }

        var mcpItem = navigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, "mcp", StringComparison.Ordinal));
        if (mcpItem is not null)
        {
            if (mcpUpdateCount > 0)
            {
                string mcpAccessName = mcpUpdateCount == 1
                    ? AppStrings.Get(lang, "Shell.McpStatus.OneUpdate")
                    : AppStrings.Format(lang, "Shell.McpStatus.ManyUpdates", mcpUpdateCount);
                if (mcpItem.InfoBadge is Microsoft.UI.Xaml.Controls.InfoBadge existingMcp)
                {
                    existingMcp.Value = mcpUpdateCount;
                    AutomationProperties.SetName(existingMcp, mcpAccessName);
                }
                else
                {
                    var badge = new Microsoft.UI.Xaml.Controls.InfoBadge { Value = mcpUpdateCount };
                    AutomationProperties.SetAutomationId(badge, "NavMcp_UpdateBadge");
                    AutomationProperties.SetName(badge, mcpAccessName);
                    mcpItem.InfoBadge = badge;
                }
            }
            else
            {
                mcpItem.InfoBadge = null;
            }
        }

        var skillsItem = navigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, "skills", StringComparison.Ordinal));
        if (skillsItem is null)
        {
            return;
        }

        int total = skillUpdateCount + missingSourceCount;
        if (total > 0)
        {
            string accessibleName = SkillsStatusAccessibleName(lang, skillUpdateCount, missingSourceCount);
            if (skillsItem.InfoBadge is Microsoft.UI.Xaml.Controls.InfoBadge existing)
            {
                existing.Value = total;
                AutomationProperties.SetName(existing, accessibleName);
            }
            else
            {
                var badge = new Microsoft.UI.Xaml.Controls.InfoBadge { Value = total };
                AutomationProperties.SetAutomationId(badge, "NavSkills_UpdateBadge");
                AutomationProperties.SetName(badge, accessibleName);
                skillsItem.InfoBadge = badge;
            }
        }
        else
        {
            skillsItem.InfoBadge = null;
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject node)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            var child = VisualTreeHelper.GetChild(node, index);
            if (child is FrameworkElement element) yield return element;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private sealed record ErrorFallbackProps(Exception Error, string Language, Action OnRetry, Action<string> AnnounceAssertive);

    private sealed class ErrorFallbackView : Component<ErrorFallbackProps>
    {
        public override Element Render()
        {
            UseEffect(() =>
            {
                Props.AnnounceAssertive(AppStrings.Format(Props.Language, "Shell.Error.Announce", Props.Error.Message));
            }, Props.Error.Message);

            return VStack(12,
                InfoBar(AppStrings.Get(Props.Language, "Shell.Error.Title"), Props.Error.Message)
                    .Error()
                    .IsClosable(false) with { IsOpen = true },
                Button(AppStrings.Get(Props.Language, "Shell.Error.Retry"), Props.OnRetry)
                    .AccentButton()
                    .AutomationId("Shell_ErrorRetry")
            )
            .Padding(24)
            .AutomationId("Shell_ErrorBoundaryFallback");
        }
    }
}

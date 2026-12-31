using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Aurequo.App.Components;
using Aurequo.App.Components.Pages;
using Aurequo.App.State;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Aurequo.App.Tests;

internal static class UiTestHarness
{
    private static readonly ConditionalWeakTable<AppStore, HermeticSeamConfig> StoreSeams = new();
    public static string TestTempRoot =>
        Path.GetFullPath(Environment.GetEnvironmentVariable("AUREQUO_UI_TEST_TEMP_ROOT")
            ?? Path.Combine(Path.GetTempPath(), "Aurequo-UI-Tests"));

    public static FrameworkElement RootElement =>
        (FrameworkElement)Program.TestWindow.NativeWindow.Content;

    public static IEnumerable<FrameworkElement> Tree(DependencyObject? node)
    {
        if (node is null) yield break;
        if (node is FrameworkElement hidden && hidden.Visibility == Visibility.Collapsed) yield break;
        if (node is FrameworkElement element) yield return element;

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int index = 0; index < count; index++)
        {
            foreach (var child in Tree(VisualTreeHelper.GetChild(node, index)))
            {
                yield return child;
            }
        }
    }

    public static IEnumerable<FrameworkElement> TreeIncludingCollapsed(DependencyObject? node)
    {
        if (node is null) yield break;
        if (node is FrameworkElement element) yield return element;

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int index = 0; index < count; index++)
        {
            foreach (var child in TreeIncludingCollapsed(VisualTreeHelper.GetChild(node, index)))
            {
                yield return child;
            }
        }
    }

    public static FrameworkElement[] Elements() =>
        Tree(Program.TestWindow.NativeWindow.Content).ToArray();

    public static string[] Texts() =>
        Elements().OfType<TextBlock>().Select(t => t.Text).ToArray();

    public static IReadOnlyList<Popup> OpenPopups()
    {
        var xamlRoot = Program.TestWindow.NativeWindow.Content?.XamlRoot;
        return xamlRoot is null
            ? []
            : VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
    }

    public static FrameworkElement[] PopupElements()
    {
        var result = new List<FrameworkElement>();
        var popups = OpenPopups();
        var popupTrees = popups.SelectMany(p => Tree(p.Child)).ToArray();

        foreach (var popup in popups)
        {
            if (popup.Child is FrameworkElement childFe && childFe.Parent is ContentDialog parentDialog)
            {
                result.Add(parentDialog);
            }
        }

        if (popups.Count > 0)
        {
            var popupSet = popupTrees.Cast<DependencyObject>().ToHashSet();
            foreach (var dialog in TreeIncludingCollapsed(Program.TestWindow.NativeWindow.Content).OfType<ContentDialog>())
            {
                if (dialog.Content is DependencyObject contentObj && popupSet.Contains(contentObj))
                {
                    result.Add(dialog);
                }
            }
        }

        result.AddRange(popupTrees);
        return result.Distinct().ToArray();
    }

    public static FrameworkElement[] ElementsIncludingPopups() =>
        Elements().Concat(PopupElements()).ToArray();

    public static string[] TextsIncludingPopups() =>
        ElementsIncludingPopups().OfType<TextBlock>().Select(t => t.Text).ToArray();

    public static T FindByAutomationId<T>(string automationId, bool includePopups = false)
        where T : FrameworkElement
    {
        var match = TryFindByAutomationId<T>(automationId, includePopups);
        if (match is not null)
        {
            return match;
        }

        var source = includePopups ? ElementsIncludingPopups() : Elements();

        var foundIds = source
            .Select(e => $"{e.GetType().Name}:{AutomationProperties.GetAutomationId(e)}:{e.Name}")
            .Where(s => !s.EndsWith("::", StringComparison.Ordinal))
            .Take(40);
        var collapsedDialogs = TreeIncludingCollapsed(Program.TestWindow.NativeWindow.Content)
            .OfType<ContentDialog>()
            .Select(d => $"{AutomationProperties.GetAutomationId(d)}(vis={d.Visibility},content={d.Content?.GetType().Name})");
        var popupsInfo = OpenPopups()
            .Select(p => $"Popup(child={p.Child?.GetType().Name},parent={(p.Child as FrameworkElement)?.Parent?.GetType().Name})");

        Assert.Fail($"Element {typeof(T).Name} with AutomationId '{automationId}' (includePopups={includePopups}) not found. Popups=[{string.Join("; ", popupsInfo)}], CollapsedDialogs=[{string.Join("; ", collapsedDialogs)}], Ids=[{string.Join(", ", foundIds)}]");
        throw new InvalidOperationException();
    }

    public static T? TryFindByAutomationId<T>(string automationId, bool includePopups = false)
        where T : FrameworkElement
    {
        var source = includePopups ? ElementsIncludingPopups() : Elements();
        var direct = source.OfType<T>().FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == automationId);
        if (direct is not null)
        {
            return direct;
        }

        if (includePopups && typeof(T) == typeof(ContentDialog))
        {
            string prefix = automationId.EndsWith("_Dialog", StringComparison.Ordinal)
                ? automationId[..^"Dialog".Length]
                : automationId.EndsWith("Dialog", StringComparison.Ordinal)
                    ? automationId[..^"Dialog".Length]
                    : automationId;

            var openDialogs = OpenPopups().Select(p => p.Child).OfType<ContentDialog>().ToArray();
            foreach (var dialog in openDialogs)
            {
                if (Tree(dialog).Any(e => AutomationProperties.GetAutomationId(e).StartsWith(prefix, StringComparison.Ordinal)))
                {
                    return (T)(FrameworkElement)dialog;
                }
            }

            if (openDialogs.Length == 1)
            {
                return (T)(FrameworkElement)openDialogs[0];
            }
        }

        return null;
    }

    public static async Task<T> WaitForElementAsync<T>(
        string automationId,
        bool includePopups = false,
        int timeoutMs = 4000) where T : FrameworkElement
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            var found = TryFindByAutomationId<T>(automationId, includePopups);
            if (found is not null)
            {
                return found;
            }

            await WaitForUiAsync(80);
        }

        return FindByAutomationId<T>(automationId, includePopups);
    }

    public static async Task WaitForUiAsync(int delayMs = 200)
    {
        await Program.TestWindow.Host.WaitForIdleAsync();
        if (delayMs > 0)
        {
            await Task.Delay(delayMs);
        }
        await Program.TestWindow.Host.WaitForIdleAsync();
        (Program.TestWindow.NativeWindow.Content as FrameworkElement)?.UpdateLayout();
    }

    public static async Task MountAsync(Microsoft.UI.Reactor.Core.Component component, int settleMs = 320)
    {
        Program.TestWindow.Host.Mount(_ => Microsoft.UI.Reactor.Factories.Border(null));
        await Program.TestWindow.Host.WaitForIdleAsync();
        Program.TestWindow.Host.Mount(component);
        await WaitForUiAsync(settleMs);
    }

    public static async Task MountElementAsync(Element element, int settleMs = 320)
    {
        Program.TestWindow.Host.Mount(_ => Microsoft.UI.Reactor.Factories.Border(null));
        await Program.TestWindow.Host.WaitForIdleAsync();
        Program.TestWindow.Host.Mount(_ => element);
        await WaitForUiAsync(settleMs);
    }

    public static async Task DismissAllOpenDialogsAsync()
    {
        try
        {
            foreach (var tip in ElementsIncludingPopups().OfType<TeachingTip>().Where(t => t.IsOpen).ToArray())
            {
                try { tip.IsOpen = false; } catch { }
            }

            foreach (var dialog in ElementsIncludingPopups().OfType<ContentDialog>().ToArray())
            {
                try { dialog.Hide(); } catch { }
            }

            foreach (var popup in OpenPopups().ToArray())
            {
                if (popup.Child is ContentDialog cd)
                {
                    try { cd.Hide(); } catch { }
                }
                else
                {
                    try { popup.IsOpen = false; } catch { }
                }
            }

            await WaitForUiAsync(120);
        }
        catch
        {
        }
    }

    public static async Task InvokeAsync(Control control, int settleMs = 200)
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
        {
            invoker.Invoke();
        }
        else
        {
            Assert.Fail($"Control {control.GetType().Name} ({AutomationProperties.GetAutomationId(control)}) does not expose IInvokeProvider.");
        }

        await WaitForUiAsync(settleMs);
    }

    public static async Task SetTextAsync(TextBox box, string value, int settleMs = 150)
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(box);
        if (peer?.GetPattern(PatternInterface.Value) is IValueProvider valueProvider)
        {
            valueProvider.SetValue(value);
        }
        else
        {
            box.Text = value;
        }

        await WaitForUiAsync(settleMs);
    }

    public static async Task SetPasswordAsync(PasswordBox box, string value, int settleMs = 150)
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(box);
        if (peer?.GetPattern(PatternInterface.Value) is IValueProvider valueProvider)
        {
            valueProvider.SetValue(value);
        }
        else
        {
            box.Password = value;
        }

        await WaitForUiAsync(settleMs);
    }

    public static async Task SetAutoSuggestTextAsync(AutoSuggestBox box, string value, bool submit = false, int settleMs = 180)
    {
        var innerBox = Tree(box).OfType<TextBox>().FirstOrDefault();
        if (innerBox is not null)
        {
            var innerPeer = FrameworkElementAutomationPeer.CreatePeerForElement(innerBox);
            if (innerPeer?.GetPattern(PatternInterface.Value) is IValueProvider innerVp)
            {
                innerVp.SetValue(value);
            }
            else
            {
                innerBox.Text = value;
            }
        }
        else
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(box);
            if (peer?.GetPattern(PatternInterface.Value) is IValueProvider vp)
            {
                vp.SetValue(value);
            }
            else
            {
                box.Text = value;
            }
        }

        await WaitForUiAsync(settleMs);
    }

    public static string GetComboItemLabel(object? item)
    {
        if (item is string text)
        {
            return text;
        }

        if (item is DependencyObject dep)
        {
            string autoName = AutomationProperties.GetName(dep);
            if (!string.IsNullOrWhiteSpace(autoName))
            {
                return autoName;
            }

            if (item is FrameworkElement fe)
            {
                string? tbText = Tree(fe).OfType<TextBlock>().Select(tb => tb.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                if (!string.IsNullOrWhiteSpace(tbText))
                {
                    return tbText;
                }
            }
        }

        return item?.ToString() ?? string.Empty;
    }

    public static async Task SelectComboAsync(ComboBox combo, int index, int settleMs = 180)
    {
        combo.SelectedIndex = index;
        await WaitForUiAsync(settleMs);
    }

    public static async Task ToggleAsync(ToggleSwitch toggle, bool isOn, int settleMs = 180)
    {
        if (toggle.IsOn != isOn)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(toggle);
            if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
            {
                toggleProvider.Toggle();
            }
            else
            {
                toggle.IsOn = isOn;
            }

            await WaitForUiAsync(settleMs);
        }
    }

    public static async Task SelectTabAsync(FrameworkElement tabContainer, int index, int settleMs = 200)
    {
        if (tabContainer is SelectorBar bar)
        {
            Assert.IsTrue(index >= 0 && index < bar.Items.Count, $"Invalid SelectorBar index {index}.");
            bar.SelectedItem = bar.Items[index];
            await WaitForUiAsync(settleMs);
            return;
        }

        var buttons = Tree(tabContainer).OfType<Button>().ToArray();
        Assert.IsTrue(index >= 0 && index < buttons.Length,
            $"Invalid segmented tab index {index} for '{AutomationProperties.GetAutomationId(tabContainer)}' (found {buttons.Length} buttons).");
        await InvokeAsync(buttons[index], settleMs);
    }

    public static async Task ClickDialogButtonAsync(ContentDialog dialog, string buttonTextOrId, int settleMs = 220)
    {
        var popupButtons = OpenPopups()
            .SelectMany(p => Tree(p.Child))
            .OfType<Button>();

        var dialogButtons = Tree(dialog)
            .OfType<Button>()
            .Concat(popupButtons)
            .Distinct()
            .ToArray();

        var target = dialogButtons.FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == buttonTextOrId)
            ?? dialogButtons.FirstOrDefault(b => string.Equals(b.Name, buttonTextOrId, StringComparison.Ordinal))
            ?? dialogButtons.FirstOrDefault(b => string.Equals(b.Content?.ToString(), buttonTextOrId, StringComparison.Ordinal))
            ?? dialogButtons.FirstOrDefault(b => Tree(b).OfType<TextBlock>().Any(t => string.Equals(t.Text, buttonTextOrId, StringComparison.Ordinal)));

        Assert.IsNotNull(target, $"Button '{buttonTextOrId}' not found inside ContentDialog '{AutomationProperties.GetAutomationId(dialog)}'. Found: [{string.Join(", ", dialogButtons.Select(b => $"{AutomationProperties.GetAutomationId(b)}/{b.Name}/{b.Content}"))}]");
        await InvokeAsync(target, settleMs);
    }

    public static async Task OpenFlyoutAndClickMenuItemAsync(FrameworkElement buttonOrSplit, params string[] itemPath)
    {
        Assert.IsTrue(itemPath.Length > 0, "Menu item path must not be empty.");

        if (buttonOrSplit is SplitButton split)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(split);
            if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expander)
            {
                expander.Expand();
            }
            else
            {
                split.Flyout?.ShowAt(split);
            }
        }
        else if (buttonOrSplit is DropDownButton dropDown)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(dropDown);
            if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
            {
                invoker.Invoke();
            }
            else
            {
                dropDown.Flyout?.ShowAt(dropDown);
            }
        }
        else if (buttonOrSplit is Button btn)
        {
            await InvokeAsync(btn, 220);
        }
        else
        {
            Assert.Fail($"Unsupported flyout trigger control: {buttonOrSplit.GetType().Name}");
        }

        await WaitForUiAsync(220);

        for (int i = 0; i < itemPath.Length - 1; i++)
        {
            string subText = itemPath[i];
            var subItem = PopupElements().OfType<MenuFlyoutSubItem>()
                .FirstOrDefault(s => string.Equals(s.Text, subText, StringComparison.Ordinal));
            Assert.IsNotNull(subItem, $"MenuFlyoutSubItem '{subText}' not found in open popups. Visible items: [{string.Join(", ", PopupElements().OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItemBase>().Select(x => x.GetType().Name))}]");

            var subPeer = FrameworkElementAutomationPeer.CreatePeerForElement(subItem);
            if (subPeer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider subExpander)
            {
                subExpander.Expand();
            }

            await WaitForUiAsync(220);
        }

        string leafText = itemPath[^1];
        var menuItem = PopupElements().OfType<MenuFlyoutItem>()
            .FirstOrDefault(m => string.Equals(m.Text, leafText, StringComparison.Ordinal));
        Assert.IsNotNull(menuItem, $"MenuFlyoutItem '{leafText}' not found in open popups. Found MenuFlyoutItems: [{string.Join(", ", PopupElements().OfType<MenuFlyoutItem>().Select(m => m.Text))}]");

        var itemPeer = FrameworkElementAutomationPeer.CreatePeerForElement(menuItem);
        if (itemPeer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider itemInvoker)
        {
            itemInvoker.Invoke();
        }
        else
        {
            Assert.Fail($"MenuFlyoutItem '{leafText}' does not expose IInvokeProvider.");
        }

        await WaitForUiAsync(240);
    }

    public static int GetSelectedTabIndex(SelectorBar bar) =>
        bar.SelectedItem is null ? -1 : bar.Items.IndexOf(bar.SelectedItem);

    public static async Task ScrollVirtualListAsync(FrameworkElement listElement, double verticalOffset, int settleMs = 200)
    {
        var scrollView = listElement as ScrollView ?? Tree(listElement).OfType<ScrollView>().FirstOrDefault();
        if (scrollView is not null)
        {
            scrollView.ScrollTo(0, verticalOffset, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
            await WaitForUiAsync(settleMs);
            return;
        }

        var scrollViewer = listElement as ScrollViewer ?? Tree(listElement).OfType<ScrollViewer>().FirstOrDefault();
        Assert.IsNotNull(scrollViewer, $"No ScrollView or ScrollViewer found for {AutomationProperties.GetAutomationId(listElement)}.");
        scrollViewer.ChangeView(null, verticalOffset, null, disableAnimation: true);
        await WaitForUiAsync(settleMs);
    }

    public static async Task ResetSkillsPageFiltersAsync()
    {
        if (TryFindByAutomationId<AutoSuggestBox>("Skills_SearchInput") is { } search && !string.IsNullOrEmpty(search.Text))
        {
            await SetAutoSuggestTextAsync(search, string.Empty, submit: false, settleMs: 140);
        }

        foreach (string filterId in new[] { "Skills_TargetFilter", "Skills_CategoryFilter", "Skills_StatusFilter" })
        {
            if (TryFindByAutomationId<ComboBox>(filterId) is { } combo && combo.Items.Count > 0 && combo.SelectedIndex != 0)
            {
                await SelectComboAsync(combo, 0, 120);
            }
        }
    }

    public static void AssertInsideHorizontally(FrameworkElement element, FrameworkElement root, string context)
    {
        var origin = element.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point());
        Assert.IsTrue(
            origin.X >= -1 && origin.X + element.ActualWidth <= root.ActualWidth + 1,
            $"{context}: {element.GetType().Name} ({AutomationProperties.GetAutomationId(element)}) outside viewport, x={origin.X}, width={element.ActualWidth}, viewport={root.ActualWidth}");
    }

    public static Windows.Foundation.Rect BoundsRelativeTo(FrameworkElement element, FrameworkElement ancestor)
    {
        var origin = element.TransformToVisual(ancestor).TransformPoint(new Windows.Foundation.Point());
        return new Windows.Foundation.Rect(origin.X, origin.Y, element.ActualWidth, element.ActualHeight);
    }

    public static void AssertVisibleBoundsInside(FrameworkElement element, FrameworkElement ancestor, string context)
    {
        Assert.AreEqual(Visibility.Visible, element.Visibility, $"{context}: element is not visible.");
        var bounds = BoundsRelativeTo(element, ancestor);
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0,
            $"{context}: expected positive visible bounds, actual={bounds}.");
        Assert.IsTrue(
            bounds.X >= -1 && bounds.Y >= -1 &&
            bounds.Right <= ancestor.ActualWidth + 1 && bounds.Bottom <= ancestor.ActualHeight + 1,
            $"{context}: bounds {bounds} exceed ancestor {ancestor.ActualWidth:F1}x{ancestor.ActualHeight:F1}.");
    }

    public static void AssertNoHorizontalOverlap(
        Windows.Foundation.Rect first,
        Windows.Foundation.Rect second,
        string context)
    {
        Assert.IsTrue(
            first.Right <= second.Left + 1 || second.Right <= first.Left + 1,
            $"{context}: horizontal bounds overlap ({first} and {second}).");
    }

    public static SettingsPage CreateHermeticSettingsPage(
        AppStore store,
        InMemoryPatStore? patStore = null,
        Func<bool>? getStartup = null,
        Action<bool>? setStartup = null,
        Func<Task<string?>>? pickFolderAsync = null,
        Action<string>? openFolder = null)
    {
        var pats = patStore ?? new InMemoryPatStore();
        return new SettingsPage(
            store: store,
            setStartup: setStartup ?? (_ => { }),
            getStartup: getStartup ?? (() => false),
            pickFolderAsync: pickFolderAsync ?? (() => Task.FromResult<string?>(null)),
            openFolder: openFolder ?? (_ => { }),
            readGitHubPat: pats.Read,
            saveGitHubPat: pats.Save,
            deleteGitHubPat: pats.Delete);
    }

    public static SkillsPage CreateHermeticSkillsPage(
        AppStore store,
        TestPathsScope paths,
        IGitHubSkillsRegistryService? registry = null,
        ISkillsScannerService? scanner = null,
        ISkillsSyncService? sync = null,
        Action<string>? openFolder = null,
        ISkillSourceProviderResolver? providers = null,
        Action<string>? openFile = null,
        Func<Task<string?>>? pickLocalFolder = null)
    {
        var effectiveRegistry = registry ?? new StubGitHubSkillsRegistryService([]);
        var effectiveProviders = providers ?? new SkillSourceProviderResolver(new ISkillSourceProvider[]
        {
            new GitHubSkillSourceProvider(effectiveRegistry),
            new GitLabSkillSourceProvider()
        });
        var effectiveScanner = scanner ?? new SkillsScannerService(effectiveRegistry, paths.UserProfileDir, effectiveProviders);
        var effectiveSync = sync ?? new SkillsSyncService(effectiveScanner, effectiveRegistry, paths.UserProfileDir, effectiveProviders);

        return new SkillsPage(
            store: store,
            scanner: effectiveScanner,
            sync: effectiveSync,
            registry: effectiveRegistry,
            openFolder: openFolder ?? (_ => { }),
            providers: effectiveProviders,
            openFile: openFile ?? (_ => { }),
            pickLocalFolder: pickLocalFolder);
    }

    public static McpPage CreateHermeticMcpPage(
        AppStore store,
        TestPathsScope paths,
        IMcpScannerService? scanner = null,
        IMcpSyncService? sync = null,
        Action<string>? openConfigFile = null)
    {
        var stashStore = new McpStashStore(paths.McpStashPath);
        var effectiveScanner = scanner ?? new McpScannerService(
            stashStore: stashStore,
            userProfileOverride: paths.UserProfileDir,
            appDataOverride: paths.AppDataDir,
            stashPathOverride: paths.McpStashPath);
        var effectiveSync = sync ?? new McpSyncService(
            stashStore: stashStore,
            userProfileOverride: paths.UserProfileDir,
            stashPathOverride: paths.McpStashPath);

        return new McpPage(
            store: store,
            scanner: effectiveScanner,
            sync: effectiveSync,
            openConfigFile: openConfigFile ?? (_ => { }));
    }

    public static AppShellComponent CreateHermeticShell(
        AppStore store,
        TestPathsScope paths,
        InMemoryPatStore? patStore = null,
        IGitHubSkillsRegistryService? registry = null,
        ISkillsScannerService? scanner = null,
        ISkillsSyncService? sync = null,
        IMcpScannerService? mcpScanner = null,
        IMcpSyncService? mcpSync = null,
        Func<Task<string?>>? pickFolderAsync = null,
        Action<string>? openFolder = null,
        Action<string>? openConfigFile = null,
        Func<Element>? renderMcpPage = null,
        Func<AppRoute, Element?>? testRouteOverride = null,
        ISkillSourceProviderResolver? providers = null)
    {
        var pats = patStore ?? new InMemoryPatStore();
        var effectiveRegistry = registry ?? new StubGitHubSkillsRegistryService(Array.Empty<UpstreamSkillEntry>());
        var effectiveProviders = providers ?? new SkillSourceProviderResolver(new ISkillSourceProvider[]
        {
            new GitHubSkillSourceProvider(effectiveRegistry),
            new GitLabSkillSourceProvider()
        });
        var effectiveScanner = scanner ?? new SkillsScannerService(effectiveRegistry, paths.UserProfileDir, effectiveProviders);
        var effectiveSync = sync ?? new SkillsSyncService(effectiveScanner, effectiveRegistry, paths.UserProfileDir, effectiveProviders);
        var mcpStash = new McpStashStore(paths.McpStashPath);
        var effectiveMcpScanner = mcpScanner ?? new McpScannerService(
            stashStore: mcpStash,
            userProfileOverride: paths.UserProfileDir,
            appDataOverride: paths.AppDataDir,
            stashPathOverride: paths.McpStashPath);
        var effectiveMcpSync = mcpSync ?? new McpSyncService(
            stashStore: mcpStash,
            userProfileOverride: paths.UserProfileDir,
            stashPathOverride: paths.McpStashPath);

        StoreSeams.Remove(store);
        StoreSeams.Add(store, new HermeticSeamConfig(
            Store: store,
            SetStartup: _ => { },
            GetStartup: () => false,
            PickFolderAsync: pickFolderAsync ?? (() => Task.FromResult<string?>(null)),
            OpenFolder: openFolder ?? (_ => { }),
            OpenConfigFile: openConfigFile ?? (_ => { }),
            ReadGitHubPat: pats.Read,
            SaveGitHubPat: pats.Save,
            DeleteGitHubPat: pats.Delete,
            Registry: effectiveRegistry,
            Providers: effectiveProviders,
            Scanner: effectiveScanner,
            Sync: effectiveSync,
            McpScanner: effectiveMcpScanner,
            McpSync: effectiveMcpSync));

        return new AppShellComponent(
            store: store,
            renderMcpPage: renderMcpPage ?? (() => Factories.Component<HermeticMcpPage>()),
            renderSkillsPage: () => Factories.Component<HermeticSkillsPage>(),
            renderSettingsPage: () => Factories.Component<HermeticSettingsPage>(),
            testRouteOverride: testRouteOverride);
    }

    internal static HermeticSeamConfig GetSeamForCurrentStore()
    {
        if (AppStore.Current is not null && StoreSeams.TryGetValue(AppStore.Current, out var config))
        {
            return config;
        }

        string fallbackRoot = Path.Combine(TestTempRoot, "fallback-" + Guid.NewGuid().ToString("N"));
        string fallbackProfile = Path.Combine(fallbackRoot, "profile");
        string fallbackAppData = Path.Combine(fallbackRoot, "appdata");
        string fallbackStash = Path.Combine(fallbackRoot, "mcp-stash.json");
        Directory.CreateDirectory(fallbackProfile);
        Directory.CreateDirectory(fallbackAppData);

        var pats = new InMemoryPatStore();
        var fallbackRegistry = new StubGitHubSkillsRegistryService(Array.Empty<UpstreamSkillEntry>());
        var fallbackProviders = new SkillSourceProviderResolver(new ISkillSourceProvider[]
        {
            new GitHubSkillSourceProvider(fallbackRegistry),
            new GitLabSkillSourceProvider()
        });
        var fallbackScanner = new SkillsScannerService(fallbackRegistry, fallbackProfile, fallbackProviders);
        var fallbackSync = new SkillsSyncService(fallbackScanner, fallbackRegistry, fallbackProfile, fallbackProviders);
        var fallbackMcpStash = new McpStashStore(fallbackStash);
        var fallbackMcpScanner = new McpScannerService(fallbackMcpStash, userProfileOverride: fallbackProfile, appDataOverride: fallbackAppData, stashPathOverride: fallbackStash);
        var fallbackMcpSync = new McpSyncService(fallbackMcpStash, userProfileOverride: fallbackProfile, stashPathOverride: fallbackStash);
        return new HermeticSeamConfig(
            Store: AppStore.Current!,
            SetStartup: _ => { },
            GetStartup: () => false,
            PickFolderAsync: () => Task.FromResult<string?>(null),
            OpenFolder: _ => { },
            OpenConfigFile: _ => { },
            ReadGitHubPat: pats.Read,
            SaveGitHubPat: pats.Save,
            DeleteGitHubPat: pats.Delete,
            Registry: fallbackRegistry,
            Providers: fallbackProviders,
            Scanner: fallbackScanner,
            Sync: fallbackSync,
            McpScanner: fallbackMcpScanner,
            McpSync: fallbackMcpSync);
    }
}

internal sealed record HermeticSeamConfig(
    AppStore Store,
    Action<bool> SetStartup,
    Func<bool> GetStartup,
    Func<Task<string?>> PickFolderAsync,
    Action<string> OpenFolder,
    Action<string> OpenConfigFile,
    Func<string?> ReadGitHubPat,
    Func<string, bool> SaveGitHubPat,
    Func<bool> DeleteGitHubPat,
    IGitHubSkillsRegistryService Registry,
    ISkillSourceProviderResolver Providers,
    ISkillsScannerService Scanner,
    ISkillsSyncService Sync,
    IMcpScannerService McpScanner,
    IMcpSyncService McpSync);

internal sealed class HermeticMcpPage : McpPage
{
    private HermeticMcpPage(HermeticSeamConfig cfg)
        : base(
            cfg.Store,
            cfg.McpScanner,
            cfg.McpSync,
            cfg.OpenConfigFile)
    {
    }

    public HermeticMcpPage() : this(UiTestHarness.GetSeamForCurrentStore()) { }
}

internal sealed class HermeticSettingsPage : SettingsPage
{
    private HermeticSettingsPage(HermeticSeamConfig cfg)
        : base(
            cfg.Store,
            cfg.SetStartup,
            cfg.GetStartup,
            cfg.PickFolderAsync,
            cfg.OpenFolder,
            cfg.ReadGitHubPat,
            cfg.SaveGitHubPat,
            cfg.DeleteGitHubPat)
    {
    }

    public HermeticSettingsPage() : this(UiTestHarness.GetSeamForCurrentStore()) { }
}

internal sealed class HermeticSkillsPage : SkillsPage
{
    private HermeticSkillsPage(HermeticSeamConfig cfg)
        : base(
            cfg.Store,
            cfg.Scanner,
            cfg.Sync,
            cfg.Registry,
            cfg.OpenFolder,
            cfg.Providers)
    {
    }

    public HermeticSkillsPage() : this(UiTestHarness.GetSeamForCurrentStore()) { }
}

internal sealed class IsolatedStoreScope : IDisposable
{
    private readonly AppStore _previousStore;
    public string TempDir { get; }
    public string SettingsPath { get; }
    public AppSettingsService SettingsService { get; }
    public AppStore Store { get; }

    public IsolatedStoreScope(
        Func<AppSettings, AppSettings>? configureSettings = null,
        TimeProvider? clock = null)
    {
        _previousStore = AppStore.Current;
        TempDir = Path.Combine(UiTestHarness.TestTempRoot, "store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        SettingsPath = Path.Combine(TempDir, "settings.json");
        SettingsService = new AppSettingsService(SettingsPath);
        // Existing UI tests expect pages to mount directly without a first-run modal dialog;
        // QuickSetupDialog tests opt in explicitly via configureSettings: s => s with { HasCompletedInitialSetup = false }.
        SettingsService.Update(s => s with { HasCompletedInitialSetup = true });
        if (configureSettings is not null)
        {
            SettingsService.Update(configureSettings);
        }

        Store = new AppStore(SettingsService, clock ?? new FixedClock(Program.FixtureTime));
    }

    public void Dispose()
    {
        AppStore.Current = _previousStore;
        try { Store.Dispose(); } catch { }
        try
        {
            if (Directory.Exists(TempDir))
            {
                Directory.Delete(TempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

internal sealed class TestPathsScope : IDisposable
{
    public string RootDir { get; }
    public string UserProfileDir { get; }
    public string AppDataDir { get; }
    public string McpStashPath { get; }
    public string CachePath { get; }
    public string WorkspacesRoot { get; }

    public TestPathsScope()
    {
        RootDir = Path.Combine(UiTestHarness.TestTempRoot, "fs-" + Guid.NewGuid().ToString("N"));
        UserProfileDir = Path.Combine(RootDir, "profile");
        AppDataDir = Path.Combine(RootDir, "appdata");
        McpStashPath = Path.Combine(RootDir, "localappdata", "mcp-stash.json");
        CachePath = Path.Combine(RootDir, "cache", "skills-tree-cache.json");
        WorkspacesRoot = Path.Combine(RootDir, "workspaces");

        Directory.CreateDirectory(UserProfileDir);
        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(Path.GetDirectoryName(McpStashPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        Directory.CreateDirectory(WorkspacesRoot);
    }

    public string CreateWorkspace(string name, params string[] subpaths)
    {
        string ws = Path.Combine(WorkspacesRoot, name);
        Directory.CreateDirectory(ws);
        foreach (string sub in subpaths)
        {
            Directory.CreateDirectory(Path.Combine(ws, sub.Replace('/', Path.DirectorySeparatorChar)));
        }
        return ws;
    }

    public static string WriteSkill(
        string targetRoot,
        string skillId,
        string skillMdContent,
        IReadOnlyDictionary<string, string>? extraFiles = null)
    {
        string dir = Path.Combine(targetRoot, skillId);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "SKILL.md"), skillMdContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (extraFiles is not null)
        {
            foreach (var (rel, text) in extraFiles)
            {
                string filePath = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                File.WriteAllText(filePath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }

        return dir;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDir))
            {
                Directory.Delete(RootDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}

internal sealed class InMemoryPatStore
{
    public string? Pat { get; set; }
    public int SaveCount { get; private set; }
    public int DeleteCount { get; private set; }

    public string? Read() => string.IsNullOrWhiteSpace(Pat) ? null : Pat;

    public bool Save(string value)
    {
        Pat = value;
        SaveCount++;
        return true;
    }

    public bool Delete()
    {
        Pat = null;
        DeleteCount++;
        return true;
    }
}

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    public List<(string Method, string Url, string? AuthHeader, string? IfNoneMatch)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? auth = request.Headers.Authorization is { } a ? $"{a.Scheme} {a.Parameter}" : null;
        string? inm = request.Headers.TryGetValues("If-None-Match", out var vals) ? string.Join(",", vals) : null;
        Requests.Add((request.Method.Method, request.RequestUri?.ToString() ?? string.Empty, auth, inm));
        return await handler(request, cancellationToken).ConfigureAwait(false);
    }

    public static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK, string? etag = null)
    {
        var resp = new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(etag))
        {
            resp.Headers.TryAddWithoutValidation("ETag", etag);
        }
        return resp;
    }

    public static HttpResponseMessage RawTextResponse(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(text, new UTF8Encoding(false), "text/plain")
        };
}

internal sealed class StubGitHubSkillsRegistryService : IGitHubSkillsRegistryService
{
    private readonly List<UpstreamSkillEntry> _skills;
    private readonly Dictionary<string, Dictionary<string, string>> _filesByKey;
    private readonly Dictionary<string, SkillManifest> _manifestsByKey;

    public int RefreshCallCount { get; private set; }
    public int DownloadCallCount { get; private set; }
    public IReadOnlyList<string> WarningsToEmit { get; set; } = [];

    public StubGitHubSkillsRegistryService(
        IEnumerable<UpstreamSkillEntry> skills,
        Dictionary<string, Dictionary<string, string>>? filesByKey = null,
        Dictionary<string, SkillManifest>? manifestsByKey = null)
    {
        _skills = skills.ToList();
        _filesByKey = filesByKey ?? new(StringComparer.OrdinalIgnoreCase);
        _manifestsByKey = manifestsByKey ?? new(StringComparer.OrdinalIgnoreCase);
    }

    public void ReplaceSkills(IEnumerable<UpstreamSkillEntry> newSkills)
    {
        _skills.Clear();
        _skills.AddRange(newSkills);
    }

    public Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default) =>
        Task.FromResult("main");

    public Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        RefreshCallCount++;
        var results = new List<RepoTreeFetchResult>();
        foreach (var repo in repos.Where(r => r.IsEnabled))
        {
            var matching = _skills
                .Where(s => string.Equals(s.SourceRepo, repo.OwnerRepo, StringComparison.OrdinalIgnoreCase))
                .ToList();
            string? warning = WarningsToEmit.FirstOrDefault();
            results.Add(new RepoTreeFetchResult(repo.OwnerRepo, repo.Branch, matching, FromCache: false, NotModified: false, Truncated: false, WarningMessage: warning));
        }
        return Task.FromResult<IReadOnlyList<RepoTreeFetchResult>>(results);
    }

    public async Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
        IReadOnlyList<SkillSourceRepo> repos,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var results = await RefreshUpstreamAsync(repos, forceRefresh, cancellationToken).ConfigureAwait(false);
        return results.SelectMany(r => r.Skills).ToList();
    }

    public Task<SkillManifest?> FetchSkillManifestAsync(UpstreamSkillEntry skill, CancellationToken cancellationToken = default)
    {
        string key = $"{skill.SourceRepo}:{skill.SkillId}";
        if (_manifestsByKey.TryGetValue(key, out var manifest))
        {
            return Task.FromResult<SkillManifest?>(manifest);
        }

        if (_filesByKey.TryGetValue(key, out var files) && files.TryGetValue("SKILL.md", out string? md))
        {
            return Task.FromResult<SkillManifest?>(SkillManifestParser.ParseContent(md, skill.SkillId));
        }

        return Task.FromResult<SkillManifest?>(null);
    }

    public async Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
        UpstreamSkillEntry skill,
        string stagingDirectory,
        CancellationToken cancellationToken = default)
    {
        DownloadCallCount++;
        Directory.CreateDirectory(stagingDirectory);
        string key = $"{skill.SourceRepo}:{skill.SkillId}";
        var fileMap = _filesByKey.TryGetValue(key, out var configured)
            ? configured
            : new Dictionary<string, string>
            {
                ["SKILL.md"] = $"---\nname: {skill.SkillId}\ndescription: Stub skill {skill.SkillId}\n---\n\n# {skill.SkillId}\n"
            };

        var shas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, content) in fileMap)
        {
            string dest = SkillSafetyGuard.ResolveSafeChildPath(stagingDirectory, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            byte[] bytes = new UTF8Encoding(false).GetBytes(content);
            await File.WriteAllBytesAsync(dest, bytes, cancellationToken).ConfigureAwait(false);
            shas[rel] = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(bytes);
        }

        return shas;
    }
}

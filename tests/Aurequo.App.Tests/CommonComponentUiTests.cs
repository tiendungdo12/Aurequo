using Aurequo.App.Components.Common;
using Aurequo.App.Components.Pages.Mcp;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using static Aurequo.App.Tests.UiTestHarness;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Tests;

[TestClass]
public sealed class CommonComponentUiTests
{
    [UITestMethod]
    public async Task PageHeader_RendersTitleAndPrimaryAction()
    {
        await MountElementAsync(PageHeader.Render(new PageHeaderProps(
            "Common header",
            "A consistent page subtitle.",
            Button("Add", () => { }).AutomationId("Test_PageHeader_Add"))));

        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_PageHeader"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Test_PageHeader_Add"));
        Assert.IsTrue(Texts().Contains("Common header"));
    }

    [UITestMethod]
    public async Task FilterBar_RendersAccessibleSearchAndFilters()
    {
        await MountElementAsync(FilterBar.Render(new FilterBarProps(
            "",
            _ => { },
            "Search by name",
            new[] { Button("Active", () => { }).AutomationId("Test_Filter_Active") },
            "3 items")));

        var search = FindByAutomationId<AutoSuggestBox>("Common_FilterBar_Query");
        Assert.AreEqual("Search by name", search.PlaceholderText);
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Test_Filter_Active"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_FilterBar"));
    }

    [UITestMethod]
    public async Task ItemRow_SeparatesSelectionAndActionControls()
    {
        const string titleText = "A deliberately long skill or server name that must remain visible";
        await MountElementAsync(Border(ItemRow.Render(new ItemRowProps(
            "Test_ItemRow_Select",
            null,
            titleText,
            "Supporting details that wrap without being pushed out of the row.",
            new[]
            {
                AurequoTokens.FluentBadge("Streamable HTTP", BadgeTone.Neutral),
                AurequoTokens.FluentBadge("12 bindings", BadgeTone.Success)
            },
            new[] { Button("Edit", () => { }).AutomationId("Test_ItemRow_Edit") },
            true,
            () => { }))).Width(900));

        var row = FindByAutomationId<FrameworkElement>("Test_ItemRow_Select_Container");
        var selectButton = FindByAutomationId<Button>("Test_ItemRow_Select");
        AssertVisibleBoundsInside(selectButton, row, "Item row selection target");

        var title = Tree(selectButton).OfType<TextBlock>().FirstOrDefault(text => text.Text == titleText);
        Assert.IsNotNull(title, "The item title must be present in the selection target.");
        AssertVisibleBoundsInside(title, selectButton, "Item row title");
        Assert.IsTrue(title.ActualWidth >= 80, $"Item row title was constrained to {title.ActualWidth:F1} DIP.");

        var transportBadge = Tree(row).OfType<TextBlock>().FirstOrDefault(text => text.Text == "Streamable HTTP");
        Assert.IsNotNull(transportBadge, "The transport badge must remain visible.");
        AssertVisibleBoundsInside(transportBadge, row, "Item row transport badge");
        AssertNoHorizontalOverlap(
            BoundsRelativeTo(title, row),
            BoundsRelativeTo(transportBadge, row),
            "Item row title and badges");
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Test_ItemRow_Edit"));
    }

    [UITestMethod]
    public async Task DetailPane_RendersActionsAndContent()
    {
        await MountElementAsync(DetailPane.Render(new DetailPaneProps(
            "Item details",
            "Selected item subtitle",
            Caption("Detail body"),
            new[] { Button("Open", () => { }).AutomationId("Test_DetailPane_Open") })));

        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_DetailPane"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Test_DetailPane_Open"));
        Assert.IsTrue(Texts().Contains("Detail body"));
    }

    [UITestMethod]
    public async Task OverflowMenu_RendersNamedNativeButton()
    {
        await MountElementAsync(OverflowMenu.Render(new OverflowMenuProps(
            "Test_Overflow",
            "More item actions",
            new[] { MenuItem("Remove", () => { }) })));

        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Test_Overflow"));
    }

    [UITestMethod]
    public async Task AgentBindingChip_HasNoOnOffContentAndKeepsItsWidth()
    {
        await MountElementAsync(AgentBindingChip.Render(new AgentBindingChipProps(
            "Test_AgentBinding",
            "Codex",
            "Toggle the server on Codex",
            true,
            true,
            _ => { })));

        var toggle = FindByAutomationId<ToggleSwitch>("Test_AgentBinding");
        Assert.AreEqual(string.Empty, toggle.OnContent);
        Assert.AreEqual(string.Empty, toggle.OffContent);
        Assert.AreEqual("Toggle the server on Codex", AutomationProperties.GetName(toggle));

        double initialWidth = toggle.ActualWidth;
        toggle.IsOn = false;
        await WaitForUiAsync(120);
        Assert.AreEqual(initialWidth, toggle.ActualWidth, 0.5);
    }

    [UITestMethod]
    public async Task McpStats_LabelsServersBindingsAndDisabledExplicitly()
    {
        await MountElementAsync(McpStats.Render(serverCount: 8, bindingCount: 12, disabledCount: 2));

        Assert.IsTrue(Texts().Contains("8 servers"));
        Assert.IsTrue(Texts().Contains("12 bindings"));
        Assert.IsTrue(Texts().Contains("2 disabled"));
    }

    [UITestMethod]
    public async Task ListDetailLayout_UsesVirtualListAndSelectedDetail()
    {
        var props = new ListDetailLayoutProps<string>(
            new[] { "one", "two" },
            value => value,
            value => ItemRow.Render(new ItemRowProps(
                $"Test_ListRow_{value}", null, value, null, Array.Empty<Element>(), Array.Empty<Element>(), value == "one", () => { })),
            "one",
            value => DetailPane.Render(new DetailPaneProps(
                value,
                null,
                Caption($"Detail for {value}"))),
            Caption("No entries"));

        await MountElementAsync(Component<ListDetailLayout<string>, ListDetailLayoutProps<string>>(props));

        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_ListDetail_Items"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_ListDetail_Detail"));
        Assert.IsNotNull(TryFindByAutomationId<FrameworkElement>("Common_ListDetailLayout"));
    }
}
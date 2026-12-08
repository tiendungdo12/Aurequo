using Microsoft.UI.Reactor.Wrappers;
namespace Aurequo.App.Components;

/// <summary>Native Toolkit SettingsCard projected into the Reactor element tree.</summary>
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsCard))]
[WrapElementSlot("HeaderIcon")]
public partial record SettingsCardElement;

/// <summary>Native Toolkit SettingsExpander projected into the Reactor element tree.</summary>
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsExpander))]
[WrapElementSlot("HeaderIcon")]
[WrapElementSlot("Content")]
public partial record SettingsExpanderElement;

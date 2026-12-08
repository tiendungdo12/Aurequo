using System;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App;

/// <summary>
/// DSL helpers for fluent conditional rendering, shorthand FontIcon sizing, and empty borders.
/// </summary>
public static class RenderConditionals
{
    public static Element? ifNotNull<T>(T? value, Func<T, Element?> render) where T : class =>
        value != null ? render(value) : null;

    public static Element? ifNotNull<T>(T? value, Func<T, Element?> render) where T : struct =>
        value.HasValue ? render(value.Value) : null;

    public static Element? ifThen(bool condition, Func<Element?> render) =>
        condition ? render() : null;

    public static Element? ifNot(bool condition, Func<Element?> render) =>
        !condition ? render() : null;

    public static FontIconData FontIcon(string glyph, double fontSize) =>
        Factories.FontIcon(glyph, fontSize: fontSize);

    public static BorderElement Border() =>
        Factories.Border(null);

    public static TextBlockElement FluentGlyph(string glyph, double fontSize, ThemeRef? foreground = null)
    {
        var tb = TextBlock(glyph)
            .FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
            .FontSize(fontSize)
            .Set(textBlock => textBlock.IsTextScaleFactorEnabled = false);
        if (foreground.HasValue)
        {
            tb = tb.Foreground(foreground.Value);
        }
        return tb;
    }
}

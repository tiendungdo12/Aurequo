using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Aurequo.App.Components.Common;

/// <summary>Uses a larger wheel step for inventory lists without changing touch, keyboard or scrollbar input.</summary>
internal static class ListMouseWheel
{
    private const uint SpiGetWheelScrollLines = 0x0068;
    private const double WheelDeltaPerNotch = 120;
    private const double DipPerLine = 48;
    private static readonly ScrollingScrollOptions s_scrollOptions = new(ScrollingAnimationMode.Auto, ScrollingSnapPointsMode.Ignore);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out uint value, uint flags);

    internal static void Attach(ScrollView list)
    {
        // Prevent ScrollPresenter from also processing the same mouse wheel input via InteractionTracker.
        list.IgnoredInputKinds |= ScrollingInputKinds.MouseWheel;
        list.PointerWheelChanged += OnWheel;
    }

    private static void OnWheel(object sender, PointerRoutedEventArgs args)
    {
        var list = (ScrollView)sender;
        var point = args.GetCurrentPoint(list);
        if (point.PointerDeviceType != PointerDeviceType.Mouse || point.Properties.IsHorizontalMouseWheel ||
            (args.KeyModifiers & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift)) != 0)
        {
            return;
        }

        int delta = point.Properties.MouseWheelDelta;
        if (delta == 0 || (delta > 0 ? list.VerticalOffset <= 0 : list.VerticalOffset >= list.ScrollableHeight))
        {
            return;
        }

        uint lines = SystemParametersInfoW(SpiGetWheelScrollLines, 0, out uint configuredLines, 0) ? configuredLines : 3;
        if (lines == 0)
        {
            return;
        }

        double step = lines == uint.MaxValue ? list.ViewportHeight : lines * DipPerLine;
        list.ScrollBy(0, -delta / WheelDeltaPerNotch * step, s_scrollOptions);
        args.Handled = true;
    }
}

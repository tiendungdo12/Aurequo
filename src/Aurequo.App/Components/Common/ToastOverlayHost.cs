using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using static Microsoft.UI.Reactor.Factories;

namespace Aurequo.App.Components.Common;

internal sealed record ToastOverlayHostProps(AppStore Store);

/// <summary>
/// Pure-Reactor bottom-right stacked in-app toast overlay (up to 3 simultaneous toasts).
/// Subscribes only to the toast + language slice so transient confirmations never cause
/// page re-renders or vertical layout shifts.
/// </summary>
internal sealed class ToastOverlayHost : Component<ToastOverlayHostProps>
{
    private readonly record struct ToastSlice(string Language, IReadOnlyList<AppToastItem> Toasts);

    private static readonly IReadOnlyList<AppToastItem> EmptyToasts = [];

    private ToastSlice ReadSlice()
    {
        AppState snap = Props.Store.GetSnapshot();
        return new ToastSlice(snap.Settings.Language, snap.Toasts ?? EmptyToasts);
    }

    public override Element Render()
    {
        ToastSlice slice = UseExternalStore(Props.Store.Subscribe, ReadSlice);
        if (slice.Toasts.Count == 0)
        {
            return Empty();
        }

        Element[] cards = slice.Toasts
            .Select(toast => Component<ToastCardItem, ToastCardProps>(
                new ToastCardProps(toast, slice.Language, Props.Store.DismissToast))
                .WithKey(toast.Id))
            .ToArray();

        return VStack(8, cards)
            .HAlign(HorizontalAlignment.Right)
            .VAlign(VerticalAlignment.Bottom)
            .Margin(0, 0, 20, 20)
            .MaxWidth(380)
            .AutomationId("Shell_ToastOverlay")
            .OnMount(static element =>
            {
                if (element is Microsoft.UI.Xaml.Controls.Panel panel)
                {
                    panel.ChildrenTransitions = new TransitionCollection
                    {
                        new EntranceThemeTransition { FromVerticalOffset = 14, IsStaggeringEnabled = false }
                    };
                }
            });
    }

    private sealed record ToastCardProps(AppToastItem Toast, string Language, Action<string> OnDismiss);

    private sealed class ToastCardItem : Component<ToastCardProps>
    {
        public override Element Render()
        {
            AppToastItem toast = Props.Toast;
            string lang = Props.Language;
            var (isPaused, setIsPaused) = UseState(false);

            UseEffect(() =>
            {
                if (isPaused || toast.DurationMs <= 0)
                {
                    return static () => { };
                }

                var cts = new CancellationTokenSource();
                _ = AutoDismissAsync(toast.Id, toast.DurationMs, Props.OnDismiss, cts.Token);
                return () =>
                {
                    try { cts.Cancel(); } catch { }
                    cts.Dispose();
                };
            }, toast.Id, isPaused, toast.DurationMs);

            string title = toast.ResolveTitle(lang);
            string? message = toast.ResolveMessage?.Invoke(lang);
            string? actionLabel = toast.ResolveActionLabel?.Invoke(lang);

            (string glyph, ThemeRef accentBrush) = toast.Tone switch
            {
                AppToastTone.Success => (FluentIcons.CheckMark, Theme.Ref("SystemFillColorSuccessBrush")),
                AppToastTone.Warning => (FluentIcons.Warning, Theme.Ref("SystemFillColorCautionBrush")),
                AppToastTone.Error => (FluentIcons.ErrorBadge, Theme.Ref("SystemFillColorCriticalBrush")),
                _ => (FluentIcons.Info, Theme.Ref("AccentTextFillColorPrimaryBrush"))
            };

            Element contentColumn = VStack(2,
                Caption(title)
                    .SemiBold()
                    .Foreground(Theme.PrimaryText)
                    .TextWrapping(TextWrapping.Wrap),
                string.IsNullOrWhiteSpace(message)
                    ? null
                    : Caption(message)
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.Wrap),
                !string.IsNullOrWhiteSpace(actionLabel) && toast.OnAction is not null
                    ? Button(Caption(actionLabel).SemiBold(), () =>
                        {
                            toast.OnAction();
                            Props.OnDismiss(toast.Id);
                        })
                        .SubtleButton()
                        .Padding(6, 2)
                        .Margin(-6, 4, 0, 0)
                        .HAlign(HorizontalAlignment.Left)
                        .AutomationName(actionLabel)
                    : null)
                .VAlign(VerticalAlignment.Center);

            Element dismissButton = Button(
                    FluentGlyph(FluentIcons.Close, 10, Theme.SecondaryText)
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center),
                    () => Props.OnDismiss(toast.Id))
                .SubtleButton()
                .Padding(6)
                .Size(26, 26)
                .VAlign(VerticalAlignment.Top)
                .AutomationName(AppStrings.Get(lang, "Toast.Dismiss"))
                .AutomationId(string.IsNullOrWhiteSpace(toast.AutomationId)
                    ? $"Toast_Close_{toast.Id}"
                    : $"{toast.AutomationId}_Close");

            Element card = Border(
                Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Border(FluentGlyph(glyph, 14, accentBrush))
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 2, 10, 0)
                        .Grid(0, 0),
                    contentColumn
                        .Margin(0, 0, 8, 0)
                        .Grid(0, 1),
                    dismissButton.Grid(0, 2)))
                .Padding(12, 10)
                .MinWidth(260)
                .MaxWidth(380)
                .CornerRadius(8)
                .Background(Theme.Ref("AcrylicBackgroundFillColorDefaultBrush"))
                .BorderBrush(Theme.CardStroke)
                .BorderThickness(1)
                .OnPointerEntered((_, _) => setIsPaused(true))
                .OnPointerExited((_, _) => setIsPaused(false))
                .Set(static b => b.UseLayoutRounding = true)
                .AutomationName(string.IsNullOrWhiteSpace(message) ? title : $"{title}. {message}")
                .AutomationId(string.IsNullOrWhiteSpace(toast.AutomationId) ? $"Toast_{toast.Id}" : toast.AutomationId);

            return card;
        }

        private static async Task AutoDismissAsync(string toastId, int durationMs, Action<string> onDismiss, CancellationToken ct)
        {
            try
            {
                await Task.Delay(durationMs, ct);
                if (!ct.IsCancellationRequested)
                {
                    onDismiss(toastId);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}

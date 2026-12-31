using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Aurequo.App.Components.Common;

/// <summary>
/// Shared, per-window width observer for responsive breakpoints via <c>UseExternalStore</c>
/// and synchronous WinUI control bindings via <see cref="BindResponsive{TElement}"/>.
/// Tracks DIP width across both <see cref="AppWindow.Changed"/> (before WinUI's Frame #1 layout pass)
/// and <see cref="Window.SizeChanged"/>, exposing a single stable subscribe delegate per native window.
/// </summary>
public static class WindowBreakpoints
{
    private static readonly ConditionalWeakTable<Window, WindowWidthObserver> Observers = new();
    private static readonly ConditionalWeakTable<XamlRoot, WindowWidthObserver> ObserversByXamlRoot = new();
    private static readonly DependencyProperty ResponsiveBindingProperty = DependencyProperty.RegisterAttached(
        "ResponsiveBinding",
        typeof(ResponsiveBinding),
        typeof(WindowBreakpoints),
        new PropertyMetadata(null));
    private static readonly Func<Action, Action> NoOpSubscribe = static _ => static () => { };

    /// <summary>
    /// Returns the current DIP width of <paramref name="window"/>, or <c>0.0</c> if unavailable.
    /// </summary>
    public static double GetCurrentWidth(ReactorWindow? window)
    {
        if (window?.NativeWindow is not { } nativeWindow)
        {
            return 0.0;
        }

        return GetOrCreateObserver(nativeWindow).RefreshAndGetWidth();
    }

    /// <summary>
    /// Returns the current DIP height of <paramref name="window"/>, or <c>0.0</c> if unavailable.
    /// </summary>
    public static double GetCurrentHeight(ReactorWindow? window)
    {
        if (window?.NativeWindow is not { } nativeWindow)
        {
            return 0.0;
        }

        return GetOrCreateObserver(nativeWindow).RefreshAndGetHeight();
    }

    /// <summary>
    /// Returns a stable <c>UseExternalStore</c> subscribe delegate for <paramref name="window"/>.
    /// When <paramref name="isActive"/> is <see langword="false"/> or <paramref name="window"/> has no native window,
    /// returns a shared no-op delegate.
    /// </summary>
    public static Func<Action, Action> GetSubscribe(ReactorWindow? window, bool isActive = true)
    {
        if (!isActive || window?.NativeWindow is not { } nativeWindow)
        {
            return NoOpSubscribe;
        }

        return GetOrCreateObserver(nativeWindow).SubscribeDelegate;
    }

    /// <summary>
    /// Returns <see langword="true"/> when the current DIP width of <paramref name="window"/> is at least
    /// <paramref name="minWidth"/>.
    /// </summary>
    public static bool Matches(ReactorWindow? window, double minWidth) =>
        GetCurrentWidth(window) >= minWidth;

    /// <summary>
    /// Returns <see langword="true"/> when the current DIP height of <paramref name="window"/> is at least
    /// <paramref name="minHeight"/>.
    /// </summary>
    public static bool MatchesHeight(ReactorWindow? window, double minHeight) =>
        GetCurrentHeight(window) >= minHeight;

    /// <summary>
    /// Binds a mounted WinUI <see cref="FrameworkElement"/> to synchronous DIP-width updates from its
    /// owning window without triggering a Reactor re-render. Safe to call repeatedly across re-renders:
    /// updates the callback and window reference without attaching duplicate <c>Loaded</c> handlers.
    /// Uses weak element registration gated by <see cref="FrameworkElement.IsLoaded"/> so cached off-screen
    /// pages do zero work while detached and automatically resume updates when re-attached.
    /// </summary>
    public static void BindResponsive<TElement>(
        TElement element,
        ReactorWindow? window,
        Action<TElement, double> applyWidth)
        where TElement : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(applyWidth);

        ResponsiveBinding binding = GetOrCreateBinding(element);
        binding.Apply = (el, w) => applyWidth((TElement)el, w);
        binding.Window = window;

        if (!binding.IsHooked)
        {
            binding.IsHooked = true;
            element.Loaded += OnElementLoaded;
        }

        WindowWidthObserver? observer = EnsureRegistered(element, binding);
        if (observer is not null && element.IsLoaded)
        {
            double currentWidth = observer.RefreshAndGetWidth();
            if (currentWidth > 0)
            {
                binding.Apply.Invoke(element, currentWidth);
            }
        }
    }

    /// <summary>
    /// Unbinds a previously bound <see cref="FrameworkElement"/> from synchronous DIP-width updates,
    /// detaching its <c>Loaded</c> handler and clearing its attached binding state.
    /// </summary>
    public static void UnbindResponsive(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (TryGetBinding(element) is not { } binding)
        {
            return;
        }

        binding.SubscribedObserver?.UnregisterElement(element);
        binding.SubscribedObserver = null;
        binding.Apply = null;
        binding.Window = null;

        if (binding.IsHooked)
        {
            element.Loaded -= OnElementLoaded;
            binding.IsHooked = false;
        }

        element.ClearValue(ResponsiveBindingProperty);
    }

    private static ResponsiveBinding GetOrCreateBinding(FrameworkElement element)
    {
        if (element.GetValue(ResponsiveBindingProperty) is ResponsiveBinding existing)
        {
            return existing;
        }

        var created = new ResponsiveBinding();
        element.SetValue(ResponsiveBindingProperty, created);
        return created;
    }

    private static ResponsiveBinding? TryGetBinding(FrameworkElement element) =>
        element.GetValue(ResponsiveBindingProperty) as ResponsiveBinding;

    private static void OnElementLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement element || TryGetBinding(element) is not { } binding)
        {
            return;
        }

        WindowWidthObserver? observer = EnsureRegistered(element, binding);
        if (observer is null)
        {
            return;
        }

        double currentWidth = observer.RefreshAndGetWidth();
        if (currentWidth > 0)
        {
            binding.Apply?.Invoke(element, currentWidth);
        }
    }

    private static WindowWidthObserver? EnsureRegistered(FrameworkElement element, ResponsiveBinding binding)
    {
        WindowWidthObserver? observer = ResolveObserver(element, binding.Window);
        if (observer is null)
        {
            return null;
        }

        if (!ReferenceEquals(binding.SubscribedObserver, observer))
        {
            binding.SubscribedObserver?.UnregisterElement(element);
            binding.SubscribedObserver = observer;
            observer.RegisterElement(element);
        }

        return observer;
    }

    private static WindowWidthObserver? ResolveObserver(FrameworkElement element, ReactorWindow? window)
    {
        if (window?.NativeWindow is { } nativeWindow)
        {
            WindowWidthObserver observer = GetOrCreateObserver(nativeWindow);
            try
            {
                RegisterXamlRoot(element.XamlRoot, observer);
            }
            catch
            {
            }

            return observer;
        }

        try
        {
            if (element.XamlRoot is { } xamlRoot
                && ObserversByXamlRoot.TryGetValue(xamlRoot, out WindowWidthObserver? observer))
            {
                return observer;
            }
        }
        catch
        {
        }

        return null;
    }

    private static WindowWidthObserver GetOrCreateObserver(Window nativeWindow)
    {
        WindowWidthObserver observer = Observers.GetValue(nativeWindow, static w => new WindowWidthObserver(w));
        try
        {
            RegisterXamlRoot(nativeWindow.Content?.XamlRoot, observer);
        }
        catch
        {
        }

        return observer;
    }

    private static void RegisterXamlRoot(XamlRoot? xamlRoot, WindowWidthObserver observer)
    {
        if (xamlRoot is not null)
        {
            ObserversByXamlRoot.AddOrUpdate(xamlRoot, observer);
        }
    }

    private sealed class ResponsiveBinding
    {
        public bool IsHooked;
        public Action<FrameworkElement, double>? Apply;
        public ReactorWindow? Window;
        public WindowWidthObserver? SubscribedObserver;
    }

    private sealed class WindowWidthObserver
    {
        private readonly Window _window;
        private readonly AppWindow? _appWindow;
        private readonly object _gate = new();
        private readonly List<Action> _listeners = [];
        private readonly List<WeakReference<FrameworkElement>> _weakElements = [];
        private double _currentWidth;
        private double _currentHeight;

        public Func<Action, Action> SubscribeDelegate { get; }

        public WindowWidthObserver(Window nativeWindow)
        {
            _window = nativeWindow;
            (_currentWidth, _currentHeight) = TryReadDipSize(nativeWindow);
            SubscribeDelegate = Subscribe;

            nativeWindow.SizeChanged += OnWindowSizeChanged;
            nativeWindow.Closed += OnWindowClosed;

            try
            {
                if (nativeWindow.AppWindow is { } appWindow)
                {
                    _appWindow = appWindow;
                    appWindow.Changed += OnAppWindowChanged;
                }
            }
            catch
            {
                // AppWindow may not be available in all hosts/test harnesses.
            }
        }

        public double RefreshAndGetWidth()
        {
            lock (_gate)
            {
                if (_currentWidth > 0)
                {
                    return _currentWidth;
                }
            }

            (double readW, double readH) = TryReadDipSize(_window);
            if (readW > 0 || readH > 0)
            {
                lock (_gate)
                {
                    if (_currentWidth <= 0 && readW > 0) _currentWidth = readW;
                    if (_currentHeight <= 0 && readH > 0) _currentHeight = readH;
                    return _currentWidth;
                }
            }

            return 0.0;
        }

        public double RefreshAndGetHeight()
        {
            lock (_gate)
            {
                if (_currentHeight > 0)
                {
                    return _currentHeight;
                }
            }

            (double readW, double readH) = TryReadDipSize(_window);
            if (readW > 0 || readH > 0)
            {
                lock (_gate)
                {
                    if (_currentWidth <= 0 && readW > 0) _currentWidth = readW;
                    if (_currentHeight <= 0 && readH > 0) _currentHeight = readH;
                    return _currentHeight;
                }
            }

            return 0.0;
        }

        public void RegisterElement(FrameworkElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            lock (_gate)
            {
                bool alreadyRegistered = false;
                for (int i = _weakElements.Count - 1; i >= 0; i--)
                {
                    if (!_weakElements[i].TryGetTarget(out FrameworkElement? target))
                    {
                        _weakElements.RemoveAt(i);
                    }
                    else if (Equals(target, element))
                    {
                        alreadyRegistered = true;
                    }
                }

                if (!alreadyRegistered)
                {
                    _weakElements.Add(new WeakReference<FrameworkElement>(element));
                }
            }
        }

        public void UnregisterElement(FrameworkElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            lock (_gate)
            {
                for (int i = _weakElements.Count - 1; i >= 0; i--)
                {
                    if (!_weakElements[i].TryGetTarget(out FrameworkElement? target) || Equals(target, element))
                    {
                        _weakElements.RemoveAt(i);
                    }
                }
            }
        }

        private Action Subscribe(Action listener)
        {
            ArgumentNullException.ThrowIfNull(listener);

            lock (_gate)
            {
                _listeners.Add(listener);
            }

            return () =>
            {
                lock (_gate)
                {
                    _listeners.Remove(listener);
                }
            };
        }

        private void OnWindowSizeChanged(object sender, WindowSizeChangedEventArgs args)
        {
            UpdateSize(args.Size.Width, args.Size.Height);
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (!args.DidSizeChange && !args.DidPresenterChange)
            {
                return;
            }

            double nextW;
            double nextH;
            try
            {
                double scale = _window.Content?.XamlRoot?.RasterizationScale ?? 0;
                if (scale > 0)
                {
                    nextW = sender.ClientSize.Width / scale;
                    nextH = sender.ClientSize.Height / scale;
                }
                else
                {
                    nextW = _window.Bounds.Width;
                    nextH = _window.Bounds.Height;
                }
            }
            catch
            {
                return;
            }

            UpdateSize(nextW, nextH);
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            try
            {
                _window.SizeChanged -= OnWindowSizeChanged;
                _window.Closed -= OnWindowClosed;
                if (_appWindow is not null)
                {
                    _appWindow.Changed -= OnAppWindowChanged;
                }
            }
            catch
            {
            }

            lock (_gate)
            {
                _listeners.Clear();
                _weakElements.Clear();
            }
        }

        private void UpdateSize(double nextWidth, double nextHeight)
        {
            bool validW = nextWidth > 0 && !double.IsNaN(nextWidth) && !double.IsInfinity(nextWidth);
            bool validH = nextHeight > 0 && !double.IsNaN(nextHeight) && !double.IsInfinity(nextHeight);
            if (!validW && !validH)
            {
                return;
            }

            Action[]? listenerSnapshot = null;
            List<FrameworkElement>? elementSnapshot = null;
            bool widthChanged = false;
            double effectiveWidth;
            lock (_gate)
            {
                widthChanged = validW && Math.Abs(nextWidth - _currentWidth) > 0.01;
                bool heightChanged = validH && Math.Abs(nextHeight - _currentHeight) > 0.01;
                if (!widthChanged && !heightChanged)
                {
                    return;
                }

                if (widthChanged) _currentWidth = nextWidth;
                if (heightChanged) _currentHeight = nextHeight;
                effectiveWidth = _currentWidth;

                if (_listeners.Count > 0)
                {
                    listenerSnapshot = [.. _listeners];
                }

                if (widthChanged && _weakElements.Count > 0)
                {
                    int writeIndex = 0;
                    for (int i = 0; i < _weakElements.Count; i++)
                    {
                        WeakReference<FrameworkElement> weakRef = _weakElements[i];
                        if (weakRef.TryGetTarget(out FrameworkElement? target))
                        {
                            _weakElements[writeIndex++] = weakRef;
                            elementSnapshot ??= new List<FrameworkElement>(_weakElements.Count - i);
                            elementSnapshot.Add(target);
                        }
                    }

                    if (writeIndex < _weakElements.Count)
                    {
                        _weakElements.RemoveRange(writeIndex, _weakElements.Count - writeIndex);
                    }
                }
            }

            if (listenerSnapshot is not null)
            {
                foreach (Action listener in listenerSnapshot)
                {
                    listener();
                }
            }

            if (widthChanged && elementSnapshot is not null)
            {
                foreach (FrameworkElement element in elementSnapshot)
                {
                    if (element.IsLoaded && TryGetBinding(element) is { } binding)
                    {
                        binding.Apply?.Invoke(element, effectiveWidth);
                    }
                }
            }
        }

        private static (double Width, double Height) TryReadDipSize(Window nativeWindow)
        {
            try
            {
                double scale = nativeWindow.Content?.XamlRoot?.RasterizationScale ?? 0;
                if (scale > 0 && nativeWindow.AppWindow is { } appWindow && appWindow.ClientSize.Width > 0 && appWindow.ClientSize.Height > 0)
                {
                    return (appWindow.ClientSize.Width / scale, appWindow.ClientSize.Height / scale);
                }
            }
            catch
            {
            }

            try
            {
                double boundsWidth = nativeWindow.Bounds.Width;
                double boundsHeight = nativeWindow.Bounds.Height;
                if (boundsWidth > 0 || boundsHeight > 0)
                {
                    return (boundsWidth, boundsHeight);
                }
            }
            catch
            {
            }

            return (0.0, 0.0);
        }
    }
}

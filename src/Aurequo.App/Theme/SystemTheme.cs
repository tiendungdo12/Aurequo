using System.Collections.Generic;
using Aurequo.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace Aurequo.App.Styling;

/// <summary>
/// Live OS light/dark theme source. <c>Application.RequestedTheme</c> and <c>ElementTheme.Default</c>
/// do not reliably follow a Windows theme switch (including external auto-theme switchers such as Auto Dark Mode)
/// while the app is running, so this watches <see cref="UISettings.ColorValuesChanged"/>, checks
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme</c>,
/// supports explicit reconciliation via <see cref="Refresh"/>, and marshals notifications back to each subscriber's UI thread.
/// </summary>
public static class SystemTheme
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    private static readonly object Gate = new();
    private static readonly List<(Action Callback, DispatcherQueue? Queue)> Subscribers = [];
    private static UISettings? _settings;
    private static bool? _testOverrideIsDark;
    private static bool _isDark = ReadIsDark(null);
    private static Windows.UI.Color _lastSystemAccent = ReadSystemAccent(null);

    /// <summary>Current OS app-mode theme (<see langword="true"/> when Windows apps are in Dark mode).</summary>
    public static bool IsDark
    {
        get
        {
            lock (Gate)
            {
                if (_testOverrideIsDark.HasValue)
                {
                    return _testOverrideIsDark.Value;
                }

                return _settings is null ? ReadIsDark(null) : _isDark;
            }
        }
    }

    /// <summary>
    /// Subscribes <paramref name="onChange"/> to OS theme changes. Returns the unsubscribe action
    /// (shape required by <c>UseExternalStore</c>).
    /// </summary>
    public static Action Subscribe(Action onChange)
    {
        var entry = (onChange, DispatcherQueue.GetForCurrentThread());
        lock (Gate)
        {
            if (_settings is null)
            {
                _settings = new UISettings();
                _isDark = ReadIsDark(_settings);
                _settings.ColorValuesChanged += OnColorValuesChanged;
            }

            Subscribers.Add(entry);
        }

        return () =>
        {
            lock (Gate)
            {
                Subscribers.Remove(entry);
            }
        };
    }

    /// <summary>
    /// Re-reads the live OS app theme (Registry <c>AppsUseLightTheme</c> + <see cref="UISettings"/>)
    /// and notifies subscribers if the effective mode changed. Safe to call from window activation,
    /// <c>ActualThemeChanged</c>, or before showing tray popups to recover from delayed/separate
    /// broadcasts by auto-theme switchers.
    /// </summary>
    public static void Refresh()
    {
        List<(Action Callback, DispatcherQueue? Queue)>? snapshot = null;
        lock (Gate)
        {
            if (_testOverrideIsDark.HasValue)
            {
                return;
            }

            bool isDark = ReadIsDark(_settings);
            if (isDark != _isDark)
            {
                _isDark = isDark;
                snapshot = [.. Subscribers];
            }
        }

        if (snapshot is not null)
        {
            NotifySubscribers(snapshot);
        }
    }

    /// <summary>
    /// Test-only seam to simulate live OS Light/Dark transitions deterministically without modifying
    /// the host machine's Windows theme settings.
    /// </summary>
    internal static void SetOverrideForTest(bool? isDark)
    {
        List<(Action Callback, DispatcherQueue? Queue)> snapshot;
        lock (Gate)
        {
            bool previous = _testOverrideIsDark ?? _isDark;
            _testOverrideIsDark = isDark;
            if (!isDark.HasValue)
            {
                _isDark = ReadIsDark(_settings);
            }

            bool current = _testOverrideIsDark ?? _isDark;
            if (current == previous)
            {
                return;
            }

            snapshot = [.. Subscribers];
        }

        NotifySubscribers(snapshot);
    }

    /// <summary>
    /// Resolves the app theme setting ("System" / "Light" / "Dark") to an explicit
    /// <see cref="ElementTheme.Light"/> or <see cref="ElementTheme.Dark"/>.
    /// </summary>
    public static ElementTheme ResolveTheme(string? settingTheme, bool osIsDark) =>
        settingTheme?.Trim().ToLowerInvariant() switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => osIsDark ? ElementTheme.Dark : ElementTheme.Light
        };

    /// <summary>Resolves <see cref="AppSettings.Theme"/> against the current live OS theme.</summary>
    public static ElementTheme ResolveTheme(AppSettings? settings) =>
        ResolveTheme(settings?.Theme, IsDark);

    /// <summary>Returns <see langword="true"/> when a background color is perceptually dark.</summary>
    public static bool IsDarkColor(Windows.UI.Color background) =>
        (5 * background.G) + (2 * background.R) + background.B < 8 * 128;

    private static void OnColorValuesChanged(UISettings sender, object args)
    {
        List<(Action Callback, DispatcherQueue? Queue)> snapshot;
        lock (Gate)
        {
            if (_testOverrideIsDark.HasValue)
            {
                return;
            }

            bool isDark = ReadIsDark(sender);
            Windows.UI.Color accent = ReadSystemAccent(sender);
            bool themeChanged = isDark != _isDark;
            bool accentChanged = accent != _lastSystemAccent;
            if (!themeChanged && !accentChanged)
            {
                return;
            }

            _isDark = isDark;
            _lastSystemAccent = accent;
            snapshot = [.. Subscribers];
        }

        NotifySubscribers(snapshot);
    }

    private static void NotifySubscribers(List<(Action Callback, DispatcherQueue? Queue)> snapshot)
    {
        foreach (var (callback, queue) in snapshot)
        {
            if (queue is null)
            {
                callback();
            }
            else
            {
                queue.TryEnqueue(() => callback());
            }
        }
    }

    private static Windows.UI.Color ReadSystemAccent(UISettings? settings)
    {
        try
        {
            settings ??= new UISettings();
            return settings.GetColorValue(UIColorType.Accent);
        }
        catch
        {
            return Windows.UI.Color.FromArgb(0xFF, 0x00, 0x78, 0xD4);
        }
    }

    private static bool ReadIsDark(UISettings? settings)
    {
        // Prefer HKCU AppsUseLightTheme directly: external auto-theme switchers (e.g. Auto Dark Mode)
        // update AppsUseLightTheme immediately, sometimes separately from SystemUsesLightTheme (taskbar)
        // or before UISettings refreshes its cached palette.
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            if (key?.GetValue(AppsUseLightThemeValue) is int appsUseLightTheme)
            {
                return appsUseLightTheme == 0;
            }
        }
        catch
        {
        }

        try
        {
            settings ??= new UISettings();
            return IsDarkColor(settings.GetColorValue(UIColorType.Background));
        }
        catch (Exception)
        {
            return false;
        }
    }
}

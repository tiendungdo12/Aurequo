using System.Security.Principal;
using Aurequo.App.Localization;
using Aurequo.App.State;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Aurequo.App.Shell;

/// <summary>
/// Coordinates Windows App SDK <see cref="AppNotificationManager"/> registration,
/// unified MCP Server &amp; Agent Skill update toast dispatching (when <c>EnableUpdateNotifications</c> is enabled),
/// toast activation routing to <see cref="AppRoute.Mcp"/> / <see cref="AppRoute.Skills"/>, and clean unregistration on exit.
/// </summary>
internal sealed partial class SkillUpdateNotificationCoordinator : IDisposable
{
    private const string ToastTag = "skill-updates";
    private const string McpToastTag = "mcp-updates";
    private const string MissingSourceToastTag = "skill-missing-source";
    private const string AppUpdateToastTag = "app-update";
    private const string ToastGroup = "updates";
    private const string AppDisplayName = "Aurequo";

    private readonly AppStore _store;
    private readonly Action<AppRoute?> _onActivateWindow;
    private readonly string? _iconPath;
    private readonly Action<string>? _log;

    private Action? _unsubscribeStore;
    private int _lastNotifiedUpdateCount;
    private int _lastNotifiedMcpUpdateCount;
    private string? _lastNotifiedAppVersion;
    private bool _isRegistered;
    private bool _disposed;

    public SkillUpdateNotificationCoordinator(
        AppStore store,
        Action<AppRoute?> onActivateWindow,
        string? iconPath = null,
        Action<string>? log = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _onActivateWindow = onActivateWindow ?? throw new ArgumentNullException(nameof(onActivateWindow));
        _iconPath = iconPath;
        _log = log;
    }

    /// <summary>
    /// Returns true when the current process is running with elevated Administrator privileges,
    /// where Windows App SDK unpackaged <see cref="AppNotificationManager"/> COM registration is unsupported.
    /// </summary>
    public static bool IsRunningElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Evaluates whether an update toast should fire for the new count and returns the updated watermark.
    /// Fires when notifications are enabled and <paramref name="currentCount"/> increases above <paramref name="lastNotifiedCount"/>.
    /// Resets watermark to 0 when notifications are disabled or count drops to 0.
    /// </summary>
    internal static (bool ShouldNotify, int NextWatermark) EvaluateNotification(
        int currentCount,
        int lastNotifiedCount,
        bool notificationsEnabled)
    {
        int normalized = Math.Max(0, currentCount);
        if (!notificationsEnabled || normalized == 0)
        {
            return (false, 0);
        }

        if (normalized > lastNotifiedCount)
        {
            return (true, normalized);
        }

        return (false, Math.Min(lastNotifiedCount, normalized));
    }

    /// <summary>
    /// Evaluates whether an application release toast should fire once for a newer <see cref="AppUpdateCheckResult.LatestVersion"/>.
    /// </summary>
    internal static (bool ShouldNotify, string? NextNotifiedVersion) EvaluateAppUpdateNotification(
        AppUpdateCheckResult? result,
        string? lastNotifiedVersion,
        bool notificationsEnabled)
    {
        if (!notificationsEnabled || result is not { Status: AppUpdateStatus.UpdateAvailable, LatestVersion: { Length: > 0 } latest })
        {
            return (false, null);
        }

        if (!string.Equals(latest, lastNotifiedVersion, StringComparison.OrdinalIgnoreCase))
        {
            return (true, latest);
        }

        return (false, lastNotifiedVersion);
    }

    /// <summary>
    /// Registers notification callbacks (before calling <c>Register</c>) when supported and non-elevated.
    /// </summary>
    public void Initialize()
    {
        if (_disposed || _isRegistered)
        {
            return;
        }

        if (IsRunningElevated())
        {
            _log?.Invoke("[INFO] AppNotificationManager skipped: process is running elevated.");
            return;
        }

        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                _log?.Invoke("[INFO] AppNotificationManager is not supported on this host.");
                return;
            }

            // Subscribe BEFORE Register() per Windows App SDK contract so cold/warm toast invocations route properly.
            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;

            try
            {
                if (!PackageIdentityHelper.HasPackageIdentity
                    && !string.IsNullOrWhiteSpace(_iconPath)
                    && File.Exists(_iconPath))
                {
                    AppNotificationManager.Default.Register(AppDisplayName, new Uri(_iconPath));
                }
                else
                {
                    AppNotificationManager.Default.Register();
                }

                _isRegistered = true;
            }
            catch
            {
                try
                {
                    AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                }
                catch
                {
                }
                throw;
            }

            _unsubscribeStore = _store.Subscribe(OnStoreChanged);
            _store.MissingSourceDetected += OnMissingSourceDetected;
            OnStoreChanged();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[WARN] AppNotificationManager initialization failed: {ex.Message}");
        }
    }

    private void OnStoreChanged()
    {
        if (_disposed || !_isRegistered)
        {
            return;
        }

        AppState state = _store.GetSnapshot();
        string lang = state.Settings.Language;
        bool enabled = state.Settings.EnableUpdateNotifications;

        var (shouldNotifySkills, nextSkillWatermark) = EvaluateNotification(
            state.SkillUpdatesAvailableCount,
            _lastNotifiedUpdateCount,
            enabled);
        _lastNotifiedUpdateCount = nextSkillWatermark;

        if (shouldNotifySkills)
        {
            int count = state.SkillUpdatesAvailableCount;
            string title = count == 1
                ? AppStrings.Get(lang, "Toast.SkillUpdates.One")
                : AppStrings.Format(lang, "Toast.SkillUpdates.Many", count);
            ShowToast(
                ToastTag,
                title,
                AppStrings.Get(lang, "Toast.SkillUpdates.Body"),
                "skills",
                AppStrings.Get(lang, "Toast.SkillUpdates.Button"));
        }

        var (shouldNotifyMcp, nextMcpWatermark) = EvaluateNotification(
            state.McpUpdatesAvailableCount,
            _lastNotifiedMcpUpdateCount,
            enabled);
        _lastNotifiedMcpUpdateCount = nextMcpWatermark;

        if (shouldNotifyMcp)
        {
            int mcpCount = state.McpUpdatesAvailableCount;
            string mcpTitle = mcpCount == 1
                ? AppStrings.Get(lang, "Toast.McpUpdates.One")
                : AppStrings.Format(lang, "Toast.McpUpdates.Many", mcpCount);
            ShowToast(
                McpToastTag,
                mcpTitle,
                AppStrings.Get(lang, "Toast.McpUpdates.Body"),
                "mcp",
                AppStrings.Get(lang, "Toast.McpUpdates.Button"));
        }

        bool appChecksEnabled = AppBuildInfo.DistributionChannel != AppDistributionChannel.MicrosoftStore
            && state.Settings.EnableBackgroundAppUpdateChecks
            && enabled;
        var (shouldNotifyApp, nextAppVersion) = EvaluateAppUpdateNotification(
            state.AppUpdateResult,
            _lastNotifiedAppVersion ?? state.Settings.LastNotifiedAppUpdateVersion,
            appChecksEnabled);
        _lastNotifiedAppVersion = nextAppVersion;

        if (shouldNotifyApp && nextAppVersion is not null)
        {
            ShowToast(
                AppUpdateToastTag,
                AppStrings.Format(lang, "Toast.AppUpdate.Title", nextAppVersion),
                AppStrings.Get(lang, "Toast.AppUpdate.GitHubBody"),
                "settings",
                AppStrings.Get(lang, "Toast.AppUpdate.Button"));
            _store.UpdateSettings(s => s with { LastNotifiedAppUpdateVersion = nextAppVersion });
        }
    }

    private void OnMissingSourceDetected(IReadOnlyList<SkillItem> skills)
    {
        if (_disposed || !_isRegistered || skills.Count == 0)
        {
            return;
        }

        AppState state = _store.GetSnapshot();
        if (!state.Settings.EnableUpdateNotifications)
        {
            return;
        }

        string lang = state.Settings.Language;
        string title = skills.Count == 1
            ? AppStrings.Format(lang, "Toast.MissingSource.One", skills[0].Name)
            : AppStrings.Format(lang, "Toast.MissingSource.Many", skills.Count);
        string names = string.Join(", ", skills.Select(skill => skill.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(4));
        string message = skills.Count > 4
            ? AppStrings.Format(lang, "Toast.MissingSource.BodyMore", names)
            : AppStrings.Format(lang, "Toast.MissingSource.Body", names);

        ShowToast(
            MissingSourceToastTag,
            title,
            message,
            "skills",
            AppStrings.Get(lang, "Toast.MissingSource.Button"));
    }

    private void ShowToast(string tag, string title, string message, string routeArg, string buttonLabel)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .AddArgument("route", routeArg)
                .AddButton(new AppNotificationButton(buttonLabel)
                    .AddArgument("route", routeArg));

            AppNotification notification = builder.BuildNotification();
            notification.Tag = tag;
            notification.Group = ToastGroup;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[WARN] Failed to show notification toast '{tag}': {ex.Message}");
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        AppRoute route = AppRoute.Skills;
        try
        {
            if (args.Arguments is not null &&
                args.Arguments.TryGetValue("route", out string? routeArg) &&
                ShellLaunchOptions.TryParseRoute(routeArg, out ShellRouteTarget parsed))
            {
                route = parsed switch
                {
                    ShellRouteTarget.Mcp => AppRoute.Mcp,
                    ShellRouteTarget.Settings => AppRoute.Settings,
                    _ => AppRoute.Skills
                };
            }
        }
        catch
        {
        }

        try
        {
            var dispatcher = ReactorApp.UIDispatcher;
            if (dispatcher is not null && !dispatcher.HasThreadAccess)
            {
                dispatcher.TryEnqueue(() => _onActivateWindow(route));
            }
            else
            {
                _onActivateWindow(route);
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[WARN] Failed to route toast activation: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _unsubscribeStore?.Invoke();
        }
        catch
        {
        }
        _unsubscribeStore = null;
        _store.MissingSourceDetected -= OnMissingSourceDetected;

        if (_isRegistered)
        {
            try
            {
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                AppNotificationManager.Default.Unregister();
            }
            catch
            {
            }
            _isRegistered = false;
        }
    }
}

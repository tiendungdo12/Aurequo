using System.Runtime.InteropServices;
using Windows.ApplicationModel;

namespace Aurequo.App.Shell;

/// <summary>
/// Detects MSIX package identity at runtime and bridges packaged-only Windows APIs
/// (such as <see cref="StartupTask"/>) while keeping unpackaged mode seamless.
/// </summary>
internal static class PackageIdentityHelper
{
    public const string DefaultStartupTaskId = "AurequoStartup";

    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;

    private static readonly Lazy<bool> s_hasPackageIdentity = new(DetectPackageIdentity);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);

    public static bool HasPackageIdentity => s_hasPackageIdentity.Value;

    public static bool IsStartupTaskActivation()
    {
        if (!HasPackageIdentity)
        {
            return false;
        }

        try
        {
            var args = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            return args.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.StartupTask;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsStartupTaskEnabled(string taskId = DefaultStartupTaskId)
    {
        if (!HasPackageIdentity)
        {
            return false;
        }

        try
        {
            return Task.Run(async () =>
            {
                StartupTask task = await StartupTask.GetAsync(taskId).AsTask().ConfigureAwait(false);
                return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }).GetAwaiter().GetResult();
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartupTaskEnabled(bool enable, string taskId = DefaultStartupTaskId)
    {
        if (!HasPackageIdentity)
        {
            return;
        }

        Task.Run(async () =>
        {
            StartupTask task = await StartupTask.GetAsync(taskId).AsTask().ConfigureAwait(false);
            if (!enable)
            {
                task.Disable();
                return;
            }

            StartupTaskState result = await task.RequestEnableAsync().AsTask().ConfigureAwait(false);
            if (result is not (StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy))
            {
                throw new InvalidOperationException($"Startup task '{taskId}' could not be enabled (state: {result}).");
            }
        }).GetAwaiter().GetResult();
    }

    private static bool DetectPackageIdentity()
    {
        try
        {
            int length = 0;
            int rc = GetCurrentPackageFullName(ref length, null);
            return rc == ErrorInsufficientBuffer || rc == 0 || rc != AppModelErrorNoPackage;
        }
        catch
        {
            return false;
        }
    }
}

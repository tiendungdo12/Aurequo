using System.Reflection;
using System.Runtime.InteropServices;
using Aurequo.App.Shell;
using Aurequo.Core.Services;

namespace Aurequo.App;

/// <summary>
/// Cung cấp thông tin phiên bản các thành phần nền tảng build ứng dụng.
/// Trích xuất từ AssemblyMetadata lúc compile, kết hợp runtime information.
/// </summary>
public static class AppBuildInfo
{
    public static string AppVersion { get; } = ResolveAppVersion("v1.0.0");
    public static string ReactorVersion { get; } = ResolveMetadata("Microsoft.UI.Reactor.Version", "0.1.0-preview.18");
    public static string WindowsAppSdkVersion { get; } = ResolveMetadata("WindowsAppSDK.Version", "2.6.5");
    public static string DotNetVersion { get; } = RuntimeInformation.FrameworkDescription;
    public static string OsVersion { get; } = RuntimeInformation.OSDescription;
    public static string Architecture { get; } = RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X64 => "x64",
        System.Runtime.InteropServices.Architecture.Arm64 => "ARM64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        var arch => arch.ToString()
    };
    public const string GitHubRepoUrl = "https://github.com/tiendungdo12/Aurequo";
    public const string ReleasesUrl = AppUpdateService.DefaultReleasesPageUrl;
    public const string ReportIssueUrl = "https://github.com/tiendungdo12/Aurequo/issues";
    public const string LicenseUrl = "https://github.com/tiendungdo12/Aurequo/blob/main/LICENSE";
    public const string MicrosoftStoreUri = AppUpdateService.DefaultMicrosoftStoreUri;
    public const string MicrosoftStoreWebUrl = AppUpdateService.DefaultMicrosoftStoreWebUrl;

    public static AppDistributionChannel DistributionChannel =>
        PackageIdentityHelper.HasPackageIdentity
            ? AppDistributionChannel.MicrosoftStore
            : AppDistributionChannel.Standalone;

    private static string ResolveAppVersion(string fallback)
    {
        try
        {
            string? info = typeof(AppBuildInfo).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(info))
            {
                return fallback;
            }

            int plusIdx = info.IndexOf('+');
            string clean = (plusIdx >= 0 ? info[..plusIdx] : info).Trim();
            if (string.IsNullOrWhiteSpace(clean))
            {
                return fallback;
            }

            return clean.StartsWith('v') ? clean : $"v{clean}";
        }
        catch
        {
            return fallback;
        }
    }

    private static string ResolveMetadata(string key, string fallback)
    {
        try
        {
            var meta = typeof(AppBuildInfo).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == key)?.Value;
            return !string.IsNullOrWhiteSpace(meta) ? meta : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}

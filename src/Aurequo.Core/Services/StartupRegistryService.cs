using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Aurequo.Core.Services;

/// <summary>
/// Manages Windows startup registration via HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// </summary>
[SupportedOSPlatform("windows")]
public class StartupRegistryService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "Aurequo";

    /// <summary>
    /// Checks whether Aurequo is currently registered to launch on Windows sign-in.
    /// </summary>
    public bool IsEnabled()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppValueName) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Registers or unregisters Aurequo from Windows startup.
    /// Window visibility obeys the persisted StartMinimized user setting.
    /// </summary>
    /// <param name="enable">True to register startup launch; false to remove.</param>
    public void SetEnabled(bool enable)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var command = $"\"{exePath}\"";
                    key.SetValue(AppValueName, command, RegistryValueKind.String);
                }
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Silently swallow registry permission issues in constrained sandboxes
        }
    }
}

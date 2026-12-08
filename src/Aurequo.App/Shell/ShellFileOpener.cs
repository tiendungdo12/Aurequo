using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Aurequo.App.Shell;

/// <summary>
/// Opens local config or skill files using the native Windows "Open with" dialog so users can
/// choose among installed editors, IDEs, or text viewers.
/// </summary>
public static class ShellFileOpener
{
    private const uint OaifAllowRegistration = 0x00000001;
    private const uint OaifExec = 0x00000004;
    private const int HResultCancelled = unchecked((int)0x800704C7);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAsInfo
    {
        public IntPtr pcszFile;
        public IntPtr pcszClass;
        public uint oaifInFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHOpenWithDialog(IntPtr hwndParent, ref OpenAsInfo poainfo);

    /// <summary>
    /// Displays the Windows "Open with" chooser for <paramref name="path"/> on a background STA thread.
    /// Falls back to <see cref="ProcessStartInfo.UseShellExecute"/> if the native dialog fails unexpectedly.
    /// </summary>
    public static void OpenWithDialog(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        string fullPath = Path.GetFullPath(path);
        var thread = new Thread(() =>
        {
            IntPtr filePtr = IntPtr.Zero;
            try
            {
                filePtr = Marshal.StringToHGlobalUni(fullPath);
                var info = new OpenAsInfo
                {
                    pcszFile = filePtr,
                    pcszClass = IntPtr.Zero,
                    oaifInFlags = OaifAllowRegistration | OaifExec
                };

                int hr = SHOpenWithDialog(IntPtr.Zero, ref info);
                if (hr < 0 && hr != HResultCancelled)
                {
                    FallbackOpenDefault(fullPath);
                }
            }
            catch
            {
                FallbackOpenDefault(fullPath);
            }
            finally
            {
                if (filePtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(filePtr);
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private static void FallbackOpenDefault(string fullPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        catch
        {
        }
    }
}

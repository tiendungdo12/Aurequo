using System.Diagnostics;
using System.Runtime.InteropServices;
using Aurequo.App.Components;
using Aurequo.App.Localization;
using Aurequo.App.Shell;
using Aurequo.App.State;
using Aurequo.App.Styling;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Hosting.Persistence;
using Microsoft.UI.Reactor.Localization;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Aurequo.App;

/// <summary>
/// Main application entry point for Aurequo (100% Native WinUI 3 Fluent 2 + Microsoft.UI.Reactor).
/// Zero WebView2, local-first MCP Servers &amp; Agent Skills Hub with System Tray Quick Switcher.
/// </summary>
internal static class Program
{
    private const string AppUserModelId = "Aurequo.Desktop";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint dwProcessId);
    private const uint ATTACH_PARENT_PROCESS = unchecked((uint)-1);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetFileType(IntPtr hFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const int STD_OUTPUT_HANDLE = -11;
    private const int STD_ERROR_HANDLE = -12;

    private const uint FILE_TYPE_UNKNOWN = 0x0000;
    private const uint FILE_TYPE_DISK = 0x0001;
    private const uint FILE_TYPE_CHAR = 0x0002;
    private const uint FILE_TYPE_PIPE = 0x0003;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();

    private static bool IsHandleRedirectedToStream(int nStdHandle)
    {
        var handle = GetStdHandle(nStdHandle);
        if (handle == IntPtr.Zero || handle == (IntPtr)(-1))
        {
            return false;
        }
        uint fileType = GetFileType(handle);
        return fileType == FILE_TYPE_DISK || fileType == FILE_TYPE_PIPE;
    }

    private static void FlushConsole()
    {
        try
        {
            Console.Out.Flush();
            Console.Error.Flush();
        }
        catch
        {
        }
    }

    private static void DetachConsole(bool attachedToParentConsole)
    {
        try
        {
            Console.Out.Flush();
            Console.Error.Flush();
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);

            if (attachedToParentConsole)
            {
                FreeConsole();
            }
            else
            {
                var stdout = GetStdHandle(STD_OUTPUT_HANDLE);
                if (stdout != IntPtr.Zero && stdout != (IntPtr)(-1))
                {
                    SetStdHandle(STD_OUTPUT_HANDLE, IntPtr.Zero);
                    CloseHandle(stdout);
                }

                var stderr = GetStdHandle(STD_ERROR_HANDLE);
                if (stderr != IntPtr.Zero && stderr != (IntPtr)(-1))
                {
                    SetStdHandle(STD_ERROR_HANDLE, IntPtr.Zero);
                    CloseHandle(stderr);
                }
            }
        }
        catch
        {
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
    private const int ASFW_ANY = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public static void TrimWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            using var cur = Process.GetCurrentProcess();
            EmptyWorkingSet(cur.Handle);
        }
        catch
        {
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        bool attachedToParentConsole = false;
        bool isRedirected = IsHandleRedirectedToStream(STD_OUTPUT_HANDLE);
        if (!isRedirected && AttachConsole(ATTACH_PARENT_PROCESS))
        {
            try
            {
                var conoutHandle = CreateFile("CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (conoutHandle != IntPtr.Zero && conoutHandle != (IntPtr)(-1))
                {
                    SetStdHandle(STD_OUTPUT_HANDLE, conoutHandle);
                    SetStdHandle(STD_ERROR_HANDLE, conoutHandle);
                    var safeHandle = new Microsoft.Win32.SafeHandles.SafeFileHandle(conoutHandle, ownsHandle: true);
                    var fs = new FileStream(safeHandle, FileAccess.Write);
                    var writer = new StreamWriter(fs, Console.OutputEncoding) { AutoFlush = true };
                    Console.SetOut(writer);
                    Console.SetError(writer);
                    attachedToParentConsole = true;
                }
            }
            catch
            {
            }
        }

        ShellLaunchOptions launchOptions = ShellLaunchOptions.Parse(args);
        bool isDiag = launchOptions.Diagnostics;
        bool startMinimized = launchOptions.StartMinimized;
        bool openWidgetOnStart = args.Contains("--open-widget", StringComparer.OrdinalIgnoreCase);
        string logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Aurequo",
            "logs");
        string logPath = Path.Combine(logDir, "startup.log");

        static void TryAppendLog(string targetPath, string content, bool overwrite = false)
        {
            try
            {
                string? dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (overwrite)
                {
                    File.WriteAllText(targetPath, content);
                }
                else
                {
                    File.AppendAllText(targetPath, content);
                }
            }
            catch
            {
            }
        }

        if (isDiag)
        {
            TryAppendLog(logPath, $"[INFO] Main started at {DateTime.Now} (--diag enabled, minimized={startMinimized}, route={launchOptions.Route}, rescan={launchOptions.RescanNow})\n", overwrite: true);
        }

        if (args.Length >= 2 && string.Equals(args[0], "--export-icon", StringComparison.OrdinalIgnoreCase))
        {
            string targetIco = args[1];
            string? icoDir = Path.GetDirectoryName(targetIco);
            if (!string.IsNullOrEmpty(icoDir)) Directory.CreateDirectory(icoDir);
            File.WriteAllBytes(targetIco, IconGenerator.BuildMultiResolutionIconBytes());
            File.WriteAllText(targetIco + ".ver", IconGenerator.IconVersionMarker);
            if (args.Length >= 3)
            {
                string targetPng = args[2];
                string? pngDir = Path.GetDirectoryName(targetPng);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                File.WriteAllBytes(targetPng, IconGenerator.RenderPngFrameBytes(256));
            }
            return;
        }

        // Handle CLI command flags before single-instance mutex check
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("-h", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("/?", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine("Aurequo - MCP & Skills Manager");
            Console.WriteLine();
            Console.WriteLine("Usage: Aurequo.App.exe [options]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --route <target>  Navigate to mcp, skills, or settings");
            Console.WriteLine("  --rescan          Trigger an immediate MCP & Skills configuration rescan");
            Console.WriteLine("  --status          Report running instance PID and memory consumption");
            Console.WriteLine("  --kill, --exit    Terminate all running Aurequo.App instances");
            Console.WriteLine("  --minimized       Start minimized directly to the Windows System Tray");
            Console.WriteLine("  --diag            Enable verbose startup diagnostic logging to startup.log");
            Console.WriteLine("  --help, -h        Display this help message");
            FlushConsole();
            return;
        }

        if (args.Contains("--kill", StringComparer.OrdinalIgnoreCase) || args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            var currentPid = Environment.ProcessId;
            var running = Process.GetProcessesByName("Aurequo.App")
                .Where(p => p.Id != currentPid)
                .ToList();

            if (running.Count == 0)
            {
                Console.WriteLine("[Aurequo] No running Aurequo.App instances found.");
            }
            else
            {
                foreach (var proc in running)
                {
                    try
                    {
                        int pid = proc.Id;
                        proc.Kill();
                        proc.WaitForExit(3000);
                        Console.WriteLine($"[Aurequo] Terminated running instance (PID {pid}).");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Aurequo] Failed to terminate PID {proc.Id}: {ex.Message}");
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            FlushConsole();
            return;
        }

        if (args.Contains("--status", StringComparer.OrdinalIgnoreCase))
        {
            var currentPid = Environment.ProcessId;
            var running = Process.GetProcessesByName("Aurequo.App")
                .Where(p => p.Id != currentPid)
                .ToList();

            if (running.Count == 0)
            {
                Console.WriteLine("[Aurequo] No running Aurequo.App instance detected.");
            }
            else
            {
                foreach (var proc in running)
                {
                    try
                    {
                        proc.Refresh();
                        double wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
                        Console.WriteLine($"[Aurequo] Running instance detected (PID: {proc.Id}, Working Set: {wsMb:F1} MB).");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Aurequo] Running instance detected (PID: {proc.Id}, Status check failed: {ex.Message}).");
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            FlushConsole();
            return;
        }

        try
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                TryAppendLog(logPath, $"[UNHANDLED] {e.ExceptionObject}\n");
            };

            // Single-instance enforcement using Local mutex with AbandonedMutex resilience
            bool isInitialInstance = SingleInstanceIpc.TryAcquirePrimaryMutex(
                SingleInstanceIpc.DefaultMutexName,
                out Mutex? mutex);

            using var _mutex = mutex;

            if (!isInitialInstance)
            {
                var currentPid = Environment.ProcessId;
                var running = Process.GetProcessesByName("Aurequo.App")
                    .Where(p => p.Id != currentPid)
                    .ToList();

                string pidInfo = running.Count > 0 ? string.Join(", ", running.Select(p => p.Id)) : "unknown";
                foreach (var p in running)
                {
                    p.Dispose();
                }

                Console.WriteLine($"[Aurequo] Existing instance already running (PID {pidInfo}). Forwarding activation...");
                if (isDiag) TryAppendLog(logPath, $"[INFO] Second instance detected (PID {pidInfo}). Forwarding via Named Pipe...\n");

                AllowSetForegroundWindow(ASFW_ANY);

                bool signalSent = false;
                try
                {
                    signalSent = Task.Run(() => SingleInstanceIpc.TrySendToPrimaryAsync(
                        SingleInstanceIpc.DefaultPipeName,
                        launchOptions,
                        TimeSpan.FromSeconds(2),
                        maxRetries: 3)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    if (isDiag) TryAppendLog(logPath, $"[WARN] IPC forward failed: {ex.Message}\n");
                }

                if (!signalSent && running.Count == 0)
                {
                    Console.WriteLine("[Aurequo] Warning: Single-instance lock held, but no active Aurequo.App process was found.");
                    Console.WriteLine("[Aurequo] If the window does not appear, run 'Aurequo.App.exe --kill' and restart.");
                }

                FlushConsole();
                return;
            }

            if (!PackageIdentityHelper.HasPackageIdentity)
            {
                try
                {
                    SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
                }
                catch
                {
                }
            }

            using var ipcCts = new CancellationTokenSource();

            var settingsService = new AppSettingsService();
            using var store = new AppStore(settingsService);

            // Report startup info to parent console, then detach so closing console does not terminate GUI process
            if (launchOptions.Route.HasValue || (!startMinimized && !settingsService.Current.StartMinimized))
            {
                Console.WriteLine($"[Aurequo] Starting Aurequo MCP & Skills Manager (PID {Environment.ProcessId})...");
            }
            else
            {
                Console.WriteLine($"[Aurequo] Starting Aurequo in background tray mode (PID {Environment.ProcessId})...");
            }
            DetachConsole(attachedToParentConsole);

            // Ensure fallback AppIcon.ico exists beside binary in unpackaged mode
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (!PackageIdentityHelper.HasPackageIdentity || !File.Exists(iconPath))
            {
                IconGenerator.EnsureIconFile(iconPath);
            }

            // Window state persistence store under LocalAppData (works for both unpackaged and packaged full-trust)
            ReactorApp.WindowPersistenceStore = new UnpackagedAppDataStore("Aurequo", "Aurequo");

            // Centralized render error logging & localized built-in Reactor strings (Reactor preview 19)
            ReactorStrings.Resolver = (key, englishDefault) =>
            {
                string effectiveLang = Aurequo.Core.Localization.AppLanguage.ResolveEffectiveCode(store.GetSnapshot().Settings.Language);
                if (!string.Equals(effectiveLang, Aurequo.Core.Localization.AppLanguage.VietnameseCode, StringComparison.OrdinalIgnoreCase))
                {
                    return englishDefault;
                }

                return key switch
                {
                    ReactorStringKeys.ErrorFallbackSafeMessage => "Đã xảy ra sự cố khi hiển thị giao diện.",
                    ReactorStringKeys.ContentDialogPrimaryButton => "Đồng ý",
                    ReactorStringKeys.ValidationRequired => "Trường này là bắt buộc.",
                    ReactorStringKeys.ValidationUrl => "Vui lòng nhập URL hợp lệ.",
                    ReactorStringKeys.AutoSuggestEmpty => "Không tìm thấy kết quả phù hợp.",
                    ReactorStringKeys.AutoSuggestError => "Tìm kiếm thất bại. Vui lòng thử lại.",
                    _ => englishDefault
                };
            };

            ReactorApp.DefaultRenderErrorHandler = error =>
            {
                TryAppendLog(logPath, $"[RENDER_ERROR] Source: {error.Source}, Exception: {error.Exception}\n");
                return null;
            };

            // ShutdownPolicy: Explicit keeps the System Tray Quick Switcher alive when the main window hides
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;

            SkillUpdateNotificationCoordinator? notificationCoordinator = null;

            static AppRoute MapRoute(ShellRouteTarget target) => target switch
            {
                ShellRouteTarget.Skills   => AppRoute.Skills,
                ShellRouteTarget.Settings => AppRoute.Settings,
                _                         => AppRoute.Mcp
            };

            void LogDiag(string message)
            {
                if (!isDiag) return;
                TryAppendLog(logPath, message + "\n");
            }

            try
            {
                ReactorApp.Run(startupContext =>
                {
                    if (Microsoft.UI.Xaml.Application.Current is { } xamlApp)
                    {
                        xamlApp.UnhandledException += (_, exArgs) =>
                        {
                            TryAppendLog(logPath, $"[XAML-UNHANDLED] {exArgs.Exception?.GetType().FullName}: {exArgs.Message}\n{exArgs.Exception}\n");
                        };
                    }
                    Aurequo.App.Styling.AurequoTokens.InitializeResources();
                    SystemTheme.Refresh();
                    var bootSettings = store.GetSnapshot().Settings;
                    AccentColorService.Apply(bootSettings, SystemTheme.ResolveTheme(bootSettings));
                    ReactorWindow? mainWindow = null;
                    TrayPopupWindowManager? popupManager = null;
                    SystemTrayController? trayController = null;
                    bool isExiting = false;

                    void ExitApplication()
                    {
                        isExiting = true;
                        try { ipcCts.Cancel(); } catch { }
                        store.AppUpdates.Dispose();
                        notificationCoordinator?.Dispose();
                        trayController?.Dispose();
                        popupManager?.Dispose();
                        try
                        {
                            mainWindow?.Close();
                        }
                        catch
                        {
                        }
                        Environment.Exit(0);
                    }

                    OverlappedPresenterState? preservedWindowState = null;
                    PointInt32? preservedWindowPosition = null;
                    SizeInt32? preservedWindowSize = null;

                    void OpenOrCreateMainWindow(bool shouldActivate = true)
                    {
                        if (mainWindow is not null)
                        {
                            if (shouldActivate)
                            {
                                if (mainWindow.AppWindow.Presenter is OverlappedPresenter presenter)
                                {
                                    if (presenter.State == OverlappedPresenterState.Minimized)
                                    {
                                        presenter.Restore();
                                    }
                                    else if (preservedWindowState == OverlappedPresenterState.Maximized && presenter.State != OverlappedPresenterState.Maximized)
                                    {
                                        presenter.Maximize();
                                    }
                                    else if (preservedWindowState == OverlappedPresenterState.Restored)
                                    {
                                        try
                                        {
                                            if (preservedWindowPosition.HasValue &&
                                                (mainWindow.AppWindow.Position.X != preservedWindowPosition.Value.X || mainWindow.AppWindow.Position.Y != preservedWindowPosition.Value.Y))
                                            {
                                                mainWindow.AppWindow.Move(preservedWindowPosition.Value);
                                            }

                                            if (preservedWindowSize.HasValue &&
                                                (mainWindow.AppWindow.Size.Width != preservedWindowSize.Value.Width || mainWindow.AppWindow.Size.Height != preservedWindowSize.Value.Height))
                                            {
                                                mainWindow.AppWindow.Resize(preservedWindowSize.Value);
                                            }
                                        }
                                        catch
                                        {
                                        }
                                    }
                                }

                                mainWindow.Show();
                                mainWindow.Activate();
                                SystemTheme.Refresh();

                                var hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(mainWindow.AppWindow.Id);
                                if (hwnd != IntPtr.Zero)
                                {
                                    SetForegroundWindow(hwnd);
                                }
                            }
                            else
                            {
                                mainWindow.Show();
                            }
                            return;
                        }

                        var currentSettings = store.GetSnapshot().Settings;
                        SystemTheme.Refresh();
                        var initialTheme = SystemTheme.ResolveTheme(currentSettings);
                        mainWindow = ReactorApp.OpenWindow(
                            new WindowSpec
                            {
                                Title = AppStrings.Get(currentSettings.Language, "Shell.WindowTitle"),
                                Width = 1040,
                                Height = 720,
                                MinWidth = 480,
                                MinHeight = 520,
                                ShowInTaskbar = true,
                                CornerStyle = WindowCornerStyle.Rounded,
                                Backdrop = AurequoTokens.ToBackdropChoice(
                                    currentSettings.Backdrop,
                                    keepLit: currentSettings.KeepBackdropLitWhenInactive,
                                    fallback: BackdropPreset.Mica,
                                    theme: initialTheme),
                                ActivateOnOpen = shouldActivate
                            }.WithPersistence("main-window", WindowStartPosition.CenterOnCurrent),
                            () => new AppShellComponent(store)
                        );

                        try
                        {
                            SeasonalThemeKind initialSeasonal = SeasonalThemeResolver.Resolve(currentSettings.SeasonalTheme);
                            bool initialDark = initialTheme == Microsoft.UI.Xaml.ElementTheme.Dark;
                            string resolvedIconPath = IconGenerator.ResolveSeasonalIconPath(initialSeasonal, initialDark, iconPath);
                            if (File.Exists(resolvedIconPath))
                            {
                                mainWindow.AppWindow.SetIcon(resolvedIconPath);
                            }
                        }
                        catch
                        {
                        }

                        mainWindow.Closing += (s, e) =>
                        {
                            if (!isExiting && e.Reason == WindowCloseReason.UserClosed)
                            {
                                if (store.GetSnapshot().Settings.CloseToTray)
                                {
                                    e.Cancel = true;
                                    if (mainWindow.AppWindow.Presenter is OverlappedPresenter presenter)
                                    {
                                        preservedWindowState = presenter.State;
                                    }
                                    try
                                    {
                                        preservedWindowPosition = mainWindow.AppWindow.Position;
                                        preservedWindowSize = mainWindow.AppWindow.Size;
                                    }
                                    catch
                                    {
                                    }
                                    mainWindow.Hide();
                                    TrimWorkingSet();
                                }
                                else
                                {
                                    ExitApplication();
                                }
                            }
                        };

                        mainWindow.Closed += (s, e) =>
                        {
                            mainWindow = null;
                        };

                        if (!shouldActivate)
                        {
                            if (mainWindow.AppWindow.Presenter is OverlappedPresenter presenter)
                            {
                                preservedWindowState = presenter.State;
                            }
                            try
                            {
                                preservedWindowPosition = mainWindow.AppWindow.Position;
                                preservedWindowSize = mainWindow.AppWindow.Size;
                            }
                            catch
                            {
                            }
                            mainWindow.Hide();
                        }
                    }

                    void ApplyLaunchOptions(ShellLaunchOptions opts)
                    {
                        if (opts.ActivateWindow)
                        {
                            OpenOrCreateMainWindow(shouldActivate: true);
                        }

                        if (opts.Route is { } targetRoute)
                        {
                            store.RequestNavigate(MapRoute(targetRoute));
                        }

                        if (opts.RescanNow)
                        {
                            store.TriggerRescan();
                        }
                    }

                    // Initialize System Tray popups and controller
                    popupManager = new TrayPopupWindowManager(store, () => OpenOrCreateMainWindow(), ExitApplication);
                    trayController = new SystemTrayController(store, popupManager);
                    trayController.Initialize();

                    // Initialize Skill Update toast coordinator
                    notificationCoordinator = new SkillUpdateNotificationCoordinator(
                        store,
                        route =>
                        {
                            OpenOrCreateMainWindow(shouldActivate: true);
                            if (route.HasValue)
                            {
                                store.RequestNavigate(route.Value);
                            }
                        },
                        iconPath,
                        LogDiag);
                    notificationCoordinator.Initialize();

                    // Apply cold-launch route before opening main window
                    if (launchOptions.Route is { } initialRoute)
                    {
                        store.RequestNavigate(MapRoute(initialRoute));
                    }

                    // Open window or start hidden directly in tray only when explicitly requested or StartMinimized is enabled
                    bool isMinimized = !launchOptions.Route.HasValue
                        && (startMinimized || settingsService.Current.StartMinimized);
                    OpenOrCreateMainWindow(shouldActivate: !isMinimized);
                    store.AppUpdates.Start();

                    // Update Windows Taskbar JumpList on the UI thread with explicit AUMID (unpackaged only)
                    if (!PackageIdentityHelper.HasPackageIdentity)
                    {
                        JumpList.AppUserModelId = AppUserModelId;
                    }
                    _ = UpdateJumpListAsync(iconPath, LogDiag);

                    // Start Named Pipe IPC server loop for secondary launch activation forwarding
                    _ = Task.Run(() => SingleInstanceIpc.StartServerLoopAsync(
                        SingleInstanceIpc.DefaultPipeName,
                        opts =>
                        {
                            var dispatcher = ReactorApp.UIDispatcher;
                            dispatcher?.TryEnqueue(() => ApplyLaunchOptions(opts));
                            return Task.CompletedTask;
                        },
                        ipcCts.Token));

                    // Non-blocking background initial skill + MCP update count scan for shell InfoBadge & optional toast
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            ISkillsScannerService scanner = new SkillsScannerService();
                            SkillsScanResult scanResult = await scanner.ScanAsync(settingsService.Current, ipcCts.Token).ConfigureAwait(false);
                            store.SetSkillsInventory(scanResult);
                            store.SetSkillUpdatesAvailableCount(scanResult.UpdateAvailableCount);
                        }
                        catch (Exception ex)
                        {
                            LogDiag($"[WARN] Initial skill update scan failed: {ex.Message}");
                        }

                        try
                        {
                            var mcpScanner = new McpScannerService();
                            var mcpSync = new McpSyncService();
                            var mcpUpdateService = new McpUpdateService(mcpSync, enableNetwork: true);
                            McpScanResult mcpScan = await mcpScanner.ScanAsync(settingsService.Current, ipcCts.Token).ConfigureAwait(false);
                            store.SetMcpInventory(mcpScan);
                            IReadOnlyDictionary<string, McpUpdateCheckResult> mcpUpdates = await mcpUpdateService
                                .CheckUpdatesAsync(mcpScan.Items, ipcCts.Token)
                                .ConfigureAwait(false);
                            int mcpUpdateCount = mcpUpdates.Values.Count(u => u.Status == McpUpdateStatus.UpdateAvailable);
                            store.SetMcpUpdatesAvailableCount(mcpUpdateCount);
                        }
                        catch (Exception ex)
                        {
                            LogDiag($"[WARN] Initial MCP update check failed: {ex.Message}");
                        }
                    }, ipcCts.Token);

                    if (launchOptions.RescanNow)
                    {
                        store.TriggerRescan();
                    }

                    if (openWidgetOnStart)
                    {
                        var uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await Task.Delay(300).ConfigureAwait(false);
                                void OpenWidget()
                                {
                                    try
                                    {
                                        AllowSetForegroundWindow(ASFW_ANY);
                                        popupManager.SuppressLightDismiss = true;
                                        popupManager.ToggleFlyout();
                                        LogDiag("[INFO] --open-widget ToggleFlyout invoked.");
                                    }
                                    catch (Exception ex)
                                    {
                                        LogDiag($"[ERROR] --open-widget ToggleFlyout failed: {ex}");
                                    }
                                }

                                if (uiQueue is not null)
                                {
                                    uiQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, OpenWidget);
                                }
                                else if (ReactorApp.UIDispatcher is { } rd)
                                {
                                    rd.TryEnqueue(OpenWidget);
                                }
                                else
                                {
                                    LogDiag("[WARN] --open-widget found neither DispatcherQueue nor ReactorApp.UIDispatcher.");
                                }
                            }
                            catch (Exception ex)
                            {
                                LogDiag($"[ERROR] --open-widget task failed: {ex}");
                            }
                        });
                    }
                });
            }
            finally
            {
                try { ipcCts.Cancel(); } catch { }
                notificationCoordinator?.Dispose();
            }
        }
        catch (Exception ex)
        {
            TryAppendLog(logPath, $"[CRITICAL EXCEPTION] {ex}\n");
        }
    }

    private static WindowIcon? ResolveJumpListItemIcon(string iconName, string fallbackIcoPath)
    {
        if (PackageIdentityHelper.HasPackageIdentity)
        {
            return WindowIcon.FromResource($"ms-appx:///Assets/JumpList/{iconName}.png");
        }

        string itemIcoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "JumpList", $"{iconName}.ico");
        if (File.Exists(itemIcoPath))
        {
            return WindowIcon.FromPath(itemIcoPath);
        }

        return File.Exists(fallbackIcoPath) ? WindowIcon.FromPath(fallbackIcoPath) : null;
    }

    private static async Task UpdateJumpListAsync(string iconPath, Action<string> log)
    {
        try
        {
            await JumpList.UpdateAsync(new JumpListItem[]
            {
                JumpListItem.ForCommandLine("MCP Servers", new[] { "--route", "mcp" }, "Open MCP Servers Manager", ResolveJumpListItemIcon("mcp", iconPath)),
                JumpListItem.ForCommandLine("Agent Skills", new[] { "--route", "skills" }, "Open Agent Skills Manager", ResolveJumpListItemIcon("skills", iconPath)),
                JumpListItem.ForCommandLine("Rescan Configs", new[] { "--rescan" }, "Rescan MCP and Agent Skills configurations", ResolveJumpListItemIcon("rescan", iconPath)),
                JumpListItem.ForCommandLine("Settings", new[] { "--route", "settings" }, "Open Aurequo Settings", ResolveJumpListItemIcon("settings", iconPath))
            });
        }
        catch (Exception ex)
        {
            log($"[WARN] JumpList.UpdateAsync failed: {ex.Message}");
        }
    }
}

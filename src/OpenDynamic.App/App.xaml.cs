using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using OpenDynamic.App.Infrastructure;
using Serilog;

namespace OpenDynamic.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private SingleInstanceManager? _singleInstance;
    private TrayIconManager? _trayIconManager;
    private Services.IHotkeyService? _hotkeyService;
    private System.Windows.Interop.HwndSource? _hwndSource;
    private System.Windows.Interop.HwndSourceHook? _taskbarCreatedHook;
    private bool _isPrimaryInstance;
    private bool _themeInitialized;

    public static new App Current => (App)Application.Current;

    public IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Run without requiring an active window
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // AUD-013: IslandWindow uses AllowsTransparency="True" (WS_EX_LAYERED / UpdateLayeredWindow),
        // which requires a CPU-side GDI DIB section on every frame. Using SoftwareOnly renders directly
        // into the system-memory bitmap without loading ~33 MB of D3D9/vendor GPU driver DLLs,
        // avoiding ~50 MB of private staging buffers, 13 driver threads, and PCIe GPU-to-CPU readback stalls.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        LoggingConfiguration.ConfigureLogging();
        RegisterGlobalExceptionHandlers();

        // Configure dependency injection
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddAppServices();
        Services = serviceCollection.BuildServiceProvider();

        _singleInstance = Services.GetRequiredService<SingleInstanceManager>();
        if (!_singleInstance.TryAcquire())
        {
            _singleInstance.SignalExistingInstance();
            Log.Information("Another instance of openDynamic is already running. Signaled existing instance and exiting.");
            Shutdown();
            return;
        }

        _isPrimaryInstance = true;
        AccessibilityThemeManager.Initialize();
        _themeInitialized = true;

        _singleInstance.InstanceActivated += () =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                Log.Information("Secondary instance launch detected. Activating island.");
                var orch = Services.GetService<Orchestration.IslandOrchestrator>();
                if (orch != null)
                {
                    if (orch.StateMachine.CurrentState == Core.State.IslandState.Hidden)
                    {
                        orch.SetHovering(true);
                    }
                    else
                    {
                        orch.RequestToggleExpand();
                    }
                }
            });
        };

        Log.Information("openDynamic initialized successfully (Single instance acquired, ShutdownMode=OnExplicitShutdown).");

        var islandWindow = Services.GetRequiredService<Windowing.IslandWindow>();
        islandWindow.Show();

        var orchestrator = Services.GetRequiredService<Orchestration.IslandOrchestrator>();

        // Initialize Media GSMTC Service (only when EnableMediaWidget is enabled) & Register MediaWidget
        var startupSettings = Services.GetRequiredService<Core.Settings.AppSettings>();
        var mediaService = Services.GetRequiredService<Services.MediaService>();
        if (startupSettings.EnableMediaWidget)
        {
            _ = mediaService.InitializeAsync();
        }

        var mediaWidget = Services.GetRequiredService<Widgets.Media.MediaWidget>();
        orchestrator.RegisterWidget(mediaWidget);

        // Register VolumeWidget (Priority 80, Transient)
        var volumeWidget = Services.GetRequiredService<Widgets.Volume.VolumeWidget>();
        orchestrator.RegisterWidget(volumeWidget);

        // Register BatteryWidget (Priority 90, Transient)
        var batteryWidget = Services.GetRequiredService<Widgets.Battery.BatteryWidget>();
        orchestrator.RegisterWidget(batteryWidget);

        // Register EnergySaverWidget (Priority 88, Transient)
        var energySaverWidget = Services.GetRequiredService<Widgets.EnergySaver.EnergySaverWidget>();
        orchestrator.RegisterWidget(energySaverWidget);

        // Register HardwareWidget (Priority 10)
        var hardwareWidget = Services.GetRequiredService<Widgets.Hardware.HardwareWidget>();
        orchestrator.RegisterWidget(hardwareWidget);

        // Register TimerWidget (Priority 50 running, Priority 100 on alert)
        var timerWidget = Services.GetRequiredService<Widgets.Timer.TimerWidget>();
        orchestrator.RegisterWidget(timerWidget);

        // Register StopwatchWidget (Priority 45, Continuous)
        var stopwatchWidget = Services.GetRequiredService<Widgets.Stopwatch.StopwatchWidget>();
        orchestrator.RegisterWidget(stopwatchWidget);

        // Register NetworkWidget (Priority 65, Transient)
        var networkWidget = Services.GetRequiredService<Widgets.Network.NetworkWidget>();
        orchestrator.RegisterWidget(networkWidget);

        // Register DeviceWidget (Priority 60, Transient)
        var deviceWidget = Services.GetRequiredService<Widgets.Device.DeviceWidget>();
        orchestrator.RegisterWidget(deviceWidget);

        // Register ClipboardWidget (Priority 55, Transient)
        var clipboardWidget = Services.GetRequiredService<Widgets.Clipboard.ClipboardWidget>();
        orchestrator.RegisterWidget(clipboardWidget);

        // Register ScreenshotWidget (Priority 75, Transient) & Start ScreenshotWatcherService
        var screenshotWatcher = Services.GetRequiredService<Services.ScreenshotWatcherService>();
        screenshotWatcher.Start();

        var screenshotWidget = Services.GetRequiredService<Widgets.Screenshot.ScreenshotWidget>();
        orchestrator.RegisterWidget(screenshotWidget);

        // Register PrivacyWidget (Priority 85, Transient) & Start PrivacyAccessMonitor if enabled
        var privacySettings = Services.GetRequiredService<Core.Settings.AppSettings>();
        var privacyMonitor = Services.GetRequiredService<Services.PrivacyAccessMonitor>();
        if (privacySettings.EnableMicrophoneIndicator || privacySettings.EnableCameraIndicator || privacySettings.EnablePrivacyAlerts)
        {
            privacyMonitor.Start();
        }

        var privacyWidget = Services.GetRequiredService<Widgets.Privacy.PrivacyWidget>();
        orchestrator.RegisterWidget(privacyWidget);

        // Register AmbientClockWidget (Priority 5, OnHover)
        var clockWidget = Services.GetRequiredService<Widgets.Clock.AmbientClockWidget>();
        orchestrator.RegisterWidget(clockWidget);

        // Initialize System Tray Icon Manager (H.NotifyIcon.Wpf) stored in class field to prevent GC collection
        _trayIconManager = Services.GetRequiredService<TrayIconManager>();
        _trayIconManager.Initialize();

        // Initialize Global Hotkey Service using native Win32 RegisterHotKey
        _hotkeyService = Services.GetRequiredService<Services.IHotkeyService>();
        _hwndSource = System.Windows.Interop.HwndSource.FromHwnd(islandWindow.Hwnd);
        if (_hwndSource != null)
        {
            uint taskbarCreatedMsg = Native.NativeMethods.RegisterWindowMessage("TaskbarCreated");
            _taskbarCreatedHook = (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg != 0 && (uint)msg == taskbarCreatedMsg)
                {
                    Log.Information("TaskbarCreated broadcast received from Windows Shell. Recreating tray icon...");
                    _trayIconManager?.Recreate();
                }
                return IntPtr.Zero;
            };
            _hwndSource.AddHook(_taskbarCreatedHook);

            _hotkeyService.Initialize(islandWindow.Hwnd, _hwndSource);
            var settings = Services.GetRequiredService<Core.Settings.AppSettings>();
            if (settings.EnableGlobalHotkeys && !string.IsNullOrWhiteSpace(settings.ToggleIslandHotkey))
            {
                _hotkeyService.UpdateHotkey(settings.ToggleIslandHotkey);
            }

            _hotkeyService.HotkeyTriggered += (s, ev) =>
            {
                if (orchestrator.StateMachine.CurrentState == Core.State.IslandState.Hidden)
                {
                    orchestrator.RequestRestore();
                }
                else
                {
                    orchestrator.RequestHide();
                }
            };
        }

        // Verify and correct autostart executable path if registered
        var autostartService = Services.GetRequiredService<Core.Autostart.IAutostartService>();
        autostartService.VerifyAndCorrectExecutablePath();

#if DEBUG
        // Register demo widgets for manual testing/fault injection from debug window
        var demoA = new Widgets.Demo.DemoWidgetA(priority: 70, startActive: false);
        var demoB = new Widgets.Demo.DemoWidgetB(priority: 50, startActive: false);
        orchestrator.RegisterWidget(demoA);
        orchestrator.RegisterWidget(demoB);
#endif

        // Perform initial brief reveal (3 seconds) on startup so the user visually confirms that openDynamic is running
        var appSettings = Services.GetRequiredService<Core.Settings.AppSettings>();
        if (orchestrator.StateMachine.CurrentState == Core.State.IslandState.Hidden && appSettings.EnableAmbientClock)
        {
            Log.Information("App startup: performing initial ambient clock reveal (3s).");
            orchestrator.SetHovering(true);
            var startupTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            startupTimer.Tick += (s, ev) =>
            {
                startupTimer.Stop();
                if (orchestrator.ActivePrimaryWidget is Widgets.Clock.AmbientClockWidget && !islandWindow.IsPhysicalCursorOverInteractiveZone())
                {
                    orchestrator.SetHovering(false);
                }
            };
            startupTimer.Start();
        }

        ProcessCommandLineArgs(e.Args);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (s, e) =>
        {
            Log.Error(e.Exception, "Unhandled exception intercepted on WPF Dispatcher. Preserving application state.");
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                Log.Fatal(ex, "Unhandled AppDomain exception (IsTerminating: {IsTerminating})", e.IsTerminating);
            }
            else
            {
                Log.Fatal("Unhandled AppDomain exception: {ExceptionObject} (IsTerminating: {IsTerminating})", e.ExceptionObject, e.IsTerminating);
            }
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Log.Error(e.Exception, "Unobserved Task exception intercepted. Preserving application state.");
            e.SetObserved();
        };
    }

    private void ProcessCommandLineArgs(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
#if DEBUG
            if (args[i] == "--trigger-test-exception")
            {
                Log.Information("Triggering test exception on Dispatcher to verify global exception handling...");
                Dispatcher.BeginInvoke(() =>
                {
                    throw new InvalidOperationException("Test intentional exception handled by DispatcherUnhandledException");
                });
            }
#endif

            if (args[i] == "--exit-after-ms" && i + 1 < args.Length && int.TryParse(args[i + 1], out int ms))
            {
                Log.Information("Scheduled shutdown configured after {Milliseconds} ms.", ms);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(ms);
                        Log.Information("Scheduled delay elapsed. Shutting down...");
                        Dispatcher.Invoke(Shutdown);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during application shutdown
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Exception in scheduled shutdown task ({ExceptionType}).", ex.GetType().Name);
                    }
                });
            }

            if (args[i] == "--smoke-test")
            {
                Log.Information("Smoke test flag present. Shutting down after 1000 ms...");
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(1000);
                        Dispatcher.Invoke(Shutdown);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during application shutdown
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Exception in smoke test shutdown task ({ExceptionType}).", ex.GetType().Name);
                    }
                });
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_isPrimaryInstance)
            {
                if (_hwndSource != null && _taskbarCreatedHook != null)
                {
                    _hwndSource.RemoveHook(_taskbarCreatedHook);
                    _taskbarCreatedHook = null;
                }
                _hwndSource = null;

                _trayIconManager?.Dispose();
                _trayIconManager = null;

                _hotkeyService?.Dispose();
                _hotkeyService = null;

                var settingsService = Services?.GetService<Core.Settings.ISettingsService>();
                settingsService?.SaveImmediate();

                var settingsWindow = Services?.GetService<Views.SettingsWindow>();
                settingsWindow?.ForceClose();

                var islandWindow = Services?.GetService<Windowing.IslandWindow>();
                islandWindow?.Close();

                settingsService?.Dispose();
            }

            if (_themeInitialized)
            {
                AccessibilityThemeManager.Shutdown();
                _themeInitialized = false;
            }

            if (Services is IDisposable disposableServices)
            {
                disposableServices.Dispose();
            }
            _singleInstance?.Dispose();
            _singleInstance = null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Exception encountered during OnExit cleanup.");
        }
        finally
        {
            LoggingConfiguration.CloseAndFlush();
            base.OnExit(e);
        }
    }
}

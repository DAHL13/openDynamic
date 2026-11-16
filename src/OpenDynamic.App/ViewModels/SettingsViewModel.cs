using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using OpenDynamic.App.Orchestration;
using OpenDynamic.App.Services;
using OpenDynamic.App.Widgets.Hardware;
using OpenDynamic.App.Windowing;
using OpenDynamic.Core.Animation;
using OpenDynamic.Core.Audio.Spectrum;
using OpenDynamic.Core.Autostart;
using OpenDynamic.Core.Clock;
using OpenDynamic.Core.Settings;
using OpenDynamic.Core.Stopwatch;
using OpenDynamic.Core.Timer;
using Serilog;

namespace OpenDynamic.App.ViewModels;

/// <summary>
/// Display item wrapper allowing user to edit timer label in SettingsWindow.
/// </summary>
public sealed class EditableTimerItem : ObservableObject
{
    private readonly TimerController _controller;
    private readonly Action _onChanged;

    public string Id => _controller.Id;

    public string Label
    {
        get => _controller.Label;
        set
        {
            if (_controller.Label != value)
            {
                _controller.Label = value ?? string.Empty;
                OnPropertyChanged();
                _onChanged();
            }
        }
    }

    public string DurationDisplay => $"{_controller.TotalDuration.TotalMinutes:F0} min";

    public EditableTimerItem(TimerController controller, Action onChanged)
    {
        _controller = controller;
        _onChanged = onChanged;
    }
}

/// <summary>
/// ViewModel for the application settings window.
/// Manages configuration state, debounced persistence, and real-time live application to the active island.
/// All user text and numeric input is strictly isolated to this ViewModel per Golden Rule 3 and project requirements.
/// </summary>
public partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly IslandOrchestrator _orchestrator;
    private readonly WindowPositioner _windowPositioner;
    private readonly IHotkeyService _hotkeyService;
    private readonly IAutostartService _autostartService;
    private readonly Func<IslandWindow>? _getIslandWindow;
    private bool _isDisposed;
    private bool _suppressMonitorSave;
    private readonly NetworkService? _networkService;
    private readonly DeviceService? _deviceService;
    private readonly ITimerCollection? _timerCollection;
    private readonly ClipboardService? _clipboardService;
    private readonly Services.PrivacyAccessMonitor? _privacyMonitor;
    private readonly Services.EnergySaverService? _energySaverService;
    private readonly Services.ScreenshotWatcherService? _screenshotWatcherService;

    private readonly AppSettings _settings;

    [ObservableProperty]
    private ObservableCollection<string> _availableMonitors = new();

    [ObservableProperty]
    private int _targetMonitorIndex;

    [ObservableProperty]
    private double _offsetX;

    [ObservableProperty]
    private double _offsetY;

    [ObservableProperty]
    private double _capsuleWidth;

    [ObservableProperty]
    private double _capsuleHeight;

    [ObservableProperty]
    private double _capsuleCornerRadius;

    [ObservableProperty]
    private double _scaleFactor;

    // Multimedia
    [ObservableProperty]
    private bool _enableMediaWidget;

    [ObservableProperty]
    private int _defaultMediaPriority;

    [ObservableProperty]
    private int _mediaPauseGracePeriodSeconds;

    [ObservableProperty]
    private bool _enableDynamicMediaColor;

    [ObservableProperty]
    private bool _enableMediaGestures;

    [ObservableProperty]
    private double _mediaGestureSensitivity;

    [ObservableProperty]
    private AudioVisualizerMode _visualizerMode;

    public record VisualizerModeOption(AudioVisualizerMode Value, string DisplayName);

    public IReadOnlyList<VisualizerModeOption> VisualizerModeOptions { get; } = new List<VisualizerModeOption>
    {
        new(AudioVisualizerMode.Disabled, "Desactivado (Sin barras)"),
        new(AudioVisualizerMode.Simulated, "Simulado (Animación procedimental)"),
        new(AudioVisualizerMode.Real, "Real (Espectro reactivo WASAPI)")
    };

    public VisualizerModeOption SelectedVisualizerModeOption
    {
        get => VisualizerModeOptions.FirstOrDefault(o => o.Value == VisualizerMode) ?? VisualizerModeOptions[2];
        set
        {
            if (value != null && VisualizerMode != value.Value)
            {
                VisualizerMode = value.Value;
                OnPropertyChanged(nameof(SelectedVisualizerModeOption));
                OnPropertyChanged(nameof(IsReactiveVisualizerEnabled));
            }
        }
    }

    public bool IsReactiveVisualizerEnabled
    {
        get => VisualizerMode == AudioVisualizerMode.Real;
        set
        {
            if (value != (VisualizerMode == AudioVisualizerMode.Real))
            {
                VisualizerMode = value ? AudioVisualizerMode.Real : AudioVisualizerMode.Simulated;
            }
        }
    }

    // Volume
    [ObservableProperty]
    private bool _enableVolumeWidget;

    [ObservableProperty]
    private int _defaultVolumePriority;

    [ObservableProperty]
    private double _volumeTransientDurationSeconds;

    // Battery
    [ObservableProperty]
    private bool _enableBatteryWidget;

    [ObservableProperty]
    private int _defaultBatteryPriority;

    [ObservableProperty]
    private int _batteryLowThresholdPercent;

    [ObservableProperty]
    private int _batteryCriticalThresholdPercent;

    // Energy Saver
    [ObservableProperty]
    private bool _enableEnergySaverAlerts;

    [ObservableProperty]
    private int _defaultEnergySaverPriority;

    [ObservableProperty]
    private double _energySaverTransientDurationSeconds;

    [ObservableProperty]
    private bool _enableEnergySaverEfficientMode;

    [ObservableProperty]
    private bool _energySaverReduceAnimations;

    [ObservableProperty]
    private bool _energySaverCapAudioVisualizer;

    [ObservableProperty]
    private bool _energySaverThrottleHardwareSampling;

    [ObservableProperty]
    private double _energySaverHardwareSamplingIntervalSeconds;

    public string EnergySaverStateSummaryText
    {
        get
        {
            var state = _energySaverService?.CurrentState ?? Services.EnergySaverService.QueryPlatformEnergySaverState();
            return state switch
            {
                Core.EnergySaver.EnergySaverState.On => "Activado (Modo eficiente activo)",
                Core.EnergySaver.EnergySaverState.Off => "Desactivado (Rendimiento estándar)",
                Core.EnergySaver.EnergySaverState.NotSupported => "No compatible (Equipo sin batería)",
                _ => "Desconocido"
            };
        }
    }

    public void RefreshEnergySaverStatus()
    {
        _energySaverService?.HandleStatusChanged();
        OnPropertyChanged(nameof(EnergySaverStateSummaryText));
    }

    // Hardware
    [ObservableProperty]
    private bool _enableHardwareMonitoring;

    [ObservableProperty]
    private int _defaultHardwarePriority;

    [ObservableProperty]
    private double _hardwareSamplingIntervalSeconds;

    [ObservableProperty]
    private bool _enableGpuMonitoring;

    // Timer
    [ObservableProperty]
    private bool _enableTimerWidget;

    [ObservableProperty]
    private int _defaultTimerPriority;

    [ObservableProperty]
    private int _pomodoroWorkDurationMinutes;

    [ObservableProperty]
    private int _pomodoroBreakDurationMinutes;

    // Multi-timer management (Phase 12)
    [ObservableProperty]
    private ObservableCollection<EditableTimerItem> _editableTimers = new();

    [ObservableProperty]
    private string _newTimerLabel = string.Empty;

    [ObservableProperty]
    private int _newTimerDurationMinutes = 10;

    [ObservableProperty]
    private bool _canAddNewTimer = true;

    // Stopwatch (Phase 12)
    [ObservableProperty]
    private bool _enableStopwatchWidget;

    [ObservableProperty]
    private int _defaultStopwatchPriority;

    // Hotkey & Autostart
    [ObservableProperty]
    private bool _hideOnFullscreen;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private string _toggleIslandHotkey;

    [ObservableProperty]
    private bool _hasHotkeyConflict;

    [ObservableProperty]
    private string? _hotkeyConflictMessage;

    // Network Alerts (Phase 11)
    [ObservableProperty]
    private bool _enableNetworkAlerts;

    [ObservableProperty]
    private int _defaultNetworkPriority;

    [ObservableProperty]
    private double _networkTransientDurationSeconds;

    // Device Alerts (Phase 11)
    [ObservableProperty]
    private bool _enableDeviceAlerts;

    [ObservableProperty]
    private int _defaultDevicePriority;

    [ObservableProperty]
    private double _deviceTransientDurationSeconds;

    [ObservableProperty]
    private ObservableCollection<string> _ignoredDeviceNames = new();

    [ObservableProperty]
    private string _newIgnoredDeviceName = string.Empty;

    [ObservableProperty]
    private string? _selectedIgnoredDevice;

    // Clipboard History (Phase 14 - Strict RAM Residency)
    [ObservableProperty]
    private bool _enableClipboardWidget;

    [ObservableProperty]
    private int _defaultClipboardPriority;

    [ObservableProperty]
    private double _clipboardTransientDurationSeconds;

    [ObservableProperty]
    private bool _showClipboardPreview;

    [ObservableProperty]
    private int _clipboardHistoryCapacity;

    [ObservableProperty]
    private int _clipboardExpirationMinutes;

    // Screenshot Preview (Phase 21 - Reactive FileSystemWatcher, Strict RAM)
    [ObservableProperty]
    private bool _enableScreenshotWidget;

    [ObservableProperty]
    private bool _showScreenshotThumbnail;

    [ObservableProperty]
    private int _defaultScreenshotPriority;

    [ObservableProperty]
    private double _screenshotTransientDurationSeconds;

    [ObservableProperty]
    private int _screenshotHistoryCapacity;

    [ObservableProperty]
    private int _screenshotHistoryRetentionMinutes;

    [ObservableProperty]
    private bool _enableScreenshotTrashAction;

    [ObservableProperty]
    private string _additionalScreenshotFolder = string.Empty;

    public string DefaultScreenshotsFolderPath => Services.ScreenshotWatcherService.ResolveDefaultScreenshotsFolder();

    public bool IsDefaultScreenshotsFolderMissing
    {
        get
        {
            string path = DefaultScreenshotsFolderPath;
            return string.IsNullOrWhiteSpace(path) || !System.IO.Directory.Exists(path);
        }
    }

    public string DefaultScreenshotsFolderStatusText
    {
        get
        {
            string path = DefaultScreenshotsFolderPath;
            if (string.IsNullOrWhiteSpace(path) || !System.IO.Directory.Exists(path))
            {
                return "Carpeta no encontrada — puedes elegir una carpeta adicional abajo";
            }

            return EnableScreenshotWidget
                ? $"Activa ({path})"
                : $"Encontrada, vigilancia desactivada ({path})";
        }
    }

    public bool IsAdditionalScreenshotFolderMissing
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AdditionalScreenshotFolder))
            {
                return false;
            }

            return !System.IO.Directory.Exists(AdditionalScreenshotFolder);
        }
    }

    public string AdditionalScreenshotFolderStatusText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AdditionalScreenshotFolder))
            {
                return "Opcional: ej. carpeta personalizada de Recortes o ShareX";
            }

            return System.IO.Directory.Exists(AdditionalScreenshotFolder)
                ? "Carpeta adicional encontrada y vigilada"
                : "Carpeta no encontrada (elige otra carpeta existente)";
        }
    }

    // Privacy Sensor Indicators (Phase 15 - Microphone and Camera)
    [ObservableProperty]
    private bool _enableMicrophoneIndicator;

    [ObservableProperty]
    private bool _enableCameraIndicator;

    [ObservableProperty]
    private bool _enablePrivacyAlerts;

    [ObservableProperty]
    private int _defaultPrivacyPriority;

    [ObservableProperty]
    private double _privacyTransientDurationSeconds;

    [ObservableProperty]
    private ObservableCollection<string> _ignoredPrivacyApps = new();

    [ObservableProperty]
    private string _newIgnoredPrivacyApp = string.Empty;

    [ObservableProperty]
    private string? _selectedIgnoredPrivacyApp;

    // Ambient Clock (Phase 19)
    [ObservableProperty]
    private bool _enableAmbientClock;

    [ObservableProperty]
    private ClockTimeFormat _clockTimeFormat;

    [ObservableProperty]
    private bool _clockShowSeconds;

    [ObservableProperty]
    private bool _clockShowDate;

    [ObservableProperty]
    private bool _clockShowWeekNumber;

    [ObservableProperty]
    private int _defaultAmbientClockPriority;

    public record ClockTimeFormatOption(ClockTimeFormat Value, string DisplayName);

    public IReadOnlyList<ClockTimeFormatOption> ClockTimeFormatOptions { get; } = new List<ClockTimeFormatOption>
    {
        new(ClockTimeFormat.Auto, "Automático (según el sistema)"),
        new(ClockTimeFormat.TwelveHour, "12 horas (AM/PM)"),
        new(ClockTimeFormat.TwentyFourHour, "24 horas")
    };

    public ClockTimeFormatOption SelectedClockTimeFormatOption
    {
        get => ClockTimeFormatOptions.FirstOrDefault(o => o.Value == ClockTimeFormat) ?? ClockTimeFormatOptions[0];
        set
        {
            if (value != null && ClockTimeFormat != value.Value)
            {
                ClockTimeFormat = value.Value;
                OnPropertyChanged(nameof(SelectedClockTimeFormatOption));
            }
        }
    }

    // Motion and Animations (Phase 10)
    [ObservableProperty]
    private MotionMode _motionMode;

    [ObservableProperty]
    private string _systemAnimationStatusText = string.Empty;

    public record MotionModeOption(MotionMode Value, string DisplayName);

    public IReadOnlyList<MotionModeOption> MotionModeOptions { get; } = new List<MotionModeOption>
    {
        new(MotionMode.Auto, "Automático (Sigue a Windows)"),
        new(MotionMode.Reduced, "Reducidas (Sin rebote ni efectos)"),
        new(MotionMode.Full, "Completas (Física elástica de resortes)")
    };

    public MotionModeOption SelectedMotionModeOption
    {
        get => MotionModeOptions.FirstOrDefault(o => o.Value == MotionMode) ?? MotionModeOptions[0];
        set
        {
            if (value != null && MotionMode != value.Value)
            {
                MotionMode = value.Value;
                OnPropertyChanged(nameof(SelectedMotionModeOption));
            }
        }
    }

    public SettingsViewModel(
        ISettingsService settingsService,
        IslandOrchestrator orchestrator,
        WindowPositioner windowPositioner,
        IHotkeyService hotkeyService,
        IAutostartService autostartService,
        Func<IslandWindow>? getIslandWindow = null,
        NetworkService? networkService = null,
        DeviceService? deviceService = null,
        ITimerCollection? timerCollection = null,
        ClipboardService? clipboardService = null,
        Services.PrivacyAccessMonitor? privacyMonitor = null,
        Services.EnergySaverService? energySaverService = null,
        Services.ScreenshotWatcherService? screenshotWatcherService = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        _hotkeyService = hotkeyService ?? throw new ArgumentNullException(nameof(hotkeyService));
        _autostartService = autostartService ?? throw new ArgumentNullException(nameof(autostartService));
        _getIslandWindow = getIslandWindow;
        _networkService = networkService;
        _deviceService = deviceService;
        _timerCollection = timerCollection;
        _clipboardService = clipboardService;
        _privacyMonitor = privacyMonitor;
        _energySaverService = energySaverService;
        _screenshotWatcherService = screenshotWatcherService;

        if (_energySaverService != null)
        {
            _energySaverService.StateChanged += OnEnergySaverStateChanged;
            _energySaverService.HandleStatusChanged();
        }

        WeakReferenceMessenger.Default.Register<Widgets.Messages.EnergySaverStatusChangedMessage>(this, (_, msg) =>
        {
            RunOnUiDispatcher(() => OnPropertyChanged(nameof(EnergySaverStateSummaryText)));
        });

        _settings = _settingsService.CurrentSettings;

        // Populate monitors list
        var monitorNames = WindowPositioner.GetAvailableMonitorNames();
        AvailableMonitors = new ObservableCollection<string>(monitorNames);

        // Load current settings into observable properties
        _targetMonitorIndex = Math.Clamp(_settings.TargetMonitorIndex, 0, Math.Max(0, monitorNames.Count - 1));
        _offsetX = _settings.OffsetX;
        _offsetY = _settings.OffsetY;
        _capsuleWidth = _settings.CapsuleWidth;
        _capsuleHeight = _settings.CapsuleHeight;
        _capsuleCornerRadius = _settings.CapsuleCornerRadius;
        _scaleFactor = _settings.ScaleFactor;

        _enableMediaWidget = _settings.EnableMediaWidget;
        _defaultMediaPriority = _settings.DefaultMediaPriority;
        _mediaPauseGracePeriodSeconds = _settings.MediaPauseGracePeriodSeconds;
        _enableDynamicMediaColor = _settings.EnableDynamicMediaColor;
        _enableMediaGestures = _settings.EnableMediaGestures;
        _mediaGestureSensitivity = _settings.MediaGestureSensitivity;
        _visualizerMode = _settings.VisualizerMode;

        _enableVolumeWidget = _settings.EnableVolumeWidget;
        _defaultVolumePriority = _settings.DefaultVolumePriority;
        _volumeTransientDurationSeconds = _settings.VolumeTransientDurationSeconds;

        _enableBatteryWidget = _settings.EnableBatteryWidget;
        _defaultBatteryPriority = _settings.DefaultBatteryPriority;
        _batteryLowThresholdPercent = _settings.BatteryLowThresholdPercent;
        _batteryCriticalThresholdPercent = _settings.BatteryCriticalThresholdPercent;

        _enableEnergySaverAlerts = _settings.EnableEnergySaverAlerts;
        _defaultEnergySaverPriority = _settings.DefaultEnergySaverPriority;
        _energySaverTransientDurationSeconds = _settings.EnergySaverTransientDurationSeconds;
        _enableEnergySaverEfficientMode = _settings.EnableEnergySaverEfficientMode;
        _energySaverReduceAnimations = _settings.EnergySaverReduceAnimations;
        _energySaverCapAudioVisualizer = _settings.EnergySaverCapAudioVisualizer;
        _energySaverThrottleHardwareSampling = _settings.EnergySaverThrottleHardwareSampling;
        _energySaverHardwareSamplingIntervalSeconds = _settings.EnergySaverHardwareSamplingIntervalSeconds;

        _enableHardwareMonitoring = _settings.EnableHardwareMonitoring;
        _defaultHardwarePriority = _settings.DefaultHardwarePriority;
        _hardwareSamplingIntervalSeconds = _settings.HardwareSamplingIntervalSeconds;
        _enableGpuMonitoring = _settings.EnableGpuMonitoring;

        _enableTimerWidget = _settings.EnableTimerWidget;
        _defaultTimerPriority = _settings.DefaultTimerPriority;
        _pomodoroWorkDurationMinutes = _settings.PomodoroWorkDurationMinutes;
        _pomodoroBreakDurationMinutes = _settings.PomodoroBreakDurationMinutes;

        _enableStopwatchWidget = _settings.EnableStopwatchWidget;
        _defaultStopwatchPriority = _settings.DefaultStopwatchPriority;

        if (_timerCollection != null)
        {
            _timerCollection.TimersChanged += OnTimerCollectionTimersChanged;
            ReloadEditableTimers();
        }

        _enableNetworkAlerts = _settings.EnableNetworkAlerts;
        _defaultNetworkPriority = _settings.DefaultNetworkPriority;
        _networkTransientDurationSeconds = _settings.NetworkTransientDurationSeconds;

        _enableDeviceAlerts = _settings.EnableDeviceAlerts;
        _defaultDevicePriority = _settings.DefaultDevicePriority;
        _deviceTransientDurationSeconds = _settings.DeviceTransientDurationSeconds;

        _ignoredDeviceNames = new ObservableCollection<string>(_settings.IgnoredDeviceNames ?? Enumerable.Empty<string>());

        _enableClipboardWidget = _settings.EnableClipboardWidget;
        _defaultClipboardPriority = _settings.DefaultClipboardPriority;
        _clipboardTransientDurationSeconds = _settings.ClipboardTransientDurationSeconds;
        _showClipboardPreview = _settings.ShowClipboardPreview;
        _clipboardHistoryCapacity = _settings.ClipboardHistoryCapacity;
        _clipboardExpirationMinutes = _settings.ClipboardExpirationMinutes;

        _enableScreenshotWidget = _settings.EnableScreenshotWidget;
        _showScreenshotThumbnail = _settings.ShowScreenshotThumbnail;
        _defaultScreenshotPriority = _settings.DefaultScreenshotPriority;
        _screenshotTransientDurationSeconds = _settings.ScreenshotTransientDurationSeconds;
        _screenshotHistoryCapacity = _settings.ScreenshotHistoryCapacity;
        _screenshotHistoryRetentionMinutes = _settings.ScreenshotHistoryRetentionMinutes;
        _enableScreenshotTrashAction = _settings.EnableScreenshotTrashAction;
        _additionalScreenshotFolder = _settings.AdditionalScreenshotFolder ?? string.Empty;

        _enableMicrophoneIndicator = _settings.EnableMicrophoneIndicator;
        _enableCameraIndicator = _settings.EnableCameraIndicator;
        _enablePrivacyAlerts = _settings.EnablePrivacyAlerts;
        _defaultPrivacyPriority = _settings.DefaultPrivacyPriority;
        _privacyTransientDurationSeconds = _settings.PrivacyTransientDurationSeconds;
        _ignoredPrivacyApps = new ObservableCollection<string>(_settings.IgnoredPrivacyApps ?? Enumerable.Empty<string>());

        _enableAmbientClock = _settings.EnableAmbientClock;
        _clockTimeFormat = _settings.ClockTimeFormat;
        _clockShowSeconds = _settings.ClockShowSeconds;
        _clockShowDate = _settings.ClockShowDate;
        _clockShowWeekNumber = _settings.ClockShowWeekNumber;
        _defaultAmbientClockPriority = _settings.DefaultAmbientClockPriority;

        _hideOnFullscreen = _settings.HideOnFullscreen;
        _startWithWindows = _autostartService.IsEnabled();
        _toggleIslandHotkey = _settings.ToggleIslandHotkey;

        _motionMode = _settings.MotionMode;
        UpdateSystemAnimationStatus();
        System.Windows.SystemParameters.StaticPropertyChanged += OnSystemParametersStaticPropertyChanged;

        _hasHotkeyConflict = _hotkeyService.HasConflict;
        _hotkeyConflictMessage = _hotkeyService.ConflictMessage;

        _hotkeyService.HotkeyConflictOccurred += OnHotkeyConflictOccurred;
    }

    private void OnHotkeyConflictOccurred(object? sender, string message)
    {
        RunOnUiDispatcher(() =>
        {
            HasHotkeyConflict = true;
            HotkeyConflictMessage = message;
        });
    }

    private void OnEnergySaverStateChanged(object? sender, OpenDynamic.Core.EnergySaver.EnergySaverState e)
    {
        RunOnUiDispatcher(() => OnPropertyChanged(nameof(EnergySaverStateSummaryText)));
    }

    private void OnTimerCollectionTimersChanged(object? sender, EventArgs e)
    {
        RunOnUiDispatcher(ReloadEditableTimers);
    }

    private void RunOnUiDispatcher(Action action)
    {
        if (_isDisposed) return;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            if (!_isDisposed)
            {
                action();
            }
        });
    }

    partial void OnTargetMonitorIndexChanged(int value)
    {
        if (value < 0 || _suppressMonitorSave)
        {
            return;
        }

        _settings.TargetMonitorIndex = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnOffsetXChanged(double value)
    {
        _settings.OffsetX = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnOffsetYChanged(double value)
    {
        _settings.OffsetY = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnCapsuleWidthChanged(double value)
    {
        _settings.CapsuleWidth = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnCapsuleHeightChanged(double value)
    {
        _settings.CapsuleHeight = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnCapsuleCornerRadiusChanged(double value)
    {
        _settings.CapsuleCornerRadius = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnScaleFactorChanged(double value)
    {
        _settings.ScaleFactor = value;
        _settingsService.SaveDebounced();
        ApplyPositionLive();
    }

    partial void OnEnableMediaWidgetChanged(bool value)
    {
        _settings.EnableMediaWidget = value;
        _settingsService.SaveDebounced();

        var mediaWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Media.MediaWidget>().FirstOrDefault();
        mediaWidget?.ApplySettingsLive();
    }

    partial void OnDefaultMediaPriorityChanged(int value)
    {
        _settings.DefaultMediaPriority = value;
        _settingsService.SaveDebounced();

        var mediaWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Media.MediaWidget>().FirstOrDefault();
        mediaWidget?.ApplySettingsLive();
    }

    partial void OnMediaPauseGracePeriodSecondsChanged(int value)
    {
        _settings.MediaPauseGracePeriodSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableDynamicMediaColorChanged(bool value)
    {
        _settings.EnableDynamicMediaColor = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableMediaGesturesChanged(bool value)
    {
        _settings.EnableMediaGestures = value;
        _settingsService.SaveDebounced();
    }

    partial void OnMediaGestureSensitivityChanged(double value)
    {
        _settings.MediaGestureSensitivity = value;
        _settingsService.SaveDebounced();
    }

    partial void OnVisualizerModeChanged(AudioVisualizerMode value)
    {
        _settings.VisualizerMode = value;
        _settingsService.SaveDebounced();
        OnPropertyChanged(nameof(SelectedVisualizerModeOption));
        OnPropertyChanged(nameof(IsReactiveVisualizerEnabled));

        var mediaWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Media.MediaWidget>().FirstOrDefault();
        mediaWidget?.UpdateVisualizerState();
    }

    partial void OnEnableVolumeWidgetChanged(bool value)
    {
        _settings.EnableVolumeWidget = value;
        _settingsService.SaveDebounced();

        var volumeWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Volume.VolumeWidget>().FirstOrDefault();
        volumeWidget?.ApplyEnabledState(value);
    }

    partial void OnDefaultVolumePriorityChanged(int value)
    {
        _settings.DefaultVolumePriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnVolumeTransientDurationSecondsChanged(double value)
    {
        _settings.VolumeTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableBatteryWidgetChanged(bool value)
    {
        _settings.EnableBatteryWidget = value;
        _settingsService.SaveDebounced();

        var batteryWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Battery.BatteryWidget>().FirstOrDefault();
        batteryWidget?.ApplyEnabledState(value);
    }

    partial void OnDefaultBatteryPriorityChanged(int value)
    {
        _settings.DefaultBatteryPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnBatteryLowThresholdPercentChanged(int value)
    {
        int clamped = Math.Max(value, _settings.BatteryCriticalThresholdPercent + 1);
        _settings.BatteryLowThresholdPercent = clamped;
        _settingsService.SaveDebounced();
        if (clamped != value)
        {
            BatteryLowThresholdPercent = clamped;
        }
    }

    partial void OnBatteryCriticalThresholdPercentChanged(int value)
    {
        int clamped = Math.Min(value, _settings.BatteryLowThresholdPercent - 1);
        _settings.BatteryCriticalThresholdPercent = clamped;
        _settingsService.SaveDebounced();
        if (clamped != value)
        {
            BatteryCriticalThresholdPercent = clamped;
        }
    }

    partial void OnEnableEnergySaverAlertsChanged(bool value)
    {
        _settings.EnableEnergySaverAlerts = value;
        _settingsService.SaveDebounced();
    }

    partial void OnDefaultEnergySaverPriorityChanged(int value)
    {
        _settings.DefaultEnergySaverPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnergySaverTransientDurationSecondsChanged(double value)
    {
        _settings.EnergySaverTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableEnergySaverEfficientModeChanged(bool value)
    {
        _settings.EnableEnergySaverEfficientMode = value;
        _settingsService.SaveDebounced();
        _energySaverService?.ReevaluateProfile();
    }

    partial void OnEnergySaverReduceAnimationsChanged(bool value)
    {
        _settings.EnergySaverReduceAnimations = value;
        _settingsService.SaveDebounced();
        _energySaverService?.ReevaluateProfile();
    }

    partial void OnEnergySaverCapAudioVisualizerChanged(bool value)
    {
        _settings.EnergySaverCapAudioVisualizer = value;
        _settingsService.SaveDebounced();
        _energySaverService?.ReevaluateProfile();
    }

    partial void OnEnergySaverThrottleHardwareSamplingChanged(bool value)
    {
        _settings.EnergySaverThrottleHardwareSampling = value;
        _settingsService.SaveDebounced();
        _energySaverService?.ReevaluateProfile();
    }

    partial void OnEnergySaverHardwareSamplingIntervalSecondsChanged(double value)
    {
        _settings.EnergySaverHardwareSamplingIntervalSeconds = value;
        _settingsService.SaveDebounced();
        _energySaverService?.ReevaluateProfile();
    }

    partial void OnEnableHardwareMonitoringChanged(bool value)
    {
        _settings.EnableHardwareMonitoring = value;
        _settingsService.SaveDebounced();

        var hwWidget = _orchestrator.RegisteredWidgets.OfType<HardwareWidget>().FirstOrDefault();
        if (hwWidget != null)
        {
            if (value && !hwWidget.IsActive)
            {
                hwWidget.EnableMonitoring();
            }
            else if (!value && hwWidget.IsActive)
            {
                hwWidget.DisableMonitoring();
            }
        }
    }

    partial void OnDefaultHardwarePriorityChanged(int value)
    {
        _settings.DefaultHardwarePriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnHardwareSamplingIntervalSecondsChanged(double value)
    {
        _settings.HardwareSamplingIntervalSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableGpuMonitoringChanged(bool value)
    {
        _settings.EnableGpuMonitoring = value;
        _settingsService.SaveDebounced();

        var hwWidget = _orchestrator.RegisteredWidgets.OfType<HardwareWidget>().FirstOrDefault();
        hwWidget?.ApplyGpuMonitoringSetting(value);
    }

    partial void OnEnableTimerWidgetChanged(bool value)
    {
        _settings.EnableTimerWidget = value;
        _settingsService.SaveDebounced();

        var timerWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Timer.TimerWidget>().FirstOrDefault();
        timerWidget?.ApplyEnabledState(value);
    }

    partial void OnDefaultTimerPriorityChanged(int value)
    {
        _settings.DefaultTimerPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnPomodoroWorkDurationMinutesChanged(int value)
    {
        _settings.PomodoroWorkDurationMinutes = value;
        _settingsService.SaveDebounced();
    }

    partial void OnPomodoroBreakDurationMinutesChanged(int value)
    {
        _settings.PomodoroBreakDurationMinutes = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableStopwatchWidgetChanged(bool value)
    {
        _settings.EnableStopwatchWidget = value;
        _settingsService.SaveDebounced();

        var sw = _orchestrator.RegisteredWidgets.OfType<Widgets.Stopwatch.StopwatchWidget>().FirstOrDefault();
        if (sw != null && !value && sw.IsActive)
        {
            sw.Reset();
        }
    }

    partial void OnDefaultStopwatchPriorityChanged(int value)
    {
        _settings.DefaultStopwatchPriority = value;
        _settingsService.SaveDebounced();

        var sw = _orchestrator.RegisteredWidgets.OfType<Widgets.Stopwatch.StopwatchWidget>().FirstOrDefault();
        if (sw != null)
        {
            sw.Priority = value;
        }
    }

    [RelayCommand]
    public void AddCustomTimer()
    {
        if (_timerCollection == null) return;
        if (_timerCollection.Timers.Count >= _timerCollection.MaxTimers) return;

        string label = string.IsNullOrWhiteSpace(NewTimerLabel)
            ? $"Temporizador {_timerCollection.Timers.Count + 1}"
            : NewTimerLabel.Trim();

        int mins = Math.Clamp(NewTimerDurationMinutes, 1, 180);
        _timerCollection.AddTimer(label, TimeSpan.FromMinutes(mins));

        NewTimerLabel = string.Empty;
        ReloadEditableTimers();
        _settingsService.SaveDebounced();
    }

    [RelayCommand]
    public void DeleteCustomTimer(string id)
    {
        if (_timerCollection == null) return;
        _timerCollection.RemoveTimer(id);
        ReloadEditableTimers();
        _settingsService.SaveDebounced();
    }

    private void ReloadEditableTimers()
    {
        if (_timerCollection == null || _isDisposed) return;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            RunOnUiDispatcher(ReloadEditableTimers);
            return;
        }

        EditableTimers.Clear();
        foreach (var timer in _timerCollection.Timers)
        {
            EditableTimers.Add(new EditableTimerItem(timer, () =>
            {
                _settingsService.SaveDebounced();
            }));
        }
        CanAddNewTimer = _timerCollection.Timers.Count < _timerCollection.MaxTimers;
    }

    partial void OnEnableNetworkAlertsChanged(bool value)
    {
        _settings.EnableNetworkAlerts = value;
        _settingsService.SaveDebounced();

        if (value)
        {
            _networkService?.Start();
        }
        else
        {
            _networkService?.Stop();
        }
    }

    partial void OnDefaultNetworkPriorityChanged(int value)
    {
        _settings.DefaultNetworkPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnNetworkTransientDurationSecondsChanged(double value)
    {
        _settings.NetworkTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnEnableDeviceAlertsChanged(bool value)
    {
        _settings.EnableDeviceAlerts = value;
        _settingsService.SaveDebounced();

        if (value)
        {
            var hwnd = _getIslandWindow?.Invoke()?.Hwnd ?? IntPtr.Zero;
            _deviceService?.Start(hwnd);
        }
        else
        {
            _deviceService?.Stop();
        }
    }

    partial void OnDefaultDevicePriorityChanged(int value)
    {
        _settings.DefaultDevicePriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnDeviceTransientDurationSecondsChanged(double value)
    {
        _settings.DeviceTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    [RelayCommand]
    public void AddIgnoredDevice()
    {
        if (string.IsNullOrWhiteSpace(NewIgnoredDeviceName)) return;

        string trimmed = NewIgnoredDeviceName.Trim();
        if (!IgnoredDeviceNames.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            IgnoredDeviceNames.Add(trimmed);
            _settings.IgnoredDeviceNames = IgnoredDeviceNames.ToList();
            _deviceService?.UpdateIgnoredDevices();
            _settingsService.SaveDebounced();
        }

        NewIgnoredDeviceName = string.Empty;
    }

    [RelayCommand]
    public void RemoveIgnoredDevice(string? deviceName)
    {
        string? target = deviceName ?? SelectedIgnoredDevice;
        if (string.IsNullOrWhiteSpace(target)) return;

        var existing = IgnoredDeviceNames.FirstOrDefault(d => string.Equals(d, target, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            IgnoredDeviceNames.Remove(existing);
            _settings.IgnoredDeviceNames = IgnoredDeviceNames.ToList();
            _deviceService?.UpdateIgnoredDevices();
            _settingsService.SaveDebounced();
        }
    }

    partial void OnEnableClipboardWidgetChanged(bool value)
    {
        _settings.EnableClipboardWidget = value;
        _settingsService.SaveDebounced();
        _clipboardService?.UpdateEnabledState(value);
    }

    partial void OnDefaultClipboardPriorityChanged(int value)
    {
        _settings.DefaultClipboardPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnClipboardTransientDurationSecondsChanged(double value)
    {
        _settings.ClipboardTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnShowClipboardPreviewChanged(bool value)
    {
        _settings.ShowClipboardPreview = value;
        _settingsService.SaveDebounced();
    }

    partial void OnClipboardHistoryCapacityChanged(int value)
    {
        _settings.ClipboardHistoryCapacity = Math.Clamp(value, 1, 10);
        if (_clipboardService != null)
        {
            _clipboardService.HistoryManager.Capacity = _settings.ClipboardHistoryCapacity;
        }
        _settingsService.SaveDebounced();
    }

    partial void OnClipboardExpirationMinutesChanged(int value)
    {
        _settings.ClipboardExpirationMinutes = Math.Max(1, value);
        if (_clipboardService != null)
        {
            _clipboardService.HistoryManager.Expiration = TimeSpan.FromMinutes(_settings.ClipboardExpirationMinutes);
        }
        _settingsService.SaveDebounced();
    }

    [RelayCommand]
    public void ClearClipboardHistory()
    {
        _clipboardService?.ClearHistory();
    }

    partial void OnEnableScreenshotWidgetChanged(bool value)
    {
        _settings.EnableScreenshotWidget = value;
        _settingsService.SaveDebounced();
        _screenshotWatcherService?.ApplySettings();
        OnPropertyChanged(nameof(DefaultScreenshotsFolderStatusText));
        OnPropertyChanged(nameof(IsDefaultScreenshotsFolderMissing));

        if (!value)
        {
            var sw = _orchestrator.RegisteredWidgets.OfType<Widgets.Screenshot.ScreenshotWidget>().FirstOrDefault();
            if (sw != null && sw.IsActive)
            {
                sw.OnCollapse();
            }
        }
    }

    partial void OnShowScreenshotThumbnailChanged(bool value)
    {
        _settings.ShowScreenshotThumbnail = value;
        _settingsService.SaveDebounced();
    }

    partial void OnDefaultScreenshotPriorityChanged(int value)
    {
        _settings.DefaultScreenshotPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnScreenshotTransientDurationSecondsChanged(double value)
    {
        _settings.ScreenshotTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    partial void OnScreenshotHistoryCapacityChanged(int value)
    {
        _settings.ScreenshotHistoryCapacity = Math.Clamp(value, 1, 10);
        _screenshotWatcherService?.ApplySettings();
        _settingsService.SaveDebounced();
    }

    partial void OnScreenshotHistoryRetentionMinutesChanged(int value)
    {
        _settings.ScreenshotHistoryRetentionMinutes = Math.Clamp(value, 1, 120);
        _screenshotWatcherService?.ApplySettings();
        _settingsService.SaveDebounced();
    }

    partial void OnEnableScreenshotTrashActionChanged(bool value)
    {
        _settings.EnableScreenshotTrashAction = value;
        _settingsService.SaveDebounced();
    }

    partial void OnAdditionalScreenshotFolderChanged(string value)
    {
        _settings.AdditionalScreenshotFolder = value?.Trim() ?? string.Empty;
        _settingsService.SaveDebounced();
        _screenshotWatcherService?.ApplySettings();
        OnPropertyChanged(nameof(IsAdditionalScreenshotFolderMissing));
        OnPropertyChanged(nameof(AdditionalScreenshotFolderStatusText));
    }

    [RelayCommand]
    public void BrowseAdditionalScreenshotFolder()
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Seleccionar carpeta adicional de capturas de pantalla",
                Multiselect = false
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                AdditionalScreenshotFolder = dialog.FolderName;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to open folder selection dialog for AdditionalScreenshotFolder.");
        }
    }

    [RelayCommand]
    public void ClearAdditionalScreenshotFolder()
    {
        AdditionalScreenshotFolder = string.Empty;
    }

    [RelayCommand]
    public void ClearScreenshotHistory()
    {
        _screenshotWatcherService?.ClearHistory();
    }

    partial void OnEnableMicrophoneIndicatorChanged(bool value)
    {
        _settings.EnableMicrophoneIndicator = value;
        _settingsService.SaveDebounced();
        UpdatePrivacyMonitorLifecycle();
        _getIslandWindow?.Invoke()?.RefreshPrivacyIndicators();
        _orchestrator.UpdateOrchestration();
    }

    partial void OnEnableCameraIndicatorChanged(bool value)
    {
        _settings.EnableCameraIndicator = value;
        _settingsService.SaveDebounced();
        UpdatePrivacyMonitorLifecycle();
        _getIslandWindow?.Invoke()?.RefreshPrivacyIndicators();
        _orchestrator.UpdateOrchestration();
    }

    partial void OnEnablePrivacyAlertsChanged(bool value)
    {
        _settings.EnablePrivacyAlerts = value;
        _settingsService.SaveDebounced();
        UpdatePrivacyMonitorLifecycle();
    }

    partial void OnDefaultPrivacyPriorityChanged(int value)
    {
        _settings.DefaultPrivacyPriority = value;
        _settingsService.SaveDebounced();
    }

    partial void OnPrivacyTransientDurationSecondsChanged(double value)
    {
        _settings.PrivacyTransientDurationSeconds = value;
        _settingsService.SaveDebounced();
    }

    private void UpdatePrivacyMonitorLifecycle()
    {
        if (_privacyMonitor == null) return;
        bool anyEnabled = _settings.EnableMicrophoneIndicator || _settings.EnableCameraIndicator || _settings.EnablePrivacyAlerts;
        if (anyEnabled)
        {
            _privacyMonitor.Start();
        }
        else
        {
            _privacyMonitor.Stop();
        }
    }

    [RelayCommand]
    public void AddIgnoredPrivacyApp()
    {
        if (string.IsNullOrWhiteSpace(NewIgnoredPrivacyApp)) return;

        string trimmed = NewIgnoredPrivacyApp.Trim();
        if (!IgnoredPrivacyApps.Any(a => string.Equals(a, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            IgnoredPrivacyApps.Add(trimmed);
            _settings.IgnoredPrivacyApps = IgnoredPrivacyApps.ToList();
            _settingsService.SaveDebounced();
            _privacyMonitor?.Aggregator.UpdateIgnoredApps(_settings.IgnoredPrivacyApps);
        }

        NewIgnoredPrivacyApp = string.Empty;
    }

    [RelayCommand]
    public void RemoveIgnoredPrivacyApp(string? appName)
    {
        string? target = appName ?? SelectedIgnoredPrivacyApp;
        if (string.IsNullOrWhiteSpace(target)) return;

        var existing = IgnoredPrivacyApps.FirstOrDefault(a => string.Equals(a, target, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            IgnoredPrivacyApps.Remove(existing);
            _settings.IgnoredPrivacyApps = IgnoredPrivacyApps.ToList();
            _settingsService.SaveDebounced();
            _privacyMonitor?.Aggregator.UpdateIgnoredApps(_settings.IgnoredPrivacyApps);
        }
    }

    partial void OnEnableAmbientClockChanged(bool value)
    {
        _settings.EnableAmbientClock = value;
        _settingsService.SaveDebounced();
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
        _orchestrator.UpdateOrchestration();
    }

    partial void OnClockTimeFormatChanged(ClockTimeFormat value)
    {
        _settings.ClockTimeFormat = value;
        _settingsService.SaveDebounced();
        OnPropertyChanged(nameof(SelectedClockTimeFormatOption));
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
    }

    partial void OnClockShowSecondsChanged(bool value)
    {
        _settings.ClockShowSeconds = value;
        _settingsService.SaveDebounced();
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
    }

    partial void OnClockShowDateChanged(bool value)
    {
        _settings.ClockShowDate = value;
        _settingsService.SaveDebounced();
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
    }

    partial void OnClockShowWeekNumberChanged(bool value)
    {
        _settings.ClockShowWeekNumber = value;
        _settingsService.SaveDebounced();
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
    }

    partial void OnDefaultAmbientClockPriorityChanged(int value)
    {
        _settings.DefaultAmbientClockPriority = value;
        _settingsService.SaveDebounced();
        var clock = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clock?.UpdateFromSettings();
        _orchestrator.UpdateOrchestration();
    }

    partial void OnHideOnFullscreenChanged(bool value)
    {
        _settings.HideOnFullscreen = value;
        _settingsService.SaveDebounced();
        _getIslandWindow?.Invoke()?.RefreshFullscreenMonitoring();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        _settings.StartWithWindows = value;
        _settingsService.SaveDebounced();
        _autostartService.SetEnabled(value);
    }

    partial void OnToggleIslandHotkeyChanged(string value)
    {
        _settings.ToggleIslandHotkey = value;
        _settingsService.SaveDebounced();
        ApplyHotkey();
    }

    partial void OnMotionModeChanged(MotionMode value)
    {
        _settings.MotionMode = value;
        _settingsService.SaveDebounced();
        UpdateSystemAnimationStatus();
        ApplyPositionLive();
    }

    private void OnSystemParametersStaticPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(System.Windows.SystemParameters.ClientAreaAnimation))
        {
            RunOnUiDispatcher(UpdateSystemAnimationStatus);
        }
    }

    public void UpdateSystemAnimationStatus()
    {
        bool sysAnim = System.Windows.SystemParameters.ClientAreaAnimation;
        var resolved = MotionProfileResolver.Resolve(MotionMode, sysAnim);
        string modeDesc = resolved.AllowDecorative
            ? "Animaciones activas (Física de resortes completa)"
            : "Animaciones reducidas (Movimiento directo/amortiguado, sin efectos decorativos)";

        SystemAnimationStatusText = $"Windows: {(sysAnim ? "Efectos activados" : "Efectos desactivados")} | Efectivo: {modeDesc}";
    }

    [RelayCommand]
    public void ApplyHotkey()
    {
        if (string.IsNullOrWhiteSpace(ToggleIslandHotkey))
        {
            _hotkeyService.Unregister();
            HasHotkeyConflict = false;
            HotkeyConflictMessage = null;
            return;
        }

        bool success = _hotkeyService.UpdateHotkey(ToggleIslandHotkey);
        HasHotkeyConflict = !success;
        HotkeyConflictMessage = _hotkeyService.ConflictMessage;
    }

    /// <summary>
    /// Refreshes the list of available display monitors and adjusts the selected index if needed.
    /// </summary>
    [RelayCommand]
    public void RefreshMonitors()
    {
        var monitorNames = WindowPositioner.GetAvailableMonitorNames();
        int desiredMonitorIndex = _settings.TargetMonitorIndex;
        int clampedIndex = Math.Clamp(desiredMonitorIndex, 0, Math.Max(0, monitorNames.Count - 1));

        bool prevSuppress = _suppressMonitorSave;
        _suppressMonitorSave = true;
        try
        {
            if (!AvailableMonitors.SequenceEqual(monitorNames))
            {
                AvailableMonitors.Clear();
                foreach (var name in monitorNames)
                {
                    AvailableMonitors.Add(name);
                }
            }

            if (TargetMonitorIndex != clampedIndex)
            {
                TargetMonitorIndex = clampedIndex;
            }
        }
        finally
        {
            _suppressMonitorSave = prevSuppress;
        }
    }

    [RelayCommand]
    public void ResetPosition()
    {
        TargetMonitorIndex = 0;
        OffsetX = 0.0;
        OffsetY = 0.0;
        CapsuleWidth = 200.0;
        CapsuleHeight = 36.0;
        CapsuleCornerRadius = 14.0;
        ScaleFactor = 1.0;
        ApplyPositionLive();
    }

    [RelayCommand]
    public void ResetToDefaults() => ResetAllDefaults();

    [RelayCommand]
    public void ResetAllDefaults()
    {
        var defaults = new AppSettings();
        _settings.CopyFrom(defaults);
        _settingsService.SaveImmediate();

        // Refresh all VM properties
        TargetMonitorIndex = _settings.TargetMonitorIndex;
        OffsetX = _settings.OffsetX;
        OffsetY = _settings.OffsetY;
        CapsuleWidth = _settings.CapsuleWidth;
        CapsuleHeight = _settings.CapsuleHeight;
        CapsuleCornerRadius = _settings.CapsuleCornerRadius;
        ScaleFactor = _settings.ScaleFactor;

        EnableMediaWidget = _settings.EnableMediaWidget;
        DefaultMediaPriority = _settings.DefaultMediaPriority;
        MediaPauseGracePeriodSeconds = _settings.MediaPauseGracePeriodSeconds;
        EnableDynamicMediaColor = _settings.EnableDynamicMediaColor;
        EnableMediaGestures = _settings.EnableMediaGestures;
        MediaGestureSensitivity = _settings.MediaGestureSensitivity;
        VisualizerMode = _settings.VisualizerMode;
        OnPropertyChanged(nameof(SelectedVisualizerModeOption));
        OnPropertyChanged(nameof(IsReactiveVisualizerEnabled));

        EnableVolumeWidget = _settings.EnableVolumeWidget;
        DefaultVolumePriority = _settings.DefaultVolumePriority;
        VolumeTransientDurationSeconds = _settings.VolumeTransientDurationSeconds;

        EnableBatteryWidget = _settings.EnableBatteryWidget;
        DefaultBatteryPriority = _settings.DefaultBatteryPriority;
        BatteryLowThresholdPercent = _settings.BatteryLowThresholdPercent;
        BatteryCriticalThresholdPercent = _settings.BatteryCriticalThresholdPercent;

        EnableEnergySaverAlerts = _settings.EnableEnergySaverAlerts;
        DefaultEnergySaverPriority = _settings.DefaultEnergySaverPriority;
        EnergySaverTransientDurationSeconds = _settings.EnergySaverTransientDurationSeconds;
        EnableEnergySaverEfficientMode = _settings.EnableEnergySaverEfficientMode;
        EnergySaverReduceAnimations = _settings.EnergySaverReduceAnimations;
        EnergySaverCapAudioVisualizer = _settings.EnergySaverCapAudioVisualizer;
        EnergySaverThrottleHardwareSampling = _settings.EnergySaverThrottleHardwareSampling;
        EnergySaverHardwareSamplingIntervalSeconds = _settings.EnergySaverHardwareSamplingIntervalSeconds;
        OnPropertyChanged(nameof(EnergySaverStateSummaryText));

        EnableHardwareMonitoring = _settings.EnableHardwareMonitoring;
        DefaultHardwarePriority = _settings.DefaultHardwarePriority;
        HardwareSamplingIntervalSeconds = _settings.HardwareSamplingIntervalSeconds;
        EnableGpuMonitoring = _settings.EnableGpuMonitoring;

        EnableTimerWidget = _settings.EnableTimerWidget;
        DefaultTimerPriority = _settings.DefaultTimerPriority;
        PomodoroWorkDurationMinutes = _settings.PomodoroWorkDurationMinutes;
        PomodoroBreakDurationMinutes = _settings.PomodoroBreakDurationMinutes;

        EnableStopwatchWidget = _settings.EnableStopwatchWidget;
        DefaultStopwatchPriority = _settings.DefaultStopwatchPriority;

        EnableNetworkAlerts = _settings.EnableNetworkAlerts;
        DefaultNetworkPriority = _settings.DefaultNetworkPriority;
        NetworkTransientDurationSeconds = _settings.NetworkTransientDurationSeconds;

        EnableDeviceAlerts = _settings.EnableDeviceAlerts;
        DefaultDevicePriority = _settings.DefaultDevicePriority;
        DeviceTransientDurationSeconds = _settings.DeviceTransientDurationSeconds;

        IgnoredDeviceNames.Clear();
        foreach (var d in _settings.IgnoredDeviceNames)
        {
            IgnoredDeviceNames.Add(d);
        }
        _deviceService?.UpdateIgnoredDevices();

        EnableClipboardWidget = _settings.EnableClipboardWidget;
        DefaultClipboardPriority = _settings.DefaultClipboardPriority;
        ClipboardTransientDurationSeconds = _settings.ClipboardTransientDurationSeconds;
        ShowClipboardPreview = _settings.ShowClipboardPreview;
        ClipboardHistoryCapacity = _settings.ClipboardHistoryCapacity;
        ClipboardExpirationMinutes = _settings.ClipboardExpirationMinutes;

        EnableScreenshotWidget = _settings.EnableScreenshotWidget;
        ShowScreenshotThumbnail = _settings.ShowScreenshotThumbnail;
        DefaultScreenshotPriority = _settings.DefaultScreenshotPriority;
        ScreenshotTransientDurationSeconds = _settings.ScreenshotTransientDurationSeconds;
        ScreenshotHistoryCapacity = _settings.ScreenshotHistoryCapacity;
        ScreenshotHistoryRetentionMinutes = _settings.ScreenshotHistoryRetentionMinutes;
        EnableScreenshotTrashAction = _settings.EnableScreenshotTrashAction;
        AdditionalScreenshotFolder = _settings.AdditionalScreenshotFolder ?? string.Empty;
        _screenshotWatcherService?.ApplySettings();
        OnPropertyChanged(nameof(DefaultScreenshotsFolderStatusText));
        OnPropertyChanged(nameof(IsDefaultScreenshotsFolderMissing));
        OnPropertyChanged(nameof(AdditionalScreenshotFolderStatusText));
        OnPropertyChanged(nameof(IsAdditionalScreenshotFolderMissing));

        EnableMicrophoneIndicator = _settings.EnableMicrophoneIndicator;
        EnableCameraIndicator = _settings.EnableCameraIndicator;
        EnablePrivacyAlerts = _settings.EnablePrivacyAlerts;
        DefaultPrivacyPriority = _settings.DefaultPrivacyPriority;
        PrivacyTransientDurationSeconds = _settings.PrivacyTransientDurationSeconds;

        IgnoredPrivacyApps.Clear();
        foreach (var a in _settings.IgnoredPrivacyApps)
        {
            IgnoredPrivacyApps.Add(a);
        }
        _privacyMonitor?.Aggregator.UpdateIgnoredApps(_settings.IgnoredPrivacyApps);
        UpdatePrivacyMonitorLifecycle();

        EnableAmbientClock = _settings.EnableAmbientClock;
        ClockTimeFormat = _settings.ClockTimeFormat;
        ClockShowSeconds = _settings.ClockShowSeconds;
        ClockShowDate = _settings.ClockShowDate;
        ClockShowWeekNumber = _settings.ClockShowWeekNumber;
        DefaultAmbientClockPriority = _settings.DefaultAmbientClockPriority;
        OnPropertyChanged(nameof(SelectedClockTimeFormatOption));
        var clockWidget = _orchestrator.RegisteredWidgets.OfType<Widgets.Clock.AmbientClockWidget>().FirstOrDefault();
        clockWidget?.UpdateFromSettings();

        HideOnFullscreen = _settings.HideOnFullscreen;
        StartWithWindows = _settings.StartWithWindows;
        ToggleIslandHotkey = _settings.ToggleIslandHotkey;

        MotionMode = _settings.MotionMode;
        OnPropertyChanged(nameof(SelectedMotionModeOption));
        UpdateSystemAnimationStatus();

        ApplyPositionLive();
        ApplyHotkey();
    }

    private void ApplyPositionLive()
    {
        try
        {
            var window = _getIslandWindow?.Invoke();
            window?.ApplySettingsAndReposition();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to apply live position update from SettingsViewModel.");
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        if (_energySaverService != null)
        {
            _energySaverService.StateChanged -= OnEnergySaverStateChanged;
        }

        if (_timerCollection != null)
        {
            _timerCollection.TimersChanged -= OnTimerCollectionTimersChanged;
        }

        System.Windows.SystemParameters.StaticPropertyChanged -= OnSystemParametersStaticPropertyChanged;
        _hotkeyService.HotkeyConflictOccurred -= OnHotkeyConflictOccurred;
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }
}

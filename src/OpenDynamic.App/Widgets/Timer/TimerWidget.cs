using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using OpenDynamic.App.Services;
using OpenDynamic.App.Widgets.Messages;
using OpenDynamic.App.Widgets.Timer.Views;
using OpenDynamic.Core.Settings;
using OpenDynamic.Core.Timer;
using OpenDynamic.Core.Widgets;
using Serilog;

namespace OpenDynamic.App.Widgets.Timer;

/// <summary>
/// Display item wrapper representing an individual timer in the expanded view list.
/// </summary>
public sealed class TimerDisplayItem : ObservableObject
{
    private static readonly SolidColorBrush RunningBrush = CreateFrozenBrush(0xFF, 0x9F, 0x0A);
    private static readonly SolidColorBrush CompletedBrush = CreateFrozenBrush(0xFF, 0x45, 0x3A);
    private static readonly SolidColorBrush PausedBrush = CreateFrozenBrush(0x8E, 0x8E, 0x93);
    private static readonly SolidColorBrush ReadyBrush = CreateFrozenBrush(0x63, 0x63, 0x66);

    private readonly TimerController _controller;
    private readonly Action _onChanged;
    private readonly Action<string> _onDelete;

    public string Id => _controller.Id;
    public string Label => _controller.Label;
    public string FormattedTime => _controller.CurrentSnapshot.FormattedTime;
    public bool IsRunning => _controller.State == TimerState.Running;
    public bool IsPaused => _controller.State == TimerState.Paused;
    public bool IsCompleted => _controller.State == TimerState.Completed;

    public string StatusText => _controller.State switch
    {
        TimerState.Running => "En curso",
        TimerState.Paused => "Pausado",
        TimerState.Completed => "Cumplido",
        _ => "Listo"
    };

    public SolidColorBrush StatusBrush => _controller.State switch
    {
        TimerState.Running => RunningBrush,
        TimerState.Completed => CompletedBrush,
        TimerState.Paused => PausedBrush,
        _ => ReadyBrush
    };

    public string PlayPauseIconData => _controller.State == TimerState.Running
        ? "M 4,2 H 7 V 14 H 4 Z M 9,2 H 12 V 14 H 9 Z"
        : "M 4,2 L 14,8 L 4,14 Z";

    public ICommand TogglePlayPauseCommand { get; }
    public ICommand DeleteCommand { get; }

    public TimerDisplayItem(TimerController controller, Action onChanged, Action<string> onDelete)
    {
        _controller = controller;
        _onChanged = onChanged;
        _onDelete = onDelete;

        TogglePlayPauseCommand = new RelayCommand(() =>
        {
            if (_controller.State == TimerState.Running)
            {
                _controller.Pause();
            }
            else if (_controller.State == TimerState.Paused)
            {
                _controller.Resume();
            }
            else
            {
                _controller.Start();
            }
            _onChanged();
        });

        DeleteCommand = new RelayCommand(() => _onDelete(_controller.Id));
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(FormattedTime));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(PlayPauseIconData));
    }

    internal static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Countdown and Pomodoro widget operating via timestamp-based target times (Golden Rule 5).
/// Coordinates up to 5 concurrent timers, shows the earliest finishing timer in the notch capsule,
/// provides quick preset buttons (1, 5, 10, 15 min), and sequences transient completion alerts (5s each).
/// Uses shared <see cref="TimingUiCoordinator"/> so zero timers run when idle (Golden Rule 1 &amp; 11).
/// </summary>
public sealed class TimerWidget : IslandWidgetBase
{
    private static readonly SolidColorBrush StatusAlertBrush = TimerDisplayItem.CreateFrozenBrush(0xFF, 0x45, 0x3A);
    private static readonly SolidColorBrush StatusBreakBrush = TimerDisplayItem.CreateFrozenBrush(0x34, 0xC7, 0x59);
    private static readonly SolidColorBrush StatusActiveBrush = TimerDisplayItem.CreateFrozenBrush(0xFF, 0x9F, 0x0A);
    private readonly ITimerCollection _timerCollection;
    private readonly AppSettings _settings;
    private readonly TimingUiCoordinator _timingCoordinator;
    private readonly ITimerPersistenceService? _persistenceService;
    private readonly Dispatcher _dispatcher;

    private readonly DispatcherTimer _alertTimer;
    private volatile bool _isDisposed;
    private bool _isCompletedAlert;
    private string _currentAlertTitle = "¡Tiempo cumplido!";
    private string _currentAlertSubtitle = "Temporizador";
    private bool _isDecorativeAllowed = true;

    public override string Id => "timer";

    public TimerController PrimaryController => _timerCollection.PrimaryTimer;

    public string CurrentTimerLabel => PrimaryController.Label;

    public string FormattedTime => PrimaryController.CurrentSnapshot.FormattedTime;

    public double ProgressPercent => PrimaryController.CurrentSnapshot.ProgressRatio * 100.0;

    public string ModeDescription => PrimaryController.Mode switch
    {
        TimerMode.PomodoroWork => "Pomodoro (Enfoque)",
        TimerMode.PomodoroBreak => "Pomodoro (Descanso)",
        _ => PrimaryController.Label
    };

    public string ModeBadgeText => PrimaryController.Mode switch
    {
        TimerMode.PomodoroWork => "Enfoque",
        TimerMode.PomodoroBreak => "Descanso",
        _ => PrimaryController.Label
    };

    public bool HasModeBadge => PrimaryController.Mode is TimerMode.PomodoroWork or TimerMode.PomodoroBreak;

    public bool IsStandardMode => PrimaryController.Mode == TimerMode.Standard;

    public bool IsPomodoroWorkMode => PrimaryController.Mode == TimerMode.PomodoroWork;

    public bool IsPomodoroBreakMode => PrimaryController.Mode == TimerMode.PomodoroBreak;

    public Visibility AlertBadgeVisibility => _isCompletedAlert ? Visibility.Visible : Visibility.Collapsed;

    public string AlertTitle => _currentAlertTitle;
    public string AlertSubtitle => _currentAlertSubtitle;

    public string SatelliteTimeText
    {
        get
        {
            var rem = PrimaryController.RemainingTime;
            if (rem <= TimeSpan.Zero) return "00:00";
            if (rem.TotalHours >= 1) return $"{((int)rem.TotalHours)}h {rem.Minutes}m";
            return $"{rem.Minutes:D2}:{rem.Seconds:D2}";
        }
    }

    public SolidColorBrush StatusColorBrush
    {
        get
        {
            if (_isCompletedAlert) return StatusAlertBrush; // Red
            if (PrimaryController.Mode == TimerMode.PomodoroBreak) return StatusBreakBrush; // Green
            return StatusActiveBrush; // Orange
        }
    }

    public string PlayPauseIconData => PrimaryController.State == TimerState.Running
        ? "M 4,2 H 7 V 14 H 4 Z M 9,2 H 12 V 14 H 9 Z" // Pause bars
        : "M 4,2 L 14,8 L 4,14 Z"; // Play triangle

    public bool IsDecorativeAllowed
    {
        get => _isDecorativeAllowed;
        set => SetProperty(ref _isDecorativeAllowed, value);
    }

    public ObservableCollection<TimerDisplayItem> DisplayTimers { get; } = new();

    public ICommand TogglePlayPauseCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand AddOneMinuteCommand { get; }
    public ICommand AddFiveMinutesCommand { get; }
    public ICommand SwitchToStandardCommand { get; }
    public ICommand SwitchToPomodoroWorkCommand { get; }
    public ICommand SwitchToPomodoroBreakCommand { get; }
    public ICommand PresetOneMinuteCommand { get; }
    public ICommand PresetFiveMinutesCommand { get; }
    public ICommand PresetTenMinutesCommand { get; }
    public ICommand PresetFifteenMinutesCommand { get; }

    public TimerWidget(
        ITimerCollection timerCollection,
        AppSettings settings,
        TimingUiCoordinator timingCoordinator,
        ITimerPersistenceService? persistenceService = null)
        : base(settings?.DefaultTimerPriority ?? ActivityPriority.Timer)
    {
        _timerCollection = timerCollection ?? throw new ArgumentNullException(nameof(timerCollection));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _timingCoordinator = timingCoordinator ?? throw new ArgumentNullException(nameof(timingCoordinator));
        _persistenceService = persistenceService;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        TogglePlayPauseCommand = new RelayCommand(TogglePlayPause);
        ResetCommand = new RelayCommand(Reset);
        AddOneMinuteCommand = new RelayCommand(() => AddTime(TimeSpan.FromMinutes(1)));
        AddFiveMinutesCommand = new RelayCommand(() => AddTime(TimeSpan.FromMinutes(5)));
        SwitchToStandardCommand = new RelayCommand(() => SwitchMode(TimerMode.Standard));
        SwitchToPomodoroWorkCommand = new RelayCommand(() => SwitchMode(TimerMode.PomodoroWork));
        SwitchToPomodoroBreakCommand = new RelayCommand(() => SwitchMode(TimerMode.PomodoroBreak));

        PresetOneMinuteCommand = new RelayCommand(() => ApplyQuickPreset(1));
        PresetFiveMinutesCommand = new RelayCommand(() => ApplyQuickPreset(5));
        PresetTenMinutesCommand = new RelayCommand(() => ApplyQuickPreset(10));
        PresetFifteenMinutesCommand = new RelayCommand(() => ApplyQuickPreset(15));

        _timerCollection.Tick += OnCollectionTick;
        _timerCollection.AlertTriggered += OnCollectionAlertTriggered;
        _timerCollection.TimersChanged += OnCollectionTimersChanged;

        _alertTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
        _alertTimer.Tick += OnAlertTimerTick;

        _timingCoordinator.RegisterTimerWidget(() => IsActive && IsVisibleOnIsland, RefreshFromTick);

        WeakReferenceMessenger.Default.Register<MotionProfileChangedMessage>(this, (_, msg) =>
        {
            DispatchToUi(() => IsDecorativeAllowed = msg.Profile.AllowDecorative);
        });

        // Restore persisted timers if any were saved
        RestorePersistedTimers();
        RebuildDisplayTimers();
    }

    public override void Initialize()
    {
        base.Initialize();
        RebuildDisplayTimers();
        UpdatePresentation();
    }

    public void Start(TimeSpan? duration = null, TimerMode? mode = null)
    {
        if (!_settings.EnableTimerWidget)
        {
            return;
        }

        _isCompletedAlert = false;
        PrimaryController.Start(duration, mode);

        Priority = _settings.DefaultTimerPriority;
        IsTransient = false;
        TransientDuration = null;
        IsActive = true;

        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);

        UpdatePresentation();
        Log.Information("TimerWidget started primary: Duration {Total}, Target {Target}",
            PrimaryController.TotalDuration, PrimaryController.TargetEndTimeUtc);
    }

    public void Pause()
    {
        PrimaryController.Pause();
        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
        Log.Information("TimerWidget paused at {Remaining}", PrimaryController.RemainingTime);
    }

    public void Resume()
    {
        if (!_settings.EnableTimerWidget)
        {
            return;
        }

        PrimaryController.Resume();
        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
        Log.Information("TimerWidget resumed toward {Target}", PrimaryController.TargetEndTimeUtc);
    }

    public void TogglePlayPause()
    {
        if (PrimaryController.State == TimerState.Running)
        {
            Pause();
        }
        else if (PrimaryController.State == TimerState.Paused)
        {
            Resume();
        }
        else
        {
            Start();
        }
    }

    public void Reset()
    {
        _isCompletedAlert = false;
        _alertTimer.Stop();
        PrimaryController.Reset();

        if (!_timerCollection.AnyRunning)
        {
            IsActive = false;
            IsTransient = false;
            TransientDuration = null;
        }

        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
        Log.Information("TimerWidget primary reset.");
    }

    public void AddTime(TimeSpan additionalTime)
    {
        PrimaryController.AddTime(additionalTime);
        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
    }

    public void SwitchMode(TimerMode mode)
    {
        TimeSpan duration = mode switch
        {
            TimerMode.PomodoroWork => TimeSpan.FromMinutes(_settings.PomodoroWorkDurationMinutes),
            TimerMode.PomodoroBreak => TimeSpan.FromMinutes(_settings.PomodoroBreakDurationMinutes),
            _ => TimeSpan.FromMinutes(10)
        };

        PrimaryController.SetMode(mode, duration);
        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
    }

    public void ApplyQuickPreset(int minutes)
    {
        if (!_settings.EnableTimerWidget)
        {
            return;
        }

        var duration = TimeSpan.FromMinutes(minutes);

        if (_timerCollection.Timers.Count < _timerCollection.MaxTimers)
        {
            // Add a new preset timer and start it
            var newTimer = _timerCollection.AddTimer($"Temp {minutes}m", duration);
            newTimer.Start();
        }
        else
        {
            // Update and restart primary timer with preset duration
            PrimaryController.Start(duration, TimerMode.Standard);
        }

        Priority = _settings.DefaultTimerPriority;
        IsTransient = false;
        TransientDuration = null;
        IsActive = true;

        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        RebuildDisplayTimers();
        UpdatePresentation();

        Log.Information("[TimerWidget] Applied preset {Minutes}m.", minutes);
    }

    /// <summary>
    /// Applies live changes to EnableTimerWidget.
    /// When disabled, stops all running timers and deactivates the widget.
    /// </summary>
    public void ApplyEnabledState(bool enabled)
    {
        if (!enabled)
        {
            _isCompletedAlert = false;
            _alertTimer.Stop();

            foreach (var timer in _timerCollection.Timers)
            {
                if (timer.State is TimerState.Running or TimerState.Paused)
                {
                    timer.Reset();
                }
            }

            IsActive = false;
            IsTransient = false;
            TransientDuration = null;

            _timingCoordinator.EvaluateTimerState();
            _persistenceService?.Save(_timerCollection.Timers);
            RebuildDisplayTimers();
            UpdatePresentation();
        }
    }

    public void DeleteTimer(string id)
    {
        _timerCollection.RemoveTimer(id);
        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        RebuildDisplayTimers();
        UpdatePresentation();
    }

    public void RefreshFromTick()
    {
        UpdatePresentation();
    }

    public override void SetDisplayState(WidgetDisplayMode mode, bool isVisible)
    {
        bool wasVisible = IsVisibleOnIsland;
        base.SetDisplayState(mode, isVisible);

        if (_isDisposed) return;

        if (isVisible && !wasVisible && _timerCollection.AnyRunning)
        {
            _timerCollection.UpdateTick();
            UpdatePresentation();
        }

        _timingCoordinator.EvaluateTimerState();
    }

    private void DispatchToUi(Action action)
    {
        if (_isDisposed) return;

        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (!_isDisposed)
            {
                action();
            }
        });
    }

    private void OnCollectionTick(object? sender, TimerSnapshot snapshot)
    {
        DispatchToUi(UpdatePresentation);
    }

    private void OnCollectionAlertTriggered(object? sender, TimerAlert alert)
    {
        DispatchToUi(() => HandleCollectionAlertTriggered(alert));
    }

    private void HandleCollectionAlertTriggered(TimerAlert alert)
    {
        if (_isDisposed || !_settings.EnableTimerWidget)
        {
            return;
        }

        _isCompletedAlert = true;
        _currentAlertTitle = "¡Tiempo cumplido!";
        _currentAlertSubtitle = alert.Label;

        var alertDuration = TimeSpan.FromSeconds(_settings.TimerAlertTransientDurationSeconds > 0
            ? _settings.TimerAlertTransientDurationSeconds
            : 5.0);

        // Privacy: do not log user-defined timer Label
        Log.Information("TimerWidget transient alert triggered (Priority {Priority}, Duration {Duration}s).",
            _settings.DefaultTimerAlertPriority, alertDuration.TotalSeconds);

        Activate(transientDuration: alertDuration, priorityOverride: _settings.DefaultTimerAlertPriority);

        CurrentActivity = new IslandActivity(
            Id: Id,
            Title: _currentAlertTitle,
            Subtitle: _currentAlertSubtitle,
            Priority: Priority,
            IsTransient: true,
            Duration: alertDuration);

        UpdatePresentation();

        try
        {
            System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not play notification audio on timer completion.");
        }

        // Schedule 5s alert expiration to cycle through the queue
        _alertTimer.Stop();
        _alertTimer.Interval = alertDuration;
        _alertTimer.Start();
    }

    private void OnAlertTimerTick(object? sender, EventArgs e)
    {
        _alertTimer.Stop();

        // Check if there are more pending alerts in sequence
        var nextAlert = _timerCollection.DismissActiveAlertAndGetNext();
        if (nextAlert != null)
        {
            // Another alert was pending and was promoted
            return;
        }

        _isCompletedAlert = false;

        if (_timerCollection.AnyRunning)
        {
            Priority = _settings.DefaultTimerPriority;
            IsTransient = false;
            TransientDuration = null;
        }
        else
        {
            IsActive = false;
            IsTransient = false;
            TransientDuration = null;
        }

        _timingCoordinator.EvaluateTimerState();
        _persistenceService?.Save(_timerCollection.Timers);
        UpdatePresentation();
    }

    private void OnCollectionTimersChanged(object? sender, EventArgs e)
    {
        DispatchToUi(() =>
        {
            if (_isDisposed) return;
            RebuildDisplayTimers();
            _timingCoordinator.EvaluateTimerState();
            _persistenceService?.Save(_timerCollection.Timers);
            UpdatePresentation();
        });
    }

    private void RebuildDisplayTimers()
    {
        DisplayTimers.Clear();
        foreach (var timer in _timerCollection.Timers)
        {
            DisplayTimers.Add(new TimerDisplayItem(timer, () =>
            {
                if (!_settings.EnableTimerWidget)
                {
                    timer.Reset();
                }
                _timingCoordinator.EvaluateTimerState();
                _persistenceService?.Save(_timerCollection.Timers);
                UpdatePresentation();
            }, DeleteTimer));
        }
    }

    private void RestorePersistedTimers()
    {
        if (_persistenceService == null || !_settings.EnableTimerWidget) return;

        try
        {
            var result = _persistenceService.Restore();

            // Restore active/paused timers
            foreach (var rec in result.RestoredTimers)
            {
                var totalDuration = TimeSpan.FromSeconds(rec.TotalDurationSeconds);
                if (rec.Id == "primary")
                {
                    // Primary already exists
                    var primary = _timerCollection.PrimaryTimer;
                    primary.Label = rec.Label;
                    if (rec.State == TimerState.Running && rec.TargetEndTimeUtc.HasValue)
                    {
                        primary.RestoreRunning(totalDuration, rec.TargetEndTimeUtc.Value, rec.Mode);
                    }
                    else if (rec.State == TimerState.Paused)
                    {
                        primary.RestorePaused(totalDuration, TimeSpan.FromSeconds(rec.RemainingSeconds), rec.Mode);
                    }
                    else
                    {
                        primary.SetMode(rec.Mode, totalDuration);
                    }
                }
                else if (_timerCollection.Timers.Count < _timerCollection.MaxTimers)
                {
                    var timer = _timerCollection.AddTimer(rec.Label, totalDuration, rec.Mode);
                    if (rec.State == TimerState.Running && rec.TargetEndTimeUtc.HasValue)
                    {
                        timer.RestoreRunning(totalDuration, rec.TargetEndTimeUtc.Value, rec.Mode);
                    }
                    else if (rec.State == TimerState.Paused)
                    {
                        timer.RestorePaused(totalDuration, TimeSpan.FromSeconds(rec.RemainingSeconds), rec.Mode);
                    }
                }
            }

            // If any expired while closed, notify once without logging user-defined labels
            if (result.ExpiredWhileClosed.Count > 0)
            {
                Log.Information("[TimerWidget] {ExpiredCount} timer(s) expired while application was closed.", result.ExpiredWhileClosed.Count);
            }

            if (_timerCollection.AnyRunning)
            {
                IsActive = true;
                Priority = _settings.DefaultTimerPriority;
                _timingCoordinator.EvaluateTimerState();
            }

            // Re-persist active/paused timers after restoration (removes already-expired records cleanly)
            _persistenceService.Save(_timerCollection.Timers);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[TimerWidget] Could not restore persisted timers.");
        }
    }

    private void UpdatePresentation()
    {
        OnPropertyChanged(nameof(PrimaryController));
        OnPropertyChanged(nameof(CurrentTimerLabel));
        OnPropertyChanged(nameof(FormattedTime));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ModeDescription));
        OnPropertyChanged(nameof(ModeBadgeText));
        OnPropertyChanged(nameof(HasModeBadge));
        OnPropertyChanged(nameof(IsStandardMode));
        OnPropertyChanged(nameof(IsPomodoroWorkMode));
        OnPropertyChanged(nameof(IsPomodoroBreakMode));
        OnPropertyChanged(nameof(AlertBadgeVisibility));
        OnPropertyChanged(nameof(AlertTitle));
        OnPropertyChanged(nameof(AlertSubtitle));
        OnPropertyChanged(nameof(SatelliteTimeText));
        OnPropertyChanged(nameof(StatusColorBrush));
        OnPropertyChanged(nameof(PlayPauseIconData));

        // Refresh individual items
        foreach (var item in DisplayTimers)
        {
            item.Refresh();
        }

        if (IsActive && !_isCompletedAlert)
        {
            CurrentActivity = new IslandActivity(
                Id: Id,
                Title: "Temporizador",
                Subtitle: $"{CurrentTimerLabel}: {FormattedTime}",
                Priority: Priority,
                IsTransient: IsTransient,
                Duration: TransientDuration);
        }
    }

    public override UserControl CreateCompactView()
    {
        return new TimerCompactView { DataContext = this };
    }

    public override UserControl CreateExpandedView()
    {
        return new TimerExpandedView { DataContext = this };
    }

    public override UserControl CreateSplitView()
    {
        return new TimerSplitView { DataContext = this };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _isDisposed = true;
            _alertTimer.Stop();
            _alertTimer.Tick -= OnAlertTimerTick;

            _timerCollection.Tick -= OnCollectionTick;
            _timerCollection.AlertTriggered -= OnCollectionAlertTriggered;
            _timerCollection.TimersChanged -= OnCollectionTimersChanged;
            _timingCoordinator.UnregisterTimerWidget();
            WeakReferenceMessenger.Default.UnregisterAll(this);
        }

        base.Dispose(disposing);
    }
}

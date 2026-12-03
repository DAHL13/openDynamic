namespace OpenDynamic.Core.Timer;

/// <summary>
/// Domain implementation of <see cref="ITimerController"/> operating strictly via absolute target timestamps.
/// Adheres strictly to Golden Rule 1 (0% CPU, no busy loops) and Golden Rule 5 (isolated domain in Core,
/// zero UI dependencies, deterministic time via <see cref="TimeProvider"/>).
/// </summary>
public sealed class TimerController : ITimerController
{
    private readonly object _syncLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly string _id;
    private string _label;
    private TimeSpan _standardDuration;
    private TimeSpan _pomodoroWorkDuration;
    private TimeSpan _pomodoroBreakDuration;

    private TimerMode _mode = TimerMode.Standard;
    private TimerState _state = TimerState.Stopped;
    private TimeSpan _totalDuration;
    private TimeSpan _remainingTime;
    private DateTimeOffset? _targetEndTimeUtc;

    public string Id => _id;
    public string Label
    {
        get { lock (_syncLock) return _label; }
        set { lock (_syncLock) _label = value ?? string.Empty; }
    }

    public TimerMode Mode { get { lock (_syncLock) return _mode; } }
    public TimerState State { get { lock (_syncLock) return _state; } }
    public TimeSpan TotalDuration { get { lock (_syncLock) return _totalDuration; } }
    public TimeSpan RemainingTime
    {
        get
        {
            lock (_syncLock)
            {
                return GetRemainingTime_NoLock();
            }
        }
    }
    public DateTimeOffset? TargetEndTimeUtc { get { lock (_syncLock) return _targetEndTimeUtc; } }

    public TimerSnapshot CurrentSnapshot
    {
        get
        {
            lock (_syncLock)
            {
                return CreateSnapshot_NoLock();
            }
        }
    }

    public event EventHandler<TimerSnapshot>? Tick;
    public event EventHandler<TimerSnapshot>? Completed;

    public TimerController(
        TimeProvider? timeProvider = null,
        TimeSpan? defaultStandardDuration = null,
        TimeSpan? pomodoroWorkDuration = null,
        TimeSpan? pomodoroBreakDuration = null,
        string? id = null,
        string? label = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _id = id ?? Guid.NewGuid().ToString("N");
        _label = label ?? "Temporizador";
        _standardDuration = defaultStandardDuration ?? TimeSpan.FromMinutes(10);
        _pomodoroWorkDuration = pomodoroWorkDuration ?? TimeSpan.FromMinutes(25);
        _pomodoroBreakDuration = pomodoroBreakDuration ?? TimeSpan.FromMinutes(5);

        _totalDuration = _standardDuration;
        _remainingTime = _totalDuration;
    }

    /// <summary>
    /// Starts countdown toward target UTC timestamp based on specified or current duration.
    /// </summary>
    public void Start(TimeSpan? duration = null, TimerMode? mode = null)
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            if (mode.HasValue)
            {
                _mode = mode.Value;
            }

            if (duration.HasValue)
            {
                _totalDuration = duration.Value;
            }
            else if (_state == TimerState.Stopped || _state == TimerState.Completed)
            {
                _totalDuration = GetDurationForMode(_mode);
            }

            _remainingTime = _totalDuration;
            _targetEndTimeUtc = SafeAddDateTimeOffset(_timeProvider.GetUtcNow(), _totalDuration);
            _state = TimerState.Running;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Restores a running timer from persisted state while preserving its original TotalDuration.
    /// </summary>
    public void RestoreRunning(TimeSpan totalDuration, DateTimeOffset targetEndTimeUtc, TimerMode mode = TimerMode.Standard)
    {
        TimerSnapshot? snapshot = null;
        lock (_syncLock)
        {
            _mode = mode;
            var diff = targetEndTimeUtc - _timeProvider.GetUtcNow();
            if (diff <= TimeSpan.Zero)
            {
                _totalDuration = totalDuration > TimeSpan.Zero ? totalDuration : GetDurationForMode(mode);
                _remainingTime = TimeSpan.Zero;
                _targetEndTimeUtc = null;
                _state = TimerState.Completed;
                return;
            }

            _totalDuration = totalDuration >= diff ? totalDuration : diff;
            _remainingTime = diff;
            _targetEndTimeUtc = targetEndTimeUtc;
            _state = TimerState.Running;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Restores a paused timer from persisted state while preserving both TotalDuration and RemainingTime.
    /// </summary>
    public void RestorePaused(TimeSpan totalDuration, TimeSpan remainingTime, TimerMode mode = TimerMode.Standard)
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            _mode = mode;
            var safeRemaining = remainingTime > TimeSpan.Zero ? remainingTime : GetDurationForMode(mode);
            _totalDuration = totalDuration >= safeRemaining ? totalDuration : safeRemaining;
            _remainingTime = safeRemaining;
            _targetEndTimeUtc = null;
            _state = TimerState.Paused;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Suspends active countdown, preserving remaining time without drift.
    /// </summary>
    public void Pause()
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            if (_state != TimerState.Running) return;

            var now = _timeProvider.GetUtcNow();
            if (_targetEndTimeUtc.HasValue)
            {
                var diff = _targetEndTimeUtc.Value - now;
                _remainingTime = diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
            }

            _targetEndTimeUtc = null;
            _state = TimerState.Paused;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Resumes paused countdown by establishing a new target timestamp based on preserved remaining time.
    /// </summary>
    public void Resume()
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            if (_state != TimerState.Paused) return;

            if (_remainingTime <= TimeSpan.Zero)
            {
                _remainingTime = _totalDuration;
            }

            _targetEndTimeUtc = SafeAddDateTimeOffset(_timeProvider.GetUtcNow(), _remainingTime);
            _state = TimerState.Running;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Stops countdown and restores initial duration for current mode.
    /// </summary>
    public void Stop()
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            _state = TimerState.Stopped;
            _targetEndTimeUtc = null;
            _totalDuration = GetDurationForMode(_mode);
            _remainingTime = _totalDuration;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Resets the timer to beginning of active mode duration.
    /// </summary>
    public void Reset()
    {
        Stop();
    }

    /// <summary>
    /// Switches operational mode and resets duration.
    /// </summary>
    public void SetMode(TimerMode mode, TimeSpan? duration = null)
    {
        TimerSnapshot snapshot;
        lock (_syncLock)
        {
            _mode = mode;
            _totalDuration = duration ?? GetDurationForMode(mode);
            _remainingTime = _totalDuration;
            _targetEndTimeUtc = null;
            _state = TimerState.Stopped;

            snapshot = CreateSnapshot_NoLock();
        }

        Tick?.Invoke(this, snapshot);
    }

    /// <summary>
    /// Adds or subtracts duration from active session.
    /// </summary>
    public void AddTime(TimeSpan additionalTime)
    {
        TimerSnapshot snapshot;
        bool fireCompleted = false;

        lock (_syncLock)
        {
            if (_state == TimerState.Running && _targetEndTimeUtc.HasValue)
            {
                _targetEndTimeUtc = SafeAddDateTimeOffset(_targetEndTimeUtc.Value, additionalTime);
                if (additionalTime > TimeSpan.Zero)
                {
                    _totalDuration = SafeAddTimeSpan(_totalDuration, additionalTime);
                }

                var liveRem = GetRemainingTime_NoLock();
                if (_totalDuration < liveRem)
                {
                    _totalDuration = liveRem;
                }
                if (_totalDuration < TimeSpan.FromSeconds(1))
                {
                    _totalDuration = TimeSpan.FromSeconds(1);
                }

                (snapshot, fireCompleted) = UpdateTick_NoLock();
            }
            else if (_state == TimerState.Paused)
            {
                _remainingTime = SafeAddTimeSpan(_remainingTime, additionalTime);
                if (additionalTime > TimeSpan.Zero)
                {
                    _totalDuration = SafeAddTimeSpan(_totalDuration, additionalTime);
                }
                if (_remainingTime < TimeSpan.Zero)
                {
                    _remainingTime = TimeSpan.Zero;
                }
                if (_remainingTime > _totalDuration)
                {
                    _totalDuration = _remainingTime;
                }
                if (_totalDuration < TimeSpan.FromSeconds(1))
                {
                    _totalDuration = TimeSpan.FromSeconds(1);
                }

                snapshot = CreateSnapshot_NoLock();
            }
            else
            {
                _remainingTime = SafeAddTimeSpan(_remainingTime, additionalTime);
                if (_remainingTime < TimeSpan.Zero)
                {
                    _remainingTime = TimeSpan.Zero;
                }
                _totalDuration = _remainingTime;

                snapshot = CreateSnapshot_NoLock();
            }
        }

        if (fireCompleted)
        {
            Completed?.Invoke(this, snapshot);
        }
        else
        {
            Tick?.Invoke(this, snapshot);
        }
    }

    /// <summary>
    /// Computes delta between target timestamp and clock time.
    /// Fires Completed event once when target timestamp is surpassed.
    /// </summary>
    public TimerSnapshot UpdateTick()
    {
        TimerSnapshot snapshot;
        bool fireCompleted;

        lock (_syncLock)
        {
            (snapshot, fireCompleted) = UpdateTick_NoLock();
        }

        if (fireCompleted)
        {
            Completed?.Invoke(this, snapshot);
        }
        else
        {
            Tick?.Invoke(this, snapshot);
        }

        return snapshot;
    }

    private (TimerSnapshot Snapshot, bool CompletedNow) UpdateTick_NoLock()
    {
        if (_state == TimerState.Running && _targetEndTimeUtc.HasValue)
        {
            var now = _timeProvider.GetUtcNow();
            var diff = _targetEndTimeUtc.Value - now;

            if (diff <= TimeSpan.Zero)
            {
                _remainingTime = TimeSpan.Zero;
                _state = TimerState.Completed;
                _targetEndTimeUtc = null;

                return (CreateSnapshot_NoLock(), true);
            }

            _remainingTime = diff;
        }

        return (CreateSnapshot_NoLock(), false);
    }

    private TimeSpan GetRemainingTime_NoLock()
    {
        if (_state == TimerState.Running && _targetEndTimeUtc.HasValue)
        {
            var diff = _targetEndTimeUtc.Value - _timeProvider.GetUtcNow();
            return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
        }
        return _remainingTime;
    }

    private TimeSpan GetDurationForMode(TimerMode mode) => mode switch
    {
        TimerMode.PomodoroWork => _pomodoroWorkDuration,
        TimerMode.PomodoroBreak => _pomodoroBreakDuration,
        _ => _standardDuration
    };

    private TimerSnapshot CreateSnapshot_NoLock()
    {
        var effectiveRemaining = GetRemainingTime_NoLock();
        double progressRatio = 0.0;
        double remainingRatio = 1.0;

        if (_totalDuration > TimeSpan.Zero)
        {
            double totalSecs = _totalDuration.TotalSeconds;
            double remSecs = Math.Clamp(effectiveRemaining.TotalSeconds, 0.0, totalSecs);
            remainingRatio = remSecs / totalSecs;
            progressRatio = 1.0 - remainingRatio;
        }

        string formatted = FormatTime(effectiveRemaining);

        return new TimerSnapshot(
            effectiveRemaining,
            _totalDuration,
            _targetEndTimeUtc,
            _mode,
            _state,
            formatted,
            progressRatio,
            remainingRatio,
            _label,
            _id);
    }

    private static DateTimeOffset SafeAddDateTimeOffset(DateTimeOffset origin, TimeSpan delta)
    {
        if (delta > TimeSpan.Zero && origin > DateTimeOffset.MaxValue - delta)
        {
            return DateTimeOffset.MaxValue;
        }
        if (delta < TimeSpan.Zero && origin < DateTimeOffset.MinValue - delta)
        {
            return DateTimeOffset.MinValue;
        }
        return origin + delta;
    }

    private static TimeSpan SafeAddTimeSpan(TimeSpan origin, TimeSpan delta)
    {
        if (delta > TimeSpan.Zero && origin > TimeSpan.MaxValue - delta)
        {
            return TimeSpan.MaxValue;
        }
        if (delta < TimeSpan.Zero && origin < TimeSpan.MinValue - delta)
        {
            return TimeSpan.MinValue;
        }
        return origin + delta;
    }

    /// <summary>
    /// Formats a duration into standard countdown display (<c>mm:ss</c> or <c>hh:mm:ss</c>).
    /// Uses ceiling rounding on sub-seconds to ensure countdown transitions naturally.
    /// </summary>
    public static string FormatTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        double ceilSeconds = Math.Ceiling(time.TotalSeconds);
        long totalSeconds = ceilSeconds >= long.MaxValue ? long.MaxValue : (long)ceilSeconds;
        if (totalSeconds < 0) totalSeconds = 0;

        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;

        return hours > 0
            ? $"{hours:D2}:{minutes:D2}:{seconds:D2}"
            : $"{minutes:D2}:{seconds:D2}";
    }
}

namespace OpenDynamic.Core.Timer;

/// <summary>
/// Domain implementation of <see cref="ITimerCollection"/> managing up to 5 concurrent timestamp-based timers.
/// Governs primary timer selection (earliest completion), sequential alert queueing, and background expiration.
/// Adheres strictly to Golden Rule 1 (0% CPU, no busy loops) and Golden Rule 5 (isolated in Core, zero UI dependencies).
/// </summary>
public sealed class TimerCollection : ITimerCollection, IDisposable
{
    public const int DefaultMaxTimers = 5;
    private static readonly TimeSpan MaxTimerDueTime = TimeSpan.FromMilliseconds(uint.MaxValue - 2);

    private readonly TimeProvider _timeProvider;
    private readonly int _maxTimers;
    private readonly TimeSpan? _defaultStandardDuration;
    private readonly TimeSpan? _pomodoroWorkDuration;
    private readonly TimeSpan? _pomodoroBreakDuration;
    private readonly List<TimerController> _timers = new();
    private readonly Queue<TimerAlert> _alertQueue = new();
    private readonly object _lock = new();

    private ITimer? _backgroundTimer;
    private DateTimeOffset? _scheduledTargetUtc;
    private bool _isBatchUpdating;
    private TimerAlert? _activeAlert;
    private bool _disposed;

    public int MaxTimers => _maxTimers;

    public IReadOnlyList<TimerController> Timers
    {
        get
        {
            lock (_lock)
            {
                return _timers.ToList().AsReadOnly();
            }
        }
    }

    public TimerController PrimaryTimer
    {
        get
        {
            lock (_lock)
            {
                // Rule: The timer that finishes earliest among those currently running
                var running = _timers
                    .Where(t => t.State == TimerState.Running && t.TargetEndTimeUtc.HasValue)
                    .OrderBy(t => t.TargetEndTimeUtc!.Value)
                    .FirstOrDefault();

                if (running != null) return running;

                // Secondary fallback: Paused timers ordered by remaining duration
                var paused = _timers
                    .Where(t => t.State == TimerState.Paused)
                    .OrderBy(t => t.RemainingTime)
                    .FirstOrDefault();

                if (paused != null) return paused;

                // Final fallback: First timer in collection
                return _timers.Count > 0 ? _timers[0] : CreateDefaultTimer();
            }
        }
    }

    public bool AnyRunning
    {
        get
        {
            lock (_lock)
            {
                return _timers.Any(t => t.State == TimerState.Running);
            }
        }
    }

    public TimerAlert? ActiveAlert
    {
        get
        {
            lock (_lock)
            {
                return _activeAlert;
            }
        }
    }

    public IReadOnlyCollection<TimerAlert> PendingAlerts
    {
        get
        {
            lock (_lock)
            {
                return _alertQueue.ToList().AsReadOnly();
            }
        }
    }

    public event EventHandler<TimerAlert>? AlertTriggered;
    public event EventHandler<TimerSnapshot>? Tick;
    public event EventHandler? TimersChanged;

    public TimerCollection(
        TimeProvider? timeProvider = null,
        int maxTimers = DefaultMaxTimers,
        TimeSpan? defaultStandardDuration = null,
        TimeSpan? pomodoroWorkDuration = null,
        TimeSpan? pomodoroBreakDuration = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _maxTimers = maxTimers > 0 ? maxTimers : DefaultMaxTimers;
        _defaultStandardDuration = defaultStandardDuration;
        _pomodoroWorkDuration = pomodoroWorkDuration;
        _pomodoroBreakDuration = pomodoroBreakDuration;

        // Create default initial timer (guarantees backward compatibility with Phase 6)
        var defaultTimer = new TimerController(
            _timeProvider,
            _defaultStandardDuration,
            _pomodoroWorkDuration,
            _pomodoroBreakDuration,
            id: "primary",
            label: "Temporizador");

        HookTimer(defaultTimer);
        _timers.Add(defaultTimer);
    }

    public TimerController AddTimer(string label, TimeSpan duration, TimerMode mode = TimerMode.Standard)
    {
        TimerController timer;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!TryAddTimer_NoLock(label, duration, mode, out timer!))
            {
                throw new InvalidOperationException($"Cannot add more than {_maxTimers} timers.");
            }
        }

        TimersChanged?.Invoke(this, EventArgs.Empty);
        return timer;
    }

    public bool TryAddTimer(string label, TimeSpan duration, out TimerController? timer, TimerMode mode = TimerMode.Standard)
    {
        bool added;
        lock (_lock)
        {
            if (_disposed)
            {
                timer = null;
                return false;
            }

            added = TryAddTimer_NoLock(label, duration, mode, out timer);
        }

        if (added)
        {
            TimersChanged?.Invoke(this, EventArgs.Empty);
        }

        return added;
    }

    private bool TryAddTimer_NoLock(string label, TimeSpan duration, TimerMode mode, out TimerController? timer)
    {
        if (_timers.Count >= _maxTimers)
        {
            timer = null;
            return false;
        }

        timer = new TimerController(
            _timeProvider,
            defaultStandardDuration: duration,
            pomodoroWorkDuration: _pomodoroWorkDuration,
            pomodoroBreakDuration: _pomodoroBreakDuration,
            id: Guid.NewGuid().ToString("N"),
            label: string.IsNullOrWhiteSpace(label) ? $"Temporizador {_timers.Count + 1}" : label);

        timer.SetMode(mode, duration);
        HookTimer(timer);
        _timers.Add(timer);

        ScheduleNextCompletion_NoLock();
        return true;
    }

    public bool RemoveTimer(string id)
    {
        lock (_lock)
        {
            if (_disposed) return false;

            var timer = _timers.FirstOrDefault(t => t.Id == id);
            if (timer == null) return false;

            UnhookTimer(timer);
            timer.Stop();
            _timers.Remove(timer);

            // Ensure collection is never completely empty
            if (_timers.Count == 0)
            {
                var replacement = CreateDefaultTimer();
                HookTimer(replacement);
                _timers.Add(replacement);
            }

            ScheduleNextCompletion_NoLock();
        }

        TimersChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public TimerController? GetTimer(string id)
    {
        lock (_lock)
        {
            return _timers.FirstOrDefault(t => t.Id == id);
        }
    }

    public TimerAlert? DismissActiveAlertAndGetNext()
    {
        TimerAlert? nextAlert = null;
        lock (_lock)
        {
            if (_alertQueue.Count > 0)
            {
                _activeAlert = _alertQueue.Dequeue();
                nextAlert = _activeAlert;
            }
            else
            {
                _activeAlert = null;
            }
        }

        if (nextAlert != null)
        {
            AlertTriggered?.Invoke(this, nextAlert);
        }

        return nextAlert;
    }

    public TimerSnapshot UpdateTick()
    {
        List<TimerController> timersCopy;
        lock (_lock)
        {
            if (_disposed)
            {
                return CreateDisposedFallbackSnapshot();
            }

            _isBatchUpdating = true;
            timersCopy = _timers.ToList();
        }

        try
        {
            foreach (var timer in timersCopy)
            {
                if (timer.State == TimerState.Running)
                {
                    timer.UpdateTick();
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                _isBatchUpdating = false;
            }
        }

        TimerSnapshot snapshot;
        lock (_lock)
        {
            if (_disposed)
            {
                return CreateDisposedFallbackSnapshot();
            }

            ScheduleNextCompletion_NoLock();
            snapshot = PrimaryTimer.CurrentSnapshot;
        }

        Tick?.Invoke(this, snapshot);
        return snapshot;
    }

    private static TimerSnapshot CreateDisposedFallbackSnapshot() =>
        new(TimeSpan.Zero, TimeSpan.Zero, null, TimerMode.Standard, TimerState.Stopped, "00:00", 0.0, 1.0, "Temporizador", "primary");

    private void HookTimer(TimerController timer)
    {
        timer.Completed += OnTimerCompleted;
        timer.Tick += OnTimerIndividualTick;
    }

    private void UnhookTimer(TimerController timer)
    {
        timer.Completed -= OnTimerCompleted;
        timer.Tick -= OnTimerIndividualTick;
    }

    private void OnTimerCompleted(object? sender, TimerSnapshot snapshot)
    {
        if (sender is not TimerController controller) return;

        TimerAlert alert;
        bool shouldTriggerImmediately = false;
        bool isBatch;

        lock (_lock)
        {
            isBatch = _isBatchUpdating;
            alert = new TimerAlert(controller.Id, controller.Label, controller.Mode, _timeProvider.GetUtcNow());

            if (_activeAlert == null)
            {
                _activeAlert = alert;
                shouldTriggerImmediately = true;
            }
            else
            {
                _alertQueue.Enqueue(alert);
            }
        }

        if (shouldTriggerImmediately)
        {
            AlertTriggered?.Invoke(this, alert);
        }

        if (!isBatch)
        {
            ScheduleNextCompletion();
        }
    }

    private void OnTimerIndividualTick(object? sender, TimerSnapshot snapshot)
    {
        bool isBatch;
        lock (_lock)
        {
            if (_disposed) return;
            isBatch = _isBatchUpdating;
        }

        if (!isBatch)
        {
            TimerSnapshot primarySnapshot;
            lock (_lock)
            {
                if (_disposed) return;
                ScheduleNextCompletion_NoLock();
                primarySnapshot = PrimaryTimer.CurrentSnapshot;
            }

            Tick?.Invoke(this, primarySnapshot);
        }
    }

    private void ScheduleNextCompletion()
    {
        lock (_lock)
        {
            ScheduleNextCompletion_NoLock();
        }
    }

    private void ScheduleNextCompletion_NoLock()
    {
        if (_disposed) return;

        DateTimeOffset? earliestTarget = null;
        var now = _timeProvider.GetUtcNow();

        foreach (var timer in _timers)
        {
            if (timer.State == TimerState.Running && timer.TargetEndTimeUtc.HasValue)
            {
                var target = timer.TargetEndTimeUtc.Value;
                if (!earliestTarget.HasValue || target < earliestTarget.Value)
                {
                    earliestTarget = target;
                }
            }
        }

        if (earliestTarget == _scheduledTargetUtc &&
            (!earliestTarget.HasValue ||
             (_backgroundTimer != null &&
              earliestTarget.Value > now &&
              (earliestTarget.Value - now) <= MaxTimerDueTime)))
        {
            return;
        }

        _scheduledTargetUtc = earliestTarget;
        _backgroundTimer?.Dispose();
        _backgroundTimer = null;

        if (earliestTarget.HasValue)
        {
            var dueTime = earliestTarget.Value - now;
            if (dueTime < TimeSpan.Zero)
            {
                dueTime = TimeSpan.Zero;
            }
            else if (dueTime > MaxTimerDueTime)
            {
                // Clamp dueTime to .NET/Win32 ITimer maximum supported timeout (~49.7 days)
                dueTime = MaxTimerDueTime;
            }

            _backgroundTimer = _timeProvider.CreateTimer(
                _ => UpdateTick(),
                null,
                dueTime,
                Timeout.InfiniteTimeSpan);
        }
    }

    private TimerController CreateDefaultTimer()
    {
        return new TimerController(
            _timeProvider,
            _defaultStandardDuration,
            _pomodoroWorkDuration,
            _pomodoroBreakDuration,
            id: "primary",
            label: "Temporizador");
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;

            _backgroundTimer?.Dispose();
            _backgroundTimer = null;
            _scheduledTargetUtc = null;

            foreach (var timer in _timers)
            {
                UnhookTimer(timer);
            }
            _timers.Clear();
            _alertQueue.Clear();
        }
    }
}

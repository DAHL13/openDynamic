using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using OpenDynamic.App.Widgets.Messages;
using OpenDynamic.Core.Widgets;

namespace OpenDynamic.App.Widgets;

/// <summary>
/// Abstract base class implementing <see cref="IIslandWidget"/> with CommunityToolkit.Mvvm support,
/// automatic weak messaging dispatch, and standard lifecycle hooks.
/// </summary>
public abstract class IslandWidgetBase : ObservableObject, IIslandWidget
{
    private int _priority;
    private bool _isActive;
    private bool _isTransient;
    private DateTimeOffset? _lastActivatedUtc;
    private TimeSpan? _transientDuration;
    private IslandActivity? _currentActivity;
    private WidgetDisplayMode _displayMode = WidgetDisplayMode.Compact;
    private bool _isVisibleOnIsland;
    private DispatcherTimer? _transientTimer;
    private bool _isDisposed;

    public abstract string Id { get; }

    public int Priority
    {
        get => _priority;
        set
        {
            if (SetProperty(ref _priority, value))
            {
                NotifyChanged();
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        protected set
        {
            if (SetProperty(ref _isActive, value))
            {
                if (value)
                {
                    LastActivatedUtc = DateTimeOffset.UtcNow;
                }
                NotifyChanged();
            }
        }
    }

    public bool IsTransient
    {
        get => _isTransient;
        protected set
        {
            if (SetProperty(ref _isTransient, value))
            {
                NotifyChanged();
            }
        }
    }

    public virtual ActivityActivationMode ActivationMode { get; protected set; } = ActivityActivationMode.Event;

    public DateTimeOffset? LastActivatedUtc
    {
        get => _lastActivatedUtc;
        protected set => SetProperty(ref _lastActivatedUtc, value);
    }

    public TimeSpan? TransientDuration
    {
        get => _transientDuration;
        protected set => SetProperty(ref _transientDuration, value);
    }

    public IslandActivity? CurrentActivity
    {
        get => _currentActivity;
        protected set
        {
            if (SetProperty(ref _currentActivity, value))
            {
                NotifyChanged();
            }
        }
    }

    public WidgetDisplayMode DisplayMode
    {
        get => _displayMode;
        internal set => SetProperty(ref _displayMode, value);
    }

    public bool IsVisibleOnIsland
    {
        get => _isVisibleOnIsland;
        protected set => SetProperty(ref _isVisibleOnIsland, value);
    }

    /// <summary>
    /// Updates the display state and visibility. Subclasses can override to manage resource timers.
    /// </summary>
    public virtual void SetDisplayState(WidgetDisplayMode mode, bool isVisible)
    {
        DisplayMode = mode;
        IsVisibleOnIsland = isVisible;
    }

    public event EventHandler? Changed;

    protected IslandWidgetBase(int initialPriority = ActivityPriority.Normal)
    {
        _priority = initialPriority;
    }

    /// <summary>
    /// Activates the widget with optional transient duration and priority override.
    /// </summary>
    public virtual void Activate(TimeSpan? transientDuration = null, int? priorityOverride = null)
    {
        if (priorityOverride.HasValue)
        {
            _priority = priorityOverride.Value;
        }

        _isTransient = transientDuration.HasValue;
        _transientDuration = transientDuration;
        _lastActivatedUtc = DateTimeOffset.UtcNow;
        _isActive = true;

        OnPropertyChanged(nameof(Priority));
        OnPropertyChanged(nameof(IsTransient));
        OnPropertyChanged(nameof(TransientDuration));
        OnPropertyChanged(nameof(LastActivatedUtc));
        OnPropertyChanged(nameof(IsActive));

        NotifyChanged();
    }

    /// <summary>
    /// Deactivates the widget.
    /// </summary>
    public virtual void Deactivate()
    {
        if (!_isActive) return;

        _isActive = false;
        _isTransient = false;
        _transientDuration = null;

        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsTransient));
        OnPropertyChanged(nameof(TransientDuration));

        NotifyChanged();
    }

    /// <summary>
    /// Fires the <see cref="Changed"/> event and publishes <see cref="ActivityChangedMessage"/> via <see cref="WeakReferenceMessenger"/>.
    /// </summary>
    protected void NotifyChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        WeakReferenceMessenger.Default.Send(new ActivityChangedMessage(this));
    }

    public abstract UserControl? CreateCompactView();

    public abstract UserControl? CreateExpandedView();

    public virtual UserControl? CreateSplitView() => CreateCompactView();

    public virtual void Initialize()
    {
    }

    private bool _wasExpandedTransient;

    protected bool IsExpandedTransientPaused =>
        DisplayMode == WidgetDisplayMode.Expanded || _wasExpandedTransient;

    internal bool HasPausedTransientExpansion => _wasExpandedTransient;

    public virtual void OnExpand()
    {
    }

    public virtual void OnCollapse()
    {
    }

    /// <summary>
    /// Pauses transient expiration while the user keeps a transient widget expanded.
    /// </summary>
    protected void PauseTransientTimerOnExpand()
    {
        StopTransientTimer();
        _wasExpandedTransient = true;
        IsTransient = false;
        TransientDuration = null;
    }

    /// <summary>
    /// Deactivates a transient widget when collapsing after user expansion.
    /// </summary>
    protected bool TryCompleteTransientExpansion()
    {
        if (!_wasExpandedTransient)
        {
            return false;
        }

        _wasExpandedTransient = false;
        Deactivate();
        return true;
    }

    /// <summary>
    /// Activates a transient widget with its auto-close timer, or preserves the expanded state without auto-closing.
    /// </summary>
    protected void ActivateTransientOrKeepExpanded(TimeSpan duration, int? priorityOverride, Action onExpired)
    {
        if (IsExpandedTransientPaused)
        {
            Activate(transientDuration: null, priorityOverride: priorityOverride);
            return;
        }

        Activate(transientDuration: duration, priorityOverride: priorityOverride);
        ResetTransientTimer(duration, () =>
        {
            if (IsExpandedTransientPaused || !IsTransient)
            {
                return;
            }

            onExpired();
        });
    }

    /// <summary>
    /// Starts or resets this widget's transient expiration timer safely without race conditions.
    /// </summary>
    protected void ResetTransientTimer(TimeSpan duration, Action onExpired)
    {
        StartSafeOneShotTimer(() => _transientTimer, timer => _transientTimer = timer, duration, onExpired);
    }

    /// <summary>
    /// Stops any active transient expiration timer on this widget.
    /// </summary>
    protected void StopTransientTimer()
    {
        StopSafeTimer(() => _transientTimer, timer => _transientTimer = timer);
    }

    /// <summary>
    /// Starts or replaces a one-shot <see cref="DispatcherTimer"/> whose callback checks identity before firing.
    /// </summary>
    protected static void StartSafeOneShotTimer(
        Func<DispatcherTimer?> getter,
        Action<DispatcherTimer?> setter,
        TimeSpan duration,
        Action onTick)
    {
        getter()?.Stop();

        TimeSpan safeDuration = duration > TimeSpan.Zero
            ? duration
            : TimeSpan.FromMilliseconds(1);

        var timer = new DispatcherTimer
        {
            Interval = safeDuration
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!ReferenceEquals(getter(), timer))
            {
                return;
            }

            setter(null);
            onTick();
        };
        setter(timer);
        timer.Start();
    }

    /// <summary>
    /// Safely stops and clears a timer field managed by <see cref="StartSafeOneShotTimer"/>.
    /// </summary>
    protected static void StopSafeTimer(Func<DispatcherTimer?> getter, Action<DispatcherTimer?> setter)
    {
        var current = getter();
        setter(null);
        current?.Stop();
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            if (disposing)
            {
                StopTransientTimer();
            }
            Changed = null;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}

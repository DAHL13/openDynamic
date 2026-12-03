namespace OpenDynamic.Core.Privacy;

/// <summary>
/// Pure domain aggregator that evaluates sensor access entries based on FILETIME timestamps,
/// applies exclusion filters, and emits deterministic state and alert events.
/// Pure C# (Regla de Oro 5) with zero dependencies on Windows, Win32, or UI.
/// </summary>
public class PrivacyAccessAggregator : IPrivacyAccessAggregator
{
    private readonly object _syncLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly HashSet<string> _ignoredApps = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _activeMicApps = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeCamApps = new(StringComparer.OrdinalIgnoreCase);
    private List<PrivacyAccessEntry> _lastRawEntries = new();

    private PrivacyAccessState _currentState = PrivacyAccessState.Empty;

    public PrivacyAccessState CurrentState
    {
        get
        {
            lock (_syncLock)
            {
                return _currentState;
            }
        }
    }

    public IReadOnlyCollection<string> IgnoredApps
    {
        get
        {
            lock (_syncLock)
            {
                return _ignoredApps.ToArray();
            }
        }
    }

    public event EventHandler<PrivacyAccessState>? StateChanged;
    public event EventHandler<PrivacyAccessChange>? AccessAlertTriggered;

    public PrivacyAccessAggregator(
        IEnumerable<string>? ignoredApps = null,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (ignoredApps != null)
        {
            foreach (var app in ignoredApps)
            {
                if (!string.IsNullOrWhiteSpace(app))
                {
                    _ignoredApps.Add(app.Trim());
                }
            }
        }
    }

    public void UpdateIgnoredApps(IEnumerable<string> ignoredApps)
    {
        ArgumentNullException.ThrowIfNull(ignoredApps);

        PrivacyAccessState? updatedState = null;

        lock (_syncLock)
        {
            _ignoredApps.Clear();
            foreach (var app in ignoredApps)
            {
                if (!string.IsNullOrWhiteSpace(app))
                {
                    _ignoredApps.Add(app.Trim());
                }
            }

            if (_lastRawEntries.Count > 0)
            {
                var evaluated = EvaluateEntries_NoLock(
                    _lastRawEntries,
                    suppressAlerts: true,
                    alertList: null,
                    out bool hasStateChange);

                if (hasStateChange)
                {
                    updatedState = evaluated;
                }
            }
        }

        if (updatedState != null)
        {
            StateChanged?.Invoke(this, updatedState);
        }
    }

    public PrivacyAccessState ProcessEntries(IEnumerable<PrivacyAccessEntry> rawEntries, bool suppressAlerts = false)
    {
        ArgumentNullException.ThrowIfNull(rawEntries);

        var materializedEntries = rawEntries.ToList();
        var alertList = new List<PrivacyAccessChange>();

        PrivacyAccessState newState;
        bool hasStateChange;

        lock (_syncLock)
        {
            _lastRawEntries = materializedEntries;
            newState = EvaluateEntries_NoLock(materializedEntries, suppressAlerts, alertList, out hasStateChange);
        }

        // Fire alert events outside lock to prevent deadlock
        foreach (var alert in alertList)
        {
            AccessAlertTriggered?.Invoke(this, alert);
        }

        if (hasStateChange)
        {
            StateChanged?.Invoke(this, newState);
        }

        return newState;
    }

    private PrivacyAccessState EvaluateEntries_NoLock(
        IReadOnlyList<PrivacyAccessEntry> materializedEntries,
        bool suppressAlerts,
        List<PrivacyAccessChange>? alertList,
        out bool hasStateChange)
    {
        var newMicApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newCamApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = _timeProvider.GetUtcNow();
        hasStateChange = false;

        foreach (var entry in materializedEntries)
        {
            if (entry == null || !entry.IsInUse)
            {
                continue;
            }

            string appId = (entry.AppId ?? string.Empty).Trim();
            string name = !string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.DisplayName.Trim() : appId;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (IsAppIgnored(name, appId))
            {
                continue;
            }

            if (entry.Resource == PrivacyResourceType.Microphone)
            {
                newMicApps.Add(name);
            }
            else if (entry.Resource == PrivacyResourceType.Camera)
            {
                newCamApps.Add(name);
            }
        }

        if (!suppressAlerts && alertList != null)
        {
            // Detect Microphone transitions
            // Started
            foreach (var app in newMicApps)
            {
                if (!_activeMicApps.Contains(app))
                {
                    alertList.Add(new PrivacyAccessChange
                    {
                        Resource = PrivacyResourceType.Microphone,
                        EventKind = PrivacyAccessEventKind.Started,
                        AppName = app,
                        TimestampUtc = now
                    });
                }
            }
            // Stopped
            foreach (var app in _activeMicApps)
            {
                if (!newMicApps.Contains(app))
                {
                    alertList.Add(new PrivacyAccessChange
                    {
                        Resource = PrivacyResourceType.Microphone,
                        EventKind = PrivacyAccessEventKind.Stopped,
                        AppName = app,
                        TimestampUtc = now
                    });
                }
            }

            // Detect Camera transitions
            // Started
            foreach (var app in newCamApps)
            {
                if (!_activeCamApps.Contains(app))
                {
                    alertList.Add(new PrivacyAccessChange
                    {
                        Resource = PrivacyResourceType.Camera,
                        EventKind = PrivacyAccessEventKind.Started,
                        AppName = app,
                        TimestampUtc = now
                    });
                }
            }
            // Stopped
            foreach (var app in _activeCamApps)
            {
                if (!newCamApps.Contains(app))
                {
                    alertList.Add(new PrivacyAccessChange
                    {
                        Resource = PrivacyResourceType.Camera,
                        EventKind = PrivacyAccessEventKind.Stopped,
                        AppName = app,
                        TimestampUtc = now
                    });
                }
            }
        }

        // Check if aggregate state changed
        bool micActive = newMicApps.Count > 0;
        bool camActive = newCamApps.Count > 0;

        if (_currentState.IsMicrophoneActive != micActive ||
            _currentState.IsCameraActive != camActive ||
            !_activeMicApps.SetEquals(newMicApps) ||
            !_activeCamApps.SetEquals(newCamApps))
        {
            hasStateChange = true;
        }

        _activeMicApps.Clear();
        _activeMicApps.UnionWith(newMicApps);

        _activeCamApps.Clear();
        _activeCamApps.UnionWith(newCamApps);

        var newState = new PrivacyAccessState(
            isMicrophoneActive: micActive,
            isCameraActive: camActive,
            activeMicrophoneApps: _activeMicApps.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToArray(),
            activeCameraApps: _activeCamApps.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToArray());

        _currentState = newState;
        return newState;
    }

    public void Reset()
    {
        PrivacyAccessState emptyState;
        lock (_syncLock)
        {
            _activeMicApps.Clear();
            _activeCamApps.Clear();
            _lastRawEntries.Clear();
            _currentState = PrivacyAccessState.Empty;
            emptyState = _currentState;
        }

        StateChanged?.Invoke(this, emptyState);
    }

    private bool IsAppIgnored(string? name, string? appId)
    {
        string safeName = name ?? string.Empty;
        string safeAppId = appId ?? string.Empty;

        // Exclude openDynamic itself
        if (safeName.Contains("openDynamic", StringComparison.OrdinalIgnoreCase) ||
            safeAppId.Contains("openDynamic", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if ((!string.IsNullOrEmpty(safeName) && _ignoredApps.Contains(safeName)) ||
            (!string.IsNullOrEmpty(safeAppId) && _ignoredApps.Contains(safeAppId)))
        {
            return true;
        }

        // Check without .exe extension if applicable
        if (safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            string baseName = safeName[..^4];
            if (_ignoredApps.Contains(baseName))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Alias for <see cref="PrivacyAccessAggregator"/> conforming to architecture terminology.
/// </summary>
public sealed class PrivacyIndicatorAggregator : PrivacyAccessAggregator
{
    public PrivacyIndicatorAggregator(
        IEnumerable<string>? ignoredApps = null,
        TimeProvider? timeProvider = null)
        : base(ignoredApps, timeProvider)
    {
    }
}

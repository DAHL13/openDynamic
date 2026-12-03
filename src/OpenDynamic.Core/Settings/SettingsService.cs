using System.Text.Json;
using OpenDynamic.Core.Clock;

namespace OpenDynamic.Core.Settings;

/// <summary>
/// Service responsible for persisting and loading <see cref="AppSettings"/> with schema versioning,
/// fault tolerance against corrupt files (automatic .bak generation and default regeneration),
/// and debounced writing (500 ms) to avoid SSD wear.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private readonly object _syncLock = new();
    private readonly Action<string, Exception?>? _warningLogger;
    private readonly int _debounceMilliseconds;
    private readonly TimeProvider _timeProvider;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly bool _isCustomFilePath;

    private ITimer? _debounceTimer;
    private bool _isSavePending;
    private bool _isDisposed;

    /// <summary>
    /// Gets the current loaded application settings.
    /// </summary>
    public AppSettings CurrentSettings { get; private set; }

    /// <summary>
    /// Gets the target settings file path.
    /// </summary>
    public string SettingsFilePath { get; }

    /// <summary>
    /// Gets the backup file path used when corruption is detected.
    /// </summary>
    public string BackupFilePath { get; }

    private string GoodBackupFilePath => SettingsFilePath + ".good.bak";

    /// <summary>
    /// Event fired whenever settings are reloaded, migrated, or updated.
    /// </summary>
    public event EventHandler<AppSettings>? SettingsChanged;

    /// <summary>
    /// Initializes a new instance of <see cref="SettingsService"/>.
    /// </summary>
    /// <param name="customFilePath">Optional custom file path for testing or override.</param>
    /// <param name="warningLogger">Optional logging callback for warnings and corruption notices.</param>
    /// <param name="debounceMilliseconds">Debounce interval in milliseconds. Defaults to 500 ms.</param>
    /// <param name="timeProvider">Optional time provider for deterministic timer testing.</param>
    public SettingsService(
        string? customFilePath = null,
        Action<string, Exception?>? warningLogger = null,
        int debounceMilliseconds = 500,
        TimeProvider? timeProvider = null)
    {
        _warningLogger = warningLogger;
        _debounceMilliseconds = Math.Max(10, debounceMilliseconds);
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            _isCustomFilePath = true;
            SettingsFilePath = customFilePath;
        }
        else
        {
            _isCustomFilePath = false;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string folder = Path.Combine(appData, "openDynamic");
            SettingsFilePath = Path.Combine(folder, "settings.json");
        }

        BackupFilePath = SettingsFilePath + ".bak";
        CurrentSettings = new AppSettings();

        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
    }

    /// <inheritdoc />
    public void Load()
    {
        AppSettings? notifySettings = null;

        lock (_syncLock)
        {
            EnsureDirectoryExists();
            CleanupLegacyApprovalRules();

            if (!File.Exists(SettingsFilePath))
            {
                // First run: save defaults immediately
                CurrentSettings = new AppSettings();
                WriteSettingsToDisk(CurrentSettings);
                notifySettings = CurrentSettings;
            }
            else
            {
                try
                {
                    string json = File.ReadAllText(SettingsFilePath);
                    var (hasExplicitSchemaVersion, presentProps) = ParseJsonMetadata(json);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions);

                    if (loaded == null)
                    {
                        throw new JsonException("Deserialized AppSettings instance was null.");
                    }

                    if (!hasExplicitSchemaVersion)
                    {
                        loaded.SchemaVersion = 0;
                    }

                    // Check schema version migration
                    if (loaded.SchemaVersion < AppSettings.CurrentSchemaVersion)
                    {
                        _warningLogger?.Invoke(
                            $"Migrating settings schema from v{loaded.SchemaVersion} to v{AppSettings.CurrentSchemaVersion}.",
                            null);

                        if (loaded.SchemaVersion < 2)
                        {
                            // Migration v1 -> v2: Transition from floating pill (8 DIP offset, 18 corner radius)
                            // to top rectangular notch flush against the bezel (0 DIP offset, 14 corner radius).
                            loaded.OffsetY = 0.0;
                            loaded.CapsuleCornerRadius = 14.0;
                            if (Math.Abs(loaded.CapsuleWidth - 160.0) < 0.001)
                            {
                                loaded.CapsuleWidth = 200.0;
                            }
                        }

                        if (loaded.SchemaVersion < 3)
                        {
                            // Migration v2 -> v3: Introduce MotionMode setting with Auto as default.
                            if (!Enum.IsDefined(typeof(Animation.MotionMode), loaded.MotionMode))
                            {
                                loaded.MotionMode = Animation.MotionMode.Auto;
                            }
                        }

                        if (loaded.SchemaVersion < 4)
                        {
                            // Migration v3 -> v4: Introduce Network & Device alert settings and ignore list.
                            if (!presentProps.Contains(nameof(AppSettings.EnableNetworkAlerts))) loaded.EnableNetworkAlerts = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultNetworkPriority))) loaded.DefaultNetworkPriority = 65;
                            if (!presentProps.Contains(nameof(AppSettings.NetworkTransientDurationSeconds))) loaded.NetworkTransientDurationSeconds = 3.0;
                            if (!presentProps.Contains(nameof(AppSettings.EnableDeviceAlerts))) loaded.EnableDeviceAlerts = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultDevicePriority))) loaded.DefaultDevicePriority = 60;
                            if (!presentProps.Contains(nameof(AppSettings.DeviceTransientDurationSeconds))) loaded.DeviceTransientDurationSeconds = 3.0;
                            loaded.IgnoredDeviceNames ??= new List<string>();
                        }

                        if (loaded.SchemaVersion < 5)
                        {
                            // Migration v4 -> v5: Introduce Stopwatch widget settings, priority (45), and configurable timer presets.
                            if (!presentProps.Contains(nameof(AppSettings.EnableStopwatchWidget))) loaded.EnableStopwatchWidget = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultStopwatchPriority))) loaded.DefaultStopwatchPriority = 45;
                            if (loaded.TimerPresetsMinutes == null || loaded.TimerPresetsMinutes.Count == 0)
                            {
                                loaded.TimerPresetsMinutes = new List<int> { 1, 5, 10, 15 };
                            }
                        }

                        if (loaded.SchemaVersion < 6)
                        {
                            // Migration v5 -> v6: Introduce Dynamic Album Art Color and Horizontal Media Gestures.
                            if (!presentProps.Contains(nameof(AppSettings.EnableDynamicMediaColor))) loaded.EnableDynamicMediaColor = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnableMediaGestures))) loaded.EnableMediaGestures = true;
                            if (!presentProps.Contains(nameof(AppSettings.MediaGestureSensitivity))) loaded.MediaGestureSensitivity = 120.0;
                        }

                        if (loaded.SchemaVersion < 7)
                        {
                            // Migration v6 -> v7: Introduce In-Memory Clipboard History (Strictly Opt-In, false by default).
                            if (!presentProps.Contains(nameof(AppSettings.EnableClipboardWidget))) loaded.EnableClipboardWidget = false;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultClipboardPriority))) loaded.DefaultClipboardPriority = 55;
                            if (!presentProps.Contains(nameof(AppSettings.ClipboardTransientDurationSeconds))) loaded.ClipboardTransientDurationSeconds = 2.0;
                            if (!presentProps.Contains(nameof(AppSettings.ShowClipboardPreview))) loaded.ShowClipboardPreview = true;
                            if (!presentProps.Contains(nameof(AppSettings.ClipboardHistoryCapacity))) loaded.ClipboardHistoryCapacity = 5;
                            if (!presentProps.Contains(nameof(AppSettings.ClipboardExpirationMinutes))) loaded.ClipboardExpirationMinutes = 10;
                        }

                        if (loaded.SchemaVersion < 8)
                        {
                            // Migration v7 -> v8: Introduce Microphone & Camera indicators, privacy transient alerts, priority (85), and ignored privacy apps.
                            if (!presentProps.Contains(nameof(AppSettings.EnableMicrophoneIndicator))) loaded.EnableMicrophoneIndicator = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnableCameraIndicator))) loaded.EnableCameraIndicator = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnablePrivacyAlerts))) loaded.EnablePrivacyAlerts = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultPrivacyPriority))) loaded.DefaultPrivacyPriority = 85;
                            if (!presentProps.Contains(nameof(AppSettings.PrivacyTransientDurationSeconds))) loaded.PrivacyTransientDurationSeconds = 3.0;
                            loaded.IgnoredPrivacyApps ??= new List<string>();
                        }

                        if (loaded.SchemaVersion < 9)
                        {
                            // Migration v8 -> v9: Introduce Audio Visualizer mode (Disabled, Simulated, Real).
                            // Defaults to Real.
                            if (!Enum.IsDefined(typeof(Audio.Spectrum.AudioVisualizerMode), loaded.VisualizerMode))
                            {
                                loaded.VisualizerMode = Audio.Spectrum.AudioVisualizerMode.Real;
                            }
                        }

                        if (loaded.SchemaVersion < 11)
                        {
                            // Migration v10 -> v11: Legacy approval integration settings are cleanly omitted.
                            // System.Text.Json automatically drops unknown properties during deserialization.
                        }

                        if (loaded.SchemaVersion < 12)
                        {
                            // Migration v11 -> v12: Introduce Ambient Clock settings with defaults.
                            if (!presentProps.Contains(nameof(AppSettings.EnableAmbientClock))) loaded.EnableAmbientClock = true;
                            if (!presentProps.Contains(nameof(AppSettings.ClockTimeFormat))) loaded.ClockTimeFormat = ClockTimeFormat.Auto;
                            if (!presentProps.Contains(nameof(AppSettings.ClockShowSeconds))) loaded.ClockShowSeconds = false;
                            if (!presentProps.Contains(nameof(AppSettings.ClockShowDate))) loaded.ClockShowDate = true;
                            if (!presentProps.Contains(nameof(AppSettings.ClockShowWeekNumber))) loaded.ClockShowWeekNumber = false;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultAmbientClockPriority))) loaded.DefaultAmbientClockPriority = 5;
                        }

                        if (loaded.SchemaVersion < 13)
                        {
                            // Migration v12 -> v13: Introduce Energy Saver & Resource Profile settings.
                            if (!presentProps.Contains(nameof(AppSettings.EnableEnergySaverAlerts))) loaded.EnableEnergySaverAlerts = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultEnergySaverPriority))) loaded.DefaultEnergySaverPriority = 88;
                            if (!presentProps.Contains(nameof(AppSettings.EnergySaverTransientDurationSeconds))) loaded.EnergySaverTransientDurationSeconds = 3.0;
                            if (!presentProps.Contains(nameof(AppSettings.EnableEnergySaverEfficientMode))) loaded.EnableEnergySaverEfficientMode = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnergySaverReduceAnimations))) loaded.EnergySaverReduceAnimations = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnergySaverCapAudioVisualizer))) loaded.EnergySaverCapAudioVisualizer = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnergySaverThrottleHardwareSampling))) loaded.EnergySaverThrottleHardwareSampling = true;
                            if (!presentProps.Contains(nameof(AppSettings.EnergySaverHardwareSamplingIntervalSeconds))) loaded.EnergySaverHardwareSamplingIntervalSeconds = 5.0;
                        }

                        if (loaded.SchemaVersion < 14)
                        {
                            // Migration v13 -> v14: Introduce Screenshot Preview widget settings.
                            if (!presentProps.Contains(nameof(AppSettings.EnableScreenshotWidget))) loaded.EnableScreenshotWidget = true;
                            if (!presentProps.Contains(nameof(AppSettings.ShowScreenshotThumbnail))) loaded.ShowScreenshotThumbnail = true;
                            if (!presentProps.Contains(nameof(AppSettings.DefaultScreenshotPriority))) loaded.DefaultScreenshotPriority = 75;
                            if (!presentProps.Contains(nameof(AppSettings.ScreenshotTransientDurationSeconds))) loaded.ScreenshotTransientDurationSeconds = 6.0;
                            if (!presentProps.Contains(nameof(AppSettings.ScreenshotHistoryCapacity))) loaded.ScreenshotHistoryCapacity = 5;
                            if (!presentProps.Contains(nameof(AppSettings.ScreenshotHistoryRetentionMinutes))) loaded.ScreenshotHistoryRetentionMinutes = 30;
                            if (!presentProps.Contains(nameof(AppSettings.EnableScreenshotTrashAction))) loaded.EnableScreenshotTrashAction = true;
                            loaded.AdditionalScreenshotFolder ??= string.Empty;
                        }

                        loaded.SchemaVersion = AppSettings.CurrentSchemaVersion;
                        loaded.SanitizeAndClamp();
                        CurrentSettings = loaded;
                        WriteSettingsToDisk(CurrentSettings);
                    }
                    else
                    {
                        loaded.SchemaVersion = AppSettings.CurrentSchemaVersion;
                        loaded.SanitizeAndClamp();
                        CurrentSettings = loaded;
                        TryWriteGoodBackup(json);
                    }

                    notifySettings = CurrentSettings;
                }
                catch (Exception ex) when (ex is JsonException or FormatException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    _warningLogger?.Invoke(
                        "Settings file was corrupt or unreadable. Backing up to .bak and recovering settings.",
                        ex);

                    BackupCorruptFile();

                    // Try restoring from last known good backup before falling back to factory defaults
                    CurrentSettings = TryLoadGoodBackup() ?? new AppSettings();
                    WriteSettingsToDisk(CurrentSettings);
                    notifySettings = CurrentSettings;
                }
            }
        }

        if (notifySettings != null)
        {
            SettingsChanged?.Invoke(this, notifySettings);
        }
    }

    private static (bool HasExplicitSchemaVersion, HashSet<string> PropertyNames) ParseJsonMetadata(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Settings root JSON element must be an object.");
        }

        bool hasExplicitSchemaVersion = false;
        var propertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            propertyNames.Add(prop.Name);
            if (string.Equals(prop.Name, nameof(AppSettings.SchemaVersion), StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number)
            {
                hasExplicitSchemaVersion = true;
            }
        }

        return (hasExplicitSchemaVersion, propertyNames);
    }

    /// <inheritdoc />
    public Task LoadAsync()
    {
        return Task.Run(Load);
    }

    /// <inheritdoc />
    public void SaveDebounced()
    {
        lock (_syncLock)
        {
            if (_isDisposed) return;

            _isSavePending = true;
            var dueTime = TimeSpan.FromMilliseconds(_debounceMilliseconds);

            if (_debounceTimer == null)
            {
                _debounceTimer = _timeProvider.CreateTimer(OnDebounceTimerElapsed, null, dueTime, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _debounceTimer.Change(dueTime, Timeout.InfiniteTimeSpan);
            }
        }
    }

    /// <inheritdoc />
    public void SaveImmediate()
    {
        AppSettings? notifySettings = null;

        lock (_syncLock)
        {
            if (_isDisposed) return;

            _debounceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _isSavePending = false;

            WriteSettingsToDisk(CurrentSettings);
            notifySettings = CurrentSettings;
        }

        if (notifySettings != null)
        {
            SettingsChanged?.Invoke(this, notifySettings);
        }
    }

    /// <inheritdoc />
    public Task SaveImmediateAsync()
    {
        return Task.Run(SaveImmediate);
    }

    private void OnDebounceTimerElapsed(object? state)
    {
        AppSettings? notifySettings = null;

        lock (_syncLock)
        {
            if (_isDisposed || !_isSavePending) return;

            _isSavePending = false;
            WriteSettingsToDisk(CurrentSettings);
            notifySettings = CurrentSettings;
        }

        if (notifySettings != null)
        {
            SettingsChanged?.Invoke(this, notifySettings);
        }
    }

    private void WriteSettingsToDisk(AppSettings settings)
    {
        try
        {
            EnsureDirectoryExists();
            string json = JsonSerializer.Serialize(settings, _jsonOptions);

            string tempFile = SettingsFilePath + ".tmp";
            WriteUtf8Atomic(tempFile, json);
            File.Move(tempFile, SettingsFilePath, overwrite: true);
            TryWriteGoodBackup(json);
        }
        catch (Exception ex)
        {
            _warningLogger?.Invoke("Failed to write settings to disk.", ex);
        }
    }

    private static void WriteUtf8Atomic(string tempPath, string content)
    {
        using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(fs, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
        writer.Flush();
        fs.Flush(flushToDisk: true);
    }

    private void TryWriteGoodBackup(string validJson)
    {
        try
        {
            string tempGood = GoodBackupFilePath + ".tmp";
            WriteUtf8Atomic(tempGood, validJson);
            File.Move(tempGood, GoodBackupFilePath, overwrite: true);
        }
        catch
        {
            // Best effort: never fail settings persistence due to auxiliary backup write
        }
    }

    private AppSettings? TryLoadGoodBackup()
    {
        try
        {
            if (!File.Exists(GoodBackupFilePath))
            {
                return null;
            }

            string goodJson = File.ReadAllText(GoodBackupFilePath);
            var restored = JsonSerializer.Deserialize<AppSettings>(goodJson, _jsonOptions);
            if (restored == null)
            {
                return null;
            }

            restored.SchemaVersion = AppSettings.CurrentSchemaVersion;
            restored.SanitizeAndClamp();
            return restored;
        }
        catch
        {
            return null;
        }
    }

    private void BackupCorruptFile()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                File.Copy(SettingsFilePath, BackupFilePath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            _warningLogger?.Invoke("Failed to create backup copy of corrupt settings file.", ex);
        }
    }

    private void EnsureDirectoryExists()
    {
        string? dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private void CleanupLegacyApprovalRules()
    {
        try
        {
            var directoriesToCheck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string? settingsDir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(settingsDir))
            {
                directoriesToCheck.Add(settingsDir);
            }

            if (!_isCustomFilePath)
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(appData))
                {
                    directoriesToCheck.Add(Path.Combine(appData, "openDynamic"));
                }
            }

            foreach (string dir in directoriesToCheck)
            {
                if (!Directory.Exists(dir)) continue;

                string legacyFileName = string.Concat("approval", "-", "rules.json");
                string rulesFile = Path.Combine(dir, legacyFileName);
                if (File.Exists(rulesFile))
                {
                    try
                    {
                        File.Delete(rulesFile);
                        _warningLogger?.Invoke("Legacy approval rules file was removed.", null);
                    }
                    catch (Exception ex)
                    {
                        _warningLogger?.Invoke("Failed to remove legacy approval rules file.", ex);
                    }
                }

                string rulesBak = Path.Combine(dir, legacyFileName + ".bak");
                if (File.Exists(rulesBak))
                {
                    try
                    {
                        File.Delete(rulesBak);
                        _warningLogger?.Invoke("Legacy approval rules backup file was removed.", null);
                    }
                    catch (Exception ex)
                    {
                        _warningLogger?.Invoke("Failed to remove legacy approval rules backup file.", ex);
                    }
                }
            }
        }
        catch
        {
            // Defensive: ensure cleanup never crashes settings loading
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_isDisposed) return;
            _isDisposed = true;

            if (_isSavePending)
            {
                _isSavePending = false;
                WriteSettingsToDisk(CurrentSettings);
            }

            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }
}

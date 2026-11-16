using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDynamic.Core.Timer;

/// <summary>
/// DTO representing a persisted timer record in <c>%AppData%\openDynamic\timers.json</c>.
/// </summary>
public sealed class PersistedTimerRecord
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public DateTimeOffset? TargetEndTimeUtc { get; set; }
    public double TotalDurationSeconds { get; set; }
    public double RemainingSeconds { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<TimerMode>))]
    public TimerMode Mode { get; set; } = TimerMode.Standard;

    [JsonConverter(typeof(JsonStringEnumConverter<TimerState>))]
    public TimerState State { get; set; } = TimerState.Stopped;
}

/// <summary>
/// Result of inspecting and restoring persisted timers upon application startup.
/// </summary>
public sealed record TimerRestoreResult(
    IReadOnlyList<PersistedTimerRecord> RestoredTimers,
    IReadOnlyList<PersistedTimerRecord> ExpiredWhileClosed);

/// <summary>
/// Interface for persisting active running timers across application restarts.
/// </summary>
public interface ITimerPersistenceService
{
    string FilePath { get; }
    void Save(IEnumerable<TimerController> timers);
    TimerRestoreResult Restore(TimeProvider? timeProvider = null);
    void Clear();
}

/// <summary>
/// Service persisting running and paused timers to <c>%AppData%\openDynamic\timers.json</c>.
/// Restores valid upcoming timers and identifies timers that expired while the application was closed.
/// Adheres strictly to Golden Rule 5 (isolated in Core) and Golden Rule 7 (privacy: only labels/times).
/// </summary>
public sealed class TimerPersistenceService : ITimerPersistenceService
{
    private readonly string _filePath;
    private readonly Action<string, Exception?>? _logger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly object _syncLock = new();

    public string FilePath => _filePath;

    public TimerPersistenceService(string? customFilePath = null, Action<string, Exception?>? logger = null)
    {
        _logger = logger;
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            _filePath = customFilePath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _filePath = Path.Combine(appData, "openDynamic", "timers.json");
        }

        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
    }

    public void Save(IEnumerable<TimerController> timers)
    {
        lock (_syncLock)
        {
            try
            {
                var directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var list = timers
                    .Where(t => t.State is TimerState.Running or TimerState.Paused)
                    .Select(t => new PersistedTimerRecord
                    {
                        Id = t.Id,
                        Label = t.Label,
                        TargetEndTimeUtc = t.TargetEndTimeUtc,
                        TotalDurationSeconds = t.TotalDuration.TotalSeconds,
                        RemainingSeconds = t.RemainingTime.TotalSeconds,
                        Mode = t.Mode,
                        State = t.State
                    })
                    .ToList();

                if (list.Count == 0)
                {
                    if (File.Exists(_filePath))
                    {
                        File.Delete(_filePath);
                    }
                    return;
                }

                string json = JsonSerializer.Serialize(list, _jsonOptions);
                string tempFile = _filePath + ".tmp";
                using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }
                File.Move(tempFile, _filePath, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger?.Invoke("Could not save persisted timers to disk.", ex);
            }
        }
    }

    public TimerRestoreResult Restore(TimeProvider? timeProvider = null)
    {
        lock (_syncLock)
        {
            var clock = timeProvider ?? TimeProvider.System;
            var now = clock.GetUtcNow();

            var restored = new List<PersistedTimerRecord>();
            var expired = new List<PersistedTimerRecord>();

            if (!File.Exists(_filePath))
            {
                return new TimerRestoreResult(restored, expired);
            }

            try
            {
                string json = File.ReadAllText(_filePath);
                var records = JsonSerializer.Deserialize<List<PersistedTimerRecord>>(json, _jsonOptions);

                if (records != null)
                {
                    var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var record in records)
                    {
                        if (record == null ||
                            string.IsNullOrWhiteSpace(record.Id) ||
                            !seenIds.Add(record.Id) ||
                            double.IsNaN(record.TotalDurationSeconds) ||
                            double.IsInfinity(record.TotalDurationSeconds) ||
                            record.TotalDurationSeconds <= 0)
                        {
                            continue;
                        }

                        if (!Enum.IsDefined(typeof(TimerMode), record.Mode) ||
                            !Enum.IsDefined(typeof(TimerState), record.State))
                        {
                            continue;
                        }

                        if (record.State == TimerState.Running && record.TargetEndTimeUtc.HasValue)
                        {
                            if (record.TargetEndTimeUtc.Value > now)
                            {
                                // Still valid and running
                                restored.Add(record);
                            }
                            else
                            {
                                // Expired while the app was closed!
                                expired.Add(record);
                            }
                        }
                        else if (record.State == TimerState.Paused &&
                                 !double.IsNaN(record.RemainingSeconds) &&
                                 !double.IsInfinity(record.RemainingSeconds) &&
                                 record.RemainingSeconds > 0)
                        {
                            restored.Add(record);
                        }

                        if (restored.Count >= TimerCollection.DefaultMaxTimers)
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                _logger?.Invoke("Could not restore persisted timers from disk. Backing up corrupt file to .bak.", ex);
                BackupCorruptFile();
            }

            return new TimerRestoreResult(restored, expired);
        }
    }

    private void BackupCorruptFile()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                File.Move(_filePath, _filePath + ".bak", overwrite: true);
            }
        }
        catch (Exception ex)
        {
            _logger?.Invoke("Could not back up corrupt persisted timers file.", ex);
        }
    }

    public void Clear()
    {
        lock (_syncLock)
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    File.Delete(_filePath);
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke("Could not delete persisted timers file.", ex);
            }
        }
    }
}

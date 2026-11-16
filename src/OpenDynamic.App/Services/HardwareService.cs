using System.Diagnostics;
using System.Runtime.InteropServices;
using OpenDynamic.App.Native;
using OpenDynamic.Core.Hardware;
using OpenDynamic.Core.Settings;
using Serilog;

namespace OpenDynamic.App.Services;

/// <summary>
/// Native hardware monitoring service implementing <see cref="IHardwareMonitor"/>.
/// Retrieves CPU usage via Win32 GetSystemTimes and physical memory via GlobalMemoryStatusEx.
/// GPU monitoring is strictly optional and disabled by default in settings to preserve zero idle CPU (Golden Rule 1).
/// Isolated from crashes with comprehensive error trapping and logging (Golden Rule 4).
/// </summary>
public sealed class HardwareService : IHardwareMonitor, IDisposable
{
    private readonly object _sampleLock = new();
    private readonly AppSettings _settings;
    private NativeMethods.FILETIME _prevIdleTime;
    private NativeMethods.FILETIME _prevKernelTime;
    private NativeMethods.FILETIME _prevUserTime;
    private bool _hasPreviousTimes;
    private HardwareSnapshot _currentSnapshot;

    // Optional GPU performance counters (only created if EnableGpuMonitoring is explicitly set to true)
    private PerformanceCounter[]? _gpuCounters;
    private bool _gpuInitializationAttempted;
    private DateTime _lastGpuRefreshUtc = DateTime.MinValue;

    public HardwareSnapshot CurrentSnapshot
    {
        get
        {
            lock (_sampleLock)
            {
                return _currentSnapshot;
            }
        }
    }

    public HardwareService(AppSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _currentSnapshot = new HardwareSnapshot(0.0, 0.0, 0.0, 0.0, null);
    }

    /// <summary>
    /// Resets the CPU baseline so the next sample recalibrates timestamps without large delta spikes
    /// after an idle/hidden period.
    /// </summary>
    public void ResetCpuBaseline()
    {
        lock (_sampleLock)
        {
            _hasPreviousTimes = false;
        }
    }

    /// <summary>
    /// Releases any initialized GPU performance counters immediately when GPU monitoring or the hardware widget is disabled.
    /// </summary>
    public void ReleaseGpuCounters()
    {
        lock (_sampleLock)
        {
            ReleaseGpuCounters_NoLock();
        }
    }

    private void ReleaseGpuCounters_NoLock()
    {
        if (_gpuCounters != null)
        {
            foreach (var counter in _gpuCounters)
            {
                try
                {
                    counter.Dispose();
                }
                catch
                {
                    // Ignore disposal error
                }
            }
            _gpuCounters = null;
        }
        _gpuInitializationAttempted = false;
    }

    /// <summary>
    /// Samples current hardware metrics. Safe to call on a background thread.
    /// </summary>
    public HardwareSnapshot Sample()
    {
        lock (_sampleLock)
        {
            double cpuPercent = _currentSnapshot.CpuUsagePercent;
            double ramPercent = _currentSnapshot.RamUsagePercent;
            double usedGb = _currentSnapshot.UsedRamGb;
            double totalGb = _currentSnapshot.TotalRamGb;
            double? gpuPercent = null;

            // 1. Sample CPU usage via direct Win32 GetSystemTimes (Zero external dependencies)
            try
            {
                if (NativeMethods.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
                {
                    if (_hasPreviousTimes)
                    {
                        ulong idleDelta = idleTime.Value - _prevIdleTime.Value;
                        ulong kernelDelta = kernelTime.Value - _prevKernelTime.Value;
                        ulong userDelta = userTime.Value - _prevUserTime.Value;
                        cpuPercent = HardwareCalculator.CalculateCpuUsage(idleDelta, kernelDelta, userDelta);
                    }

                    _prevIdleTime = idleTime;
                    _prevKernelTime = kernelTime;
                    _prevUserTime = userTime;
                    _hasPreviousTimes = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error reading CPU times via Win32 GetSystemTimes.");
            }

            // 2. Sample RAM usage via Win32 GlobalMemoryStatusEx
            try
            {
                var memStatus = new NativeMethods.MEMORYSTATUSEX
                {
                    dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
                };

                if (NativeMethods.GlobalMemoryStatusEx(ref memStatus))
                {
                    ramPercent = memStatus.dwMemoryLoad;
                    totalGb = HardwareCalculator.ToGigabytes(memStatus.ullTotalPhys);
                    ulong usedBytes = memStatus.ullTotalPhys > memStatus.ullAvailPhys
                        ? memStatus.ullTotalPhys - memStatus.ullAvailPhys
                        : 0;
                    usedGb = HardwareCalculator.ToGigabytes(usedBytes);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error reading RAM status via Win32 GlobalMemoryStatusEx.");
            }

            // 3. Optional GPU monitoring (strictly disabled by default)
            if (_settings.EnableGpuMonitoring)
            {
                gpuPercent = SampleGpuUsageSafe_NoLock();
            }
            else if (_gpuCounters != null)
            {
                ReleaseGpuCounters_NoLock();
            }

            _currentSnapshot = new HardwareSnapshot(cpuPercent, ramPercent, usedGb, totalGb, gpuPercent);
            return _currentSnapshot;
        }
    }

    private double? SampleGpuUsageSafe_NoLock()
    {
        try
        {
            if (!_gpuInitializationAttempted)
            {
                _gpuInitializationAttempted = true;
                InitializeGpuCounters_NoLock();
            }

            if (_gpuCounters == null || _gpuCounters.Length == 0)
            {
                return null;
            }

            double sum = 0.0;
            int staleCounterCount = 0;
            foreach (var counter in _gpuCounters)
            {
                try
                {
                    sum += counter.NextValue();
                }
                catch (InvalidOperationException)
                {
                    // Process-specific GPU engine instance exited
                    staleCounterCount++;
                }
                catch
                {
                    // Ignore transient read failure
                }
            }

            if (staleCounterCount > 0 && (DateTime.UtcNow - _lastGpuRefreshUtc) >= TimeSpan.FromSeconds(30))
            {
                ReleaseGpuCounters_NoLock();
            }

            return Math.Clamp(sum, 0.0, 100.0);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not sample GPU performance counters.");
            return null;
        }
    }

    private void InitializeGpuCounters_NoLock()
    {
        var counters = new List<PerformanceCounter>();
        try
        {
            _lastGpuRefreshUtc = DateTime.UtcNow;

            if (!PerformanceCounterCategory.Exists("GPU Engine"))
            {
                Log.Debug("PerformanceCounterCategory 'GPU Engine' does not exist on this machine.");
                return;
            }

            var category = new PerformanceCounterCategory("GPU Engine");
            var instanceNames = category.GetInstanceNames();

            foreach (var name in instanceNames)
            {
                // Filter 3D engine counters for representative GPU load
                if (name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        counters.Add(new PerformanceCounter("GPU Engine", "Utilization Percentage", name, true));
                    }
                    catch
                    {
                        // Process exited between enumeration and counter creation
                    }
                }
            }

            _gpuCounters = counters.ToArray();
            Log.Information("HardwareService: Initialized {Count} GPU Engine performance counters.", _gpuCounters.Length);
        }
        catch (Exception ex)
        {
            foreach (var c in counters)
            {
                try { c.Dispose(); } catch { }
            }
            Log.Warning(ex, "Failed to initialize GPU performance counters. GPU monitoring will be unavailable.");
            _gpuCounters = null;
        }
    }

    public void Dispose()
    {
        ReleaseGpuCounters();
    }
}

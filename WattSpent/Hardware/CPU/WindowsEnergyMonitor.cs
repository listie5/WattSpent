using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using WattSpent.Hardware.Interfaces;

namespace WattSpent.Hardware.CPU;

public sealed class WindowsEnergyMonitor : ICpuMonitor
{
    private const string Category = "Energy Meter";
    private const string Counter = "Power";
    private const string Package = "rapl_package0_pkg";

    private PdhCounter? _query;
    private bool _useManagedCounter;
    private PerformanceCounter? _counter;
    private CounterSample? _previous;
    private bool _unsupported;
    private bool _disposed;

    public PowerReading ReadPackagePower()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_unsupported)
            return PowerReading.Unsupported;

        if (!_useManagedCounter)
        {
            try
            {
                _query ??= PdhCounter.Open($@"\{Category}({Package})\{Counter}");
                if (_query != null && _query.TryRead(out var sample))
                    return ProcessSample(sample);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
                                       BadImageFormatException or Win32Exception or InvalidOperationException)
            {
                Debug.WriteLine(ex.Message);
            }

            // Fall back once. Never mix baselines from two counter APIs.
            _query?.Dispose();
            _query = null;
            _previous = null;
            _useManagedCounter = true;
        }

        try
        {
            if (_counter is null)
            {
                if (!PerformanceCounterCategory.Exists(Category) ||
                    !PerformanceCounterCategory.CounterExists(Counter, Category) ||
                    !PerformanceCounterCategory.InstanceExists(Package, Category))
                {
                    _unsupported = true;
                    return PowerReading.Unsupported;
                }

                _counter = new PerformanceCounter(Category, Counter, Package, readOnly: true);
            }

            var sample = _counter.NextSample();
            if (sample.CounterType != PerformanceCounterType.AverageCount64)
            {
                _unsupported = true;
                return PowerReading.Unsupported;
            }

            return ProcessSample(sample);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or
                                   UnauthorizedAccessException or SecurityException or IOException)
        {
            _previous = null;
            _counter?.Dispose();
            _counter = null;
            return PowerReading.Unavailable;
        }
    }

    private PowerReading ProcessSample(CounterSample sample)
    {
        var previous = _previous;
        _previous = sample;
        return previous.HasValue ? Calculate(previous.Value, sample) : PowerReading.Unavailable;
    }

    internal static PowerReading Calculate(CounterSample previous, CounterSample current)
    {
        // Discard resets and stale intervals. The current sample becomes the next baseline.
        if (current.BaseValue <= previous.BaseValue || current.RawValue < previous.RawValue)
            return PowerReading.Invalid;

        var elapsed = current.TimeStamp100nSec - previous.TimeStamp100nSec;
        if (elapsed <= 0 || elapsed > 3 * TimeSpan.TicksPerSecond)
            return PowerReading.Unavailable;

        // This package counter reports the interval average in milliwatts.
        return PowerReading.FromWatts(CounterSample.Calculate(previous, current) / 1000d);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _query?.Dispose();
        _counter?.Dispose();
    }
}

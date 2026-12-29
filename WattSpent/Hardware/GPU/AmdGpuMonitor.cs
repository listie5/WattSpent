using WattSpent.Hardware.Interfaces;
using static WattSpent.Hardware.GPU.Adlx;

namespace WattSpent.Hardware.GPU;

public sealed class AmdGpuMonitor : IGpuMonitor
{
    private nint _system, _gpu, _service;
    private bool _disposed;
    public GpuPowerScope Scope { get; private set; }

    public PowerReading ReadPower()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Environment.Is64BitProcess) return PowerReading.Unsupported;
        try
        {
            if (_system == 0)
            {
                if (ADLXQueryFullVersion(out ulong version) != 0) return PowerReading.Unavailable;
                // Only use driver interface families with a checked native layout.
                if (version >> 32 is not (0x10005 or 0x20000)) return PowerReading.Unsupported;
                if (ADLXInitialize(version, out var system) != 0 || system == 0)
                    return PowerReading.Unavailable;
                _system = system;
            }

            return ReadFromSystem();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return PowerReading.Unsupported;
        }
    }

    private PowerReading ReadFromSystem()
    {
        nint list = 0, support = 0, sample = 0;
        try
        {
            if (_gpu == 0)
            {
                if (Method<GetInterface>(_system, 1)(_system, out list) != 0 || list == 0)
                    return PowerReading.Unavailable;
                if (SelectDiscrete(list) is PowerReading failure) return failure;
            }

            if (Scope == GpuPowerScope.Unknown)
            {
                if (_service == 0 && (Method<GetInterface>(_system, 9)(_system, out _service) != 0 || _service == 0))
                    return PowerReading.Unavailable;
                if (Method<GetMetrics>(_service, 21)(_service, _gpu, out support) != 0 || support == 0)
                    return PowerReading.Unavailable;

                int status = Method<Supported>(support, 9)(support, out byte board);
                if (status == 0 && board != 0)
                    Scope = GpuPowerScope.Board;
                else
                {
                    if (status != 0 && status != NotSupported) return PowerReading.Unavailable;
                    status = Method<Supported>(support, 8)(support, out byte chip);
                    if (status == NotSupported || (status == 0 && chip == 0)) return PowerReading.Unsupported;
                    if (status != 0) return PowerReading.Unavailable;
                    Scope = GpuPowerScope.Chip;
                }
            }

            int result = Method<GetMetrics>(_service, 18)(_service, _gpu, out sample);
            if (result == NotSupported) return PowerReading.Unsupported;
            if (result != 0 || sample == 0) return PowerReading.Unavailable;
            int slot = Scope == GpuPowerScope.Board ? 10 : 9;
            // ADLX reports watts directly, unlike NVML's milliwatts.
            return Method<Power>(sample, slot)(sample, out double watts) switch
            {
                0 => PowerReading.FromWatts(watts),
                NotSupported => PowerReading.Unsupported,
                _ => PowerReading.Unavailable
            };
        }
        finally
        {
            Release(ref sample);
            Release(ref support);
            Release(ref list);
        }
    }

    private PowerReading? SelectDiscrete(nint list)
    {
        nint selected = 0;
        try
        {
            uint count = Method<Size>(list, 3)(list);
            for (uint index = 0; index < count; index++)
            {
                if (Method<At>(list, 11)(list, index, out var gpu) != 0 || gpu == 0)
                    return PowerReading.Unavailable;
                try
                {
                    if (Method<GetTypeId>(gpu, 5)(gpu, out int type) != 0)
                        return PowerReading.Unavailable;
                    if (type == 1) continue; // GPUTYPE_INTEGRATED
                    if (type != 2 || selected != 0) return PowerReading.Unsupported;
                    selected = gpu;
                    gpu = 0; // Transfer the reference to the monitor.
                }
                finally { Release(ref gpu); }
            }
            if (selected == 0) return PowerReading.Unsupported;
            _gpu = selected;
            selected = 0;
            return null;
        }
        finally { Release(ref selected); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Release(ref _service);
        Release(ref _gpu);
        // ADLX owns IADLXSystem. Only the derived interfaces are reference-counted.
        if (_system != 0) ADLXTerminate();
    }
}

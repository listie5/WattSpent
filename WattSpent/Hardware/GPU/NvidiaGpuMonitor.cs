using System.Text;
using WattSpent.Hardware.Interfaces;

namespace WattSpent.Hardware.GPU;

public sealed class NvidiaGpuMonitor : IGpuMonitor
{
    private bool _initialized;
    private bool _disposed;
    private nint _device;

    public GpuPowerScope Scope => GpuPowerScope.Board;
    public string? DeviceName { get; private set; }

    public PowerReading ReadPower()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            if (!_initialized)
            {
                if (Nvml.Initialize() != Nvml.Result.Success)
                    return PowerReading.Unavailable;
                _initialized = true;
            }

            if (_device == 0)
            {
                if (Nvml.GetCount(out uint count) != Nvml.Result.Success)
                    return PowerReading.Unavailable;

                // NVML indices do not correspond to Windows display adapter indices.
                // Avoid attributing power to the wrong adapter on multi-NVIDIA systems.
                if (count != 1)
                    return PowerReading.Unsupported;

                if (Nvml.GetDevice(0, out var device) != Nvml.Result.Success)
                    return PowerReading.Unavailable;

                var name = new StringBuilder(128);
                if (Nvml.GetName(device, name, (uint)name.Capacity) != Nvml.Result.Success)
                    return PowerReading.Unavailable;
                DeviceName = name.ToString();
                _device = device;
            }

            var result = Nvml.GetPower(_device, out uint milliwatts);
            if (result == Nvml.Result.GpuLost)
            {
                _device = 0;
                DeviceName = null;
            }

            return result switch
            {
                Nvml.Result.Success => PowerReading.FromWatts(milliwatts / 1000d),
                Nvml.Result.NotSupported => PowerReading.Unsupported,
                _ => PowerReading.Unavailable
            };
        }
        catch (Exception ex) when (IsLibraryError(ex))
        {
            // A missing or incompatible NVML library cannot provide readings this run.
            return PowerReading.Unsupported;
        }
    }

    private static bool IsLibraryError(Exception ex) =>
        ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_initialized)
        {
            try { Nvml.Shutdown(); }
            catch (Exception ex) when (IsLibraryError(ex))
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }
    }
}

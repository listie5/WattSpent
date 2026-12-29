using WattSpent.Hardware.CPU;
using WattSpent.Hardware.GPU;
using WattSpent.Hardware.Interfaces;

namespace WattSpent.Hardware;

public static class MonitorSelector
{
    // The Windows provider checks package counter support independently of CPU brand.
    public static ICpuMonitor CreateCpu() => new WindowsEnergyMonitor();

    public static IGpuMonitor? CreateGpu(HardwareSnapshot snapshot)
    {
        var adapters = snapshot.BoardCandidates.ToArray();
        if (adapters.Any(IsNvidia)) return new NvidiaGpuMonitor();
        if (adapters.Any(IsAmd)) return new AmdGpuMonitor();
        if (adapters.Any(IsIntel)) return new IntelGpuMonitor();

        // Let NVML probe when Windows could not identify all adapters.
        if (!snapshot.AdapterScanComplete || adapters.Any(adapter =>
            adapter.Manufacturer is null && adapter.Model is null))
            return new NvidiaGpuMonitor();

        return null;
    }

    internal static bool IsIntel(DeviceInfo adapter) =>
        adapter.Manufacturer?.StartsWith("Intel", StringComparison.OrdinalIgnoreCase) == true ||
        adapter.Model?.Contains("Intel", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool IsAmd(DeviceInfo adapter) =>
        adapter.Manufacturer?.StartsWith("AMD", StringComparison.OrdinalIgnoreCase) == true ||
        adapter.Manufacturer?.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) == true ||
        adapter.Model?.Contains("Radeon", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool IsNvidia(DeviceInfo adapter) =>
        adapter.Manufacturer?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true ||
        adapter.Model?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;
}

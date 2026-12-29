using WattWatch.Hardware.Interfaces;

namespace WattWatch.Hardware;

public enum MonitoringAvailability
{
    Starting,
    Full,
    Partial,
    TemporarilyUnavailable,
    Unsupported
}

public static class MonitoringCoverage
{
    public static MonitoringAvailability Evaluate(PowerReading? cpu, PowerReading? gpu,
        GpuPowerScope scope, HardwareSnapshot hardware) =>
        Evaluate(cpu, gpu, scope, HasSingleSupportedBoard(hardware));

    internal static bool HasSingleSupportedBoard(HardwareSnapshot hardware) =>
        hardware.AdapterScanComplete && hardware.BoardCandidates.ToArray() is [var board] &&
        (MonitorSelector.IsNvidia(board) || MonitorSelector.IsIntel(board) || MonitorSelector.IsAmd(board));

    internal static MonitoringAvailability Evaluate(PowerReading? cpu, PowerReading? gpu,
        GpuPowerScope scope, bool singleSupportedBoard)
    {
        if (cpu is null || gpu is null)
            return MonitoringAvailability.Starting;

        bool cpuMeasured = cpu.Value.Status == PowerReadingStatus.Measured;
        bool gpuMeasured = gpu.Value.Status == PowerReadingStatus.Measured;

        // Integrated graphics are not a separate board to add to package power.
        if (cpuMeasured && gpuMeasured && scope == GpuPowerScope.Board && singleSupportedBoard)
            return MonitoringAvailability.Full;

        if (cpuMeasured || gpuMeasured)
            return MonitoringAvailability.Partial;

        if (cpu.Value.Status == PowerReadingStatus.Unsupported &&
            gpu.Value.Status == PowerReadingStatus.Unsupported)
            return MonitoringAvailability.Unsupported;

        return MonitoringAvailability.TemporarilyUnavailable;
    }
}

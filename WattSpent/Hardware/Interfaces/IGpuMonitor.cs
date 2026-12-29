namespace WattSpent.Hardware.Interfaces;

public enum GpuPowerScope
{
    Unknown,
    Chip,
    Board
}

/// <summary>
/// Monitors one graphics adapter. The owner reads off the UI thread and
/// disposes the monitor after the last read to release any native resources.
/// </summary>
public interface IGpuMonitor : IDisposable
{
    /// <summary>Only Board represents verified whole-board coverage.</summary>
    GpuPowerScope Scope { get; }

    /// <summary>
    /// Reads power in watts for the declared scope. Return Unavailable for
    /// temporary read failures and Unsupported when no sensor is supported.
    /// </summary>
    PowerReading ReadPower();
}

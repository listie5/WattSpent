namespace WattWatch.Hardware.Interfaces;

/// <summary>
/// Monitors one CPU package. The owner reads off the UI thread and disposes
/// the monitor after the last read to release any sensor handles.
/// </summary>
public interface ICpuMonitor : IDisposable
{
    /// <summary>
    /// Reads package power in watts, including any integrated graphics covered
    /// by the package sensor. Return Unavailable for temporary read failures
    /// and Unsupported when the device has no supported package sensor.
    /// </summary>
    PowerReading ReadPackagePower();
}

namespace WattSpent.Hardware;

public enum PowerReadingStatus
{
    Unavailable,
    Unsupported,
    Invalid,
    Measured
}

/// <summary>A single sensor result. Only measured readings have a watt value.</summary>
public readonly record struct PowerReading
{
    public PowerReadingStatus Status { get; }
    public double? Watts { get; }

    private PowerReading(PowerReadingStatus status, double? watts = null)
    {
        Status = status;
        Watts = watts;
    }

    // A default-initialized reading must never count as a measurement of zero.
    public static PowerReading Unavailable => default;
    public static PowerReading Unsupported => new(PowerReadingStatus.Unsupported);
    public static PowerReading Invalid => new(PowerReadingStatus.Invalid);

    /// <summary>Accepts zero. Rejects negative or non-finite sensor values.</summary>
    public static PowerReading FromWatts(double watts) =>
        double.IsFinite(watts) && watts >= 0
            ? new PowerReading(PowerReadingStatus.Measured, watts)
            : Invalid;
}

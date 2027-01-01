namespace WattSpent.Core.Calculations;

public readonly record struct ComponentPower(double MeasuredWatts, double EstimatedInternalWatts);

public sealed class ComponentPowerCalculator
{
    public const double DefaultAllowanceWatts = 30;
    public double AllowanceWatts { get; }

    public ComponentPowerCalculator(double allowanceWatts = DefaultAllowanceWatts)
    {
        if (!IsValid(allowanceWatts))
            throw new ArgumentOutOfRangeException(nameof(allowanceWatts));

        AllowanceWatts = allowanceWatts;
    }

    // Both inputs must cover complete, non-overlapping components. PSU losses are excluded.
    public ComponentPower? Calculate(double? cpuPackageWatts, double? gpuBoardWatts)
    {
        if (cpuPackageWatts is not double cpu || gpuBoardWatts is not double gpu ||
            !IsValid(cpu) || !IsValid(gpu))
            return null;

        double measured = cpu + gpu;
        double estimated = measured + AllowanceWatts;
        return double.IsFinite(estimated) ? new ComponentPower(measured, estimated) : null;
    }

    private static bool IsValid(double watts) => double.IsFinite(watts) && watts >= 0;
}

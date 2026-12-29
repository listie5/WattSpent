namespace WattSpent.Core.Calculations;

public record PowerSupply(int Watts, string Grade)
{
    public static readonly Dictionary<string, int[]> Curves = new()
    {
        ["Standard"] = [82,85,82], ["Bronze"] = [85,88,85],
        ["Silver"] = [87,90,87], ["Gold"] = [90,92,89],
        ["Platinum"] = [92,94,90], ["Titanium"] = [93,95,91]
    };

    public double? Efficiency(double watts)
    {
        if (!double.IsFinite(watts) || watts < 0) return null;
        if (Watts == 0) return .88;
        if (watts > Watts || !Curves.TryGetValue(Grade, out var curve)) return null;
        double load = watts / Watts;
        // Hold the first certified value below the lowest tested load.
        if (Grade == "Titanium" && load < .2)
            return .90 + .03 * Math.Clamp((load - .1) / .1, 0, 1);
        int i = load <= .5 ? 0 : 1;
        double fraction = i == 0 ? Math.Max(0, load - .2) / .3 : (load - .5) / .5;
        return (curve[i] + fraction * (curve[i+1] - curve[i])) / 100;
    }
}

public sealed class Session(double rate)
{
    private double _last;
    private double? _previous;
    private double _wattSeconds;
    public double Rate { get; } = rate;
    public double Seconds { get; private set; }
    public double Skipped { get; private set; }
    public double Peak { get; private set; }
    public double Average => Seconds > 0 ? _wattSeconds / Seconds : 0;
    public double Energy => _wattSeconds / 3_600_000;
    public double Cost => Energy * Rate;

    // Integrate the last known wall draw only across continuous, valid samples.
    public void Sample(double elapsed, double? watts)
    {
        double dt = elapsed - _last;
        if (dt < 0 || !double.IsFinite(dt)) return;
        if (watts is not >= 0 || !double.IsFinite(watts.Value)) watts = null;
        if (dt <= 3 && _previous is double prior && watts.HasValue)
        {
            Seconds += dt;
            _wattSeconds += prior * dt;
        }
        else Skipped += dt;
        if (watts.HasValue) Peak = Math.Max(Peak, watts.Value);
        _last = elapsed;
        _previous = watts;
    }
}

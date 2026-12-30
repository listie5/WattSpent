using System.ComponentModel;
using WattSpent.Core.Calculations;
using WattSpent.Hardware;
using WattSpent.Hardware.Interfaces;

namespace WattSpent.ViewModels;

public sealed record HardwareRow(string Component, string Manufacturer, string Model, string Reading = "—")
{
    public string Name => Model == "Unavailable" ? Manufacturer : Model;
}

public sealed class HardwareViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private readonly HardwareSnapshot _hardware;
    private readonly bool _singleSupportedBoard;
    public bool IntegratedOnly { get; }
    private GpuPowerScope _scope;
    private ComponentPowerCalculator _calculator;
    private PowerReading? _cpu;
    private PowerReading? _gpu;
    private bool _firstCpuSample = true;

    public MonitoringAvailability Availability =>
        MonitoringCoverage.Evaluate(_cpu, _gpu, _scope, _singleSupportedBoard, IntegratedOnly);

    public string MonitoringStatus => Availability switch
    {
        MonitoringAvailability.Full => "",
        MonitoringAvailability.Partial when _cpu?.Watts is null => "GPU only. CPU power unavailable.",
        MonitoringAvailability.Partial when _gpu?.Watts is null => "CPU only. GPU power unavailable.",
        MonitoringAvailability.Partial => "Full GPU board power could not be verified.",
        MonitoringAvailability.Unsupported => "No supported CPU or GPU power sensors detected.",
        MonitoringAvailability.TemporarilyUnavailable => "CPU and GPU power unavailable. Retrying…",
        _ => "Waiting for samples…"
    };

    public string GpuProviderNote
    {
        get
        {
            var adapters = _hardware.BoardCandidates;
            if (adapters.Any(MonitorSelector.IsNvidia)) return "";
            if (adapters.Any(MonitorSelector.IsAmd)) return "AMD ADLX · experimental";
            return adapters.Any(MonitorSelector.IsIntel) ? "Intel IGCL · experimental" : "";
        }
    }

    public string GpuLabel => _scope switch
    {
        GpuPowerScope.Board => "GPU board",
        GpuPowerScope.Chip => "GPU only",
        _ => "GPU power"
    };

    private ComponentPower? _totals;
    private bool _dirty;
    private PowerReading? _publishedCpu, _publishedGpu;
    private ComponentPower? _publishedTotals;
    private MonitoringAvailability _publishedAvailability;
    private string _publishedStatus;

    private static readonly PropertyChangedEventArgs CpuChanged = new(nameof(CpuPower));
    private static readonly PropertyChangedEventArgs GpuChanged = new(nameof(GpuPower));
    private static readonly PropertyChangedEventArgs CombinedChanged = new(nameof(CombinedPower));
    private static readonly PropertyChangedEventArgs InternalChanged = new(nameof(EstimatedInternalPower));
    private static readonly PropertyChangedEventArgs AvailabilityChanged = new(nameof(Availability));
    private static readonly PropertyChangedEventArgs StatusChanged = new(nameof(MonitoringStatus));
    private static readonly PropertyChangedEventArgs AllowanceChanged = new(nameof(AllowancePower));
    private static readonly PropertyChangedEventArgs LabelChanged = new(nameof(GpuLabel));
    public string CpuPower => _cpu.HasValue ? FormatPower(_cpu.Value) : "Waiting for samples…";
    public string GpuPower => _gpu.HasValue ? FormatPower(_gpu.Value) : "Waiting for samples…";
    public string AllowancePower => $"{_calculator.AllowanceWatts:F2} W";
    public double? InternalWatts => _totals?.EstimatedInternalWatts;
    public string CombinedPower => _totals is { } power ? $"{power.MeasuredWatts:F2} W" : "—";
    public string EstimatedInternalPower => _totals is { } power ? $"{power.EstimatedInternalWatts:F2} W" : "—";

    public void UpdateAllowance(int watts)
    {
        _calculator = new ComponentPowerCalculator(watts);
        Recalculate();
        PropertyChanged?.Invoke(this, AllowanceChanged);
    }

    public void UpdateCpuPower(PowerReading reading)
    {
        // Windows needs two samples. Wait only once so ongoing failures remain visible.
        bool warmingUp = _firstCpuSample && reading.Status == PowerReadingStatus.Unavailable;
        _firstCpuSample = false;
        if (warmingUp || _cpu == reading)
            return;

        _cpu = reading;
        Recalculate();
    }

    public void UpdateGpuPower(PowerReading reading, GpuPowerScope? scope = null)
    {
        if (scope.HasValue && scope.Value != _scope)
        {
            _scope = scope.Value;
            PropertyChanged?.Invoke(this, LabelChanged);
        }
        else if (_gpu == reading)
            return;
        _gpu = reading;
        Recalculate();
    }

    private void Recalculate()
    {
        _totals = Availability == MonitoringAvailability.Full
            ? _calculator.Calculate(_cpu?.Watts, IntegratedOnly ? 0 : _gpu?.Watts)
            : null;
        _dirty = true;
    }

    // Keep calculations current on every sample, but publish once per visible dashboard tick.
    public void PublishReadings()
    {
        if (!_dirty) return;
        _dirty = false;
        if (_publishedCpu != _cpu) PropertyChanged?.Invoke(this, CpuChanged);
        if (_publishedGpu != _gpu) PropertyChanged?.Invoke(this, GpuChanged);
        if (_publishedTotals?.MeasuredWatts != _totals?.MeasuredWatts)
            PropertyChanged?.Invoke(this, CombinedChanged);
        if (_publishedTotals?.EstimatedInternalWatts != _totals?.EstimatedInternalWatts)
            PropertyChanged?.Invoke(this, InternalChanged);
        var availability = Availability;
        var status = MonitoringStatus;
        if (_publishedAvailability != availability) PropertyChanged?.Invoke(this, AvailabilityChanged);
        if (_publishedStatus != status) PropertyChanged?.Invoke(this, StatusChanged);
        _publishedCpu = _cpu;
        _publishedGpu = _gpu;
        _publishedTotals = _totals;
        _publishedAvailability = availability;
        _publishedStatus = status;
    }

    private static string FormatPower(PowerReading reading) =>
        reading.Status switch
        {
            PowerReadingStatus.Measured => $"{reading.Watts:F2} W",
            PowerReadingStatus.Unsupported => "Unsupported",
            PowerReadingStatus.Invalid => "Invalid reading",
            _ => "Unavailable"
        };

    public IReadOnlyList<HardwareRow> Rows { get; }
    public string Status { get; }

    public HardwareViewModel(HardwareSnapshot snapshot, GpuPowerScope scope,
        double allowanceWatts = ComponentPowerCalculator.DefaultAllowanceWatts)
    {
        _calculator = new ComponentPowerCalculator(allowanceWatts);
        _hardware = snapshot;
        IntegratedOnly = snapshot.IntegratedOnly;
        _singleSupportedBoard = MonitoringCoverage.HasSingleSupportedBoard(snapshot);
        _scope = scope;
        _publishedAvailability = Availability;
        _publishedStatus = MonitoringStatus;
        var rows = new List<HardwareRow> { Row("CPU package", snapshot.Processor) };
        int boards = snapshot.BoardCandidates.Count();
        bool singleBoard = snapshot.AdapterScanComplete && boards == 1;
        foreach (var adapter in snapshot.DisplayAdapters)
        {
            if (adapter.IsIntegrated)
                rows.Add(Row("Integrated GPU", adapter) with { Reading = "Shared package" });
            else
                rows.Add(Row(singleBoard ? "GPU" : "Display adapter", adapter));
        }
        if (!singleBoard && (boards > 0 || !snapshot.AdapterScanComplete))
            rows.Add(new HardwareRow("GPU", "Sensor", "Adapter attribution uncertain"));

        rows.Add(Row("Motherboard", snapshot.Motherboard));
        Rows = rows;
        Status = !snapshot.AdapterScanComplete
            ? "Windows could not finish listing display adapters."
            : snapshot.DisplayAdapters.Count == 0
                ? "Windows reported no display adapters."
                : "";
    }

    private static HardwareRow Row(string component, DeviceInfo device) =>
        new(component, device.Manufacturer ?? "Unavailable", device.Model ?? "Unavailable");
}

using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using WattSpent.Core.Calculations;
using WattSpent.Hardware;
using WattSpent.Hardware.CPU;
using WattSpent.Hardware.GPU;
using WattSpent.Hardware.Interfaces;
using WattSpent.ViewModels;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var calculator = new ComponentPowerCalculator();
Check(calculator.Calculate(33.81, 72.54) is { } result &&
      Math.Abs(result.MeasuredWatts - 106.35) < 1e-10 &&
      Math.Abs(result.EstimatedInternalWatts - 136.35) < 1e-10, "Reference calculation");
Check(calculator.Calculate(0, 0) == new ComponentPower(0, 30), "Zero readings");
Check(new ComponentPowerCalculator(0).Calculate(1, 2) == new ComponentPower(3, 3), "Zero allowance");
Check(calculator.Calculate(null, 10) is null && calculator.Calculate(10, null) is null, "Missing input");
Check(calculator.Calculate(double.MaxValue, double.MaxValue) is null, "Overflow");
foreach (double invalid in new[] { -1d, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
{
    Check(calculator.Calculate(invalid, 10) is null && calculator.Calculate(10, invalid) is null, "Invalid input");
    try
    {
        new ComponentPowerCalculator(invalid);
        throw new Exception("Invalid allowance accepted");
    }
    catch (ArgumentOutOfRangeException) { }
}

var unknown = new DeviceInfo(null, null);
var hardware = new HardwareSnapshot(unknown, new[] { new DeviceInfo("NVIDIA", null) }, unknown, true);
var missing = new HardwareViewModel(hardware, GpuPowerScope.Board);
missing.UpdateCpuPower(PowerReading.Unsupported);
missing.UpdateGpuPower(PowerReading.Unsupported);
Check(missing.Availability == MonitoringAvailability.Unsupported, "Neither sensor supported");
CheckHidden(missing);
missing.UpdateGpuPower(PowerReading.FromWatts(60));
Check(missing.Availability == MonitoringAvailability.Partial && missing.MonitoringStatus.StartsWith("GPU only"), "GPU only");
CheckHidden(missing);
missing.UpdateGpuPower(PowerReading.Unsupported);
missing.UpdateCpuPower(PowerReading.FromWatts(40));
Check(missing.Availability == MonitoringAvailability.Partial && missing.MonitoringStatus.StartsWith("CPU only"), "CPU only");
CheckHidden(missing);
Check(MonitorSelector.CreateGpu(hardware with { DisplayAdapters = Array.Empty<DeviceInfo>() }) is null,
    "No display adapters");
Check(MonitorSelector.CreateGpu(hardware with { DisplayAdapters = new[] { new DeviceInfo("Unknown vendor", "Other GPU") } }) is null,
    "Unsupported GPU vendor");
var vm = new HardwareViewModel(hardware, GpuPowerScope.Board, 20);
int updates = 0;
vm.PropertyChanged += (_, e) =>
{
    if (e.PropertyName == nameof(HardwareViewModel.CombinedPower)) updates++;
};
vm.UpdateCpuPower(PowerReading.FromWatts(10.004));
CheckHidden(vm);
vm.UpdateGpuPower(PowerReading.FromWatts(20.004));
Check(vm.CombinedPower == "30.01 W" && vm.EstimatedInternalPower == "50.01 W", "Round only for display");
Check(updates == 0, "Calculate without rendering");
vm.PublishReadings();
Check(updates == 1, "Publish both sensors together");
vm.UpdateGpuPower(PowerReading.FromWatts(20.004));
vm.PublishReadings();
Check(updates == 1, "Skip unchanged readings");
var changed = new System.Collections.Generic.HashSet<string?>();
vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
vm.UpdateCpuPower(PowerReading.FromWatts(12));
vm.PublishReadings();
Check(changed.SetEquals(["CpuPower", "CombinedPower", "EstimatedInternalPower"]), "CPU-only refresh");
changed.Clear();
vm.UpdateCpuPower(PowerReading.FromWatts(10.004));
vm.UpdateGpuPower(PowerReading.Unavailable);
vm.PublishReadings();
Check(changed.Contains("MonitoringStatus") && changed.Contains("Availability") &&
    changed.Contains("EstimatedInternalPower") && changed.Contains("GpuPower"), "Lost GPU reading");
changed.Clear();
vm.UpdateCpuPower(PowerReading.Unavailable);
vm.UpdateGpuPower(PowerReading.FromWatts(20.004));
vm.PublishReadings();
Check(changed.Contains("MonitoringStatus") && !changed.Contains("Availability") &&
    vm.MonitoringStatus.StartsWith("GPU only"), "Partial coverage changed sensors");
vm.UpdateCpuPower(PowerReading.FromWatts(10.004));
vm.PublishReadings();
vm.UpdateGpuPower(PowerReading.FromWatts(20.004), GpuPowerScope.Chip);
CheckHidden(vm);
vm.UpdateGpuPower(PowerReading.FromWatts(20.004), GpuPowerScope.Board);
Check(vm.InternalWatts.HasValue, "Scope changes apply even at unchanged wattage");
vm.UpdateGpuPower(PowerReading.Unavailable);
CheckHidden(vm);
vm.UpdateGpuPower(PowerReading.FromWatts(20));
Check(vm.EstimatedInternalPower == "50.00 W", "Recovery");
vm.UpdateCpuPower(PowerReading.Invalid);
CheckHidden(vm);
vm.UpdateGpuPower(PowerReading.Unsupported);
vm.UpdateCpuPower(PowerReading.Unsupported);
CheckHidden(vm);
var chip = new HardwareViewModel(hardware, GpuPowerScope.Chip);
chip.UpdateCpuPower(PowerReading.FromWatts(10));
chip.UpdateGpuPower(PowerReading.FromWatts(20));
CheckHidden(chip);
var radeon = new DeviceInfo("Advanced Micro Devices, Inc.", "AMD Radeon RX");
var amd = hardware with { DisplayAdapters = new[] { radeon } };
using var selected = MonitorSelector.CreateGpu(amd) ?? throw new Exception("Missing AMD provider");
Check(selected is AmdGpuMonitor, "Radeon selection");
var amdVm = new HardwareViewModel(amd, selected.Scope);
amdVm.UpdateCpuPower(PowerReading.FromWatts(45));
amdVm.UpdateGpuPower(PowerReading.FromWatts(100), GpuPowerScope.Board);
Check(amdVm.InternalWatts == 175 && amdVm.Availability == MonitoringAvailability.Full, "AMD board");
amdVm.UpdateGpuPower(PowerReading.FromWatts(100), GpuPowerScope.Chip);
CheckHidden(amdVm);
amdVm.UpdateGpuPower(PowerReading.Unsupported);
CheckHidden(amdVm);
var mixed = amd with { DisplayAdapters = new[] { radeon, hardware.DisplayAdapters[0] } };
using var mixedMonitor = MonitorSelector.CreateGpu(mixed);
Check(mixedMonitor is NvidiaGpuMonitor, "Preserve NVIDIA on mixed systems");
var mixedVm = new HardwareViewModel(mixed, GpuPowerScope.Board);
mixedVm.UpdateCpuPower(PowerReading.FromWatts(40));
mixedVm.UpdateGpuPower(PowerReading.FromWatts(75));
CheckHidden(mixedVm);
var arc = hardware with { DisplayAdapters = new[] { new DeviceInfo("Intel Corporation", "Intel Arc") } };
using var intel = MonitorSelector.CreateGpu(arc);
Check(intel is IntelGpuMonitor, "Intel selection");
var arcVm = new HardwareViewModel(arc, GpuPowerScope.Unknown);
arcVm.UpdateCpuPower(PowerReading.FromWatts(40));
arcVm.UpdateGpuPower(PowerReading.FromWatts(85), GpuPowerScope.Board);
Check(arcVm.InternalWatts == 155, "Intel board");
arcVm.UpdateGpuPower(PowerReading.FromWatts(65), GpuPowerScope.Chip);
CheckHidden(arcVm);
var integrated = new DeviceInfo("Intel", "UHD Graphics", true);
var zero = PowerReading.FromWatts(0);
var integratedAmd = new DeviceInfo("AMD", "Radeon Graphics", true);
foreach (var system in new[] { hardware, amd, arc })
{
    using var expected = MonitorSelector.CreateGpu(system) ?? throw new Exception("Missing dedicated GPU provider");
    foreach (var igpu in new[] { integrated, integratedAmd })
    {
        var hybrid = system with { DisplayAdapters = new[] { igpu, system.DisplayAdapters[0] } };
        using var provider = MonitorSelector.CreateGpu(hybrid);
        Check(provider?.GetType() == expected.GetType(), "Dedicated provider with integrated graphics");
        var hybridVm = new HardwareViewModel(hybrid, GpuPowerScope.Board);
        hybridVm.UpdateCpuPower(PowerReading.FromWatts(40));
        hybridVm.UpdateGpuPower(PowerReading.FromWatts(100));
        Check(hybridVm.InternalWatts == 170 && hybridVm.Rows.Count == 4, "Keep iGPU listed without adding watts");
        var incomplete = hybrid with { AdapterScanComplete = false };
        Check(MonitoringCoverage.Evaluate(zero, zero, GpuPowerScope.Board, incomplete) ==
            MonitoringAvailability.Partial, "Incomplete scan");
    }
}
Check(MonitorSelector.CreateGpu(hardware with { DisplayAdapters = new[] { integrated } }) is null,
    "No standalone iGPU polling");
var laptop = hardware with { DisplayAdapters = new[] { integrated } };
var laptopVm = new HardwareViewModel(laptop, GpuPowerScope.Unknown, 8);
laptopVm.UpdateGpuPower(PowerReading.Unsupported);
laptopVm.UpdateCpuPower(PowerReading.FromWatts(12));
Check(laptopVm.InternalWatts == 20 && laptopVm.Availability == MonitoringAvailability.Full,
    "Integrated graphics use package power once");
laptopVm.UpdateCpuPower(PowerReading.Unavailable);
CheckHidden(laptopVm);
foreach (var uncertain in new[] { laptop with { AdapterScanComplete = false },
    laptop with { DisplayAdapters = Array.Empty<DeviceInfo>() },
    laptop with { DisplayAdapters = new[] { integrated, unknown } } })
{
    var uncertainVm = new HardwareViewModel(uncertain, GpuPowerScope.Unknown);
    uncertainVm.UpdateCpuPower(PowerReading.FromWatts(12));
    uncertainVm.UpdateGpuPower(PowerReading.Unsupported);
    CheckHidden(uncertainVm);
}
var gold = new PowerSupply(650, "Gold");
Check(gold.Efficiency(50) == .90 && gold.Efficiency(325) == .92, "Gold curve");
Check(gold.Efficiency(650) == .89 && gold.Efficiency(651) is null, "Overload");
Check(new PowerSupply(0, "").Efficiency(100) == .88, "Unknown supply");
Check(Math.Abs(new PowerSupply(1000, "Titanium").Efficiency(150)!.Value - .915) < 1e-10, "Titanium");
var session = new Session(6);
session.Sample(0, 100);
session.Sample(1, 200);
session.Sample(3, 150);
Check(session.Average == 500d / 3 && session.Peak == 200, "Weighted average and peak");
session.Sample(10, 100);
session.Sample(11, null);
session.Sample(12, 100);
Check(session.Skipped == 9 && session.Seconds == 3, "Suspend and missing readings");
Check(session.Energy == 500d / 3600000 && session.Cost == session.Energy * 6, "Energy and cost");
Console.WriteLine("Power and session checks passed.");

// Optional Windows hardware check. The normal checks do not need live power sensors.
if (Array.Exists(args, arg => arg == "--live-cpu"))
{
    using var reference = new PerformanceCounter("Energy Meter", "Power", "rapl_package0_pkg", readOnly: true);
    using var monitor = new WindowsEnergyMonitor();
    var previous = reference.NextSample();
    Check(monitor.ReadPackagePower().Status == PowerReadingStatus.Unavailable, "CPU warm-up");
    const int count = 10;
    double expected = 0, actual = 0;
    for (int i = 0; i < count; i++)
    {
        Thread.Sleep(1000);
        var current = reference.NextSample();
        var reading = monitor.ReadPackagePower();
        Check(reading.Status == PowerReadingStatus.Measured, "CPU sample");
        expected += CounterSample.Calculate(previous, current) / 1000d;
        actual += reading.Watts!.Value;
        previous = current;
    }

    Console.WriteLine($"Mean CPU power: {actual / count:F2} W, reference: {expected / count:F2} W");
    // The two readers sample a few milliseconds apart. Allow for short workload spikes.
    Check(expected > 0 && Math.Abs(actual - expected) <= expected * 0.05, "CPU power within 5% of reference");
}

static void CheckHidden(HardwareViewModel model) =>
    Check(model.InternalWatts is null && model.CombinedPower == "—" && model.EstimatedInternalPower == "—", "Incomplete coverage");

static void Check(bool passed, string name)
{
    if (!passed) throw new Exception(name);
}

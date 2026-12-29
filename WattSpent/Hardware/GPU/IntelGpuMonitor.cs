using System.Runtime.InteropServices;
using WattSpent.Hardware.Interfaces;

namespace WattSpent.Hardware.GPU;

public sealed class IntelGpuMonitor : IGpuMonitor
{
    private nint _api, _device;
    private bool _legacy, _disposed;
    private double? _time, _board, _chip;
    public GpuPowerScope Scope { get; private set; }

    public PowerReading ReadPower()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Environment.Is64BitProcess) return PowerReading.Unsupported;
        try
        {
            if (_device == 0 && Connect() is PowerReading failure) return failure;

            var data = new Igcl.Telemetry { Size = 1016, Version = 1 };
            int status = 0;
            if (!_legacy)
            {
                try { status = Igcl.ctlPowerTelemetryGetV2(_device, ref data); }
                catch (EntryPointNotFoundException) { _legacy = true; }
                if (Unsupported(status)) _legacy = true;
            }
            if (_legacy)
            {
                data = new Igcl.Telemetry { Size = 1024, Version = 1 };
                status = Igcl.ctlPowerTelemetryGet(_device, ref data);
            }
            if (status != 0)
            {
                _time = null;
                return Unsupported(status) ? PowerReading.Unsupported : PowerReading.Unavailable;
            }

            return Calculate(data.Timestamp.Read(7), (_legacy ? data.BoardV1 : data.BoardV2).Read(6),
                data.Chip.Read(6)); // seconds, joules, joules
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return PowerReading.Unsupported;
        }
    }

    private static bool Unsupported(int status) =>
        status is 0x40000009 or 0x4000000a or 0x40000010 or 0x40000015;

    private PowerReading? Connect()
    {
        if (_api == 0)
        {
            var args = new Igcl.InitArgs
            {
                Size = (uint)Marshal.SizeOf<Igcl.InitArgs>(),
                AppVersion = 0x10001, Flags = 1 // IGCL 1.1 with Level Zero telemetry
            };
            int status = Igcl.ctlInit(ref args, out var api);
            if (status != 0 || api == 0)
                return Unsupported(status) ? PowerReading.Unsupported : PowerReading.Unavailable;
            _api = api;
        }

        uint count = 0;
        if (Igcl.ctlEnumerateDevices(_api, ref count, null) != 0) return PowerReading.Unavailable;
        if (count == 0) return PowerReading.Unsupported;
        var devices = new nint[count];
        if (Igcl.ctlEnumerateDevices(_api, ref count, devices) != 0 || count != devices.Length)
            return PowerReading.Unavailable;

        nint selected = 0;
        var luid = Marshal.AllocHGlobal(8);
        try
        {
            foreach (var device in devices)
            {
                var props = new Igcl.Adapter { Size = 320, Version = 2, DeviceId = luid, DeviceIdSize = 8 };
                if (Igcl.ctlGetDeviceProperties(device, ref props) != 0) return PowerReading.Unavailable;
                if (!props.IsDiscreteIntel) continue;
                if (selected != 0) return PowerReading.Unsupported;
                selected = device;
            }
        }
        finally { Marshal.FreeHGlobal(luid); }
        _device = selected;
        return selected == 0 ? PowerReading.Unsupported : null;
    }

    internal PowerReading Calculate(double? seconds, double? board, double? chip)
    {
        Scope = GpuPowerScope.Unknown;
        if (seconds is null || (board is null && chip is null))
        {
            _time = null;
            return PowerReading.Unsupported;
        }

        var dt = seconds - _time;
        var boardDelta = board - _board;
        var chipDelta = chip - _chip;
        _time = Valid(seconds);
        _board = Valid(board);
        _chip = Valid(chip);
        if (_time is null) return PowerReading.Invalid;
        if (dt is not (> 0 and <= 3)) return PowerReading.Unavailable;

        // Some drivers expose a permanently zero card counter. Never present
        // a frozen board as measured idle power or add chip energy to the board.
        if (boardDelta > 0 && _board.HasValue)
        {
            Scope = GpuPowerScope.Board;
            return PowerReading.FromWatts(boardDelta.Value / dt.Value);
        }
        if (chipDelta > 0 && _chip.HasValue)
        {
            Scope = GpuPowerScope.Chip;
            return PowerReading.FromWatts(chipDelta.Value / dt.Value);
        }
        return boardDelta < 0 || chipDelta < 0 ? PowerReading.Invalid : PowerReading.Unavailable;
    }

    private static double? Valid(double? value) =>
        value is >= 0 && double.IsFinite(value.Value) ? value : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_api != 0) Igcl.ctlClose(_api);
    }
}

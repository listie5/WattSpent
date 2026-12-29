using System.Runtime.InteropServices;

namespace WattWatch.Hardware.GPU;

// x64 layout from Intel's igcl_api.h. Only the fields used for read-only telemetry
// are named. Size includes the unused fields written by the graphics driver.
internal static class Igcl
{
    private const string Library = "ControlLib.dll";

    [StructLayout(LayoutKind.Sequential)]
    internal struct InitArgs
    {
        public uint Size;
        public byte Version;
        public uint AppVersion, Flags, SupportedVersion;
        public Guid ApplicationId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 320)]
    internal struct Adapter
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public byte Version;
        [FieldOffset(8)] public nint DeviceId;
        [FieldOffset(16)] public uint DeviceIdSize;
        [FieldOffset(20)] public uint DeviceType;
        [FieldOffset(64)] public uint Vendor;
        [FieldOffset(188)] public uint Flags;

        public readonly bool IsDiscreteIntel => DeviceType == 1 && Vendor == 0x8086 && (Flags & 1) == 0;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct Item
    {
        [FieldOffset(0)] public byte Supported;
        [FieldOffset(4)] public int Units;
        [FieldOffset(8)] public int Type;
        [FieldOffset(16)] public double Value;

        public readonly double? Read(int units) =>
            Supported == 1 && Units == units && Type == 9 ? Value : null;
    }

    // V2 drops the VRAM limit flags before the card counter. The two field
    // offsets are alternatives, never read both from a single driver call.
    [StructLayout(LayoutKind.Explicit, Size = 1024)]
    internal struct Telemetry
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public byte Version;
        [FieldOffset(8)] public Item Timestamp;
        [FieldOffset(32)] public Item Chip;
        [FieldOffset(376)] public Item BoardV2;
        [FieldOffset(384)] public Item BoardV1;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlInit(ref InitArgs args, out nint api);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlEnumerateDevices(nint api, ref uint count, [Out] nint[]? devices);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlGetDeviceProperties(nint device, ref Adapter properties);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlPowerTelemetryGetV2(nint device, ref Telemetry data);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlPowerTelemetryGet(nint device, ref Telemetry data);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, ExactSpelling = true)]
    internal static extern int ctlClose(nint api);
}

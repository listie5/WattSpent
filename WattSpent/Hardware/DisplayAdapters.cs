using System.Runtime.InteropServices;
using System.Text;

namespace WattSpent.Hardware;

// SetupAPI enumerates present display devices, including adapters without a connected monitor.
internal static class DisplayAdapters
{
    private static readonly Guid DisplayClass = new("4d36e968-e325-11ce-bfc1-08002be10318");
    private const uint Present = 0x02;
    private const uint DeviceDescription = 0x00;
    private const uint HardwareIds = 0x01;
    private const uint Manufacturer = 0x0B;
    private const uint EnumeratorName = 0x16;
    private const int NoMoreItems = 259;

    public static (IReadOnlyList<DeviceInfo> Devices, bool Complete) Scan()
    {
        var devices = new List<DeviceInfo>();
        var integrated = DxCore.IntegratedIds();
        var set = SetupDiGetClassDevsW(in DisplayClass, 0, 0, Present);
        if (set == -1)
            return (devices, false);

        try
        {
            var data = new DeviceData { Size = (uint)Marshal.SizeOf<DeviceData>() };
            for (uint index = 0; ; index++)
            {
                if (!SetupDiEnumDeviceInfo(set, index, ref data))
                    return (devices, Marshal.GetLastPInvokeError() == NoMoreItems);

                // Keep separate entries even when two installed adapters have the same model.
                var ids = ReadProperty(set, ref data, HardwareIds);
                var name = ReadProperty(set, ref data, DeviceDescription);
                if (IsVirtual(ReadProperty(set, ref data, EnumeratorName), ids, name)) continue;
                devices.Add(new DeviceInfo(ReadProperty(set, ref data, Manufacturer),
                                           name,
                                           ids?.Split('\0').Any(integrated.Contains) == true));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    internal static bool IsVirtual(string? enumerator, string? ids, string? name)
    {
        // Keep physical GPUs even when the driver has an unfamiliar display name.
        if (string.Equals(enumerator, "PCI", StringComparison.OrdinalIgnoreCase) ||
            ids?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true) return false;

        return string.Equals(enumerator, "SWD", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(enumerator, "ROOT", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "Wonder Monitor", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadProperty(nint set, ref DeviceData data, uint property)
    {
        SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, null, 0, out uint size);
        if (size == 0)
            return null;

        var buffer = new byte[size];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out uint type,
                                              buffer, size, out uint written) ||
            type != (property == HardwareIds ? 7u : 1u)) // REG_MULTI_SZ / REG_SZ
            return null;

        var text = Encoding.Unicode.GetString(buffer, 0, (int)written).TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DeviceInstance;
        public nuint Reserved;
    }

    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern nint SetupDiGetClassDevsW(in Guid deviceClass, nint enumerator, nint parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref DeviceData data);

    [DllImport("setupapi.dll", ExactSpelling = true)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(nint set, ref DeviceData data,
        uint property, out uint type, [Out] byte[]? buffer, uint size, out uint required);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);
}

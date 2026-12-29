using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace WattSpent.Hardware;

public sealed record DeviceInfo(string? Manufacturer, string? Model, bool IsIntegrated = false);

public sealed record HardwareSnapshot(
    DeviceInfo Processor,
    IReadOnlyList<DeviceInfo> DisplayAdapters,
    DeviceInfo Motherboard,
    bool AdapterScanComplete)
{
    // Unknown adapters stay in the coverage check until positively identified.
    public IEnumerable<DeviceInfo> BoardCandidates => DisplayAdapters.Where(a => !a.IsIntegrated);
    public bool IntegratedOnly => AdapterScanComplete && DisplayAdapters.Count > 0 && !BoardCandidates.Any();
}

public static class HardwareDetector
{
    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern int PowerDeterminePlatformRoleEx(uint version);

    public static bool IsMobile()
    {
        const int mobile = 2, slate = 8;
        return PowerDeterminePlatformRoleEx(2) is mobile or slate;
    }

    private const string CpuKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    private const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";

    public static HardwareSnapshot Detect()
    {
        var vendor = ReadValue(CpuKey, "VendorIdentifier") switch
        {
            "AuthenticAMD" => "AMD",
            "GenuineIntel" => "Intel",
            var other => other
        };

        var cpu = new DeviceInfo(vendor, ReadValue(CpuKey, "ProcessorNameString"));
        var board = new DeviceInfo(ReadValue(BiosKey, "BaseBoardManufacturer"),
                                   ReadValue(BiosKey, "BaseBoardProduct"));
        var (adapters, complete) = DisplayAdapters.Scan();
        return new HardwareSnapshot(cpu, adapters, board, complete);
    }

    private static string? ReadValue(string path, string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            var value = (key?.GetValue(name) as string)?.Trim();
            return value?.ToUpperInvariant() switch
            {
                null or "" or "UNKNOWN" or "DEFAULT STRING" or "TO BE FILLED BY O.E.M."
                    or "BASE BOARD MANUFACTURER" or "BASE BOARD PRODUCT NAME" => null,
                _ => value
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return null;
        }
    }
}

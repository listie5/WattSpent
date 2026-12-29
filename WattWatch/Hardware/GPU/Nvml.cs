using System.Runtime.InteropServices;
using System.Text;

namespace WattWatch.Hardware.GPU;

internal static class Nvml
{
    private const string Library = "nvml.dll";

    internal enum Result
    {
        Success = 0,
        NotSupported = 3,
        GpuLost = 15
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlInit_v2", ExactSpelling = true)]
    internal static extern Result Initialize();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlDeviceGetCount_v2", ExactSpelling = true)]
    internal static extern Result GetCount(out uint count);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlDeviceGetHandleByIndex_v2", ExactSpelling = true)]
    internal static extern Result GetDevice(uint index, out nint device);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlDeviceGetName", ExactSpelling = true)]
    internal static extern Result GetName(nint device, StringBuilder name, uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlDeviceGetPowerUsage", ExactSpelling = true)]
    internal static extern Result GetPower(nint device, out uint milliwatts);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, EntryPoint = "nvmlShutdown", ExactSpelling = true)]
    internal static extern Result Shutdown();
}

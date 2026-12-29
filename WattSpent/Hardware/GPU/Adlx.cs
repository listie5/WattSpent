using System.Runtime.InteropServices;

namespace WattSpent.Hardware.GPU;

// AMD ADLX C interface, SDK 1.5 and 2.0. Slots include inherited methods.
// https://github.com/GPUOpen-LibrariesAndSDKs/ADLX/tree/v1.5/SDK/Include
internal static class Adlx
{
    private const string Library = "amdadlx64.dll";
    internal const int NotSupported = 12;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADLXQueryFullVersion(out ulong version);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADLXInitialize(ulong version, out nint system);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADLXTerminate();

    // ISystem.h and IPerformanceMonitoring.h use stdcall and one-byte adlx_bool.
    internal delegate int GetInterface(nint self, out nint value);
    internal delegate int GetMetrics(nint self, nint gpu, out nint value);
    internal delegate uint Size(nint self);
    internal delegate int At(nint self, uint index, out nint gpu);
    internal delegate int GetTypeId(nint self, out int type);
    internal delegate int Supported(nint self, out byte supported);
    internal delegate int Power(nint self, out double watts);
    private delegate int ReleaseReference(nint self);

    internal static T Method<T>(nint instance, int slot) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * nint.Size));
    }

    internal static void Release(ref nint instance)
    {
        if (instance == 0) return;
        Method<ReleaseReference>(instance, 1)(instance);
        instance = 0;
    }
}

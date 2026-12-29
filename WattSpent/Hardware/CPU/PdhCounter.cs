using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WattSpent.Hardware.CPU;

// Query just the requested counter, without building the managed counter category cache.
internal sealed class PdhCounter : SafeHandleZeroOrMinusOneIsInvalid
{
    private nint _counter;

    private PdhCounter() : base(ownsHandle: true) { }

    internal static PdhCounter? Open(string path)
    {
        if (PdhOpenQueryW(0, 0, out var query) == 0 &&
            PdhAddEnglishCounterW(query, path, 0, out query._counter) == 0)
            return query;

        query.Dispose();
        return null;
    }

    internal bool TryRead(out CounterSample sample)
    {
        sample = default;
        if (PdhCollectQueryData(this) != 0 ||
            PdhGetRawCounterValue(_counter, out var type, out var raw) != 0 ||
            raw.Status > 1 || type != PerformanceCounterType.AverageCount64)
            return false;

        // PDH returns the timestamp as a FILETIME (two 32-bit words, in 100 ns units).
        long timestamp = ((long)raw.TimeHigh << 32) | raw.TimeLow;
        // CounterSample.Calculate treats a zero system frequency as an uninitialised sample.
        sample = new CounterSample(raw.Value, raw.Base, TimeSpan.TicksPerSecond,
            TimeSpan.TicksPerSecond, timestamp, timestamp, type);
        return true;
    }

    protected override bool ReleaseHandle() => PdhCloseQuery(handle) == 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawCounter
    {
        public uint Status, TimeLow, TimeHigh;
        public long Value, Base;
        public uint MultiCount;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(nint source, nuint userData, out PdhCounter query);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(PdhCounter query, string path, nuint userData, out nint counter);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(PdhCounter query);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetRawCounterValue(nint counter, out PerformanceCounterType type, out RawCounter raw);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(nint query);
}

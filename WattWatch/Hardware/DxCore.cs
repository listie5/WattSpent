using System.Runtime.InteropServices;

namespace WattWatch.Hardware;

// Match Windows' DXCore IsIntegrated flag to the SetupAPI PCI hardware ID.
// No inference from product names, memory size or display connections.
internal static class DxCore
{
    private static readonly Guid FactoryId = new("78ee5945-c36e-4b13-a669-005dd11c0f06");
    private static readonly Guid ListId = new("526c7776-40e9-459b-b711-f32ad76dfc28");
    private static readonly Guid AdapterId = new("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
    private static readonly Guid Graphics = new("8c47866b-7583-450d-f0f0-6bada895af4b");

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dxcore.dll", ExactSpelling = true)]
    private static extern int DXCoreCreateAdapterFactory(in Guid id, out nint factory);

    private delegate int CreateList(nint self, uint count, in Guid filter, in Guid id, out nint list);
    private delegate uint GetCount(nint self);
    private delegate int GetAdapter(nint self, uint index, in Guid id, out nint adapter);
    private delegate int GetProperty(nint self, uint key, nuint size, [Out] byte[] value);

    // IDXCoreAdapterFactory, IDXCoreAdapterList and IDXCoreAdapter inherit IUnknown.
    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * nint.Size));

    internal static HashSet<string> IntegratedIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        nint factory = 0, list = 0;
        try
        {
            if (DXCoreCreateAdapterFactory(FactoryId, out factory) < 0 ||
                Method<CreateList>(factory, 3)(factory, 1, Graphics, ListId, out list) < 0)
                return ids;

            uint count = Method<GetCount>(list, 4)(list);
            for (uint i = 0; i < count; i++)
            {
                if (Method<GetAdapter>(list, 3)(list, i, AdapterId, out var adapter) < 0) continue;
                try
                {
                    var read = Method<GetProperty>(adapter, 6);
                    byte[] integrated = new byte[1], id = new byte[16];
                    if (read(adapter, 12, 1, integrated) < 0 || integrated[0] != 1 ||
                        read(adapter, 3, 16, id) < 0) continue;

                    ids.Add($@"PCI\VEN_{BitConverter.ToUInt32(id, 0):X4}&DEV_{BitConverter.ToUInt32(id, 4):X4}" +
                            $"&SUBSYS_{BitConverter.ToUInt32(id, 8):X8}&REV_{BitConverter.ToUInt32(id, 12):X2}");
                }
                finally { Marshal.Release(adapter); }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows installations retain the conservative coverage check.
        }
        finally
        {
            if (list != 0) Marshal.Release(list);
            if (factory != 0) Marshal.Release(factory);
        }
        return ids;
    }
}

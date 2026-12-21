using Kassyi.Curius.Core;

namespace XasmLib
{
    public static class GridLib
    {
        [GpuDeviceFunction]
        public static void Sync() { Gpu.SyncGrid(); }

        [GpuDeviceFunction]
        public static void BlockSync() { Gpu.SyncThreads(); }
    }
}

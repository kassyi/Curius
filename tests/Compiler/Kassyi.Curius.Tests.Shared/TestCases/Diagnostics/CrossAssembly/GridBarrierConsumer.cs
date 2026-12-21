using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class GridConsumerKernels
    {
        [GpuKernel]
        public static void CallsGridSync(int[] data)
        {
            GridLib.Sync();
        }

        [GpuKernel]
        public static void CallsBlockSync(int[] data)
        {
            GridLib.BlockSync();
        }

        [GpuKernel(Cooperative = true)]
        public static void CooperativeCallsGridSync(int[] data)
        {
            GridLib.Sync();
        }
    }
}

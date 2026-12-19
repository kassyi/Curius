using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class SharedConsumerKernels
    {
        [GpuKernel]
        public static void ImportedAbove48K(float[] data)
        {
            var a = new SharedMemory<float>(4096);
            a[0] = data[0];
            SharedLib.Shared40K(data);
        }

        [GpuKernel]
        public static void ImportedDiamond(float[] data)
        {
            SharedLib.ViaFirst(data);
            SharedLib.ViaSecond(data);
        }

        [GpuKernel]
        public static void ImportedDiamondAndDirectCall(float[] data)
        {
            SharedLib.ViaFirst(data);
            SharedLib.Shared30KCore(data);
        }
    }
}

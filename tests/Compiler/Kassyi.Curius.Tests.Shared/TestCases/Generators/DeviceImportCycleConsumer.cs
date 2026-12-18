using DeviceImportCycleCase;
using Kassyi.Curius.Core;

// Kernels that reach both structs of the cycle of DeviceImportCycleLibrary.cs, built as another assembly
namespace DeviceImportCycleConsumerCase
{
    public static partial class CycleImportKernels
    {
        [GpuKernel]
        public static void BothKernel(float[] data)
        {
            float x = data[ThreadIndex.X];
            data[ThreadIndex.X] = new CycleCart { X = x }.Polar.R + new CyclePolar { R = x }.Cart.X;
        }
    }
}

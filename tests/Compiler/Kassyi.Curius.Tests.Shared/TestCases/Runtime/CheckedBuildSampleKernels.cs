using Kassyi.Curius.Core;

namespace SampleNamespace;

public static partial class SampleKernels
{
    [GpuKernel]
    public static void VoidScalarKernel(int value)
    {
    }
}

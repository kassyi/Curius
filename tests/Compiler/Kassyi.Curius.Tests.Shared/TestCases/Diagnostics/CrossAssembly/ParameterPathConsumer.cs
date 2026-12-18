extern alias LibA;
extern alias LibB;
using Kassyi.Curius.Core;

namespace CrossAssemblyConsumer
{
    public static partial class ParameterPathKernels
    {
        [GpuKernel]
        public static void ReadKernel(int[] data, LibA::XasmLib.Pair first, LibB::XasmLib.Pair second)
        {
            data[0] = first.A + second.A;
        }
    }
}

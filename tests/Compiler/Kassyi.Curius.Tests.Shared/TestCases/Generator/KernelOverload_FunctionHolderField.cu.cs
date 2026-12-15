using Kassyi.Curius.Core;
namespace OverloadTest
{
    public static partial class FunctionHolderKernels
    {
        // The CUDA function fields are in the leaf __curius_host.__curius_functions (no CURI0059), but CURI0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __curius_functions(int[] data, int index) { data[index] = 1; }
    }
}

using Kassyi.Curius.Core;
namespace OverloadTest
{
    public static partial class ModuleHolderNameKernels
    {
        // A class with [CudaImport] or YAML module launchers holds its module fields in __curius_host.__curius_modules;
        // the leaf name is free in the class, but CURI0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __curius_modules(int[] data, int index) { data[index] = 1; }
    }
}

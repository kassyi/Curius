using Kassyi.Curius.Core;
namespace OverloadTest
{
    public static partial class ErrorSiteKernels
    {
        // The table is in the leaf __curius_host.__curius_sites, not in the class (no CURI0059), but CURI0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __curius_sites(int[] data, int index) { data[index] = 1; }
    }
}

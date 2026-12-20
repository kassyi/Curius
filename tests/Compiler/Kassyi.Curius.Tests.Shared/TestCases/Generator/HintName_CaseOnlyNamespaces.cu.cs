using Kassyi.Curius.Core;
namespace P
{
    public static partial class K
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run(int[] data) { data[ThreadIndex.X] = 1; }
    }
}
namespace p
{
    public static partial class K
    {
        [GpuKernel]
        public static void Run(int[] data) { data[ThreadIndex.X] = 2; }
    }
}

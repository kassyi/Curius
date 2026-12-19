using Kassyi.Curius.Core;
namespace P
{
    public static partial class Ab
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run1(int[] data) { data[ThreadIndex.X] = 1; }
    }

    public static partial class ab
    {
        [GpuKernel]
        public static void Run2(int[] data) { data[ThreadIndex.X] = 2; }
    }

    public static partial class AB
    {
        [GpuKernel]
        public static void Run3(int[] data) { data[ThreadIndex.X] = 3; }
    }
}

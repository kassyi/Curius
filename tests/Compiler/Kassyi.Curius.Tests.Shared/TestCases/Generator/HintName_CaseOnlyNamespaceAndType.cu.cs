using Kassyi.Curius.Core;
namespace A
{
    public static partial class C
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run1(int[] data) { data[ThreadIndex.X] = 1; }
    }
}

public static partial class a
{
    public static partial class C
    {
        [GpuKernel]
        public static void Run2(int[] data) { data[ThreadIndex.X] = 2; }
    }
}

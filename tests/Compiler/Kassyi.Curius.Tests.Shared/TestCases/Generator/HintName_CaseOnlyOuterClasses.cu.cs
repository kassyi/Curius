using Kassyi.Curius.Core;
public static partial class Outer
{
    public static partial class K
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void Run1(int[] data) { data[ThreadIndex.X] = 1; }
    }
}

public static partial class OUTER
{
    public static partial class K
    {
        [GpuKernel]
        public static void Run2(int[] data) { data[ThreadIndex.X] = 2; }
    }
}

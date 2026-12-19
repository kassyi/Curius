using Kassyi.Curius.Core;
namespace P
{
    public static partial class K
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void RunUpper(int[] data) { data[ThreadIndex.X] = 1; }
    }

    public static partial class k
    {
        [GpuKernel]
        public static void RunLower(int[] data) { data[ThreadIndex.X] = 2; }
    }

    // The only spelling of its name: keeps the plain hint name
    public static partial class Solo
    {
        [GpuKernel]
        public static void RunSolo(int[] data) { data[ThreadIndex.X] = 3; }
    }
}

public static class Caller
{
    public static void Call(int[] data)
    {
        P.K.LaunchRunUpper(data, 1, 1);
        P.k.LaunchRunLower(data, 1, 1);
    }
}

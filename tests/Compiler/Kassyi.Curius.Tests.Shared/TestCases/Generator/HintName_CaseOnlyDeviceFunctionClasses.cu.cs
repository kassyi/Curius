using Kassyi.Curius.Core;
namespace P
{
    public static partial class Ops
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void RunUpper(int[] data) { Exchange(data); }

        [GpuDeviceFunction]
        public static void Exchange(int[] data)
        {
            data[ThreadIndex.X] = 1;
            Gpu.SyncThreads();
            data[ThreadIndex.X] += data[0];
        }
    }

    public static partial class ops
    {
        [GpuKernel]
        public static void RunLower(int[] data) { Exchange(data); }

        [GpuDeviceFunction]
        public static void Exchange(int[] data)
        {
            data[ThreadIndex.X] = 2;
            Gpu.SyncThreads();
            data[ThreadIndex.X] += data[0];
        }
    }
}

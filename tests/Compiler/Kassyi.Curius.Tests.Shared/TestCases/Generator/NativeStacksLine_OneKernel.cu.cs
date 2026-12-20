using Kassyi.Curius.Core;
namespace NativeStacksLineTest
{
public static partial class Kernels
{
    [GpuDeviceFunction]
    public static int Twice(int x) { return x * 2; }

    [GpuKernel]
    [SkipSnapshotConsistency("Generator case")]
    public static void Fill(int[] data)
    {
        int i = ThreadIndex.X;
        data[i] = Twice(i);
    }
}
}

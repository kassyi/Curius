using Kassyi.Curius.Core;
namespace NativeStacksLineTest
{
// Only a kernel uses the struct, and it does not call the getter that waits
public partial struct WaitingCells
{
    public int[] Data;

    public readonly int Waiting
    {
        [GpuDeviceFunction]
        get
        {
            Gpu.SyncThreads();
            return Data[0];
        }
    }
}

public static partial class Kernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Generator case")]
    public static void Fill(int[] data)
    {
        WaitingCells cells = default;
        cells.Data = data;
        cells.Data[ThreadIndex.X] = 1;
    }
}
}

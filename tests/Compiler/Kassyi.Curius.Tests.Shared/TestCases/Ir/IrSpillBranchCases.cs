using Kassyi.Curius.Core;

namespace IrSpillBranchCases;

public static class Cases
{
    [GpuDeviceFunction]
    public static int Suspend()
    {
        Gpu.SyncThreads();
        return 1;
    }

    [GpuDeviceFunction]
    public static int SuspendWith(int a, int b)
    {
        Gpu.SyncThreads();
        return a + b;
    }

    // Every call of the arm splits, so the block of the arm declares more than one temporary
    [GpuKernel]
    public static void SplitsInOneArm(bool c, int[] result)
    {
        result[0] = c ? SuspendWith(Suspend(), Suspend()) : 0;
    }
}

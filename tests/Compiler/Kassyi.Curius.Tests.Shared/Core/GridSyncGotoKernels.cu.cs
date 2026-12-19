using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Cooperative kernels with a <c>goto</c> that crosses <c>Gpu.SyncGrid()</c>: back to a label before the barrier, and
/// forward over it. Every thread of the launch takes the same jump.
/// </summary>
public static partial class GridSyncGotoKernels
{
    /// <summary>The value each thread adds after the last round.</summary>
    public const int Epilogue = 100;

    // A loop made of a backward goto: round i adds i + 1, and every thread leaves after n rounds
    [GpuKernel(Cooperative = true)]
    public static void BackwardGotoKernel(int[] data, int n)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int i = 0;
    again:
        data[tid] += i + 1;
        Gpu.SyncGrid();
        if (++i < n)
        {
            goto again;
        }

        data[tid] += Epilogue;
    }

    // The jump skips the barrier, and the statements around it, for every thread when n is large
    [GpuKernel(Cooperative = true)]
    public static void ForwardGotoKernel(int[] data, int n)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (n > 3)
        {
            goto skip;
        }

        data[tid] = 5;
        Gpu.SyncGrid();
        data[tid] += 7;
    skip:
        data[tid] += Epilogue;
    }
}

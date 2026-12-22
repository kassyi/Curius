#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Two static shared memory declarations that the blocks of one launch reach in different orders. On the managed path
/// the blocks of a kernel that is not cooperative use one set of regions in turn, so a region must go to the
/// declaration that asks for it, whichever declaration the block before it reached first.
/// </summary>
[SkipSnapshotConsistency("Run by SharedMemoryLimitTests on every path, which checks the values it writes")]
public static partial class StaticSharedMemoryOrderKernels
{
    // Even blocks reach the first declaration, then the second; odd blocks the other way round. Each thread writes its
    // own element of both and reads both back, so a region that two declarations share gives a wrong sum
    [GpuKernel]
    public static void DeclarationOrderKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        int block = BlockIndex.X;
        int first = block + 1;
        int second = 100 * (block + 1);
        if (block % 2 == 0)
        {
            UseFirst(tid, first, true);
            UseSecond(tid, second, true);
        }
        else
        {
            UseSecond(tid, second, true);
            UseFirst(tid, first, true);
        }

        output[block * BlockDimension.X + tid] = UseFirst(tid, 0, false) + UseSecond(tid, 0, false);
    }

    // 64 ints: a different size than the second declaration, so a region of one is not the right size for the other
    [GpuDeviceFunction]
    public static int UseFirst(int tid, int value, bool write)
    {
        var region = new SharedMemory<int>(64);
        if (write)
        {
            region[tid] = value;
        }

        return region[tid];
    }

    // 32 ints
    [GpuDeviceFunction]
    public static int UseSecond(int tid, int value, bool write)
    {
        var region = new SharedMemory<int>(32);
        if (write)
        {
            region[tid] = value;
        }

        return region[tid];
    }
}

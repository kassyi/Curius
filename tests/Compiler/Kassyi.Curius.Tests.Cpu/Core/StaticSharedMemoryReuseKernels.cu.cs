#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Core;

/// <summary>
/// A kernel with a static shared memory declaration of 4 KB, which a launch of many blocks reaches once per block
/// (<c>SharedMemoryLimitTests</c>).
/// </summary>
[SkipSnapshotConsistency("Run by SharedMemoryLimitTests, which checks the values and the memory of a managed launch")]
public static partial class StaticSharedMemoryReuseKernels
{
    // The barrier makes the kernel a state machine, or one stack per thread in the build with the stack model
    [GpuKernel]
    public static void FillBlockKernel(int[] output)
    {
        var shared = new SharedMemory<int>(1024);
        int block = BlockIndex.X;
        shared[0] = block + 1;
        Gpu.SyncThreads();
        output[block] = shared[0];
    }
}

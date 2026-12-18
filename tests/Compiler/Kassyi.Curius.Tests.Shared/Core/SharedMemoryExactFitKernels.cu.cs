using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A kernel whose static shared memory fills the 48 KB of a block exactly: 12287 floats and the 4 bytes of the launch
/// epoch that every launch carries. It must build on every path, including ptxas, so that the build-time count of
/// static shared memory (CURI0129) does not report a kernel whose arrays are all read and fit.
/// </summary>
public static partial class SharedMemoryExactFitKernels
{
    public const int Count = 12287;

    // Every thread writes its strided share of the tile, the block waits, and each thread reads the mirrored element
    [GpuKernel]
    public static void ExactFitKernel(float[] output)
    {
        var tile = new SharedMemory<float>(Count);
        for (int i = ThreadIndex.X; i < Count; i += BlockDimension.X)
        {
            tile[i] = i + 0.5f;
        }

        Gpu.SyncThreads();
        for (int i = ThreadIndex.X; i < Count; i += BlockDimension.X)
        {
            output[i] = tile[Count - 1 - i];
        }
    }
}

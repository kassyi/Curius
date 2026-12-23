using System.ComponentModel;

namespace Kassyi.Curius.Runtime;

/// <summary>
/// Checks the dimensions of a kernel launch against the limits that every GPU enforces. The generated launch
/// methods call it before any work, on CUDA and on both CPU paths, so that every path rejects the same launches in
/// the same way.
/// </summary>
/// <remarks>
/// The CPU paths accept every launch that the GPU accepts and reject what any of the declared target GPUs rejects:
/// <see cref="CheckLaunch"/> checks the dimension limits shared by every GPU, and
/// <see cref="CheckTargetSharedMemory(uint, int, int, string, string)"/> checks the per-block shared memory limit of
/// the target GPUs from <c>CuriusTargetArchitectures</c> (on CUDA, <see cref="Aot.DynamicSharedMemoryOptIn"/> checks
/// the real device). <see cref="CheckCooperativeLaunch"/> rejects a cooperative grid that not even the largest GPU of a
/// target architecture holds (on CUDA, <see cref="Aot.CooperativeLaunchLimit"/> explains what the real device rejects).
/// The run time or the memory of the machine never adds a limit. The managed state machine form,
/// and the managed stack form for a cooperative kernel, keep a context for every thread of the grid in one array
/// (<see cref="GetManagedContextCount"/>), a limit of that implementation, not of the launch.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LaunchLimits
{
    /// <summary>The largest <c>gridDimX</c> of every GPU (2^31 - 1).</summary>
    public const uint MaxGridDimX = int.MaxValue;

    /// <summary>The largest <c>gridDimY</c> and <c>gridDimZ</c> of every GPU.</summary>
    public const uint MaxGridDimYZ = 65535;

    /// <summary>The largest <c>blockDimX</c> and <c>blockDimY</c> of every GPU.</summary>
    public const uint MaxBlockDimXY = 1024;

    /// <summary>The largest <c>blockDimZ</c> of every GPU.</summary>
    public const uint MaxBlockDimZ = 64;

    /// <summary>The most threads in one block on every GPU.</summary>
    public const uint MaxThreadsPerBlock = 1024;

    private const int WarpSize = 32;

    /// <summary>
    /// Throws when a launch dimension is 0 or above the limit of every GPU, and returns the number of blocks of the
    /// grid.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <returns>
    /// <c>gridDimX * gridDimY * gridDimZ</c>, counted in 64 bits: within the limits it is below 2^63, so it never
    /// wraps.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A dimension is 0 or above its limit, or the block has more than <see cref="MaxThreadsPerBlock"/> threads; the
    /// parameter name is the dimension.
    /// </exception>
    public static long CheckLaunch(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY,
        uint blockDimZ, string kernelName)
    {
        ThrowIfOutOfRange(gridDimX, MaxGridDimX, "gridDimX", "a grid can have at most 2147483647 blocks in x",
            kernelName);
        ThrowIfOutOfRange(gridDimY, MaxGridDimYZ, "gridDimY", "a grid can have at most 65535 blocks in y",
            kernelName);
        ThrowIfOutOfRange(gridDimZ, MaxGridDimYZ, "gridDimZ", "a grid can have at most 65535 blocks in z",
            kernelName);
        ThrowIfOutOfRange(blockDimX, MaxBlockDimXY, "blockDimX", "a block can have at most 1024 threads in x",
            kernelName);
        ThrowIfOutOfRange(blockDimY, MaxBlockDimXY, "blockDimY", "a block can have at most 1024 threads in y",
            kernelName);
        ThrowIfOutOfRange(blockDimZ, MaxBlockDimZ, "blockDimZ", "a block can have at most 64 threads in z",
            kernelName);

        // Each factor is at most 1024 here, so the product cannot wrap
        var threadsPerBlock = blockDimX * blockDimY * blockDimZ;
        if (threadsPerBlock > MaxThreadsPerBlock)
        {
            throw new ArgumentOutOfRangeException(nameof(blockDimX),
                $"Curius: a block of {blockDimX} x {blockDimY} x {blockDimZ} threads exceeds the " +
                $"{MaxThreadsPerBlock} threads per block of every GPU ({kernelName}).");
        }

        return (long)gridDimX * gridDimY * gridDimZ;
    }

    /// <summary>
    /// The launch check of the CPU paths: <see cref="CheckLaunch"/>, then
    /// <see cref="CheckTargetSharedMemory(uint, int, int, string, string, int)"/> with no static shared memory. For
    /// generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory requested by the launch, in bytes.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <param name="maxSharedMemoryPerBlock">
    /// The per-block shared memory limit of the strictest target GPU, in bytes.
    /// </param>
    /// <param name="architecture">The compute capability of that target GPU (such as <c>sm_86</c>).</param>
    /// <param name="oversizedSharedMemoryPerBlock">The oversized limit for the hint, or 0 for no hint.</param>
    /// <returns>The number of blocks of the grid (<see cref="CheckLaunch"/>).</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A dimension is out of range, or the shared memory exceeds the limit.
    /// </exception>
    public static long CheckCpuLaunch(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY,
        uint blockDimZ, uint sharedMemBytes, string kernelName, int maxSharedMemoryPerBlock, string architecture,
        int oversizedSharedMemoryPerBlock = 0)
    {
        var blocks = CheckLaunch(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, kernelName);
        CheckTargetSharedMemory(sharedMemBytes, 0, maxSharedMemoryPerBlock, architecture, kernelName,
            oversizedSharedMemoryPerBlock);
        return blocks;
    }

    /// <summary>
    /// Checks the shared memory of a launch against the smallest per-block shared memory limit (with opt-in) of the
    /// target GPUs from <c>CuriusTargetArchitectures</c>. For generated code only.
    /// </summary>
    /// <param name="sharedMemBytes">The dynamic shared memory requested by the launch, in bytes.</param>
    /// <param name="staticSharedBytes">The static shared memory of the kernel, in bytes.</param>
    /// <param name="maxSharedMemoryPerBlock">
    /// The per-block shared memory limit of the strictest target GPU, in bytes.
    /// </param>
    /// <param name="architecture">The compute capability of that target GPU (such as <c>sm_86</c>).</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sharedMemBytes"/> plus <paramref name="staticSharedBytes"/> exceeds
    /// <paramref name="maxSharedMemoryPerBlock"/>.
    /// </exception>
    public static void CheckTargetSharedMemory(uint sharedMemBytes, int staticSharedBytes, int maxSharedMemoryPerBlock,
        string architecture, string kernelName) =>
        CheckTargetSharedMemory(sharedMemBytes, staticSharedBytes, maxSharedMemoryPerBlock, architecture, kernelName,
            oversizedSharedMemoryPerBlock: 0);

    /// <summary>
    /// Checks that the dynamic and static shared memory of a launch does not exceed the limit of the strictest target
    /// GPU of <c>CuriusTargetArchitectures</c>, with a hint when an oversized shared memory configuration is available.
    /// </summary>
    /// <param name="sharedMemBytes">The dynamic shared memory per block that the launch requests.</param>
    /// <param name="staticSharedBytes">The static shared memory per block of the kernel, in bytes.</param>
    /// <param name="maxSharedMemoryPerBlock">
    /// The per-block shared memory limit of the strictest target GPU, in bytes.
    /// </param>
    /// <param name="architecture">The compute capability of that target GPU (such as <c>sm_86</c>).</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <param name="oversizedSharedMemoryPerBlock">
    /// The oversized shared memory limit of the target GPU, in bytes, when the kernel could use it by enabling
    /// <c>[GpuKernel(AllowOversizedSharedMemory = true)]</c>, or 0 when no hint is shown.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sharedMemBytes"/> plus <paramref name="staticSharedBytes"/> exceeds
    /// <paramref name="maxSharedMemoryPerBlock"/>.
    /// </exception>
    public static void CheckTargetSharedMemory(uint sharedMemBytes, int staticSharedBytes, int maxSharedMemoryPerBlock,
        string architecture, string kernelName, int oversizedSharedMemoryPerBlock)
    {
        if ((long)sharedMemBytes + staticSharedBytes > maxSharedMemoryPerBlock)
        {
            var hint = oversizedSharedMemoryPerBlock > 0
                ? $"; this GPU holds up to {oversizedSharedMemoryPerBlock} bytes for a kernel with " +
                  "[GpuKernel(AllowOversizedSharedMemory = true)]"
                : "";
            throw new ArgumentOutOfRangeException(nameof(sharedMemBytes),
                $"Curius: sharedMemBytes {sharedMemBytes} plus {staticSharedBytes} bytes of static shared memory exceeds " +
                $"the {maxSharedMemoryPerBlock} bytes of shared memory per block of the target GPU {architecture} " +
                $"(CuriusTargetArchitectures); the GPU rejects the launch with CUDA_ERROR_INVALID_VALUE{hint} " +
                $"({kernelName}).");
        }
    }

    /// <summary>
    /// Checks the grid of a cooperative kernel against the largest GPU of one target architecture of
    /// <c>CuriusTargetArchitectures</c>: every block of the grid is resident until the launch ends, so a grid that does
    /// not fit on that GPU at once runs on no GPU of the architecture. For generated code only.
    /// </summary>
    /// <remarks>
    /// The registers and the static shared memory of the kernel are not counted, so the GPU may reject a grid that
    /// passes, and so may a smaller GPU of the same architecture.
    /// </remarks>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory per block that the launch requests.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <param name="architecture">The compute capability of the target GPU (such as <c>sm_86</c>).</param>
    /// <param name="multiprocessors">The multiprocessors of the largest GPU of that compute capability.</param>
    /// <param name="blocksPerMultiprocessor">The most resident blocks per multiprocessor.</param>
    /// <param name="warpsPerMultiprocessor">The most resident warps per multiprocessor.</param>
    /// <param name="threadsPerMultiprocessor">The most resident threads per multiprocessor.</param>
    /// <param name="sharedMemoryPerMultiprocessor">The most shared memory per multiprocessor, in bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The grid has more blocks than fit at once; the parameter name is <c>gridDimX</c>.
    /// </exception>
    public static void CheckCooperativeLaunch(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX,
        uint blockDimY, uint blockDimZ, uint sharedMemBytes, string kernelName, string architecture,
        int multiprocessors, int blocksPerMultiprocessor, int warpsPerMultiprocessor, int threadsPerMultiprocessor,
        int sharedMemoryPerMultiprocessor)
    {
        // Within the limits of CheckLaunch, which the launcher calls first, no product wraps and no dimension is 0
        var blocks = (long)gridDimX * gridDimY * gridDimZ;
        var threadsPerBlock = (long)blockDimX * blockDimY * blockDimZ;
        var warpsPerBlock = (threadsPerBlock + WarpSize - 1) / WarpSize;
        var fits = Math.Min(blocksPerMultiprocessor,
            Math.Min(warpsPerMultiprocessor / warpsPerBlock, threadsPerMultiprocessor / threadsPerBlock));
        if (sharedMemBytes > 0)
        {
            fits = Math.Min(fits, sharedMemoryPerMultiprocessor / sharedMemBytes);
        }

        if (blocks > fits * multiprocessors)
        {
            throw new ArgumentOutOfRangeException(nameof(gridDimX),
                $"Curius: the cooperative launch has {blocks} blocks (gridDimX {gridDimX}, gridDimY {gridDimY}, " +
                $"gridDimZ {gridDimZ}) of {threadsPerBlock} threads, but at most {fits * multiprocessors} fit at " +
                $"once on the largest GPU of the target architecture {architecture} ({fits} per multiprocessor, " +
                $"{multiprocessors} multiprocessors; CuriusTargetArchitectures); every block of a cooperative kernel " +
                "is resident until the launch ends, so the GPU rejects the launch with " +
                $"CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE ({kernelName}).");
        }
    }

    /// <summary>
    /// The index of a block in the grid, x fastest, counted in 64 bits: a grid has up to 2^31 - 1 times 65535 times
    /// 65535 blocks, far past what an <see cref="int"/> or a <see cref="uint"/> product of the grid dimensions holds.
    /// For generated code only.
    /// </summary>
    /// <param name="block">The linear index of the block, from 0 to the number of blocks minus 1.</param>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <returns>The index of the block in x, y and z.</returns>
    public static (int X, int Y, int Z) GetBlockIndex(long block, uint gridDimX, uint gridDimY) =>
        ((int)(block % gridDimX), (int)(block / gridDimX % gridDimY), (int)(block / ((long)gridDimX * gridDimY)));

    /// <summary>
    /// The number of thread contexts of a launch on the managed CPU path in the state machine form (every kernel) or in
    /// the stack form of a cooperative kernel, which keeps one for every thread of the grid in one array. For
    /// generated code only.
    /// </summary>
    /// <param name="totalBlocks">The number of blocks, from <see cref="CheckLaunch"/>.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <returns>The number of threads of the launch.</returns>
    /// <exception cref="NotSupportedException">
    /// The launch has more threads than one array holds (<see cref="Array.MaxLength"/>), a limit of the managed
    /// path only. The state machine form keeps the contexts of the whole grid; the stack form does so only for a
    /// cooperative kernel, whose blocks are all running at once, and keeps the contexts of one block for the others.
    /// </exception>
    public static int GetManagedContextCount(long totalBlocks, uint blockDimX, uint blockDimY, uint blockDimZ,
        string kernelName)
    {
        // At most 1024 threads per block after CheckLaunch, so the comparison below never wraps
        long threadsPerBlock = (long)blockDimX * blockDimY * blockDimZ;
        if (totalBlocks > Array.MaxLength / threadsPerBlock)
        {
            throw new NotSupportedException(
                $"Curius: the launch has {totalBlocks} blocks of {threadsPerBlock} threads, more than the " +
                $"{Array.MaxLength} threads that the managed CPU path can hold contexts for at once ({kernelName}). " +
                "The managed path keeps a context for every thread of the grid in one array: always in the state " +
                "machine form, and in the stack form for a cooperative kernel, whose blocks are all running at once. " +
                "The native CPU path and the GPU run a launch of a kernel that is not cooperative; a cooperative " +
                "grid must be resident on the GPU at once, so the GPU rejects a grid this large. " +
                "See https://github.com/kassyi/Curius/issues/1443 .");
        }

        return (int)(totalBlocks * threadsPerBlock);
    }

    private static void ThrowIfOutOfRange(uint value, uint max, string name, string limit, string kernelName)
    {
        if (value == 0)
        {
            throw new ArgumentOutOfRangeException(name,
                $"Curius: {name} is 0; every launch dimension must be at least 1 ({kernelName}).");
        }

        if (value > max)
        {
            throw new ArgumentOutOfRangeException(name,
                $"Curius: {name} is {value}; {limit} on every GPU ({kernelName}).");
        }
    }
}

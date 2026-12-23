namespace Kassyi.Curius.Compiler.Targets;

/// <summary>
/// How many blocks of a cooperative grid the GPUs of one compute capability hold at once (#799): the resources of a
/// multiprocessor, and the multiprocessors of the largest and the smallest of those GPUs.
/// </summary>
/// <remarks>
/// The capacity counts the resident blocks, warps and threads and the dynamic shared memory of a multiprocessor. It
/// leaves out the registers and the static shared memory of the kernel, which only the CUDA compiler knows, so it is
/// never below what the driver allows: a grid above it fails on every GPU of that size.
/// </remarks>
/// <param name="MaxMultiprocessors">
/// The multiprocessors of the largest GPU, or 0 when Curius has no confirmed number (no grid is rejected for it).
/// </param>
/// <param name="MinMultiprocessors">
/// The multiprocessors of the smallest GPU, or 0 when Curius has no confirmed number
/// (<see cref="MultiprocessorsToWarn"/>).
/// </param>
/// <param name="Blocks">The most resident blocks per multiprocessor.</param>
/// <param name="Warps">The most resident warps per multiprocessor.</param>
/// <param name="Threads">The most resident threads per multiprocessor.</param>
/// <param name="SharedMemory">The most shared memory per multiprocessor, in bytes.</param>
internal readonly record struct CooperativeCapacity(
    int MaxMultiprocessors,
    int MinMultiprocessors,
    int Blocks,
    int Warps,
    int Threads,
    int SharedMemory)
{
    private const int WarpSize = 32;

    /// <summary>
    /// The multiprocessors whose capacity a grid is warned about: those of the smallest GPU, or of the largest one when
    /// the smallest is not confirmed (every GPU then rejects the grid); 0 when neither is.
    /// </summary>
    public int MultiprocessorsToWarn => MinMultiprocessors > 0 ? MinMultiprocessors : MaxMultiprocessors;

    /// <summary>
    /// The most blocks of <paramref name="threadsPerBlock"/> threads and <paramref name="sharedMemBytes"/> bytes of
    /// dynamic shared memory on one multiprocessor (as <c>LaunchLimits.CheckCooperativeLaunch</c> counts them).
    /// </summary>
    public long GetBlocksPerMultiprocessor(long threadsPerBlock, long sharedMemBytes)
    {
        var warpsPerBlock = (threadsPerBlock + WarpSize - 1) / WarpSize;
        var fits = Math.Min(Blocks, Math.Min(Warps / warpsPerBlock, Threads / threadsPerBlock));
        return sharedMemBytes > 0 ? Math.Min(fits, SharedMemory / sharedMemBytes) : fits;
    }

    /// <summary>
    /// Whether the largest GPU never holds more blocks than that of <paramref name="other"/>, whatever the block, so
    /// that the check of <paramref name="other"/> adds nothing.
    /// </summary>
    public bool Covers(in CooperativeCapacity other) =>
        MaxMultiprocessors <= other.MaxMultiprocessors && Blocks <= other.Blocks && Warps <= other.Warps &&
        Threads <= other.Threads && SharedMemory <= other.SharedMemory;
}

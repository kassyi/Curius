using System.ComponentModel;

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// Turns the result of <c>cuLaunchCooperativeKernel</c> into an exception. For generated code only.
/// </summary>
/// <remarks>
/// The driver rejects a cooperative grid that does not fit on the GPU at once with
/// <c>CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE</c> and no number. When that happens, the exception names how many
/// blocks fit: the occupancy of the function times the number of multiprocessors. The queries do not depend on the
/// stream, so the exception is the same while the stream is being captured into a graph.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CooperativeLaunchLimit
{
    /// <summary>
    /// Returns when <paramref name="result"/> is <see cref="CUresult.CudaSuccess"/> without any query. Otherwise
    /// throws: <see cref="ArgumentOutOfRangeException"/> for a launch that the GPU rejects as too large and whose
    /// limit could be determined, <see cref="CudaException"/> for every other result, and for a too large launch
    /// whose limit could not be determined (a query failed, or the limit does not explain the error).
    /// </summary>
    /// <param name="result">The result of <c>cuLaunchCooperativeKernel</c>.</param>
    /// <param name="hfunc">The kernel function of the launch.</param>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory of the launch, in bytes.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The grid has more blocks than fit on the GPU at once (the parameter name is <c>gridDimX</c>), or not even one
    /// block fits (the parameter name is <c>blockDimX</c>).
    /// </exception>
    /// <exception cref="CudaException">
    /// <paramref name="result"/> is another error, or it is the too large launch error and the limit could not be
    /// determined (a query failed) or does not explain it (the grid is within the limit).
    /// </exception>
    public static void ThrowIfError(CUresult result, IntPtr hfunc, uint gridDimX, uint gridDimY, uint gridDimZ,
        uint blockDimX, uint blockDimY, uint blockDimZ, uint sharedMemBytes, string kernelName)
    {
        if (result == CUresult.CudaSuccess)
        {
            return;
        }

        var threadsPerBlock = blockDimX * blockDimY * blockDimZ;
        if (result == CUresult.CudaErrorCooperativeLaunchTooLarge
            && TryQueryFit(hfunc, threadsPerBlock, sharedMemBytes, out var blocksPerSm, out var multiprocessors))
        {
            if (blocksPerSm == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(blockDimX),
                    FormatNoBlockFits(blockDimX, blockDimY, blockDimZ, sharedMemBytes, kernelName));
            }

            // LaunchLimits.CheckLaunch ran in the launcher before the driver call, so the product is below 2^63
            var blocks = (long)gridDimX * gridDimY * gridDimZ;
            if (blocks > (long)blocksPerSm * multiprocessors)
            {
                throw new ArgumentOutOfRangeException(nameof(gridDimX),
                    FormatTooLarge(blocks, gridDimX, gridDimY, gridDimZ, threadsPerBlock, blocksPerSm, multiprocessors,
                        kernelName));
            }
        }

        CudaException.ThrowIfError(result);
    }

    /// <summary>
    /// The message of the exception for a cooperative grid of <paramref name="blocks"/> blocks that does not fit.
    /// </summary>
    internal static string FormatTooLarge(long blocks, uint gridDimX, uint gridDimY, uint gridDimZ,
        long threadsPerBlock, int blocksPerSm, int multiprocessors, string kernelName) =>
        $"Curius: the cooperative launch has {blocks} blocks (gridDimX {gridDimX}, gridDimY {gridDimY}, " +
        $"gridDimZ {gridDimZ}) of {threadsPerBlock} threads, but at most {(long)blocksPerSm * multiprocessors} fit " +
        $"on this GPU at once ({blocksPerSm} per multiprocessor, {multiprocessors} multiprocessors); every block " +
        "of a cooperative kernel is resident until the launch ends, so the GPU rejects the launch with " +
        $"CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE ({kernelName}).";

    /// <summary>The message of the exception for a block that does not fit on a multiprocessor, so no grid works.</summary>
    internal static string FormatNoBlockFits(uint blockDimX, uint blockDimY, uint blockDimZ, uint sharedMemBytes,
        string kernelName) =>
        $"Curius: no block of {(long)blockDimX * blockDimY * blockDimZ} threads (blockDimX {blockDimX}, " +
        $"blockDimY {blockDimY}, blockDimZ {blockDimZ}) with {sharedMemBytes} bytes of dynamic shared memory fits on " +
        "a multiprocessor of this GPU, so no grid of this cooperative kernel can launch; lower the block size" +
        (sharedMemBytes == 0 ? "" : " or sharedMemBytes") +
        "; the GPU rejects the launch with CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE " +
        $"({kernelName}).";

    // A query that fails leaves the error of the launch as it is: the limit cannot be known, and a wrong
    // explanation would hide it
    private static bool TryQueryFit(IntPtr hfunc, uint threadsPerBlock, uint sharedMemBytes, out int blocksPerSm,
        out int multiprocessors)
    {
        blocksPerSm = 0;
        multiprocessors = 0;
        return CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(out blocksPerSm, hfunc, (int)threadsPerBlock,
                sharedMemBytes) == CUresult.CudaSuccess
            && CudaDriverApi.cuCtxGetDevice(out var device) == CUresult.CudaSuccess
            && CudaDriverApi.cuDeviceGetAttribute(out multiprocessors,
                CudaDriverApi.CuDeviceAttribute.MultiprocessorCount, device) == CUresult.CudaSuccess;
    }
}

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// Turns the result of <c>cuLaunchCooperativeKernel</c> into an exception. For generated code only.
/// </summary>
/// <remarks>
/// The driver rejects a cooperative grid that does not fit on the GPU at once with
/// <c>CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE</c> and no number. When that happens, the exception names how many
/// blocks fit: the occupancy of the function times the number of multiprocessors.
/// </remarks>
public static class CooperativeLaunchLimit
{
    /// <summary>
    /// Returns when <paramref name="result"/> is <see cref="CUresult.CudaSuccess"/> without any query. Otherwise
    /// throws: <see cref="ArgumentOutOfRangeException"/> for a grid that is too large and whose limit could be
    /// determined, <see cref="CudaException"/> for every other result, and for a too large grid whose limit could not
    /// be determined (the stream is being captured, a query failed, or the limit does not explain the error).
    /// </summary>
    /// <param name="result">The result of <c>cuLaunchCooperativeKernel</c>.</param>
    /// <param name="hfunc">The kernel function of the launch.</param>
    /// <param name="hStream">The stream of the launch.</param>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory of the launch, in bytes.</param>
    /// <param name="kernelName">The kernel as <c>Type.Method</c>, for the exception message.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The grid has more blocks than fit on the GPU at once; the parameter name is <c>gridDimX</c>.
    /// </exception>
    /// <exception cref="CudaException"><paramref name="result"/> is another error.</exception>
    public static void ThrowIfError(CUresult result, IntPtr hfunc, IntPtr hStream, uint gridDimX, uint gridDimY,
        uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ, uint sharedMemBytes, string kernelName)
    {
        if (result == CUresult.CudaSuccess)
        {
            return;
        }

        var threadsPerBlock = blockDimX * blockDimY * blockDimZ;
        if (result == CUresult.CudaErrorCooperativeLaunchTooLarge
            && TryQueryFit(hfunc, hStream, threadsPerBlock, sharedMemBytes, out var blocksPerSm,
                out var multiprocessors))
        {
            // The driver checked the dimensions, so the product is below 2^63 (LaunchLimits.CheckLaunch)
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

    // A query that fails or a stream that is being captured leaves the error of the launch as it is: the limit
    // cannot be known, and a wrong explanation would hide it
    private static bool TryQueryFit(IntPtr hfunc, IntPtr hStream, uint threadsPerBlock, uint sharedMemBytes,
        out int blocksPerSm, out int multiprocessors)
    {
        blocksPerSm = 0;
        multiprocessors = 0;
        if (CudaDriverApi.cuStreamIsCapturing(hStream, out var captureStatus) != CUresult.CudaSuccess
            || captureStatus != CUstreamCaptureStatus.None)
        {
            return false;
        }

        return CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(out blocksPerSm, hfunc, (int)threadsPerBlock,
                sharedMemBytes) == CUresult.CudaSuccess
            && CudaDriverApi.cuCtxGetDevice(out var device) == CUresult.CudaSuccess
            && CudaDriverApi.cuDeviceGetAttribute(out multiprocessors,
                CudaDriverApi.CuDeviceAttribute.MultiprocessorCount, device) == CUresult.CudaSuccess;
    }
}

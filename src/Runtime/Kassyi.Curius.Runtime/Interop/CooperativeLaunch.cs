namespace Kassyi.Curius.Runtime.Interop;

/// <summary>The arguments of one <c>cuLaunchCooperativeKernel</c> call.</summary>
/// <param name="function">The kernel function.</param>
/// <param name="gridDimX">The number of blocks in x.</param>
/// <param name="gridDimY">The number of blocks in y.</param>
/// <param name="gridDimZ">The number of blocks in z.</param>
/// <param name="blockDimX">The number of threads per block in x.</param>
/// <param name="blockDimY">The number of threads per block in y.</param>
/// <param name="blockDimZ">The number of threads per block in z.</param>
/// <param name="sharedMemBytes">The dynamic shared memory of the launch, in bytes.</param>
/// <param name="stream">The stream of the launch.</param>
/// <param name="kernelParams">The addresses of the kernel arguments.</param>
internal readonly unsafe struct CooperativeLaunch(IntPtr function, uint gridDimX, uint gridDimY, uint gridDimZ,
    uint blockDimX, uint blockDimY, uint blockDimZ, uint sharedMemBytes, IntPtr stream, void** kernelParams)
{
    public IntPtr Stream => stream;

    public CUresult Run() => CudaDriverApi.cuLaunchCooperativeKernel(function, gridDimX, gridDimY, gridDimZ, blockDimX,
        blockDimY, blockDimZ, sharedMemBytes, stream, kernelParams);
}

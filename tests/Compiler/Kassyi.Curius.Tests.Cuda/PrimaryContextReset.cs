using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// The reset of the primary context of device 0 by another component of the process (<c>cudaDeviceReset</c>), for the
/// tests that run in a child process: Curius cannot be used after it.
/// </summary>
internal static class PrimaryContextReset
{
    /// <summary>Resets the primary context of device 0, which Curius uses as its global context.</summary>
    public static void Run()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxReset_v2(device));
    }
}

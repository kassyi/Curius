using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// Device functions with a barrier whose managed frames differ: an unsafe function has a struct frame that is passed by
/// pointer, and any other function a class. The kernels of another assembly call each from the other kind of method.
/// </summary>
public static partial class LibPointerFrame
{
    /// <summary>Keeps a pointer to its own stack block across the barrier, and returns <paramref name="v"/> + 1.</summary>
    [GpuDeviceFunction]
    public static unsafe int KeepBlock(int v)
    {
        int* block = stackalloc int[2];
        int* p = Same(block);
        p[1] = v;
        Gpu.SyncThreads();
        return block[1] + block[0] + 1;
    }

    /// <summary>Waits at the barrier, and returns <paramref name="v"/> + 1.</summary>
    [GpuDeviceFunction]
    public static int Wait(int v)
    {
        Gpu.SyncThreads();
        return v + 1;
    }

    [GpuDeviceFunction]
    private static unsafe int* Same(int* p) => p;
}

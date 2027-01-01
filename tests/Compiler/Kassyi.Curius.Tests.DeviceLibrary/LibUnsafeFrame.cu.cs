using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>Device functions whose managed frames another assembly holds: one is an unsafe struct, one a class
/// (#1253).</summary>
public static partial class LibUnsafeFrame
{
    /// <summary>Gives 10 * t + 7 + the next thread's t + 1, through a pointer to a local that its frame keeps.</summary>
    [GpuDeviceFunction]
    public static unsafe int WriteThroughPointer(int[] buffer, int tid)
    {
        int own = tid * 10;
        buffer[tid] = tid + 1;
        Gpu.SyncThreads();
        int* p = &own;
        *p += 7;
        return own + buffer[(tid + 1) % BlockDimension.X];
    }

    /// <summary>Gives 10 * t + the next thread's t + 1.</summary>
    [GpuDeviceFunction]
    public static int SafeAcrossBarrier(int[] buffer, int tid)
    {
        int own = tid * 10;
        buffer[tid] = tid + 1;
        Gpu.SyncThreads();
        return own + buffer[(tid + 1) % BlockDimension.X];
    }
}

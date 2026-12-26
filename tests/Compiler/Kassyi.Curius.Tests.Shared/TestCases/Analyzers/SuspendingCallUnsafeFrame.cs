using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

// Device functions whose managed frame is an unsafe struct (the class, the modifier or a block is unsafe) or a class
public static unsafe partial class UnsafeFrameOwner
{
    private struct Hidden
    {
        public int X;
    }

    [GpuDeviceFunction]
    internal static int InUnsafeClass(int[] data)
    {
        Gpu.SyncThreads();
        return data[0];
    }

    // The frame is private as well as unsafe
    [GpuDeviceFunction]
    internal static int HoldsPrivate(int[] data)
    {
        var hidden = new Hidden { X = data[0] };
        Gpu.SyncThreads();
        return hidden.X;
    }
}

public static partial class SafeFrameOwner
{
    [GpuDeviceFunction]
    internal static int Safe(int[] data)
    {
        Gpu.SyncThreads();
        return data[0];
    }

    [GpuDeviceFunction]
    internal static unsafe int UnsafeModifier(int[] data)
    {
        Gpu.SyncThreads();
        return data[0];
    }

    [GpuDeviceFunction]
    private static int PrivateUnsafeBlock(int[] data)
    {
        int value = data[0];
        unsafe
        {
            int* p = &value;
            *p += 1;
        }

        Gpu.SyncThreads();
        return value;
    }

    [GpuKernel]
    public static void CallerKernel(int[] data) => data[ThreadIndex.X] = PrivateUnsafeBlock(data);
}

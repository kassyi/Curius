#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

// Suspending calls between functions with an unsafe frame (a struct) and functions with a safe one (a class) on the
// managed path (#1253). Each function keeps a local across its barriers, so a frame that is lost or shared shows.

/// <summary>Device functions with a safe frame, and the kernels that call the unsafe ones.</summary>
public static partial class SafeFrameKernels
{
    /// <summary>Gives 100 * t + the next thread's t + 1.</summary>
    [GpuDeviceFunction]
    public static int Neighbour(int[] data, int t)
    {
        int own = t * 100;
        data[t] = t + 1;
        Gpu.SyncThreads();
        int next = data[(t + 1) % BlockDimension.X];
        Gpu.SyncThreads();
        return own + next;
    }

    [GpuDeviceFunction]
    public static int CallUnsafe(int[] data, int t) => UnsafeFrameKernels.Neighbour(data, t) + 1;

    /// <summary>The bits of the threads below 4 of <paramref name="mask"/>, which every thread of it calls.</summary>
    [GpuDeviceFunction]
    public static uint Ballot(uint mask, int t) => Warp.BallotSync(mask, t < 4);

    // An unsafe block alone makes the frame unsafe
    [GpuDeviceFunction]
    private static int WithUnsafeBlock(int[] data, int t)
    {
        int kept = t + 5;
        unsafe
        {
            int* p = &kept;
            *p += 1;
        }

        data[t] = kept;
        Gpu.SyncThreads();
        return kept * 100 + data[(t + 1) % BlockDimension.X];
    }

    [GpuKernel]
    public static void SafeCallsUnsafeKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = UnsafeFrameKernels.Neighbour(data, t);
    }

    [GpuKernel]
    public static void SafeCallsPointerWriterKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = UnsafeFrameKernels.WritesThroughPointer(data, t);
    }

    [GpuKernel]
    public static void SafeCallsPrivateBlockKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = WithUnsafeBlock(data, t);
    }

    [GpuKernel]
    public static void SafeCallsUnsafeInLoopKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += UnsafeFrameKernels.WritesThroughPointer(data, t) + i;
        }

        o[t] = sum;
    }

    [GpuKernel]
    public static void SafeNestedKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = UnsafeFrameKernels.CallSafeThatCallsUnsafe(data, t);
    }

    [GpuKernel]
    public static void SafeCallsUnsafeBallotKernel(int[] o)
    {
        int t = ThreadIndex.X;
        if ((t & 1) == 0)
        {
            o[t] = (int)UnsafeFrameKernels.Ballot(0x55555555u, t);
        }
        else
        {
            o[t] = (int)Ballot(0xAAAAAAAAu, t);
        }
    }

    [GpuKernel]
    public static void SafeCallsLibraryUnsafeKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LibUnsafeFrame.WriteThroughPointer(data, t);
    }
}

/// <summary>Device functions with an unsafe frame, and the kernels that call the safe ones.</summary>
public static unsafe partial class UnsafeFrameKernels
{
    /// <summary>Gives 100 * t + the next thread's t + 1.</summary>
    [GpuDeviceFunction]
    public static int Neighbour(int[] data, int t)
    {
        int own = t * 100;
        data[t] = t + 1;
        Gpu.SyncThreads();
        int next = data[(t + 1) % BlockDimension.X];
        Gpu.SyncThreads();
        return own + next;
    }

    // The pointer is taken again after the barrier: one kept across it moves the function to the stack model (CURI0041)
    /// <summary>Gives 100 * t + 7 + the next thread's t + 1, through pointers to a local that its frame keeps.</summary>
    [GpuDeviceFunction]
    public static int WritesThroughPointer(int[] data, int t)
    {
        int own = t * 100;
        int* before = &own;
        *before += 3;
        data[t] = t + 1;
        Gpu.SyncThreads();
        int* after = &own;
        *after += 4;
        int next = data[(t + 1) % BlockDimension.X];
        Gpu.SyncThreads();
        return own + next;
    }

    [GpuDeviceFunction]
    public static int CallSafeThatCallsUnsafe(int[] data, int t) => SafeFrameKernels.CallUnsafe(data, t) + 1;

    /// <summary>The bits of the threads below 4 of <paramref name="mask"/>, which every thread of it calls.</summary>
    [GpuDeviceFunction]
    public static uint Ballot(uint mask, int t) => Warp.BallotSync(mask, t < 4);

    [GpuKernel]
    public static void UnsafeCallsSafeKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = SafeFrameKernels.Neighbour(data, t);
    }

    [GpuKernel]
    public static void UnsafeCallsSafeInLoopKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += SafeFrameKernels.Neighbour(data, t) + i;
        }

        o[t] = sum;
    }

    [GpuKernel]
    public static void UnsafeNestedKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = SafeFrameKernels.CallUnsafe(data, t);
    }

    [GpuKernel]
    public static void UnsafeCallsSafeBallotKernel(int[] o)
    {
        int t = ThreadIndex.X;
        if ((t & 1) == 0)
        {
            o[t] = (int)SafeFrameKernels.Ballot(0x55555555u, t);
        }
        else
        {
            o[t] = (int)Ballot(0xAAAAAAAAu, t);
        }
    }

    [GpuKernel]
    public static void UnsafeCallsLibraryKernel(int[] data, int[] other, int[] o)
    {
        int t = ThreadIndex.X;
        int first = LibUnsafeFrame.WriteThroughPointer(data, t);
        o[t] = first * 1000 + LibUnsafeFrame.SafeAcrossBarrier(other, t);
    }
}

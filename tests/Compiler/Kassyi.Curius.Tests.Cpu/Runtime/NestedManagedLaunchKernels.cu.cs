#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// A static constructor runs once per process, so each test of NestedManagedLaunchTests owns a class whose static
// constructor launches a kernel (NestedManagedLaunchState.cs), and no other test touches that class. A device function
// cannot read a static field (CURI0065), so the outer kernels reach their class through a device function

/// <summary>The kernel of the class whose static field initializer launches it (NestedManagedLaunchState.cs).</summary>
[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedSameClassKernels
{
    [GpuKernel]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid + 1;
    }
}

/// <summary>The kernels that the static constructors of the helper classes launch from inside another launch.</summary>
[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedInnerKernels
{
    // Shared memory and a barrier, and a grid and block size of its own
    [GpuKernel]
    public static void RotateKernel(int[] values)
    {
        var shared = new SharedMemory<int>(8);
        int tid = ThreadIndex.X;
        shared[tid] = 1000 + tid;
        Gpu.SyncThreads();
        values[BlockIndex.X * BlockDimension.X + tid] = shared[(tid + 1) % BlockDimension.X];
    }

    [GpuKernel]
    public static void ActiveMaskKernel(uint[] masks)
    {
        masks[ThreadIndex.X] = Warp.ActiveMask();
    }

    [GpuKernel]
    public static void DivideKernel(int[] values, int divisor)
    {
        values[ThreadIndex.X] = 1 / divisor;
    }
}

/// <summary>The device functions whose classes launch a kernel from their static constructors.</summary>
[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedLaunchingHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedThrowingHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedMaskHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

/// <summary>
/// The outer kernels: each calls the device function that triggers the static constructor of its helper class, then
/// reads every coordinate of its own thread. The value is <c>10 * BlockIndex + 100 * GridDimension +
/// 1000 * BlockDimension</c> plus what the kernel adds.
/// </summary>
[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedOuterKernels
{
    [GpuKernel]
    public static void SharedMemoryOuterKernel(int[] values)
    {
        var shared = new SharedMemory<int>(8);
        int tid = ThreadIndex.X;
        shared[tid] = tid;
        Gpu.SyncThreads();
        int touched = NestedLaunchingHelper.Touch(0);
        Gpu.SyncThreads();
        int at = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        values[at] = touched + shared[(tid + 1) % BlockDimension.X] + 10 * BlockIndex.X + 100 * GridDimension.X +
            1000 * BlockDimension.X;
    }

    [GpuKernel]
    public static void ThrowingOuterKernel(int[] values)
    {
        int touched = NestedThrowingHelper.Touch(0);
        values[BlockIndex.X * BlockDimension.X + ThreadIndex.X] = touched + 10 * BlockIndex.X +
            100 * GridDimension.X + 1000 * BlockDimension.X;
    }

    [GpuKernel]
    public static void MaskOuterKernel(int[] values)
    {
        int touched = NestedMaskHelper.Touch(0);
        values[BlockIndex.X * BlockDimension.X + ThreadIndex.X] = touched + 10 * BlockIndex.X +
            100 * GridDimension.X + 1000 * BlockDimension.X;
    }
}

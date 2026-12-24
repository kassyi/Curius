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

/// <summary>A kernel that the explicit static constructor of its own class launches.</summary>
[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedCSharpConstructorKernels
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

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedSaltHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedFailingGridHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedModeHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedSecondLevelHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

[SkipSnapshotConsistency("Verified by NestedManagedLaunchTests")]
public static partial class NestedThirdLevelHelper
{
    [GpuDeviceFunction]
    public static int Touch(int x) => x;
}

/// <summary>
/// A struct whose constructor declares shared memory, one region per type argument. <c>Value</c> is what the region
/// held before. The type argument is part of the key of the region, which a nested launch must not lose.
/// </summary>
public struct NestedSalted<T>
    where T : unmanaged
{
    public int Value;

    public NestedSalted(int mode, int seed)
    {
        int touched = 0;
        if (mode == 1)
        {
            touched = NestedSaltHelper.Touch(0);
        }

        if (mode == 2)
        {
            touched = NestedFailingGridHelper.Touch(0);
        }

        var shared = new SharedMemory<int>(1);
        Value = shared[0] + touched;
        shared[0] = seed;
    }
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

    // The float region holds 77 and the int region 11 when the third constructor triggers the static constructor
    [GpuKernel]
    public static void SaltOuterKernel(int[] values, int mode)
    {
        var writeFloat = new NestedSalted<float>(0, 77);
        var writeInt = new NestedSalted<int>(0, 11);
        var readFloat = new NestedSalted<float>(mode, 22);
        var readInt = new NestedSalted<int>(0, 33);
        values[0] = readFloat.Value;
        values[1] = readInt.Value;
    }

    [GpuKernel]
    public static void ModeOuterKernel(int[] values)
    {
        int touched = NestedModeHelper.Touch(0);
        values[BlockIndex.X * BlockDimension.X + ThreadIndex.X] = touched + 10 * BlockIndex.X +
            100 * GridDimension.X + 1000 * BlockDimension.X;
    }

    // The first of three launches, each started from inside the one before
    [GpuKernel]
    public static void FirstLevelKernel(int[] values)
    {
        int touched = NestedSecondLevelHelper.Touch(0);
        values[BlockIndex.X * BlockDimension.X + ThreadIndex.X] = touched + 10 * BlockIndex.X +
            100 * GridDimension.X + 1000 * BlockDimension.X;
    }

    [GpuKernel]
    public static void SecondLevelKernel(int[] values)
    {
        int touched = NestedThirdLevelHelper.Touch(0);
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

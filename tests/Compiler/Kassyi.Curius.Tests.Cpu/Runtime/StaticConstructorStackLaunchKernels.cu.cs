#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// A static constructor runs once per process, so each test of StaticConstructorStackLaunchTests owns a class whose
// static constructor or static field initializer launches its kernel (StaticConstructorStackLaunchState.cs), and no
// other test touches that class. Each kernel runs on the managed stack model: its GPU threads run on worker threads,
// while the thread that started the initialization of the class waits for the launch to end

/// <summary>
/// A kernel that asks for the stack model, launched from the explicit static constructor of its class.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class StackConstructorKernels
{
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        Gpu.SyncThreads();
        values[tid] = tid + 1;
    }
}

/// <summary>The same kernel with one GPU thread, launched from the explicit static constructor of its class.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class StackConstructorOneThreadKernels
{
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        Gpu.SyncThreads();
        values[tid] = tid + 1;
    }
}

/// <summary>
/// A kernel that the managed path runs on the stack model by itself: a ref local that is bound again holds across the
/// barrier. Launched from the explicit static constructor of its class.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class HeldRefConstructorKernels
{
    [GpuKernel]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        int x = tid;
        int y = tid;
        ref int r = ref x;
        r = ref y;
        r += 1;
        Gpu.SyncThreads();
        values[tid] = y;
    }
}

/// <summary>The kernel of <see cref="HeldRefConstructorKernels"/>, launched from a static field initializer.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class HeldRefInitializerKernels
{
    [GpuKernel]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        int x = tid;
        int y = tid;
        ref int r = ref x;
        r = ref y;
        r += 1;
        Gpu.SyncThreads();
        values[tid] = y;
    }
}

/// <summary>A kernel that asks for the stack model, launched from the initializer of a static property.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class StackPropertyInitializerKernels
{
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        Gpu.SyncThreads();
        values[tid] = tid + 1;
    }
}

/// <summary>
/// A stack-model kernel that reads its array through a private device function of its own class after the barrier,
/// launched from the explicit static constructor of the class.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class OwnFunctionConstructorKernels
{
    [GpuDeviceFunction]
    private static int Load(int[] values, int index) => values[index] + 1;

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid;
        Gpu.SyncThreads();
        values[tid] = Load(values, tid);
    }
}

/// <summary>
/// A stack-model kernel that reads its array through an internal device function of its own class after the barrier,
/// launched from a static field initializer.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class OwnFunctionInitializerKernels
{
    [GpuDeviceFunction]
    internal static int Load(int[] values, int index) => values[index] + 1;

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid;
        Gpu.SyncThreads();
        values[tid] = Load(values, tid);
    }
}

/// <summary>A kernel that calls a device function of a class of another assembly with a static constructor.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class LibraryStaticConstructorKernels
{
    [GpuKernel]
    public static void LoadKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = LibStaticConstructor.Load(values, tid);
    }
}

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

/// <summary>A stack-model kernel that reads its array through a function of an extension block of its own class,
/// launched from the explicit static constructor of the class.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class BlockFunctionConstructorKernels
{
    extension(int)
    {
        [GpuDeviceFunction]
        public static int LoadInConstructor(int[] values, int index) => values[index] + 1;
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid;
        Gpu.SyncThreads();
        values[tid] = int.LoadInConstructor(values, tid);
    }
}

/// <summary>The same kernel, launched from a static field initializer.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class BlockFunctionInitializerKernels
{
    extension(int)
    {
        [GpuDeviceFunction]
        public static int LoadInInitializer(int[] values, int index) => values[index] + 1;
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid;
        Gpu.SyncThreads();
        values[tid] = int.LoadInInitializer(values, tid);
    }
}

/// <summary>A stack-model kernel whose function of an extension block of its own class waits at the barrier, launched from
/// the explicit static constructor of the class.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class BlockWaitConstructorKernels
{
    extension(int)
    {
        [GpuDeviceFunction]
        public static int WaitInConstructor(int value)
        {
            Gpu.SyncThreads();
            return value + 1;
        }
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = int.WaitInConstructor(tid);
    }
}

/// <summary>Kernels that call functions of extension blocks of classes of another assembly.</summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class LibraryBlockKernels
{
    [GpuKernel]
    public static void LoadKernel(int[] values, int[] source)
    {
        values[0] = int.LoadPlain(source, 0);
        values[1] = int.LoadInitializer(source, 0);
        values[2] = int.LoadConstructor(source, 0);
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void WaitKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        int plain = int.WaitPlain(tid);
        int initializer = int.WaitInitializer(tid);
        int constructor = int.WaitConstructor(tid);
        values[tid] = plain * 100 + initializer * 10 + constructor;
    }
}

/// <summary>A value whose addition is a function of a class without static initialization.</summary>
public struct InnerMacroValue
{
    public int Value;

    [GpuOperatorMacro(typeof(InnerMacroFunctions), "AddInner")]
    public static InnerMacroValue operator +(InnerMacroValue a, InnerMacroValue b) => throw new GpuOnlyException();
}

/// <summary>The target of the operator macro of <see cref="InnerMacroValue"/>.</summary>
public static partial class InnerMacroFunctions
{
    [GpuDeviceFunction]
    public static void AddInner(ref InnerMacroValue result, InnerMacroValue a, InnerMacroValue b) =>
        result.Value = a.Value + b.Value;
}

/// <summary>A value whose addition is a private function of an extension block.</summary>
public struct BlockMacroValue
{
    public int Value;

    [GpuOperatorMacro(typeof(BlockMacroConstructorKernels), "AddValues")]
    public static BlockMacroValue operator +(BlockMacroValue a, BlockMacroValue b) => throw new GpuOnlyException();
}

/// <summary>
/// A stack-model kernel that calls a private function of an extension block of its own class through an operator macro,
/// launched from the explicit static constructor of the class.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticConstructorStackLaunchTests")]
public static partial class BlockMacroConstructorKernels
{
    extension(int)
    {
        // The macro in the body gives the function a managed version, which the kernel's macro must name where it is
        [GpuDeviceFunction]
        private static void AddValues(ref BlockMacroValue result, BlockMacroValue a, BlockMacroValue b)
        {
            InnerMacroValue left = default;
            left.Value = a.Value;
            InnerMacroValue right = default;
            right.Value = b.Value;
            InnerMacroValue sum = default;
            sum = left + right;
            result.Value = sum.Value;
        }
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        BlockMacroValue a = default;
        a.Value = tid;
        BlockMacroValue one = default;
        one.Value = 1;
        BlockMacroValue sum = default;
        Gpu.SyncThreads();
        sum = a + one;
        values[tid] = sum.Value;
    }
}

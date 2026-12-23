using Kassyi.Curius.Core;
#if CURIUS_CUDA || CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
#endif

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The members of <see cref="ManagedMemberCopyKernels"/> and <see cref="ManagedMemberStopKernels"/> in kernels that the
/// CPU paths run on stacks. A build without native stacks cannot compile them.
/// </summary>
[SkipSnapshotConsistency("Compiled only where the CPU paths have stacks")]
public static partial class ManagedMemberStackKernels
{
#if CURIUS_CUDA || CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    // A copied Dispose; the span lives across the barrier
    [GpuKernel]
    public static void UsingKernel(int[] result)
    {
        Span<int> view = result;
        {
            using var scope = new MemberCopyScope(result, ThreadIndex.X, 3);
        }

        Gpu.SyncThreads();
        view[2 + ThreadIndex.X] = view[1 - ThreadIndex.X] + ThreadIndex.X;
    }

    // A constructor that has no copy, which stops the managed launch
    [GpuKernel]
    public static void ConstructorKernel(int[] result)
    {
        Span<int> view = result;
        Gpu.SyncThreads();
        view[ThreadIndex.X] = new MemberStopBox(3).V;
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void ConstructorAttributeKernel(int[] result)
    {
        Gpu.SyncThreads();
        result[ThreadIndex.X] = new MemberStopBox(3).V;
    }

    [GpuDeviceFunction]
    private static void StoreBox(int[] result)
    {
        Span<int> view = result;
        Gpu.SyncThreads();
        view[ThreadIndex.X] = new MemberStopBox(3).V;
    }

    [GpuKernel]
    public static void ConstructorFunctionKernel(int[] result) => StoreBox(result);
#endif
}

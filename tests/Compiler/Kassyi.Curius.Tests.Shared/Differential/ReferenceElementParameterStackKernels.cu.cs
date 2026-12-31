using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Changes of an inline array whose elements contain a reference (<see cref="KeyedCursor"/>). A state machine cannot
/// keep them, so the kernel is built only where the CPU paths can run it on stacks.
/// </summary>
[SkipSnapshotConsistency("Built only where the CPU paths can run the kernels on stacks, and on CUDA")]
public static partial class ReferenceElementParameterStackKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    public const int ChangeFormCount = 11;

    [GpuKernel]
    public static void ChangeElementsKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t * ChangeFormCount] = ChangedKey(data, 0);
        o[t * ChangeFormCount + 1] = ChangedKey(data, 1);
        o[t * ChangeFormCount + 2] = ChangedKey(data, 1 + t % 2);
        o[t * ChangeFormCount + 3] = ChangedByTheCallee(data, 0);
        o[t * ChangeFormCount + 4] = ChangedByTheCallee(data, 1);
        o[t * ChangeFormCount + 5] = ChangedByTheCallee(data, 1 + t % 2);
        o[t * ChangeFormCount + 6] = ChangedByALaterArgument(data, 0);
        o[t * ChangeFormCount + 7] = ChangedByALaterArgument(data, 1 + t % 2);
        o[t * ChangeFormCount + 8] = ChangedThroughAFunction(data, 1 + t % 2);
        o[t * ChangeFormCount + 9] = ChangedInFrontOfACall(data, 0);
        o[t * ChangeFormCount + 10] = ChangedInFrontOfACall(data, 1 + t % 2);
    }

    // 5, 9, whichever element it is
    [GpuDeviceFunction]
    private static int ChangedKey(KeyedCursor c, int i)
    {
        int before = c.Items[i].Key;
        c.Items[i].Key = 9;
        Gpu.SyncThreads();
        return before * 10 + c.Items[i].Key;
    }

    // The callee reads its copy, and the variable has the 9: 5, 9
    [GpuDeviceFunction]
    private static int ChangedByTheCallee(KeyedCursor c, int i)
    {
        int read = WriteAndRead(ref c.Items[i].Key, c, i);
        return read * 10 + c.Items[i].Key;
    }

    // 55, 9
    [GpuDeviceFunction]
    private static int ChangedByALaterArgument(KeyedCursor c, int i)
    {
        int read = ReferenceElementParameterKernels.ReadTwice(c, c.Items[i].Key = 9, i);
        return read * 10 + c.Items[i].Key;
    }

    [GpuDeviceFunction]
    private static ref int KeyOf(ref KeyedDataArray items, int i)
    {
        return ref items[i].Key;
    }

    // 5, 9
    [GpuDeviceFunction]
    private static int ChangedThroughAFunction(KeyedCursor c, int i)
    {
        int before = c.Items[i].Key;
        KeyOf(ref c.Items, i) = 9;
        Gpu.SyncThreads();
        return before * 10 + c.Items[i].Key;
    }

    // The statement changes the element, then waits: 9, 9
    [GpuDeviceFunction]
    private static int ChangedInFrontOfACall(KeyedCursor c, int i) =>
        Add(c.Items[i].Key = 9, Wait(0)) * 10 + c.Items[i].Key;

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Add(int a, int b) => a + b;

    [GpuDeviceFunction]
    private static int WriteAndRead(ref int p, KeyedCursor x, int i)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Items[i].Key;
    }
#endif
}

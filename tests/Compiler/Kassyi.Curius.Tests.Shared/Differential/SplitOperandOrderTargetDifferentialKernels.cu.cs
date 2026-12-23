using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels whose deconstruction has a split point (a warp shuffle) in the value or in a later target: C# evaluates the
/// parts of every target (the array and the index of an element) from left to right before the value, and stores
/// after it, so a value that reassigns the array or the index does not move the element. Every shuffle reads the
/// calling lane, so the C# of each lane alone defines the result. Each kernel has a twin that reads
/// <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models.
/// </summary>
public static partial class SplitOperandOrderTargetDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    // The value reassigns the array of the target: result[t] gets the 5 and the log keeps its 0
    [GpuKernel]
    public static void ArrayDeconstructionTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = result;
        int x;
        (arr[t], x) = ((arr = log)[t] + Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    [GpuKernel]
    public static void ArrayDeconstructionTargetWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = result;
        int x;
        (arr[t], x) = ((arr = log)[t] + Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    // The value reassigns the index of the target: result[t] gets the 5, result[t + 32] keeps its 0
    [GpuKernel]
    public static void IndexDeconstructionTargetKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (result[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] += x - 1;
    }

    [GpuKernel]
    public static void IndexDeconstructionTargetWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (result[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] += x - 1;
    }

    // The split is in the index of a later target, which also writes the index of the first one: a[t] gets the 1
    // (the old i), b[t] gets the 2 (every lane reads its own lane), and i ends as t + 1
    [GpuKernel]
    public static void LaterTargetSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i], b[Warp.ShuffleSync(Full, i++, t)]) = (1, 2);
        result[t] = i;
    }

    [GpuKernel]
    public static void LaterTargetSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i], b[Warp.ShuffleSync(Full, i++, t)]) = (1, 2);
        result[t] = i;
    }

    // The index of the target reassigns the array of the same target: C# reads the array before the index
    [GpuKernel]
    public static void OwnIndexWritesArrayTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = result;
        int x;
        (arr[(arr = log)[t] + t], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    [GpuKernel]
    public static void OwnIndexWritesArrayTargetWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = result;
        int x;
        (arr[(arr = log)[t] + t], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        log[t] += x - 1;
    }

    // The same with the split in that index: the array is read before the split, not only before the value
    [GpuKernel]
    public static void OwnIndexSplitsTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = result;
        int x;
        (arr[Warp.ShuffleSync(Full, (arr = log)[t], t) + t], x) = (5, 1);
        log[t] += x - 1;
    }

    [GpuKernel]
    public static void OwnIndexSplitsTargetWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = result;
        int x;
        (arr[Warp.ShuffleSync(Full, (arr = log)[t], t) + t], x) = (5, 1);
        log[t] += x - 1;
    }

    // The inner index of the target writes the outer one: matrix[0][1] gets the 5, matrix[1][1] keeps its 0
    [GpuKernel]
    public static void InnerIndexWritesOuterTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        AliasOuter2 matrix = default;
        int i = 0;
        int x;
        (matrix[i][(i = 1) * 0 + 1], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] = matrix[0][1] + x - 1;
        log[t] = matrix[1][1];
    }

    [GpuKernel]
    public static void InnerIndexWritesOuterTargetWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        AliasOuter2 matrix = default;
        int i = 0;
        int x;
        (matrix[i][(i = 1) * 0 + 1], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        result[t] = matrix[0][1] + x - 1;
        log[t] = matrix[1][1];
    }

    // The outer index of the target reassigns the array that the inner access reads: result[t][1] gets the 5, and
    // log[t][1] keeps its 0
    // mutant: SpilledArguments.PartsAfter without the parts that follow the inner access stores the 5 into the log
    [GpuKernel]
    public static void OuterIndexWritesInnerArrayTargetKernel(AliasInline4[] log, AliasInline4[] result)
    {
        int t = ThreadIndex.X;
        AliasInline4[] arr = result;
        int x;
        (arr[t][(arr = log)[t][0] + 1], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        log[t][1] += x - 1;
    }

    [GpuKernel]
    public static void OuterIndexWritesInnerArrayTargetWithMaskKernel(AliasInline4[] log, AliasInline4[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        AliasInline4[] arr = result;
        int x;
        (arr[t][(arr = log)[t][0] + 1], x) = (Warp.ShuffleSync(Full, 5, 0), 1);
        log[t][1] += x - 1;
    }

    // Targets that are locals: nothing to evaluate before the value, so the order cannot show
    [GpuKernel]
    public static void LocalTargetsKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        (x, y) = (Warp.ShuffleSync(Full, t, t), 2);
        result[t] = x * 10 + y;
    }
    // [WHY] The state machine leaves a reference target in place; a later target with a split must not be
    // evaluated before it. Every shuffle reads the calling lane, so result[t] ends as t + 1 in each kernel

    // A reference target writes the index of a later target that holds a split: a[t] gets the 3, b[t + 1] the 1
    [GpuKernel]
    public static void RefCallBeforeLaterSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Element(a, i++), b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefCallBeforeLaterSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Element(a, i++), b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    // The same with a target without a split between them: a[t] gets the 3, b[t + 1] the 1, a[t + 32] the 7
    [GpuKernel]
    public static void RefCallBeforePlainAndSplitTargetsKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Element(a, i++), b[i * 1], a[t + 32 + Warp.ShuffleSync(Full, 0, t)]) = (3, 1, 7);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefCallBeforePlainAndSplitTargetsWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Element(a, i++), b[i * 1], a[t + 32 + Warp.ShuffleSync(Full, 0, t)]) = (3, 1, 7);
        result[t] = i;
    }

    // A field of a reference target: cells[t].F gets the 3, b[t + 1] the 1
    [GpuKernel]
    public static void RefCallFieldBeforeLaterSplitKernel(RefTargetCell[] cells, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (CellAt(cells, i++).F, b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefCallFieldBeforeLaterSplitWithMaskKernel(RefTargetCell[] cells, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (CellAt(cells, i++).F, b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    // A ref conditional target whose condition writes the index of a later target: a[t] gets the 3, b[t + 1] the 1
    [GpuKernel]
    public static void RefConditionalBeforeLaterSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        ((i++ >= 0 ? ref a[t] : ref b[t]), b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefConditionalBeforeLaterSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        ((i++ >= 0 ? ref a[t] : ref b[t]), b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    // The later split is a call that reaches a barrier: a[t] gets the 3, b[t + 1] the 1
    [GpuKernel]
    public static void RefCallBeforeLaterBarrierKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Element(a, i++), b[i + BarrierThenReturn(0)]) = (3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefCallBeforeLaterBarrierWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Element(a, i++), b[i + BarrierThenReturn(0)]) = (3, 1);
        result[t] = i;
    }

    // An element target before the reference: a[t] gets the 2, a[t + 32] the 3, b[t + 1] the 1
    [GpuKernel]
    public static void RefCallAfterElementBeforeLaterSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i], Element(a, 32 + i++), b[i + Warp.ShuffleSync(Full, 0, t)]) = (2, 3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void RefCallAfterElementBeforeLaterSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i], Element(a, 32 + i++), b[i + Warp.ShuffleSync(Full, 0, t)]) = (2, 3, 1);
        result[t] = i;
    }

    // A null-forgiving target is the variable it encloses: its index is evaluated before the value and the later
    // target, so a[t] gets the 3 and b[t + 1] the 1
    [GpuKernel]
    public static void NullForgivingElementBeforeLaterTargetKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i++]!, b[i]) = (Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingElementBeforeLaterTargetWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i++]!, b[i]) = (Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    // The same with parentheses inside the null-forgiving operator
    [GpuKernel]
    public static void ParenthesizedNullForgivingElementBeforeLaterTargetKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        ((a[i++])!, b[i]) = (Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void ParenthesizedNullForgivingElementBeforeLaterTargetWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        ((a[i++])!, b[i]) = (Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    // The value writes the index of a null-forgiving target after C# has read it: a[t] gets the 3
    [GpuKernel]
    public static void NullForgivingElementBeforeValueWriteKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i]!, b[t + 1]) = ((i += 1) * 0 + Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingElementBeforeValueWriteWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i]!, b[t + 1]) = ((i += 1) * 0 + Warp.ShuffleSync(Full, 3, t), 1);
        result[t] = i;
    }

    // A null-forgiving target before a later target with a split: a[t] gets the 3, b[t + 1] the 1
    [GpuKernel]
    public static void NullForgivingElementBeforeLaterSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (a[i++]!, b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingElementBeforeLaterSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (a[i++]!, b[i + Warp.ShuffleSync(Full, 0, t)]) = (3, 1);
        result[t] = i;
    }

    // A null-forgiving ref argument is the variable it encloses: its index is evaluated before the split of the later
    // argument, so a[t] gets the 3
    [GpuKernel]
    public static void NullForgivingRefArgumentBeforeSplitKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        Store(ref a[i++]!, Warp.ShuffleSync(Full, 3, t) + i - t - 1);
        b[i] = 1;
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingRefArgumentBeforeSplitWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        Store(ref a[i++]!, Warp.ShuffleSync(Full, 3, t) + i - t - 1);
        b[i] = 1;
        result[t] = i;
    }

    // The same for a call that suspends: a resume must not evaluate the index again
    [GpuKernel]
    public static void NullForgivingRefArgumentOfSuspendingCallKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        StoreAfterBarrier(ref a[i++]!, 3);
        b[i] = 1;
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingRefArgumentOfSuspendingCallWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        StoreAfterBarrier(ref a[i++]!, 3);
        b[i] = 1;
        result[t] = i;
    }

    // An in parameter is given the variable without the keyword too: the callee reads the 3 that it stores in a[t]
    [GpuKernel]
    public static void NullForgivingInArgumentOfSuspendingCallKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        b[t + 1] = StoreAndRead(a[i++]!, a, t) - 2;
        result[t] = i;
    }

    [GpuKernel]
    public static void NullForgivingInArgumentOfSuspendingCallWithMaskKernel(int[] a, int[] b, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        b[t + 1] = StoreAndRead(a[i++]!, a, t) - 2;
        result[t] = i;
    }

    [GpuDeviceFunction]
    private static void Store(ref int target, int value) => target = value;

    [GpuDeviceFunction]
    private static void StoreAfterBarrier(ref int target, int value)
    {
        Gpu.SyncThreads();
        target = value;
    }

    [GpuDeviceFunction]
    private static int StoreAndRead(in int source, int[] array, int index)
    {
        Gpu.SyncThreads();
        array[index] = 3;
        return source;
    }

    [GpuDeviceFunction]
    private static ref int Element(int[] array, int index) => ref array[index];

    [GpuDeviceFunction]
    private static ref RefTargetCell CellAt(RefTargetCell[] cells, int index) => ref cells[index];

    [GpuDeviceFunction]
    private static int BarrierThenReturn(int value)
    {
        Gpu.SyncThreads();
        return value;
    }
}

/// <summary>A cell whose field a reference target selects.</summary>
public struct RefTargetCell
{
    public int F;
}

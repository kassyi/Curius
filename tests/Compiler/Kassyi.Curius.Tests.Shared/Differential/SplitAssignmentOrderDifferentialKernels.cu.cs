#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with a field that <c>??=</c> assigns and a setter that a deconstruction calls.</summary>
public struct SplitAssignmentCell
{
    public int? N;

    public int Doubled
    {
        set => N = value * 2;
    }
}

/// <summary>
/// A value with operator macros for <c>&amp;</c> and <c>|</c> and its own truth test: a negative one is false. The
/// operators are macros as a plain user-defined <c>&amp;</c> that the CPU lowering writes out of a split <c>&amp;&amp;</c>
/// does not reach the native C++ (C2678), a limit of its own outside these kernels.
/// </summary>
public struct SplitAssignmentTruth
{
    public int Value;

    public SplitAssignmentTruth(int value)
    {
        Value = value;
    }

    // Both operands show in the result, in their order
    [GpuOperatorMacro(typeof(SplitAssignmentOrderDifferentialKernels),
        nameof(SplitAssignmentOrderDifferentialKernels.TruthAnd))]
    public static SplitAssignmentTruth operator &(SplitAssignmentTruth left, SplitAssignmentTruth right) =>
        throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(SplitAssignmentOrderDifferentialKernels),
        nameof(SplitAssignmentOrderDifferentialKernels.TruthOr))]
    public static SplitAssignmentTruth operator |(SplitAssignmentTruth left, SplitAssignmentTruth right) =>
        throw new GpuOnlyException();

    public static bool operator true(SplitAssignmentTruth value) => value.Value >= 0;

    public static bool operator false(SplitAssignmentTruth value) => value.Value < 0;
}

/// <summary>
/// Kernels with a split point (a warp shuffle, a call that suspends) in a statement that the syntax passes of the CPU
/// lowering take apart: a deconstruction, a tuple literal, <c>??=</c> and an assignment of a user-defined
/// <c>&amp;&amp;</c>. C# evaluates the targets and the operands before the split first, whatever the operands after
/// them write. Every shuffle reads the calling lane and every barrier is reached by every thread, so the C# of each
/// thread alone defines the result. Each kernel has a twin that reads <c>Warp.ActiveMask()</c> first, which puts it on
/// the structured passes of the stack models.
/// </summary>
[SkipSnapshotConsistency("Value tests of an evaluation order; StackLoweringTests keeps the text of the lowering")]
public static partial class SplitAssignmentOrderDifferentialKernels
{
    private const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static void TruthAnd(ref SplitAssignmentTruth result, SplitAssignmentTruth left, SplitAssignmentTruth right)
    {
        result.Value = left.Value * 10 + right.Value;
    }

    [GpuDeviceFunction]
    public static void TruthOr(ref SplitAssignmentTruth result, SplitAssignmentTruth left, SplitAssignmentTruth right)
    {
        result.Value = left.Value * 100 + right.Value;
    }

    [GpuDeviceFunction]
    public static int StoreSync(int[] values, int i, int value)
    {
        values[i] = value;
        Gpu.SyncThreads();
        return 5;
    }

    [GpuDeviceFunction]
    public static ref int Slot(int[] values, int i) => ref values[i];

    [GpuDeviceFunction]
    public static int StoreElement(Span<int> values, int i, int value)
    {
        values[i] = value;
        return value;
    }

    [GpuDeviceFunction]
    public static int FillSpan(Span<int> values, int t)
    {
        int i = t;
        int x;
        (values[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        return x;
    }

    [GpuDeviceFunction]
    public static (int, int) PairOf(int t)
    {
        int p = 1;
        return (p, Warp.ShuffleSync(Full, p = 3, t));
    }

    [GpuDeviceFunction]
    public static int Combine((int First, int Second) pair) => pair.First * 10 + pair.Second;

    [GpuDeviceFunction]
    public static SplitAssignmentTruth MakeTruth(int value, int unused) => new(value);

    [GpuDeviceFunction]
    public static SplitAssignmentTruth SuspendTruth(int value)
    {
        Gpu.SyncThreads();
        return new SplitAssignmentTruth(value);
    }

    // The value reassigns the array of the target on the branch with the split: values[t] gets the 5
    [GpuKernel]
    public static void ConditionalValueWritesArrayKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = values;
        int x;
        (arr[t], x) = (t >= 0 ? (arr = result)[t] + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        result[t] = values[t] * 10 + x;
    }

    [GpuKernel]
    public static void ConditionalValueWritesArrayWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] arr = values;
        int x;
        (arr[t], x) = (t >= 0 ? (arr = result)[t] + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        result[t] = values[t] * 10 + x;
    }

    // The same with the index: values[t] gets the 5, values[t + 32] keeps its 0
    [GpuKernel]
    public static void ConditionalValueWritesIndexKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void ConditionalValueWritesIndexWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The split is the right operand of a &&, whose left operand writes the index
    [GpuKernel]
    public static void ShortCircuitValueWritesIndexKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = ((i += 32) >= 0 && Warp.ShuffleSync(Full, 5, t) == 5 ? 5 : 0, 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void ShortCircuitValueWritesIndexWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i], x) = ((i += 32) >= 0 && Warp.ShuffleSync(Full, 5, t) == 5 ? 5 : 0, 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // A ref conditional target before a later target with a shuffle, which writes nothing the selection reads: the
    // state machine names the selected element after the split, which gives the same place. values[t] or
    // values[t + 32] gets the 7, result[t] the 5
    [GpuKernel]
    public static void RefConditionalBeforeALaterTargetSplitKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = (t & 1) == 0;
        ((c ? ref values[t] : ref values[t + 32]), result[Warp.ShuffleSync(Full, t, t ^ 1) ^ 1]) = (7, 5);
        result[t] += (values[t] + values[t + 32]) * 10;
    }

    [GpuKernel]
    public static void RefConditionalBeforeALaterTargetSplitWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = (t & 1) == 0;
        ((c ? ref values[t] : ref values[t + 32]), result[Warp.ShuffleSync(Full, t, t ^ 1) ^ 1]) = (7, 5);
        result[t] += (values[t] + values[t + 32]) * 10;
    }

    // A target that a call selects before a later target with a barrier call, which writes values[t + 32] and reads
    // nothing that the selection writes: values[t] gets the 7, values[t + 32] the 1, result[t] the 5
    [GpuKernel]
    public static void RefCallBeforeALaterBarrierTargetKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        (Slot(values, t), result[t + StoreSync(values, t + 32, 1) - 5]) = (7, 5);
        result[t] += (values[t] + values[t + 32]) * 10;
    }

    [GpuKernel]
    public static void RefCallBeforeALaterBarrierTargetWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        (Slot(values, t), result[t + StoreSync(values, t + 32, 1) - 5]) = (7, 5);
        result[t] += (values[t] + values[t + 32]) * 10;
    }

    // The later element writes the variable that the earlier one reads: x is the 1
    [GpuKernel]
    public static void EarlierElementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void EarlierElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    // The later element is a call that writes the memory that the earlier one reads: x is the 0
    [GpuKernel]
    public static void EarlierElementInMemoryKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        (x, y) = (values[t], StoreSync(values, t, 7));
        result[t] = x * 100 + y * 10 + values[t];
    }

    [GpuKernel]
    public static void EarlierElementInMemoryWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        (x, y) = (values[t], StoreSync(values, t, 7));
        result[t] = x * 100 + y * 10 + values[t];
    }

    // The split is on one branch of the later element
    [GpuKernel]
    public static void ElementBeforeAConditionalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        (x, y) = (p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0);
        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void ElementBeforeAConditionalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        (x, y) = (p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0);
        result[t] = x * 100 + y * 10 + p;
    }

    // The element and the split are in a nested tuple, and an element after the split reads what it wrote
    [GpuKernel]
    public static void ElementOfANestedTupleKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        int z;
        ((x, y), z) = ((p, Warp.ShuffleSync(Full, p = 3, t)), p);
        result[t] = x * 100 + y * 10 + z;
    }

    [GpuKernel]
    public static void ElementOfANestedTupleWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        int z;
        ((x, y), z) = ((p, Warp.ShuffleSync(Full, p = 3, t)), p);
        result[t] = x * 100 + y * 10 + z;
    }

    // The split is in a nested tuple after the element
    [GpuKernel]
    public static void ElementBeforeANestedTupleKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        int z;
        (x, (y, z)) = (p, (p, Warp.ShuffleSync(Full, p = 3, t)));
        result[t] = x * 100 + y * 10 + z;
    }

    [GpuKernel]
    public static void ElementBeforeANestedTupleWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        int z;
        (x, (y, z)) = (p, (p, Warp.ShuffleSync(Full, p = 3, t)));
        result[t] = x * 100 + y * 10 + z;
    }

    // The tuple literal is a branch of a conditional
    [GpuKernel]
    public static void ElementsOfAConditionalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        (x, y) = t >= 0 ? (p, Warp.ShuffleSync(Full, p = 3, t)) : (0, 0);
        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void ElementsOfAConditionalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        (x, y) = t >= 0 ? (p, Warp.ShuffleSync(Full, p = 3, t)) : (0, 0);
        result[t] = x * 100 + y * 10 + p;
    }

    // The tuple literal is converted as a whole
    [GpuKernel]
    public static void ElementsUnderACastKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        (x, y) = ((int, int))(p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void ElementsUnderACastWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        (x, y) = ((int, int))(p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    // var (x, y) has no target to evaluate, but its value has elements
    [GpuKernel]
    public static void ElementsOfADeclarationKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void ElementsOfADeclarationWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        var (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = x * 100 + y * 10 + p;
    }

    // The tuple literal is stored as a tuple
    [GpuKernel]
    public static void ElementsOfATupleLocalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        (int First, int Second) pair = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = pair.First * 100 + pair.Second * 10 + p;
    }

    [GpuKernel]
    public static void ElementsOfATupleLocalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        (int First, int Second) pair = (p, Warp.ShuffleSync(Full, p = 3, t));
        result[t] = pair.First * 100 + pair.Second * 10 + p;
    }

    // The tuple literal is returned by a device function that splits
    [GpuKernel]
    public static void ElementsOfAReturnedTupleKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        (int First, int Second) pair = PairOf(t);
        result[t] = pair.First * 10 + pair.Second;
    }

    [GpuKernel]
    public static void ElementsOfAReturnedTupleWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        (int First, int Second) pair = PairOf(t);
        result[t] = pair.First * 10 + pair.Second;
    }

    // The tuple literal is an argument of a call
    [GpuKernel]
    public static void ElementsOfAnArgumentKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Combine((p, Warp.ShuffleSync(Full, p = 3, t)));
    }

    [GpuKernel]
    public static void ElementsOfAnArgumentWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Combine((p, Warp.ShuffleSync(Full, p = 3, t)));
    }

    // The same with the split on one branch of the later element
    [GpuKernel]
    public static void ElementOfAnArgumentBeforeAConditionalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Combine((p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0));
    }

    [GpuKernel]
    public static void ElementOfAnArgumentBeforeAConditionalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Combine((p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0));
    }

    // The tuple literal is the left operand of a ==, which compares after both are evaluated
    [GpuKernel]
    public static void ElementsOfAComparedTupleKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = (p, Warp.ShuffleSync(Full, p = 3, t)) == (1, 3) ? 1 : 0;
    }

    [GpuKernel]
    public static void ElementsOfAComparedTupleWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = (p, Warp.ShuffleSync(Full, p = 3, t)) == (1, 3) ? 1 : 0;
    }

    // The same with x! around both targets and the array of the later one, whose shuffle runs after the i++ of the
    // selection: values[t] gets the 7, result[t] the 5
    [GpuKernel]
    public static void NullForgivingRefCallBeforeALaterSplitTargetKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Slot(values, i++)!, result![i + Warp.ShuffleSync(Full, -1, t)]!) = (7, 5);
        result[t] += values[t] * 10;
    }

    [GpuKernel]
    public static void NullForgivingRefCallBeforeALaterSplitTargetWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Slot(values, i++)!, result![i + Warp.ShuffleSync(Full, -1, t)]!) = (7, 5);
        result[t] += values[t] * 10;
    }

    // The shuffle writes the variable that stands before it in the index, which the selection leaves alone: the index
    // is the t before, so result[t] gets the 5
    [GpuKernel]
    public static void IndexWritesIndexAfterRefCallTargetKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Slot(values, t), result[i + Warp.ShuffleSync(Full, (i += 32) * 0, t)]) = (7, 5);
        result[t] += values[t] * 10 + (i - t - 32);
    }

    [GpuKernel]
    public static void IndexWritesIndexAfterRefCallTargetWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Slot(values, t), result[i + Warp.ShuffleSync(Full, (i += 32) * 0, t)]) = (7, 5);
        result[t] += values[t] * 10 + (i - t - 32);
    }

    // A tuple literal inside x!: its first element is the 1 before
    [GpuKernel]
    public static void NullForgivingTupleKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x;
        int y;
        (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t))!;
        result[t] = x * 10 + y;
    }

    [GpuKernel]
    public static void NullForgivingTupleWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x;
        int y;
        (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t))!;
        result[t] = x * 10 + y;
    }

    // A left operand reads the variable that the later element writes: it is the 1 before
    [GpuKernel]
    public static void ElementsAfterAnOperandKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = p * 100 + Combine((p, Warp.ShuffleSync(Full, p = 3, t)));
    }

    [GpuKernel]
    public static void ElementsAfterAnOperandWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = p * 100 + Combine((p, Warp.ShuffleSync(Full, p = 3, t)));
    }

    // A left operand reads the index that the target of the later assignment increments: it reads the 3, the value
    // the 4, so result[t] is 3 * 100 + 4
    [GpuKernel]
    public static void AssignmentAfterAnOperandKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 3;
        result[t] = i * 100 + (values[t + i++] = Warp.ShuffleSync(Full, i, t));
    }

    [GpuKernel]
    public static void AssignmentAfterAnOperandWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 3;
        result[t] = i * 100 + (values[t + i++] = Warp.ShuffleSync(Full, i, t));
    }

    // The assignment is on the branch that the condition does not take: its target never increments i
    [GpuKernel]
    public static void AssignmentOnABranchNotTakenKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t < 0;
        int i = 3;
        result[t] = (c ? (values[t + i++] = Warp.ShuffleSync(Full, 5, t)) : 0) + i * 10;
    }

    [GpuKernel]
    public static void AssignmentOnABranchNotTakenWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t < 0;
        int i = 3;
        result[t] = (c ? (values[t + i++] = Warp.ShuffleSync(Full, 5, t)) : 0) + i * 10;
    }

    // A for initializer: the target is bound once
    [GpuKernel]
    public static void LoopInitializerKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int n = 0;
        int x;
        for ((values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1); n < 2; n++)
        {
            values[t + 32] += x;
        }

        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void LoopInitializerWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int n = 0;
        int x;
        for ((values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1); n < 2; n++)
        {
            values[t + 32] += x;
        }

        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // A for incrementor, which every iteration runs: the last one gives (3, 5)
    [GpuKernel]
    public static void LoopIncrementorKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x = 0;
        int y = 0;
        for (int n = 0; n < 2; (x, y) = (p, Warp.ShuffleSync(Full, p += 2, t)))
        {
            n++;
        }

        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void LoopIncrementorWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x = 0;
        int y = 0;
        for (int n = 0; n < 2; (x, y) = (p, Warp.ShuffleSync(Full, p += 2, t)))
        {
            n++;
        }

        result[t] = x * 100 + y * 10 + p;
    }

    // A switch section
    [GpuKernel]
    public static void SwitchSectionKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int x = 0;
        int y = 0;
        switch (values[t])
        {
            case 0:
                (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
                break;
            default:
                x = 9;
                break;
        }

        result[t] = x * 100 + y * 10 + p;
    }

    [GpuKernel]
    public static void SwitchSectionWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        int x = 0;
        int y = 0;
        switch (values[t])
        {
            case 0:
                (x, y) = (p, Warp.ShuffleSync(Full, p = 3, t));
                break;
            default:
                x = 9;
                break;
        }

        result[t] = x * 100 + y * 10 + p;
    }

    // A statement without braces has no list for the temporaries
    [GpuKernel]
    public static void EmbeddedStatementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x = 0;
        if (values[t] == 0)
            (values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        else
            x = 7;

        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void EmbeddedStatementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x = 0;
        if (values[t] == 0)
            (values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        else
            x = 7;

        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The target is null: the value runs
    [GpuKernel]
    public static void CoalesceOfNullKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = null;
        int k = 0;
        q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = q.Value * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceOfNullWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = null;
        int k = 0;
        q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = q.Value * 10 + k;
    }

    // The target is not null: neither the split nor the write of k runs
    [GpuKernel]
    public static void CoalesceOfAValueKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = 3;
        int k = 0;
        q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = q.Value * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceOfAValueWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = 3;
        int k = 0;
        q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = q.Value * 10 + k;
    }

    // The same with a call that suspends and writes memory
    [GpuKernel]
    public static void CoalesceOfAValueWithASuspendingCallKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = 3;
        q ??= StoreSync(values, t, 7);
        result[t] = q.Value * 10 + values[t];
    }

    [GpuKernel]
    public static void CoalesceOfAValueWithASuspendingCallWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = 3;
        q ??= StoreSync(values, t, 7);
        result[t] = q.Value * 10 + values[t];
    }

    // The value writes the index of the target: cells[t].N gets the 5, cells[t + 32].N stays null
    [GpuKernel]
    public static void CoalesceWritesIndexKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        cells[i].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    [GpuKernel]
    public static void CoalesceWritesIndexWithMaskKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        cells[i].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    // The same with the split on one branch of the value
    [GpuKernel]
    public static void CoalesceConditionalValueWritesIndexKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        cells[i].N ??= t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0;
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    [GpuKernel]
    public static void CoalesceConditionalValueWritesIndexWithMaskKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        cells[i].N ??= t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0;
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    // The index of the target splits, and so does the value, which writes the variable the index read
    [GpuKernel]
    public static void CoalesceTargetSplitsKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        cells[Warp.ShuffleSync(Full, i, t)].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    [GpuKernel]
    public static void CoalesceTargetSplitsWithMaskKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        cells[Warp.ShuffleSync(Full, i, t)].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    // The value writes the target itself: the store is not skipped
    [GpuKernel]
    public static void CoalesceValueWritesTargetKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = null;
        q ??= (int)(q = Warp.ShuffleSync(Full, 3, t)) + 4;
        result[t] = q.Value;
    }

    [GpuKernel]
    public static void CoalesceValueWritesTargetWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = null;
        q ??= (int)(q = Warp.ShuffleSync(Full, 3, t)) + 4;
        result[t] = q.Value;
    }

    // A for incrementor: the first iteration stores, the second one does not run the value
    [GpuKernel]
    public static void CoalesceLoopIncrementorKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = null;
        int k = 0;
        for (int n = 0; n < 2; q ??= (k += 1) + Warp.ShuffleSync(Full, 5, t))
        {
            n++;
        }

        result[t] = q.Value * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceLoopIncrementorWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = null;
        int k = 0;
        for (int n = 0; n < 2; q ??= (k += 1) + Warp.ShuffleSync(Full, 5, t))
        {
            n++;
        }

        result[t] = q.Value * 10 + k;
    }

    // A switch section
    [GpuKernel]
    public static void CoalesceSwitchSectionKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = 3;
        int k = 0;
        switch (values[t])
        {
            case 0:
                q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
                break;
            default:
                k = 7;
                break;
        }

        result[t] = q.Value * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceSwitchSectionWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = 3;
        int k = 0;
        switch (values[t])
        {
            case 0:
                q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
                break;
            default:
                k = 7;
                break;
        }

        result[t] = q.Value * 10 + k;
    }

    // A statement without braces
    [GpuKernel]
    public static void CoalesceEmbeddedStatementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int? q = 3;
        int k = 0;
        if (values[t] == 0)
            q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        else
            k = 7;

        result[t] = q.Value * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceEmbeddedStatementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int? q = 3;
        int k = 0;
        if (values[t] == 0)
            q ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        else
            k = 7;

        result[t] = q.Value * 10 + k;
    }

    // The left operand writes the index of the target: values[t] is 12, values[t + 32] keeps its 0
    [GpuKernel]
    public static void UserDefinedAndWritesIndexKernel(SplitAssignmentTruth[] truths, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        truths[i] = MakeTruth(1, i += 32) && SuspendTruth(2);
        result[t] = truths[t].Value * 100 + truths[t + 32].Value;
    }

    [GpuKernel]
    public static void UserDefinedAndWritesIndexWithMaskKernel(SplitAssignmentTruth[] truths, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        truths[i] = MakeTruth(1, i += 32) && SuspendTruth(2);
        result[t] = truths[t].Value * 100 + truths[t + 32].Value;
    }

    // A ref conditional that the split cannot change stays in place, and the index after it is read before the value
    // writes it: result[t] is the 1, values[t] the 2, values[t + 32] keeps its 0 and x is 5
    [GpuKernel]
    public static void RefConditionalBeforeAnIndexTheValueWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t >= 0;
        int i = t;
        int x;
        ((c ? ref result[t] : ref values[t]), values[i], x) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = result[t] * 1000 + values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void RefConditionalBeforeAnIndexTheValueWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t >= 0;
        int i = t;
        int x;
        ((c ? ref result[t] : ref values[t]), values[i], x) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = result[t] * 1000 + values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The index after the ref conditional writes its variable, which the value reads: x is t + 1
    [GpuKernel]
    public static void RefConditionalBeforeAnIndexItWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t >= 0;
        int i = t;
        int x;
        ((c ? ref result[t] : ref values[t]), values[i++], x) = (1, 2, Warp.ShuffleSync(Full, i, t));
        result[t] = result[t] * 1000 + values[t] * 100 + (x - t) * 10;
    }

    [GpuKernel]
    public static void RefConditionalBeforeAnIndexItWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t >= 0;
        int i = t;
        int x;
        ((c ? ref result[t] : ref values[t]), values[i++], x) = (1, 2, Warp.ShuffleSync(Full, i, t));
        result[t] = result[t] * 1000 + values[t] * 100 + (x - t) * 10;
    }

    // The ref conditional names locals
    [GpuKernel]
    public static void RefConditionalOfLocalsBeforeAnIndexTheValueWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        int z;
        ((c ? ref x : ref y), values[i], z) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + z;
    }

    [GpuKernel]
    public static void RefConditionalOfLocalsBeforeAnIndexTheValueWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        int z;
        ((c ? ref x : ref y), values[i], z) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + z;
    }

    // The split stands in a target after the index, and writes its variable
    [GpuKernel]
    public static void RefConditionalBeforeAnIndexALaterTargetWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        ((c ? ref x : ref y), values[i], result[Warp.ShuffleSync(Full, (i += 32) * 0, t) + t]) = (1, 2, 3);
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + result[t];
    }

    [GpuKernel]
    public static void RefConditionalBeforeAnIndexALaterTargetWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        ((c ? ref x : ref y), values[i], result[Warp.ShuffleSync(Full, (i += 32) * 0, t) + t]) = (1, 2, 3);
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + result[t];
    }

    // The index after the ref conditional writes what the condition reads, so both stay where they stand; the shuffle
    // reads and writes neither
    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t, x = 0, y = 0;
        ((i >= 0 ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t));
        result[t] = x * 1000 + y * 5000 + values[t + 32] * 10 + (i - t) / 32;
    }

    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t, x = 0, y = 0;
        ((i >= 0 ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t));
        result[t] = x * 1000 + y * 5000 + values[t + 32] * 10 + (i - t) / 32;
    }

    // The value reads the variable after its split, so it gets what the index wrote
    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesBeforeTheValueKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t, x = 0, y = 0;
        ((i >= 0 ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t) + i);
        result[t] = x * 1000 + y * 5000 + values[t + 32] - t;
    }

    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t, x = 0, y = 0;
        ((i >= 0 ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t) + i);
        result[t] = x * 1000 + y * 5000 + values[t + 32] - t;
    }

    // An element of a span: the index is read before the value writes it, and the span is the same after the split
    [GpuKernel]
    public static void SpanIndexTheValueWritesKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void SpanIndexTheValueWritesWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The index writes its variable, which the value reads: x is t + 1
    [GpuKernel]
    public static void SpanIndexTheValueReadsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i++], x) = (5, Warp.ShuffleSync(Full, i, t));
        result[t] = values[t] * 100 + (x - t);
    }

    [GpuKernel]
    public static void SpanIndexTheValueReadsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i++], x) = (5, Warp.ShuffleSync(Full, i, t));
        result[t] = values[t] * 100 + (x - t);
    }

    // The span is a parameter of a device function that suspends
    [GpuKernel]
    public static void SpanIndexInAFunctionTheValueWritesKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x = FillSpan(values, t);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void SpanIndexInAFunctionTheValueWritesWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x = FillSpan(values, t);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The element of a span stands after a ref conditional
    [GpuKernel]
    public static void RefConditionalBeforeASpanIndexTheValueWritesKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        int z;
        ((c ? ref x : ref y), values[i], z) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + z;
    }

    [GpuKernel]
    public static void RefConditionalBeforeASpanIndexTheValueWritesWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        bool c = t >= 0;
        int i = t, x = 0, y = 0;
        int z;
        ((c ? ref x : ref y), values[i], z) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = x * 1000 + y * 5000 + values[t] * 100 + values[t + 32] * 10 + z;
    }

    // A call selects the first target, and the splits of the last one leave the call and both span elements alone
    [GpuKernel]
    public static void SpanElementsAfterARefCallTargetKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        (Slot(result, t), values[t], values[Warp.ShuffleSync(Full, t, t) + 32]) = (7, 3, 5);
        result[t] = result[t] * 100 + values[t] * 10 + values[t + 32];
    }

    [GpuKernel]
    public static void SpanElementsAfterARefCallTargetWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        (Slot(result, t), values[t], values[Warp.ShuffleSync(Full, t, t) + 32]) = (7, 3, 5);
        result[t] = result[t] * 100 + values[t] * 10 + values[t + 32];
    }

    // A setter that an element of a span receives
    [GpuKernel]
    public static void SpanSetterIndexTheValueWritesKernel(Span<SplitAssignmentCell> cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (cells[i].Doubled, x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * x;
    }

    [GpuKernel]
    public static void SpanSetterIndexTheValueWritesWithMaskKernel(Span<SplitAssignmentCell> cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (cells[i].Doubled, x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * x;
    }

    // ??= of an element of a span: the first store takes the index before the value writes it
    [GpuKernel]
    public static void CoalesceSpanIndexTheValueWritesKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        cells[i] ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t] ?? -1) * 1000 + (cells[t + 32] ?? -1);
    }

    [GpuKernel]
    public static void CoalesceSpanIndexTheValueWritesWithMaskKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        cells[i] ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t] ?? -1) * 1000 + (cells[t + 32] ?? -1);
    }

    // The value does not run for an element that is not null
    [GpuKernel]
    public static void CoalesceSpanElementOfAValueKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        int k = 0;
        cells[t * 2] = 3;
        cells[t * 2] ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t * 2] ?? 0) * 10 + k;
    }

    [GpuKernel]
    public static void CoalesceSpanElementOfAValueWithMaskKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int k = 0;
        cells[t * 2] = 3;
        cells[t * 2] ??= (k = 1) + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t * 2] ?? 0) * 10 + k;
    }

    // A field of an element of a span
    [GpuKernel]
    public static void CoalesceSpanFieldIndexTheValueWritesKernel(Span<SplitAssignmentCell> cells, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        cells[i].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    [GpuKernel]
    public static void CoalesceSpanFieldIndexTheValueWritesWithMaskKernel(Span<SplitAssignmentCell> cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        cells[i].N ??= (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t);
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1);
    }

    // The span is a ref parameter: the value writes an array and suspends, which leaves the span alone
    [GpuKernel]
    public static void RefSpanElementAcrossAnArrayWriteKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (StoreSync(result, t, 3), 1);
        result[t] = values[t] * 100 + x;
    }

    [GpuKernel]
    public static void RefSpanElementAcrossAnArrayWriteWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (StoreSync(result, t, 3), 1);
        result[t] = values[t] * 100 + x;
    }

    // The value writes the index and another element of the span, which it passes by value
    [GpuKernel]
    public static void RefSpanIndexTheValueWritesKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = (StoreElement(values, i += 32, 3) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanIndexTheValueWritesWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i], x) = (StoreElement(values, i += 32, 3) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // C# calls the indexer on the variable, after the index has written it: the 5 goes to result[t]
    [GpuKernel]
    public static void SpanRewrittenByItsIndexKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[(values = result).Length * 0 + t], x) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanRewrittenByItsIndexWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[(values = result).Length * 0 + t], x) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + x;
    }

    // The same with the split in the index
    [GpuKernel]
    public static void SpanRewrittenByTheSplitOfItsIndexKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[Warp.ShuffleSync(Full, (values = result).Length * 0 + t, t)], x) = (5, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanRewrittenByTheSplitOfItsIndexWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[Warp.ShuffleSync(Full, (values = result).Length * 0 + t, t)], x) = (5, 1);
        result[t] = result[t] * 10 + x;
    }

    // The element of a span stands before the index that the value writes: values[t] is the 2, values[t + 32] the 1
    [GpuKernel]
    public static void SpanBeforeAnIndexTheValueWritesKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[t + 32], values[i], x) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    [GpuKernel]
    public static void SpanBeforeAnIndexTheValueWritesWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[t + 32], values[i], x) = (1, 2, Warp.ShuffleSync(Full, (i += 32) * 0 + 5, t));
        result[t] = values[t] * 100 + values[t + 32] * 10 + x;
    }

    // The split stands in a target after the span element, and writes its index
    [GpuKernel]
    public static void SpanIndexALaterTargetWritesKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (values[i], result[t + Warp.ShuffleSync(Full, (i += 32) * 0, t)]) = (1, 2);
        result[t] += values[t] * 100 + values[t + 32] * 10;
    }

    [GpuKernel]
    public static void SpanIndexALaterTargetWritesWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (values[i], result[t + Warp.ShuffleSync(Full, (i += 32) * 0, t)]) = (1, 2);
        result[t] += values[t] * 100 + values[t + 32] * 10;
    }

    // The value of the element itself reads what its index writes: values[t] gets t + 1
    [GpuKernel]
    public static void SpanIndexWritesBeforeItsValueKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i++], x) = (Warp.ShuffleSync(Full, i, t), 1);
        result[t] = (values[t] - t) * 10 + x;
    }

    [GpuKernel]
    public static void SpanIndexWritesBeforeItsValueWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i++], x) = (Warp.ShuffleSync(Full, i, t), 1);
        result[t] = (values[t] - t) * 10 + x;
    }

    // The value is a call that writes an array and suspends: it does not run
    [GpuKernel]
    public static void CoalesceSpanElementOfAValueWithASuspendingCallKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        cells[t * 2] = 3;
        cells[t * 2] ??= StoreSync(result, t, 9);
        result[t] += (cells[t * 2] ?? 0) * 10;
    }

    [GpuKernel]
    public static void CoalesceSpanElementOfAValueWithASuspendingCallWithMaskKernel(Span<int?> cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        cells[t * 2] = 3;
        cells[t * 2] ??= StoreSync(result, t, 9);
        result[t] += (cells[t * 2] ?? 0) * 10;
    }
}

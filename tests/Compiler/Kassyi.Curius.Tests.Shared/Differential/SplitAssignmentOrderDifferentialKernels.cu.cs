#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with a nullable field and a setter that a deconstruction calls.</summary>
public struct SplitAssignmentCell
{
    public int? N;

    public int Doubled
    {
        set => N = value * 2;
    }
}

/// <summary>A struct with a tuple field that a later element of a deconstruction assigns.</summary>
public struct SplitAssignmentTupleHolder
{
    public (int, int) Values;
}

/// <summary>A struct whose constructor writes the element that its initializer reads.</summary>
public struct SplitAssignmentBox
{
    public (int X, int Y) Pair;

    public SplitAssignmentBox(int[] values, int i)
    {
        values[i] = 5;
        Pair = default;
    }
}

/// <summary>A number that <c>new(...)</c> makes where the tuple around it names the type.</summary>
public struct SplitAssignmentNumber
{
    public int Value;

    public SplitAssignmentNumber(int value)
    {
        Value = value;
    }
}

/// <summary>Two values that an object initializer assigns.</summary>
public struct SplitAssignmentFields
{
    public int First;
    public int Second;
}

/// <summary>Two values that a later target of a deconstruction assigns.</summary>
[System.Runtime.CompilerServices.InlineArray(2)]
public struct SplitAssignmentPair
{
    private int _first;
}

/// <summary>
/// A value with operator macros for <c>&amp;</c> and <c>|</c> and its own truth test: a negative one is false. The
/// operators are macros as a plain user-defined <c>&amp;</c> that the CPU lowering writes out of a split
/// <c>&amp;&amp;</c> does not reach the native C++ (C2678), a limit of its own outside these kernels.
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

/// <summary>An array with a position in it, whose members select an element by reference.</summary>
public partial struct SplitAssignmentCursor
{
    public int[] Values;
    public int Index;

    public ref int Current => ref Values[Index];

    public ref int Next => ref Values[Index++];

    [GpuDeviceFunction]
    public ref int At(int i) => ref Values[i];
}

/// <summary>
/// Kernels with a split point (a warp shuffle, a call that suspends) in a statement that the syntax passes of the CPU
/// lowering take apart: a deconstruction, a tuple literal and an assignment of a user-defined <c>&amp;&amp;</c>. C#
/// evaluates the targets and the operands before the split first, whatever the operands after them write. Every shuffle
/// reads the calling lane and every barrier is reached by every thread, so the C# of each thread alone defines the
/// result. Each kernel has a twin that reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of
/// the stack models.
/// </summary>
[SkipSnapshotConsistency("Value tests of an evaluation order; StackLoweringTests keeps the text of the lowering")]
public static partial class SplitAssignmentOrderDifferentialKernels
{
    private const uint Full = 0xFFFFFFFFu;

    // The threads of a block of these tests
    private const int Rows = 32;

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

    // Adds to an element that holds 0, so a second call shows
    [GpuDeviceFunction]
    public static int StoreSync(int[] values, int i, int value)
    {
        values[i] += value;
        Gpu.SyncThreads();
        return 5;
    }

    [GpuDeviceFunction]
    public static ref int Slot(int[] values, int i) => ref values[i];

    [GpuDeviceFunction]
    public static ref int SlotOf(int[] values, int[] order, int i) => ref values[order[i]];

    [GpuDeviceFunction]
    public static ref int LoggedSlot(int[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static int NextAfterSync(int t)
    {
        Gpu.SyncThreads();
        return (t + 1) % Rows;
    }

    // Appends step to the digits of log[i], so the order of the calls shows
    [GpuDeviceFunction]
    public static int LogStep(int[] log, int i, int step)
    {
        log[i] = log[i] * 10 + step;
        return step;
    }

    [GpuDeviceFunction]
    public static int LogStepSync(int[] log, int i, int step)
    {
        log[i] = log[i] * 10 + step;
        Gpu.SyncThreads();
        return step;
    }

    [GpuDeviceFunction]
    public static int StoreElement(Span<int> values, int i, int value)
    {
        values[i] = value;
        return value;
    }

    [GpuDeviceFunction]
    public static int Retarget(ref Span<int> values, Span<int> other)
    {
        values = other;
        return 1;
    }

    [GpuDeviceFunction]
    public static int Replace(out Span<int> values, Span<int> other)
    {
        values = other;
        return 1;
    }

    [GpuDeviceFunction]
    public static int FillSpan(Span<int> values, int t)
    {
        int i = t;
        int x;
        (values[i], x) = ((i += 32) * 0 + Warp.ShuffleSync(Full, 5, t), 1);
        return x * 10 + (i - t) / Rows;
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
    public static int First((int First, int Second) pair) => pair.First;

    [GpuDeviceFunction]
    public static int CombineNarrow((byte First, int Second) pair) => pair.First * 10 + pair.Second;

    [GpuDeviceFunction]
    public static int CombineTargetTyped((SplitAssignmentNumber First, int Second, int Third) values) =>
        values.First.Value * 100 + values.Second * 10 + values.Third;

    [GpuDeviceFunction]
    public static int Twice(int value, out int doubled)
    {
        doubled = value * 2;
        return value;
    }

    [GpuDeviceFunction]
    public static int Join(int first, int second) => first * 1000 + second;

    [GpuDeviceFunction]
    public static int Store(int[] values, int i, int value)
    {
        values[i] = value;
        return value;
    }

    [GpuDeviceFunction]
    public static int Increment(ref int value)
    {
        value += 1;
        return value;
    }

    [GpuDeviceFunction]
    public static int ValueAfterSync(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    public static ref SplitAssignmentPair Pick(ref SplitAssignmentPair first, ref SplitAssignmentPair second, int i) =>
        ref (i == 0 ? ref first : ref second);

    [GpuDeviceFunction]
    public static SplitAssignmentTruth MakeTruth(int value, int unused) => new(value);

    [GpuDeviceFunction]
    public static SplitAssignmentTruth SuspendTruth(int value)
    {
        Gpu.SyncThreads();
        return new SplitAssignmentTruth(value);
    }

    // The value reassigns the array of the target on the branch with the split: values[t] gets the 5, and
    // the last statement writes the result through the new array
    [GpuKernel]
    public static void ConditionalValueWritesArrayKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int[] arr = values;
        int x;
        (arr[t], x) = (t >= 0 ? (arr = result)[t] + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        arr[t] = values[t] * 10 + x;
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
        arr[t] = values[t] * 10 + x;
    }

    // The same with the index: values[t] gets the 5, values[t + 32] keeps its 0. The last digit counts
    // how often the value adds the 32
    [GpuKernel]
    public static void ConditionalValueWritesIndexKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = (t >= 0 ? (i += 32) * 0 + Warp.ShuffleSync(Full, 5, t) : 0, 1);
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
    }

    // The split is the right operand of a &&, whose left operand writes the index
    [GpuKernel]
    public static void ShortCircuitValueWritesIndexKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = ((i += 32) >= 0 && Warp.ShuffleSync(Full, 5, t) == 5 ? 5 : 0, 1);
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
    }

    // The split is the right operand of a ||, whose left operand writes the index
    [GpuKernel]
    public static void ShortCircuitOrValueWritesIndexKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        int x;
        (values[i], x) = ((i += 32) < 0 || Warp.ShuffleSync(Full, 5, t) == 5 ? 5 : 0, 1);
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
    }

    [GpuKernel]
    public static void ShortCircuitOrValueWritesIndexWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        int x;
        (values[i], x) = ((i += 32) < 0 || Warp.ShuffleSync(Full, 5, t) == 5 ? 5 : 0, 1);
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
    }

    // A ref conditional target before a later target with a shuffle, which writes nothing the selection reads: the
    // state machine names the selected element after the split, which gives the same place. values[t] or
    // values[t + 32] gets the 7, result[t] the 5; the other element, which keeps its 0, has another weight
    [GpuKernel]
    public static void RefConditionalBeforeALaterTargetSplitKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        bool c = (t & 1) == 0;
        ((c ? ref values[t] : ref values[t + 32]), result[Warp.ShuffleSync(Full, t, t ^ 1) ^ 1]) = (7, 5);
        int selected = t + (t & 1) * 32;
        result[t] += values[selected] * 10 + values[selected ^ 32] * 100;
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
        int selected = t + (t & 1) * 32;
        result[t] += values[selected] * 10 + values[selected ^ 32] * 100;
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

    // The earlier element is a tuple local that nested targets take apart and the later element assigns. The expected
    // value reads section 12.23.3 of the C# standard, "evaluated exactly once in order left to right": x and y are the
    // 4 and the 5. The .NET 10 compiler gives 676 (#3134, The CPU paths disagree on a tuple local that a later element
    // of the same deconstruction reassigns). The model is named, as a stack kernel without the mask still differs on
    // the managed path (EvaluationOrderPendingBugsDifferentialKernels)
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedTargetsOfATupleLocalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ((x, y), z) = (u, Warp.ShuffleSync(Full, (u = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z;
    }

    [GpuKernel]
    public static void NestedTargetsOfATupleLocalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ((x, y), z) = (u, Warp.ShuffleSync(Full, (u = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z;
    }

    // The same with a tuple in a field, in an array element, in a span element and behind a ref local. The value is the
    // one of the standard, 456, and the .NET 10 compiler gives 676. The last term is 0 only where the later element has
    // assigned its (6, 7), so a write that is lost shows as well
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedTargetsOfATupleFieldKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        SplitAssignmentTupleHolder holder = default;
        holder.Values = (4, 5);
        ((x, y), z) = (holder.Values, Warp.ShuffleSync(Full, (holder.Values = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (holder.Values.Item2 - 7);
    }

    [GpuKernel]
    public static void NestedTargetsOfATupleFieldWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        int z;
        SplitAssignmentTupleHolder holder = default;
        holder.Values = (4, 5);
        ((x, y), z) = (holder.Values, Warp.ShuffleSync(Full, (holder.Values = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (holder.Values.Item2 - 7);
    }

#pragma warning disable CURI0080 // An array of tuples is the form under test, so its conversion per element is meant
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedTargetsOfATupleArrayElementKernel((int, int)[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        values[t] = (4, 5);
        ((x, y), z) = (values[t], Warp.ShuffleSync(Full, (values[t] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (values[t].Item2 - 7);
    }

    [GpuKernel]
    public static void NestedTargetsOfATupleArrayElementWithMaskKernel((int, int)[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        int z;
        values[t] = (4, 5);
        ((x, y), z) = (values[t], Warp.ShuffleSync(Full, (values[t] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (values[t].Item2 - 7);
    }

    // The targets are declared by the deconstruction, which evaluates nothing for them
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void DeclaredNestedTargetsOfATupleArrayElementKernel((int, int)[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = (4, 5);
        var ((x, y), z) = (values[t], Warp.ShuffleSync(Full, (values[t] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (values[t].Item2 - 7);
    }

    [GpuKernel]
    public static void DeclaredNestedTargetsOfATupleArrayElementWithMaskKernel((int, int)[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = (4, 5);
        var ((x, y), z) = (values[t], Warp.ShuffleSync(Full, (values[t] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (values[t].Item2 - 7);
    }
#pragma warning restore CURI0080

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    // The state machine cannot keep the span or the ref local across the split, so these kernels are built only where
    // the kernels run on CPU stacks
    [GpuKernel]
    public static void NestedTargetsOfATupleSpanElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        int z;
        Span<(int, int)> tuples = stackalloc (int, int)[1];
        tuples[0] = (4, 5);
        ((x, y), z) = (tuples[0], Warp.ShuffleSync(Full, (tuples[0] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (tuples[0].Item2 - 7);
    }

    [GpuKernel]
    public static void NestedTargetsOfATupleRefLocalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ref (int, int) tuple = ref u;
        ((x, y), z) = (tuple, Warp.ShuffleSync(Full, (u = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (u.Item2 - 7);
    }

    // Without the mask, the managed path of a stack kernel runs the deconstruction as it is written, and the .NET
    // compiler takes the tuple apart after the later element has assigned it: KnownDivergences.yaml lists the managed
    // path of these four under #3134
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void NestedTargetsOfATupleFieldOnStacksKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        SplitAssignmentTupleHolder holder = default;
        holder.Values = (4, 5);
        ((x, y), z) = (holder.Values, Warp.ShuffleSync(Full, (holder.Values = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (holder.Values.Item2 - 7);
    }

#pragma warning disable CURI0080 // An array of tuples is the form under test, so its conversion per element is meant
    [GpuKernel(CpuExecutionModel.Stack)]
    public static void NestedTargetsOfATupleArrayElementOnStacksKernel((int, int)[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        values[t] = (4, 5);
        ((x, y), z) = (values[t], Warp.ShuffleSync(Full, (values[t] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (values[t].Item2 - 7);
    }
#pragma warning restore CURI0080

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void NestedTargetsOfATupleSpanElementOnStacksKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        Span<(int, int)> tuples = stackalloc (int, int)[1];
        tuples[0] = (4, 5);
        ((x, y), z) = (tuples[0], Warp.ShuffleSync(Full, (tuples[0] = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (tuples[0].Item2 - 7);
    }

    [GpuKernel(CpuExecutionModel.Stack)]
    public static void NestedTargetsOfATupleRefLocalOnStacksKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ref (int, int) tuple = ref u;
        ((x, y), z) = (tuple, Warp.ShuffleSync(Full, (u = (6, 7)).Item1, t));
        result[t] = x * 100 + y * 10 + z + (u.Item2 - 7);
    }
#endif

    // Without a split no pass takes the deconstruction apart, so the managed path runs it as it is written on every
    // model: KnownDivergences.yaml lists it under #3134
    [GpuKernel]
    public static void NestedTargetsOfATupleLocalWithoutASplitKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        int z;
        (int, int) u = (4, 5);
        ((x, y), z) = (u, (u = (6, 7)).Item1);
        result[t] = x * 100 + y * 10 + z + (u.Item2 - 7);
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

    // The tuple literal is an argument of a call. The first digit is what the later element left in p
    [GpuKernel]
    public static void ElementsOfAnArgumentKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Combine((p, Warp.ShuffleSync(Full, p += 2, t)));
        result[t] += p * 100;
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
        result[t] = Combine((p, Warp.ShuffleSync(Full, p += 2, t)));
        result[t] += p * 100;
    }

    // The same with the split on one branch of the later element
    [GpuKernel]
    public static void ElementOfAnArgumentBeforeAConditionalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Combine((p, t >= 0 ? Warp.ShuffleSync(Full, p += 2, t) : 0));
        result[t] += p * 100;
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
        result[t] = Combine((p, t >= 0 ? Warp.ShuffleSync(Full, p += 2, t) : 0));
        result[t] += p * 100;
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

        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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

        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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

        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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

        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
    }

    // The left operand writes the index of the target: values[t] is 12, values[t + 32] keeps its 0
    [GpuKernel]
    public static void UserDefinedAndWritesIndexKernel(SplitAssignmentTruth[] truths, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        truths[i] = MakeTruth(1, i += 32) && SuspendTruth(2);
        result[t] = truths[t].Value * 1000 + truths[t + 32].Value * 10 + (i - t) / Rows;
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
        result[t] = truths[t].Value * 1000 + truths[t + 32].Value * 10 + (i - t) / Rows;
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
        result[t] = result[t] * 10000 + values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = result[t] * 10000 + values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = x * 10000 + y * 50000 + values[t] * 1000 + values[t + 32] * 100 + result[t] * 10 + (i - t) / Rows;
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
        result[t] = x * 10000 + y * 50000 + values[t] * 1000 + values[t + 32] * 100 + result[t] * 10 + (i - t) / Rows;
    }

    // The index after the ref conditional writes what the condition reads, so both stay where they stand; the shuffle
    // reads and writes neither. The condition holds only before the write
    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t, x = 0, y = 0;
        ((i < Rows ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t));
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
        ((i < Rows ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t));
        result[t] = x * 1000 + y * 5000 + values[t + 32] * 10 + (i - t) / 32;
    }

    // The value reads the variable after its split, so it gets what the index wrote
    [GpuKernel]
    public static void RefConditionalReadsWhatALaterIndexWritesBeforeTheValueKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t, x = 0, y = 0;
        ((i < Rows ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t) + i);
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
        ((i < Rows ? ref x : ref y), values[i = t + 32]) = (1, Warp.ShuffleSync(Full, 5, t) + i);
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x;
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
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * x + (i - t) / Rows * 10000;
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
        result[t] = (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * x + (i - t) / Rows * 10000;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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
        result[t] = values[t] * 1000 + values[t + 32] * 100 + x * 10 + (i - t) / Rows;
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

    // The same with a span that is a ref parameter
    [GpuKernel]
    public static void RefSpanRewrittenByItsIndexKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[(values = result).Length * 0 + t], x) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanRewrittenByItsIndexWithMaskKernel(ref Span<int> values, int[] result)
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

    // The same with the split in the index. A by-value span is reported (CURI0062): its frame loses this write
    [GpuKernel]
    public static void RefSpanRewrittenByTheSplitOfItsIndexKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[Warp.ShuffleSync(Full, (values = result).Length * 0 + t, t)], x) = (5, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanRewrittenByTheSplitOfItsIndexWithMaskKernel(ref Span<int> values, int[] result)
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

    // C# calls the indexer before the value writes the variable: the 5 goes to the first span, not to result[t]
    [GpuKernel]
    public static void SpanTheValueAssignsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5 + (values = result).Length * 0, t), 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanTheValueAssignsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5 + (values = result).Length * 0, t), 1);
        result[t] = result[t] * 10 + x;
    }

    // The same with the variable passed by reference
    [GpuKernel]
    public static void SpanTheValuePassesByRefKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5 + Retarget(ref values, result) * 0, t), 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanTheValuePassesByRefWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5 + Retarget(ref values, result) * 0, t), 1);
        result[t] = result[t] * 10 + x;
    }

    // The same with the write after the split of the value
    [GpuKernel]
    public static void SpanTheValueAssignsAfterItsSplitKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + (values = result).Length * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanTheValueAssignsAfterItsSplitWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + (values = result).Length * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    // The same with the write in the index of a later target
    [GpuKernel]
    public static void SpanALaterTargetAssignsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        (values[t], pair[(values = result).Length * 0]) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + pair[0];
    }

    [GpuKernel]
    public static void SpanALaterTargetAssignsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        (values[t], pair[(values = result).Length * 0]) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + pair[0];
    }

    // The value passes the variable by reference after its split
    [GpuKernel]
    public static void SpanTheValuePassesByRefAfterItsSplitKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanTheValuePassesByRefAfterItsSplitWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    // The same through an out parameter
    [GpuKernel]
    public static void SpanTheValuePassesByOutAfterItsSplitKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Replace(out values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanTheValuePassesByOutAfterItsSplitWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Replace(out values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    // A later element of the value writes the variable
    [GpuKernel]
    public static void SpanALaterElementAssignsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t), (values = result)[t] + 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanALaterElementAssignsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t), (values = result)[t] + 1);
        result[t] = result[t] * 10 + x;
    }

    // The element before the split writes the variable
    [GpuKernel]
    public static void SpanAnEarlierElementAssignsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = ((values = result)[t] + 5, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanAnEarlierElementAssignsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = ((values = result)[t] + 5, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 10 + x;
    }

    // The index of a later target passes the variable by reference
    [GpuKernel]
    public static void SpanALaterTargetPassesByRefKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Retarget(ref values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    [GpuKernel]
    public static void SpanALaterTargetPassesByRefWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Retarget(ref values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    // The same through an out parameter
    [GpuKernel]
    public static void SpanALaterTargetPassesByOutKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Replace(out values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    [GpuKernel]
    public static void SpanALaterTargetPassesByOutWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Replace(out values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    // The same in a simple assignment
    [GpuKernel]
    public static void SpanASimpleValuePassesByRefKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0;
        result[t] = result[t] * 10 + 1;
    }

    [GpuKernel]
    public static void SpanASimpleValuePassesByRefWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0;
        result[t] = result[t] * 10 + 1;
    }

    // The statement after it uses the new span
    [GpuKernel]
    public static void SpanUsedAfterTheValueReplacesItKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        values[t] += 7;
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanUsedAfterTheValueReplacesItWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        values[t] += 7;
        result[t] = result[t] * 10 + x;
    }

    // The same forms with a ref parameter of the kernel. One thread runs them: all threads share the variable, so with
    // more than one the write of one thread races with the read of the other
    // The value passes the variable by reference after its split
    [GpuKernel]
    public static void RefSpanTheValuePassesByRefAfterItsSplitKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanTheValuePassesByRefAfterItsSplitWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    // The same through an out parameter
    [GpuKernel]
    public static void RefSpanTheValuePassesByOutAfterItsSplitKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Replace(out values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanTheValuePassesByOutAfterItsSplitWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Replace(out values, result) * 0, 1);
        result[t] = result[t] * 10 + x;
    }

    // A later element of the value writes the variable
    [GpuKernel]
    public static void RefSpanALaterElementAssignsKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t), (values = result)[t] + 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanALaterElementAssignsWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t), (values = result)[t] + 1);
        result[t] = result[t] * 10 + x;
    }

    // The element before the split writes the variable
    [GpuKernel]
    public static void RefSpanAnEarlierElementAssignsKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = ((values = result)[t] + 5, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanAnEarlierElementAssignsWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = ((values = result)[t] + 5, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 10 + x;
    }

    // The index of a later target passes the variable by reference
    [GpuKernel]
    public static void RefSpanALaterTargetPassesByRefKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Retarget(ref values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanALaterTargetPassesByRefWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Retarget(ref values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    // The same through an out parameter
    [GpuKernel]
    public static void RefSpanALaterTargetPassesByOutKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Replace(out values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanALaterTargetPassesByOutWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        int x;
        (values[t], pair[Replace(out values, result) * 0], x) = (5, 2, Warp.ShuffleSync(Full, 1, t));
        result[t] = result[t] * 100 + pair[0] * 10 + x;
    }

    // The same in a simple assignment
    [GpuKernel]
    public static void RefSpanASimpleValuePassesByRefKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0;
        result[t] = result[t] * 10 + 1;
    }

    [GpuKernel]
    public static void RefSpanASimpleValuePassesByRefWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0;
        result[t] = result[t] * 10 + 1;
    }

    // The statement after it uses the new span
    [GpuKernel]
    public static void RefSpanUsedAfterTheValueReplacesItKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        values[t] += 7;
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void RefSpanUsedAfterTheValueReplacesItWithMaskKernel(ref Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (Warp.ShuffleSync(Full, 5, t) + Retarget(ref values, result) * 0, 1);
        values[t] += 7;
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

    // The argument of the call is read before the split of the next target writes it
    [GpuKernel]
    public static void ArgumentOfRefCallTheSplitWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = t;
        (Slot(values, i), values[Warp.ShuffleSync(Full, i = t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + (i - t) / Rows;
    }

    [GpuKernel]
    public static void ArgumentOfRefCallTheSplitWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = t;
        (Slot(values, i), values[Warp.ShuffleSync(Full, i = t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + (i - t) / Rows;
    }

    // The same with a method of a struct
    [GpuKernel]
    public static void ArgumentOfRefMethodTheSplitWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        int i = t;
        (cursor.At(i), values[Warp.ShuffleSync(Full, i = t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + (i - t) / Rows;
    }

    [GpuKernel]
    public static void ArgumentOfRefMethodTheSplitWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        int i = t;
        (cursor.At(i), values[Warp.ShuffleSync(Full, i = t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + (i - t) / Rows;
    }

    // The called function reads an element that nothing in the statement writes
    [GpuKernel]
    public static void RefCallReadsMemoryKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t + Rows] = t;
        (SlotOf(result, values, t + Rows), values[Warp.ShuffleSync(Full, t, t)]) = (1, 2);
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void RefCallReadsMemoryWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t + Rows] = t;
        (SlotOf(result, values, t + Rows), values[Warp.ShuffleSync(Full, t, t)]) = (1, 2);
        result[t] = result[t] * 10 + values[t];
    }

    // The split writes another element than the one the called function reads
    [GpuKernel]
    public static void RefCallReadsMemoryBesideAnotherWriteKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t + Rows] = t;
        (SlotOf(result, values, t + Rows), values[t + StoreSync(values, t, 9) - 5]) = (1, 2);
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void RefCallReadsMemoryBesideAnotherWriteWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t + Rows] = t;
        (SlotOf(result, values, t + Rows), values[t + StoreSync(values, t, 9) - 5]) = (1, 2);
        result[t] = result[t] * 10 + values[t];
    }

    // The called function writes, and nothing after it reads that
    [GpuKernel]
    public static void RefCallWritesMemoryKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        (LoggedSlot(values, result, t), values[Warp.ShuffleSync(Full, t, t) + Rows]) = (1, 2);
        result[t] = result[t] * 100 + values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void RefCallWritesMemoryWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        (LoggedSlot(values, result, t), values[Warp.ShuffleSync(Full, t, t) + Rows]) = (1, 2);
        result[t] = result[t] * 100 + values[t] * 10 + values[t + Rows];
    }

    // A later target and the value read what the called function wrote
    [GpuKernel]
    public static void RefCallWritesWhatALaterTargetReadsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (LoggedSlot(values, result, t), values[t + result[t] * Rows], values[Warp.ShuffleSync(Full, t, t)], x) =
            (1, 2, 3, result[t]);
        result[t] = x * 100 + values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void RefCallWritesWhatALaterTargetReadsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (LoggedSlot(values, result, t), values[t + result[t] * Rows], values[Warp.ShuffleSync(Full, t, t)], x) =
            (1, 2, 3, result[t]);
        result[t] = x * 100 + values[t] * 10 + values[t + Rows];
    }

    // A method of a struct that returns by reference
    [GpuKernel]
    public static void RefMethodOfAStructKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        (cursor.At(t), values[Warp.ShuffleSync(Full, t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void RefMethodOfAStructWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        (cursor.At(t), values[Warp.ShuffleSync(Full, t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    // A property that returns by reference, beside a write of another element
    [GpuKernel]
    public static void RefPropertyOfAStructKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        cursor.Index = t;
        (cursor.Current, values[t + Rows + StoreSync(values, t + Rows, 9) - 5]) = (1, 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void RefPropertyOfAStructWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        cursor.Index = t;
        (cursor.Current, values[t + Rows + StoreSync(values, t + Rows, 9) - 5]) = (1, 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    // The getter writes a field that nothing after it reads
    [GpuKernel]
    public static void RefPropertyThatAdvancesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        cursor.Index = t;
        (cursor.Next, values[Warp.ShuffleSync(Full, t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + cursor.Index - t;
    }

    [GpuKernel]
    public static void RefPropertyThatAdvancesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentCursor cursor = default;
        cursor.Values = values;
        cursor.Index = t;
        (cursor.Next, values[Warp.ShuffleSync(Full, t + Rows, t)]) = (1, 2);
        result[t] = values[t] * 100 + values[t + Rows] * 10 + cursor.Index - t;
    }

    // The next thread writes values[t] once every thread has selected its target
    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[NextAfterSync(t)]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[NextAfterSync(t)]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    // The same with the split on one branch of the index
    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesOnABranchKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[t >= 0 ? NextAfterSync(t) : 0]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesOnABranchWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[t >= 0 ? NextAfterSync(t) : 0]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    // The same with the split under a cast
    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesUnderACastKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[(int)(NextAfterSync(t) + 0L)]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesUnderACastWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), values[(int)(NextAfterSync(t) + 0L)]) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    // The same with the split in an argument of a second call that selects a target
    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesByRefCallKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), Slot(values, NextAfterSync(t))) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    [GpuKernel]
    public static void MemoryArgumentANeighbourWritesByRefCallWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = t;
        Gpu.SyncThreads();
        (Slot(result, values[t]), Slot(values, NextAfterSync(t))) = (1, 7);
        Gpu.SyncThreads();
        result[t] = result[t] * 10 + values[t];
    }

    // The value reads the span that the second target replaced
    [GpuKernel]
    public static void LaterTargetWritesTheSpanTheValueReadsKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 3;
        (values[t], result[(values = result).Length * 0 + t]) = (Warp.ShuffleSync(Full, values[t] + 4, t), 1);
        result[t] += 10;
    }

    [GpuKernel]
    public static void LaterTargetWritesTheSpanTheValueReadsWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 3;
        (values[t], result[(values = result).Length * 0 + t]) = (Warp.ShuffleSync(Full, values[t] + 4, t), 1);
        result[t] += 10;
    }

    // The same with a local
    [GpuKernel]
    public static void LaterTargetWritesTheLocalTheValueReadsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 3;
        (values[t], values[(i = 7) * 0 + t + Rows]) = (Warp.ShuffleSync(Full, i, t), 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void LaterTargetWritesTheLocalTheValueReadsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 3;
        (values[t], values[(i = 7) * 0 + t + Rows]) = (Warp.ShuffleSync(Full, i, t), 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    // The same with an element
    [GpuKernel]
    public static void LaterTargetWritesTheElementTheValueReadsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        result[t] = 3;
        (values[t], values[(result[t] = 7) * 0 + t + Rows]) = (Warp.ShuffleSync(Full, result[t], t), 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    [GpuKernel]
    public static void LaterTargetWritesTheElementTheValueReadsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        result[t] = 3;
        (values[t], values[(result[t] = 7) * 0 + t + Rows]) = (Warp.ShuffleSync(Full, result[t], t), 2);
        result[t] = values[t] * 10 + values[t + Rows];
    }

    // The index reads an element of the span that it has just assigned
    [GpuKernel]
    public static void SpanRewrittenByAnIndexThatReadsItKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 3;
        int x;
        (values[(values = result)[t] + t], x) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + x;
    }

    [GpuKernel]
    public static void SpanRewrittenByAnIndexThatReadsItWithMaskKernel(Span<int> values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 3;
        int x;
        (values[(values = result)[t] + t], x) = (Warp.ShuffleSync(Full, 5, t), 1);
        result[t] = result[t] * 10 + x;
    }

    // The argument divides by the element that the split of the next target writes: C# stops before the split
    [GpuKernel]
    public static void RefCallArgumentThrowsBeforeTheSplitKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        (Slot(values, Rows / values[t]), values[t + StoreSync(values, t, 1) - 5 + Rows]) = (1, 2);
        result[t] = values[t];
    }

    [GpuKernel]
    public static void RefCallArgumentThrowsBeforeTheSplitWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        (Slot(values, Rows / values[t]), values[t + StoreSync(values, t, 1) - 5 + Rows]) = (1, 2);
        result[t] = values[t];
    }

    // The first element is a split that writes what the condition of the later one reads
    [GpuKernel]
    public static void SplitElementBeforeAConditionalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        int y;
        (x, y) = (StoreSync(values, t, 3), values[t] == 3 ? Warp.ShuffleSync(Full, 7, t) : 1);
        result[t] = x * 10 + y;
    }

    [GpuKernel]
    public static void SplitElementBeforeAConditionalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        int y;
        (x, y) = (StoreSync(values, t, 3), values[t] == 3 ? Warp.ShuffleSync(Full, 7, t) : 1);
        result[t] = x * 10 + y;
    }

    // The target is an element of an inline array, whose index the value writes: pair[0] gets the 7
    [GpuKernel]
    public static void InlineArrayTargetTheValueWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair pair = default;
        int i = 0;
        int x;
        (pair[i], x) = (7, Warp.ShuffleSync(Full, (i = 1) * 0 + 5, t));
        result[t] = pair[0] * 1000 + pair[1] * 100 + x * 10 + i;
    }

    [GpuKernel]
    public static void InlineArrayTargetTheValueWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair pair = default;
        int i = 0;
        int x;
        (pair[i], x) = (7, Warp.ShuffleSync(Full, (i = 1) * 0 + 5, t));
        result[t] = pair[0] * 1000 + pair[1] * 100 + x * 10 + i;
    }

    // The same with an element of the inline array that a call selects: first[1] gets the 7
    [GpuKernel]
    public static void InlineArrayOfRefCallTheValueWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        SplitAssignmentPair first = default;
        SplitAssignmentPair second = default;
        int i = 0;
        int x;
        (Pick(ref first, ref second, i)[1], x) = (7, Warp.ShuffleSync(Full, (i = 1) * 0 + 5, t));
        result[t] = first[1] * 1000 + second[1] * 100 + x * 10 + i;
    }

    [GpuKernel]
    public static void InlineArrayOfRefCallTheValueWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        SplitAssignmentPair first = default;
        SplitAssignmentPair second = default;
        int i = 0;
        int x;
        (Pick(ref first, ref second, i)[1], x) = (7, Warp.ShuffleSync(Full, (i = 1) * 0 + 5, t));
        result[t] = first[1] * 1000 + second[1] * 100 + x * 10 + i;
    }

    // A tuple in the value of a ??=: its elements run only where the target is null
    [GpuKernel]
    public static void TupleInACoalescedValueKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        int k = 0;
        cells[t].N = 4;
        cells[t].N ??= Combine((k = 1, Warp.ShuffleSync(Full, 5, t)));
        int kept = k;
        cells[t + 32].N ??= Combine((k = 2, Warp.ShuffleSync(Full, 5, t)));
        result[t] = kept * 10000 + (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * 10 + k;
    }

    [GpuKernel]
    public static void TupleInACoalescedValueWithMaskKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int k = 0;
        cells[t].N = 4;
        cells[t].N ??= Combine((k = 1, Warp.ShuffleSync(Full, 5, t)));
        int kept = k;
        cells[t + 32].N ??= Combine((k = 2, Warp.ShuffleSync(Full, 5, t)));
        result[t] = kept * 10000 + (cells[t].N ?? -1) * 1000 + (cells[t + 32].N ?? -1) * 10 + k;
    }

    // The operand before the tuple literal writes the variable that its first element reads: the element is the 2 after
    [GpuKernel]
    public static void OperandWritesBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        result[t] = Join(i += 1, Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void OperandWritesBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        result[t] = Join(i += 1, Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    // The same with a call that writes the array
    [GpuKernel]
    public static void OperandStoresBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 4;
        result[t] = Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void OperandStoresBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 4;
        result[t] = Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t))));
    }

    // The same with a call that writes a local through its parameter
    [GpuKernel]
    public static void RefOperandWritesBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        result[t] = Join(Increment(ref i), Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void RefOperandWritesBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        result[t] = Join(Increment(ref i), Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    // The same before a call that suspends
    [GpuKernel]
    public static void OperandStoresBeforeSuspendingElementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 4;
        result[t] = Join(Store(values, t, 9), Combine((values[t], ValueAfterSync(5))));
    }

    [GpuKernel]
    public static void OperandStoresBeforeSuspendingElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 4;
        result[t] = Join(Store(values, t, 9), Combine((values[t], ValueAfterSync(5))));
    }

    // The index of a compound target writes it
    [GpuKernel]
    public static void CompoundTargetWritesBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        result[t] = 0;
        result[t + (i += 1) * 0] += Combine((i * 1, Warp.ShuffleSync(Full, 5, t)));
    }

    [GpuKernel]
    public static void CompoundTargetWritesBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        result[t] = 0;
        result[t + (i += 1) * 0] += Combine((i * 1, Warp.ShuffleSync(Full, 5, t)));
    }

    // A compound target is read before the call in the first element writes it: 4 + 95
    [GpuKernel]
    public static void CompoundTargetReadsBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 4;
        values[t] += Combine((Store(values, t, 9), Warp.ShuffleSync(Full, 5, t)));
        result[t] = values[t];
    }

    [GpuKernel]
    public static void CompoundTargetReadsBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 4;
        values[t] += Combine((Store(values, t, 9), Warp.ShuffleSync(Full, 5, t)));
        result[t] = values[t];
    }

    // An earlier variable of the same declaration writes it
    [GpuKernel]
    public static void DeclaratorWritesBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        int p = (i += 1), s = Combine((i * 1, Warp.ShuffleSync(Full, 5, t)));
        result[t] = p * 1000 + s;
    }

    [GpuKernel]
    public static void DeclaratorWritesBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        int p = (i += 1), s = Combine((i * 1, Warp.ShuffleSync(Full, 5, t)));
        result[t] = p * 1000 + s;
    }

    // An earlier member of an object initializer writes it
    [GpuKernel]
    public static void InitializerWritesBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        SplitAssignmentFields fields = new SplitAssignmentFields
        {
            First = (i += 1), Second = Combine((i * 1, Warp.ShuffleSync(Full, 5, t)))
        };
        result[t] = fields.First * 1000 + fields.Second;
    }

    [GpuKernel]
    public static void InitializerWritesBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        SplitAssignmentFields fields = new SplitAssignmentFields
        {
            First = (i += 1), Second = Combine((i * 1, Warp.ShuffleSync(Full, 5, t)))
        };
        result[t] = fields.First * 1000 + fields.Second;
    }

    // The tuple literal is in the value of an assignment that is the later operand
    [GpuKernel]
    public static void OperandWritesBeforeAssignedElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        result[t] = Join(i += 1, values[t] = Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void OperandWritesBeforeAssignedElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        result[t] = Join(i += 1, values[t] = Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));
    }

    // The operands are in the condition of an if
    [GpuKernel]
    public static void ConditionStoresBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 4;
        if (Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t)))) == 9095)
        {
            result[t] = 1;
        }
        else
        {
            result[t] = 2;
        }
    }

    [GpuKernel]
    public static void ConditionStoresBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 4;
        if (Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t)))) == 9095)
        {
            result[t] = 1;
        }
        else
        {
            result[t] = 2;
        }
    }

    // The operands are in an element of a deconstruction
    [GpuKernel]
    public static void DeconstructedOperandStoresBeforeElementsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 4;
        int x;
        (result[t], x) = (Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t)))), 1);
    }

    [GpuKernel]
    public static void DeconstructedOperandStoresBeforeElementsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 4;
        int x;
        (result[t], x) = (Join(Store(values, t, 9), Combine((values[t], Warp.ShuffleSync(Full, 5, t)))), 1);
    }

    // Two tuple literals: the second one reads what the shuffle of the first one left in p
    [GpuKernel]
    public static void ElementsOfTwoOperandsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Join(Combine((p, Warp.ShuffleSync(Full, p = 3, t))),
            Combine((p, Warp.ShuffleSync(Full, p = 4, t))));
    }

    [GpuKernel]
    public static void ElementsOfTwoOperandsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Join(Combine((p, Warp.ShuffleSync(Full, p = 3, t))),
            Combine((p, Warp.ShuffleSync(Full, p = 4, t))));
    }

    // The value of a ?? whose left operand is not null: the k = 1 never runs
    [GpuKernel]
    public static void ElementsOfAnUnusedCoalescedValueKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int k = 0;
        SplitAssignmentCell cell = default;
        cell.N = 4;
        int value = cell.N ?? Combine((k = 1, Warp.ShuffleSync(Full, 5, t)));
        result[t] = value * 10 + k;
    }

    [GpuKernel]
    public static void ElementsOfAnUnusedCoalescedValueWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int k = 0;
        SplitAssignmentCell cell = default;
        cell.N = 4;
        int value = cell.N ?? Combine((k = 1, Warp.ShuffleSync(Full, 5, t)));
        result[t] = value * 10 + k;
    }

    // An arm of a switch expression that is not selected: the k = 1 never runs
    [GpuKernel]
    public static void ElementsOfAnUnusedSwitchArmKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int k = 0;
        int value = (t >= 0 ? 0 : 1) switch
        {
            1 => Combine((k = 1, Warp.ShuffleSync(Full, 5, t))),
            _ => 7
        };
        result[t] = value * 10 + k;
    }

    [GpuKernel]
    public static void ElementsOfAnUnusedSwitchArmWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int k = 0;
        int value = (t >= 0 ? 0 : 1) switch
        {
            1 => Combine((k = 1, Warp.ShuffleSync(Full, 5, t))),
            _ => 7
        };
        result[t] = value * 10 + k;
    }

    // A local function writes the local that the element after the call reads
    [GpuKernel]
    public static void ElementAfterACallThatWritesItsLocalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        result[t] = Join(Bump(), Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));

        int Bump()
        {
            i += 1;
            return i;
        }
    }

    [GpuKernel]
    public static void ElementAfterACallThatWritesItsLocalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        result[t] = Join(Bump(), Combine((i * 1, Warp.ShuffleSync(Full, 5, t))));

        int Bump()
        {
            i += 1;
            return i;
        }
    }

    // The shuffle of the second literal writes what the first one reads
    [GpuKernel]
    public static void OperandsOfTwoLiteralsBeforeALaterWriteKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Join(Combine((p * 1, Warp.ShuffleSync(Full, 5, t))),
            Combine((p, Warp.ShuffleSync(Full, p = 4, t))));
    }

    [GpuKernel]
    public static void OperandsOfTwoLiteralsBeforeALaterWriteWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Join(Combine((p * 1, Warp.ShuffleSync(Full, 5, t))),
            Combine((p, Warp.ShuffleSync(Full, p = 4, t))));
    }

    // The shuffle of a later operand writes what the literal before it reads
    [GpuKernel]
    public static void ElementBeforeASplitOfALaterOperandKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Join(Combine((p * 1, Warp.ShuffleSync(Full, 5, t))), Warp.ShuffleSync(Full, p = 3, t));
    }

    [GpuKernel]
    public static void ElementBeforeASplitOfALaterOperandWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Join(Combine((p * 1, Warp.ShuffleSync(Full, 5, t))), Warp.ShuffleSync(Full, p = 3, t));
    }

    // The first element takes its type from the tuple, so it has no temporary
    [GpuKernel]
    public static void TargetTypedElementBeforeAReadOfItsLocalKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 0;
        result[t] = CombineTargetTyped((new(i++), i * 1, Warp.ShuffleSync(Full, 5, t)));
    }

    [GpuKernel]
    public static void TargetTypedElementBeforeAReadOfItsLocalWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 0;
        result[t] = CombineTargetTyped((new(i++), i * 1, Warp.ShuffleSync(Full, 5, t)));
    }

    // The statement reads the variable that an element declares
    [GpuKernel]
    public static void OutVariableOfAnElementReadLaterKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Combine((Twice(p, out var doubled), Warp.ShuffleSync(Full, 5, t))) + doubled;
    }

    [GpuKernel]
    public static void OutVariableOfAnElementReadLaterWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Combine((Twice(p, out var doubled), Warp.ShuffleSync(Full, 5, t))) + doubled;
    }

    // The deconstruction declares its targets, which evaluate nothing: the element before the call that suspends runs
    // first, and the log reads 12
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void DeclaredTargetsBeforeACallThatSuspendsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        var (x, y) = (LogStep(values, t, 1), LogStepSync(values, t, 2));
        result[t] = values[t] * 100 + x * 10 + y;
    }

    [GpuKernel]
    public static void DeclaredTargetsBeforeACallThatSuspendsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        var (x, y) = (LogStep(values, t, 1), LogStepSync(values, t, 2));
        result[t] = values[t] * 100 + x * 10 + y;
    }

    // Only the first target is declared
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void OneDeclaredTargetBeforeACallThatSuspendsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int y;
        (var x, y) = (LogStep(values, t, 1), LogStepSync(values, t, 2));
        result[t] = values[t] * 100 + x * 10 + y;
    }

    [GpuKernel]
    public static void OneDeclaredTargetBeforeACallThatSuspendsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int y;
        (var x, y) = (LogStep(values, t, 1), LogStepSync(values, t, 2));
        result[t] = values[t] * 100 + x * 10 + y;
    }

    // The constructor runs before the initializer, so the element reads what the constructor wrote: 55
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void InitializerAfterAConstructorThatWritesItsElementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        var box = new SplitAssignmentBox(values, t) { Pair = (values[t], Warp.ShuffleSync(Full, 5, t)) };
        result[t] = box.Pair.X * 10 + box.Pair.Y;
    }

    [GpuKernel]
    public static void InitializerAfterAConstructorThatWritesItsElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        var box = new SplitAssignmentBox(values, t) { Pair = (values[t], Warp.ShuffleSync(Full, 5, t)) };
        result[t] = box.Pair.X * 10 + box.Pair.Y;
    }

    // The left operand of && is always evaluated, and first
    [GpuKernel]
    public static void TupleLeftOfAnAndKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        bool isEqual = (p, Warp.ShuffleSync(Full, p = 3, t)) == (1, 3) && t >= 0;
        result[t] = isEqual ? 1 : 0;
    }

    [GpuKernel]
    public static void TupleLeftOfAnAndWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        bool isEqual = (p, Warp.ShuffleSync(Full, p = 3, t)) == (1, 3) && t >= 0;
        result[t] = isEqual ? 1 : 0;
    }

    // So is the left operand of ??
    [GpuKernel]
    public static void TupleLeftOfACoalesceKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = (int?)Digits((p, Warp.ShuffleSync(Full, p = 3, t))) ?? 9;
    }

    [GpuKernel]
    public static void TupleLeftOfACoalesceWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = (int?)Digits((p, Warp.ShuffleSync(Full, p = 3, t))) ?? 9;
    }

    // So is the operand of a switch expression
    [GpuKernel]
    public static void TupleThatASwitchSelectsOnKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        result[t] = Digits((p, Warp.ShuffleSync(Full, p = 3, t))) switch { 13 => 1, 33 => 2, _ => 0 };
    }

    [GpuKernel]
    public static void TupleThatASwitchSelectsOnWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        result[t] = Digits((p, Warp.ShuffleSync(Full, p = 3, t))) switch { 13 => 1, 33 => 2, _ => 0 };
    }

    // The elements of an array initializer are evaluated in order
    [GpuKernel]
    public static void TupleInAnArrayInitializerKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int p = 1;
        Span<int> digits = stackalloc int[] { Digits((p, Warp.ShuffleSync(Full, p = 3, t))), p };
        result[t] = digits[0] * 10 + digits[1];
    }

    [GpuKernel]
    public static void TupleInAnArrayInitializerWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int p = 1;
        Span<int> digits = stackalloc int[] { Digits((p, Warp.ShuffleSync(Full, p = 3, t))), p };
        result[t] = digits[0] * 10 + digits[1];
    }

    // The element before the split writes what the split reads
    [GpuKernel]
    public static void ArrayTargetBeforeAnElementThatTheSplitReadsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t], x) = (values[t + 32] = 7, Warp.ShuffleSync(Full, values[t + 32], t));
        result[t] = x * 1000 + values[t];
    }

    [GpuKernel]
    public static void ArrayTargetBeforeAnElementThatTheSplitReadsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t], x) = (values[t + 32] = 7, Warp.ShuffleSync(Full, values[t + 32], t));
        result[t] = x * 1000 + values[t];
    }

    // A deconstruction checks the bounds of its target before any element runs: the 7 is not written
    [GpuKernel]
    public static void OutOfRangeTargetBeforeAnElementThatWritesKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (values[t + 999], x) = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    [GpuKernel]
    public static void OutOfRangeTargetBeforeAnElementThatWritesWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (values[t + 999], x) = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    // The exception of the target comes first, not the one of the division
    [GpuKernel]
    public static void OutOfRangeTargetBeforeAnElementThatThrowsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int zero = result[t];
        int x;
        (values[t + 999], x) = (10 / zero, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    [GpuKernel]
    public static void OutOfRangeTargetBeforeAnElementThatThrowsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int zero = result[t];
        int x;
        (values[t + 999], x) = (10 / zero, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    // A field of an array element is checked with its element: the 7 is not written
    [GpuKernel]
    public static void OutOfRangeFieldTargetBeforeAnElementThatWritesKernel(SplitAssignmentCell[] cells, int[] result)
    {
        int t = ThreadIndex.X;
        int x;
        (cells[t + 999].N, x) = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    [GpuKernel]
    public static void OutOfRangeFieldTargetBeforeAnElementThatWritesWithMaskKernel(SplitAssignmentCell[] cells,
        int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (cells[t + 999].N, x) = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
        result[t] = x;
    }

    // No deconstruction: .NET checks the target of a simple assignment when it stores, after the 7 is written
    [GpuKernel]
    public static void OutOfRangeTargetOfATupleAssignmentKernel((int, int)[] pairs, int[] result)
    {
        int t = ThreadIndex.X;
        pairs[t + 999] = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
    }

    [GpuKernel]
    public static void OutOfRangeTargetOfATupleAssignmentWithMaskKernel((int, int)[] pairs, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        pairs[t + 999] = (result[t] = 7, Warp.ShuffleSync(Full, 5, t));
    }

    // The cast of the literal converts its first element explicitly
    [GpuKernel]
    public static void LiteralConvertedAsAWholeKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        values[t] = 300;
        result[t] = CombineNarrow(((byte, int))(values[t], Warp.ShuffleSync(Full, 5, t)));
    }

    [GpuKernel]
    public static void LiteralConvertedAsAWholeWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        values[t] = 300;
        result[t] = CombineNarrow(((byte, int))(values[t], Warp.ShuffleSync(Full, 5, t)));
    }

    // The element overflows in the context of the checked operator around the literal
    [GpuKernel]
    public static void CheckedLiteralOverflowsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int one = values[t] + 1;
        result[t] = checked(Combine((most + one, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void CheckedLiteralOverflowsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int one = values[t] + 1;
        result[t] = checked(Combine((most + one, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void CheckedOperandWithALiteralOverflowsKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int one = values[t] + 1;
        result[t] = checked(Join(1, Combine((most + one, Warp.ShuffleSync(Full, 5, t)))));
    }

    [GpuKernel]
    public static void CheckedOperandWithALiteralOverflowsWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int one = values[t] + 1;
        result[t] = checked(Join(1, Combine((most + one, Warp.ShuffleSync(Full, 5, t)))));
    }

    // Two operands throw: C# reports the one that it evaluates first
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void EarlierDivisionThrowsBeforeAnElementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int zero = values[t];
        result[t] = Join(Rows / zero, Combine((checked(most + zero + 1), Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void EarlierDivisionThrowsBeforeAnElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int zero = values[t];
        result[t] = Join(Rows / zero, Combine((checked(most + zero + 1), Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void EarlierOverflowThrowsBeforeAnElementKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int zero = values[t];
        result[t] = Join(checked(most + zero + 1), Combine((Rows / zero, Warp.ShuffleSync(Full, 5, t))));
    }

    [GpuKernel]
    public static void EarlierOverflowThrowsBeforeAnElementWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int zero = values[t];
        result[t] = Join(checked(most + zero + 1), Combine((Rows / zero, Warp.ShuffleSync(Full, 5, t))));
    }

    // Built where every kernel runs on CPU stacks: the state machine, which the auto build picks for these kernels,
    // throws GpuOnlyException at a shuffle in a checked block on the managed path (#3150)
#if CURIUS_BOTH_STACKS
    // The element wraps in the context of the unchecked operator around the literal
    [GpuKernel]
    public static void UncheckedLiteralInACheckedBlockKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int one = values[t] + 1;
        checked
        {
            result[t] = unchecked(Combine((most + one, Warp.ShuffleSync(Full, 5,
            t)))) == unchecked(int.MinValue * 10 + 5) ? 1 : 2;
        }
    }

    [GpuKernel]
    public static void UncheckedLiteralInACheckedBlockWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int one = values[t] + 1;
        checked
        {
            result[t] = unchecked(Combine((most + one, Warp.ShuffleSync(Full, 5,
            t)))) == unchecked(int.MinValue * 10 + 5) ? 1 : 2;
        }
    }
#endif

#if CURIUS_BOTH_STACKS
    [GpuKernel]
    public static void UncheckedElementInACheckedBlockKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int most = int.MaxValue;
        int one = values[t] + 1;
        checked
        {
            result[t] = First((unchecked(most + one), Warp.ShuffleSync(Full, 5, t))) == int.MinValue ? 1 : 2;
        }
    }

    [GpuKernel]
    public static void UncheckedElementInACheckedBlockWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int most = int.MaxValue;
        int one = values[t] + 1;
        checked
        {
            result[t] = First((unchecked(most + one), Warp.ShuffleSync(Full, 5, t))) == int.MinValue ? 1 : 2;
        }
    }
#endif

#if CURIUS_BOTH_STACKS
    // The cast is checked, and what it converts runs once
    [GpuKernel]
    public static void CastElementInACheckedBlockKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        int i = 1;
        checked
        {
            result[t] = Combine(((byte)Bump(), Warp.ShuffleSync(Full, 5, t)));
        }

        int Bump()
        {
            i += 1;
            return i;
        }
    }

    [GpuKernel]
    public static void CastElementInACheckedBlockWithMaskKernel(int[] values, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = 1;
        checked
        {
            result[t] = Combine(((byte)Bump(), Warp.ShuffleSync(Full, 5, t)));
        }

        int Bump()
        {
            i += 1;
            return i;
        }
    }
#endif

    [GpuDeviceFunction]
    private static int Digits((int Tens, int Ones) pair) => pair.Tens * 10 + pair.Ones;
}

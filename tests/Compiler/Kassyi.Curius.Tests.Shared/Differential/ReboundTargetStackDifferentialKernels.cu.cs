using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
/// <summary>A struct with a field and a property that sets it, the variables that a ref local names.</summary>
public partial struct ReboundTargetPlain
{
    public int X;

    public int Value
    {
        get => X;
        set => X = value;
    }

    public int this[int index]
    {
        get => X + index;
        set => X = value + index * 10;
    }
}

[System.Runtime.CompilerServices.InlineArray(2)]
public struct ReboundTargetInlineInt2
{
    private int _element0;
}

#endif
/// <summary>
/// Kernels that store through a <c>ref</c> variable which a later operand of the same statement binds to another
/// variable, with a split point in the value. C# finds the variable of each target from left to right before the value
/// runs, so the store goes to the variable that the target named. The state machine cannot keep the <c>ref</c> local
/// across the split, so the kernels are built only where they run on CPU stacks. Each kernel but
/// <c>PerLaneValueWithoutMaskKernel</c> reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes
/// of the stack models, and writes the values of the variables as the digits of one number.
/// </summary>
[SkipSnapshotConsistency("Built only where the kernels run on CPU stacks; the state machine would reject it")]
public static partial class ReboundTargetStackDifferentialKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    public const uint Full = 0xFFFFFFFFu;

    // The second target binds r again: the 5 goes to a, the variable r named first
    [GpuKernel]
    public static void LaterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, (r = ref b).X) = (Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // Two later targets bind r, one after the other
    [GpuKernel]
    public static void ThreeTargetsKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, (r = ref b).X, (r = ref d).X) = (Warp.ShuffleSync(Full, 5, 0), 2, 3);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The target that the rebinding moves is not the first one
    [GpuKernel]
    public static void SecondTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (d.X, r.X, (r = ref b).X) = (Warp.ShuffleSync(Full, 1, 0), 5, 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The targets are in a nested tuple
    [GpuKernel]
    public static void NestedTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        ((r.X, (r = ref b).X), d.X) = ((Warp.ShuffleSync(Full, 5, 0), 2), 3);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The value binds r again before the split
    [GpuKernel]
    public static void ValueKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, d.X) = ((r = ref b).X + Warp.ShuffleSync(Full, 5, 0), 3);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The first target is a property with a setter
    [GpuKernel]
    public static void SetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.Value, (r = ref b).X) = (Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The setter is called on the variable that the rebinding yields
    [GpuKernel]
    public static void LaterSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, (r = ref b).Value) = (Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The target is an element of the inline array that r names
    [GpuKernel]
    public static void InlineArrayTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        ref ReboundTargetInlineInt2 r = ref a;
        (r[1], (r = ref b)[1]) = (Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10 + a[0] + b[0];
    }

    // The later target is the variable that the ref assignment yields itself
    [GpuKernel]
    public static void VariableTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int a = 0;
        int b = 0;
        int d = 0;
        ref int r = ref a;
        (d, (r = ref b)) = ((r = ref a) + Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a * 100 + b * 10 + d;
    }

    // The later target is the variable that a ref assignment yields, and the value binds the first target again
    [GpuKernel]
    public static void VariableAfterFieldTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        int d = 0;
        int e = 0;
        ref ReboundTargetPlain r = ref a;
        ref int q = ref e;
        (r.X, (q = ref d)) = ((r = ref b).X + Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d + e;
    }

    // A simple assignment to the ref variable itself: here .NET prints the same number
    [GpuKernel]
    public static void WholeSimpleTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int a = 0;
        int b = 0;
        int d = 0;
        ref int r = ref a;
        r = (r = ref b) + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = a * 100 + b * 10 + d;
    }

    // A simple assignment calls the setter on the variable that r named before the value
    [GpuKernel]
    public static void SimpleSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value = (r = ref b).X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // A compound assignment reads and sets the same variable
    [GpuKernel]
    public static void CompoundSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value += (r = ref b).X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The split and the rebinding are in one branch of a conditional operator
    [GpuKernel]
    public static void ConditionalSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value = ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The assignment is an operand after a read of memory, which the threads may change while the split waits
    [GpuKernel]
    public static void ConditionalSetterAfterAnOperandKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ref ReboundTargetPlain r = ref a;
        int x = result[ThreadIndex.X] * 0 +
                (r.Value = ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + x;
    }

    // The first element writes the variable that the operand before the assignment reads: the target moves in front of
    // the statement, the element does not
    [GpuKernel]
    public static void TupleAssignmentAfterAnOperandKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        result[t] = 1;
        (int, int) a = default;
        (int, int) b = default;
        ref (int, int) r = ref a;
        int x = result[t] + Digits(r = ((result[t] = 3) + (r = ref b).Item1, Warp.ShuffleSync(Full, 5, 0)));
        result[t] = b.Item1 * 10000 + a.Item1 * 1000 + a.Item2 * 100 + x;
    }

    [GpuDeviceFunction]
    private static int Digits((int, int) pair) => pair.Item1 * 10 + pair.Item2;

    // A compound assignment whose value splits in one branch
    [GpuKernel]
    public static void ConditionalCompoundSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value += ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The condition binds r again, a branch splits
    [GpuKernel]
    public static void ConditionSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value = (r = ref b).X == 0 ? Warp.ShuffleSync(Full, 5, 0) : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The left operand of && binds r again, the right one splits
    [GpuKernel]
    public static void LogicalAndSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value = (r = ref b).X == 0 && Warp.ShuffleSync(Full, 5, 0) == 5 ? 5 : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The left operand of || binds r again, the right one splits
    [GpuKernel]
    public static void LogicalOrSetterTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        ref ReboundTargetPlain r = ref a;
        r.Value = (r = ref b).X != 0 || Warp.ShuffleSync(Full, 5, 0) == 5 ? 5 : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // An index of the target binds r before the split: the element is one of a
    [GpuKernel]
    public static void IndexTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        ref ReboundTargetInlineInt2 r = ref a;
        r[(r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0)] = 5;
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10;
    }

    // An increment of such an element
    [GpuKernel]
    public static void IndexIncrementTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        ref ReboundTargetInlineInt2 r = ref a;
        r[(r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0)]++;
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10;
    }

    // A compound assignment to such an element
    [GpuKernel]
    public static void IndexCompoundTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        ref ReboundTargetInlineInt2 r = ref a;
        r[(r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0)] += 4;
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10;
    }

    // The index splits in one branch of a conditional operator
    [GpuKernel]
    public static void IndexConditionalTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        ref ReboundTargetInlineInt2 r = ref a;
        r[ThreadIndex.X >= 0 ? (r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0) : 0] = 5;
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10;
    }

    // A read of such an element
    [GpuKernel]
    public static void IndexReadKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        a[1] = 4;
        ref ReboundTargetInlineInt2 r = ref a;
        int d = r[(r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0)];
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10 + d;
    }

    // A read through a read-only reference
    [GpuKernel]
    public static void IndexReadOnlyReadKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetInlineInt2 a = default;
        ReboundTargetInlineInt2 b = default;
        a[1] = 4;
        ref readonly ReboundTargetInlineInt2 r = ref a;
        int d = r[(r = ref b)[0] + Warp.ShuffleSync(Full, 1, 0)];
        result[ThreadIndex.X] = a[1] * 100 + b[1] * 10 + d;
    }

    // The setter of an indexer, whose index binds r before the split
    [GpuKernel]
    public static void IndexerTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ref ReboundTargetPlain r = ref a;
        r[(r = ref b).X + Warp.ShuffleSync(Full, 1, 0)] = 5;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The target binds r, which the value reads
    [GpuKernel]
    public static void SetterOfRebindingTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        b.X = 3;
        ref ReboundTargetPlain r = ref a;
        (r = ref b).Value = r.X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // The target binds r, which a branch of the value reads
    [GpuKernel]
    public static void SetterOfRebindingConditionalTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        a.X = 1;
        b.X = 3;
        ref ReboundTargetPlain r = ref a;
        (r = ref b).Value = ThreadIndex.X >= 0 ? r.X + Warp.ShuffleSync(Full, 5, 0) : 1;
        result[ThreadIndex.X] = a.X * 100 + b.X * 10;
    }

    // A simple assignment keeps the same order
    [GpuKernel]
    public static void SimpleTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        r.X = (r = ref b).X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // A branch of a conditional in the value of a deconstruction binds r again
    [GpuKernel]
    public static void ConditionalValueKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, d.X) = (ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1, 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // Only the second target goes through r
    [GpuKernel]
    public static void ConditionalSecondTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (d.X, r.X) = (ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1, 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // The condition binds r again, and the first target is a property with a setter
    [GpuKernel]
    public static void ConditionValueKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.Value, d.X) = ((r = ref b).X == 0 ? Warp.ShuffleSync(Full, 5, 0) : 1, 2);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // A later target binds r again, in front of a conditional in the value
    [GpuKernel]
    public static void ConditionalNestedTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        ((r.X, (r = ref b).X), d.X) = ((ThreadIndex.X >= 0 ? Warp.ShuffleSync(Full, 5, 0) : 1, 2), 3);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + d.X;
    }

    // One conditional is in the index of a later target, one in the value
    [GpuKernel]
    public static void ConditionalIndexInTargetKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetInlineInt2 v = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, v[ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 1, 0) : 0]) =
            (ThreadIndex.X >= 0 ? Warp.ShuffleSync(Full, 5, 0) : 1, 3);
        result[ThreadIndex.X] = a.X * 100 + b.X * 10 + v[1];
    }

    // The setter runs on the element that r.X selected first
    [GpuKernel]
    public static void SpanSetterKernel(int[] result, ReboundTargetPlain[] cells)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        b.X = 1;
        ref ReboundTargetPlain r = ref a;
        Span<ReboundTargetPlain> w = cells.AsSpan(ThreadIndex.X * 2, 2);
        w[r.X].Value = (r = ref b).X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = w[0].X * 1000 + w[1].X * 100 + a.X * 10 + b.X;
    }

    // So it does when the split is on one branch
    [GpuKernel]
    public static void ConditionalSpanSetterKernel(int[] result, ReboundTargetPlain[] cells)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        b.X = 1;
        ref ReboundTargetPlain r = ref a;
        Span<ReboundTargetPlain> w = cells.AsSpan(ThreadIndex.X * 2, 2);
        w[r.X].Value = ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1;
        result[ThreadIndex.X] = w[0].X * 1000 + w[1].X * 100 + a.X * 10 + b.X;
    }

    // The index of an indexer on a span element is read before the value
    [GpuKernel]
    public static void SpanIndexerKernel(int[] result, ReboundTargetPlain[] cells)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        b.X = 1;
        ref ReboundTargetPlain r = ref a;
        Span<ReboundTargetPlain> w = cells.AsSpan(ThreadIndex.X * 2, 2);
        w[r.X][r.X] = (r = ref b).X + Warp.ShuffleSync(Full, 5, 0);
        result[ThreadIndex.X] = w[0].X * 1000 + w[1].X * 100 + a.X * 10 + b.X;
    }

    // A setter on a span element in a deconstruction, in front of a target through r
    [GpuKernel]
    public static void SpanSetterTargetKernel(int[] result, ReboundTargetPlain[] cells)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        b.X = 1;
        ref ReboundTargetPlain r = ref a;
        Span<ReboundTargetPlain> w = cells.AsSpan(ThreadIndex.X * 2, 2);
        (w[r.X].Value, r.X) = ((r = ref b).X + Warp.ShuffleSync(Full, 5, 0), 2);
        result[ThreadIndex.X] = w[0].X * 1000 + w[1].X * 100 + a.X * 10 + b.X;
    }

    // The same with a conditional in the value
    [GpuKernel]
    public static void ConditionalSpanSetterTargetKernel(int[] result, ReboundTargetPlain[] cells)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        b.X = 1;
        ref ReboundTargetPlain r = ref a;
        Span<ReboundTargetPlain> w = cells.AsSpan(ThreadIndex.X * 2, 2);
        (w[r.X].Value, r.X) = (ThreadIndex.X >= 0 ? (r = ref b).X + Warp.ShuffleSync(Full, 5, 0) : 1, 2);
        result[ThreadIndex.X] = w[0].X * 1000 + w[1].X * 100 + a.X * 10 + b.X;
    }

    // Every lane passes another value, so a value of another thread shows
    [GpuKernel]
    public static void PerLaneValueKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, d.X) = ((r = ref b).X + Warp.ShuffleSync(Full, t + 1, 31 - t), 3);
        result[t] = a.X * 1000 + b.X * 100 + d.X;
    }

    // The same without the read of the mask
    [GpuKernel]
    public static void PerLaneValueWithoutMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        ReboundTargetPlain a = default;
        ReboundTargetPlain b = default;
        ReboundTargetPlain d = default;
        ref ReboundTargetPlain r = ref a;
        (r.X, d.X) = ((r = ref b).X + Warp.ShuffleSync(Full, t + 1, 31 - t), 3);
        result[t] = a.X * 1000 + b.X * 100 + d.X;
    }
#endif
}

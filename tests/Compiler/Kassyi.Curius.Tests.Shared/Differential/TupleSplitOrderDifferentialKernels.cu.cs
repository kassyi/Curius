#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels with a tuple literal around or before a call that splits, and with a split written in parentheses: C#
/// evaluates the elements and the operands from left to right. Every thread writes only its own element and reaches
/// every barrier, so the C# of each thread alone defines the result. Each kernel has a twin that reads
/// <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models, and one that asks for
/// the state machine.
/// </summary>
public static partial class TupleSplitOrderDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static int Join((int, int) pair) => pair.Item1 * 100 + pair.Item2;

    [GpuDeviceFunction]
    public static int Weigh(int first, int second) => first * 1000 + second;

    [GpuDeviceFunction]
    public static int WeighPair((int, int) pair, int last) => pair.Item1 * 100 + pair.Item2 * 10 + last;

    [GpuDeviceFunction]
    public static int WeighNullable((int, int?) pair, int last) => pair.Item1 * 100 + (pair.Item2 ?? 5) * 10 + last;

    [GpuDeviceFunction]
    public static int WriteAndWait(int[] data, int t)
    {
        Gpu.SyncThreads();
        data[t] = 999;
        return 12;
    }

    [GpuDeviceFunction]
    public static int Raise(ref int value)
    {
        Gpu.SyncThreads();
        value += 9;
        return value;
    }

    [GpuDeviceFunction]
    public static int RaiseOut(ref int value, out int twice)
    {
        Gpu.SyncThreads();
        value += 9;
        twice = value * 2;
        return value;
    }

    [GpuDeviceFunction]
    public static (int, int) ReturnPair(int[] data, int t) => (data[t], WriteAndWait(data, t));

    // Both elements of a declaration
    [GpuKernel]
    public static void DeclarationKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        (int, int) u = (data[t], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel]
    public static void DeclarationWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        (int, int) u = (data[t], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void DeclarationOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        (int, int) u = (data[t], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    // The literal of the second declarator
    [GpuKernel]
    public static void TwoDeclaratorsKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        (int, int) w = (p, 2), u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item2 * 10 + w.Item1;
    }

    [GpuKernel]
    public static void TwoDeclaratorsWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        (int, int) w = (p, 2), u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item2 * 10 + w.Item1;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void TwoDeclaratorsOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        (int, int) w = (p, 2), u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item2 * 10 + w.Item1;
    }

    // The right operand of a binary operator
    [GpuKernel]
    public static void RightOperandKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = data[t] + Join((p, WriteAndWait(data, t)));
        data[t] = r;
    }

    [GpuKernel]
    public static void RightOperandWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = data[t] + Join((p, WriteAndWait(data, t)));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RightOperandOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = data[t] + Join((p, WriteAndWait(data, t)));
        data[t] = r;
    }

    // A split under a condition in the right operand
    [GpuKernel]
    public static void RightOperandConditionalKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = p + Join((p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0));
        data[t] = r;
    }

    [GpuKernel]
    public static void RightOperandConditionalWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = p + Join((p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void RightOperandConditionalOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = p + Join((p, t >= 0 ? Warp.ShuffleSync(Full, p = 3, t) : 0));
        data[t] = r;
    }

    // The value of a compound assignment
    [GpuKernel]
    public static void CompoundValueKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int i = t;
        other[i] += Join((p, Warp.ShuffleSync(Full, i = 0, t) + 7));
        data[t] = i;
    }

    [GpuKernel]
    public static void CompoundValueWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int i = t;
        other[i] += Join((p, Warp.ShuffleSync(Full, i = 0, t) + 7));
        data[t] = i;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CompoundValueOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int i = t;
        other[i] += Join((p, Warp.ShuffleSync(Full, i = 0, t) + 7));
        data[t] = i;
    }

    // An argument after another one
    [GpuKernel]
    public static void ArgumentKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, Join((p, Warp.ShuffleSync(Full, p = 3, t))));
        data[t] = r;
    }

    [GpuKernel]
    public static void ArgumentWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, Join((p, Warp.ShuffleSync(Full, p = 3, t))));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ArgumentOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, Join((p, Warp.ShuffleSync(Full, p = 3, t))));
        data[t] = r;
    }

    // A literal without a type of its own, before the operand that splits
    [GpuKernel]
    public static void BeforeASplitKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighNullable((p, null), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    [GpuKernel]
    public static void BeforeASplitWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighNullable((p, null), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BeforeASplitOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighNullable((p, null), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    // A literal whose later element writes what the earlier one reads
    [GpuKernel]
    public static void AssignsBeforeASplitKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, p = 5), Warp.ShuffleSync(Full, p = 3, t)) * 10 + p;
        data[t] = r;
    }

    [GpuKernel]
    public static void AssignsBeforeASplitWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, p = 5), Warp.ShuffleSync(Full, p = 3, t)) * 10 + p;
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void AssignsBeforeASplitOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, p = 5), Warp.ShuffleSync(Full, p = 3, t)) * 10 + p;
        data[t] = r;
    }

    // A literal that splits, before another split
    [GpuKernel]
    public static void SplitsBeforeASplitKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, Warp.ShuffleSync(Full, p = 4, t)), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    [GpuKernel]
    public static void SplitsBeforeASplitWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, Warp.ShuffleSync(Full, p = 4, t)), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SplitsBeforeASplitOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = WeighPair((p, Warp.ShuffleSync(Full, p = 4, t)), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = r;
    }

    // A branch of a conditional
    [GpuKernel]
    public static void BranchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = t >= 0 ? (p, Warp.ShuffleSync(Full, p = 3, t)) : (0, 0);
        data[t] = u.Item1 * 10 + u.Item2;
    }

    [GpuKernel]
    public static void BranchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = t >= 0 ? (p, Warp.ShuffleSync(Full, p = 3, t)) : (0, 0);
        data[t] = u.Item1 * 10 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void BranchOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = t >= 0 ? (p, Warp.ShuffleSync(Full, p = 3, t)) : (0, 0);
        data[t] = u.Item1 * 10 + u.Item2;
    }

    // A literal in a literal
    [GpuKernel]
    public static void NestedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = ((p, q), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel]
    public static void NestedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = ((p, q), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = ((p, q), Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    // A split in the inner literal
    [GpuKernel]
    public static void NestedSplitKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p, Warp.ShuffleSync(Full, p = 3, t)), p);
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel]
    public static void NestedSplitWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p, Warp.ShuffleSync(Full, p = 3, t)), p);
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NestedSplitOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p, Warp.ShuffleSync(Full, p = 3, t)), p);
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    // More than the seven elements of one ValueTuple
    [GpuKernel]
    public static void NineElementsKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = (p, 1, 2, 3, 4, 5, 6, q, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item8 * 10 + u.Item9;
    }

    [GpuKernel]
    public static void NineElementsWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = (p, 1, 2, 3, 4, 5, 6, q, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item8 * 10 + u.Item9;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void NineElementsOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int q = 2;
        var u = (p, 1, 2, 3, 4, 5, 6, q, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = u.Item1 * 100 + u.Item8 * 10 + u.Item9;
    }

    // A variable before and after the split that writes it
    [GpuKernel]
    public static void SameVariableTwiceKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, Warp.ShuffleSync(Full, p = 3, t), p);
        data[t] = u.Item1 * 100 + u.Item2 * 10 + u.Item3;
    }

    [GpuKernel]
    public static void SameVariableTwiceWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, Warp.ShuffleSync(Full, p = 3, t), p);
        data[t] = u.Item1 * 100 + u.Item2 * 10 + u.Item3;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SameVariableTwiceOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, Warp.ShuffleSync(Full, p = 3, t), p);
        data[t] = u.Item1 * 100 + u.Item2 * 10 + u.Item3;
    }

    // Elements converted to a wider type
    [GpuKernel]
    public static void WidenedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        (long, long) u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = (int)(u.Item1 * 10 + u.Item2);
    }

    [GpuKernel]
    public static void WidenedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        (long, long) u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = (int)(u.Item1 * 10 + u.Item2);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void WidenedOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        (long, long) u = (p, Warp.ShuffleSync(Full, p = 3, t));
        data[t] = (int)(u.Item1 * 10 + u.Item2);
    }

    // A split in the right operand of && of an element
    [GpuKernel]
    public static void AndAlsoKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, p == 1 && Warp.ShuffleSync(Full, p = 3, t) == 3);
        data[t] = u.Item1 * 10 + (u.Item2 ? 1 : 0) + p;
    }

    [GpuKernel]
    public static void AndAlsoWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, p == 1 && Warp.ShuffleSync(Full, p = 3, t) == 3);
        data[t] = u.Item1 * 10 + (u.Item2 ? 1 : 0) + p;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void AndAlsoOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = (p, p == 1 && Warp.ShuffleSync(Full, p = 3, t) == 3);
        data[t] = u.Item1 * 10 + (u.Item2 ? 1 : 0) + p;
    }

    // A field of the literal
    [GpuKernel]
    public static void FieldKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = (p, Warp.ShuffleSync(Full, p = 3, t)).Item1 * 10 + p;
        data[t] = r;
    }

    [GpuKernel]
    public static void FieldWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = (p, Warp.ShuffleSync(Full, p = 3, t)).Item1 * 10 + p;
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FieldOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = (p, Warp.ShuffleSync(Full, p = 3, t)).Item1 * 10 + p;
        data[t] = r;
    }

    // The literal a device function returns
    [GpuKernel]
    public static void ReturnedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        var u = ReturnPair(data, t);
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel]
    public static void ReturnedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        var u = ReturnPair(data, t);
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ReturnedOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        var u = ReturnPair(data, t);
        data[t] = u.Item1 * 3 + u.Item2;
    }

    // An element that another thread writes after the barrier
    [GpuKernel]
    public static void ElementOfAnotherThreadKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        var u = (data[t ^ 1], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel]
    public static void ElementOfAnotherThreadWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        var u = (data[t ^ 1], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ElementOfAnotherThreadOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        var u = (data[t ^ 1], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    // A cast of the whole literal that narrows
    [GpuKernel]
    public static void CastToNarrowerKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte, byte))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel]
    public static void CastToNarrowerWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte, byte))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CastToNarrowerOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte, byte))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    // A cast of the whole literal from a floating-point value
    [GpuKernel]
    public static void CastFromFloatKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        float f = 2.75f + t;
        var u = ((int, int))(f, (f = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel]
    public static void CastFromFloatWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        float f = 2.75f + t;
        var u = ((int, int))(f, (f = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CastFromFloatOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        float f = 2.75f + t;
        var u = ((int, int))(f, (f = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    // A cast in a checked context that cannot overflow
    [GpuKernel]
    public static void CheckedCastToWiderKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = checked(((long, long))(p, (p = 5) + WriteAndWait(data, t)));
        data[t] = (int)(u.Item1 * 100 + u.Item2);
    }

    [GpuKernel]
    public static void CheckedCastToWiderWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = checked(((long, long))(p, (p = 5) + WriteAndWait(data, t)));
        data[t] = (int)(u.Item1 * 100 + u.Item2);
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CheckedCastToWiderOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = checked(((long, long))(p, (p = 5) + WriteAndWait(data, t)));
        data[t] = (int)(u.Item1 * 100 + u.Item2);
    }

    // A cast of the whole literal that narrows into a nullable element
    [GpuKernel]
    public static void CastToNullableKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte?, int))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    [GpuKernel]
    public static void CastToNullableWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte?, int))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CastToNullableOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int big = 300 + t;
        var u = ((byte?, int))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    // A cast of the whole literal from one nullable type to another
    [GpuKernel]
    public static void CastBetweenNullablesKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int? some = 300 + t;
        var u = ((byte?, int))(some, (some = 5).GetValueOrDefault() + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    [GpuKernel]
    public static void CastBetweenNullablesWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int? some = 300 + t;
        var u = ((byte?, int))(some, (some = 5).GetValueOrDefault() + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CastBetweenNullablesOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int? some = 300 + t;
        var u = ((byte?, int))(some, (some = 5).GetValueOrDefault() + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    // A cast of a literal in a literal
    [GpuKernel]
    public static void CastNestedLiteralKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int big = 300 + t;
        var u = (((byte, byte), int))((big, p), (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel]
    public static void CastNestedLiteralWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int big = 300 + t;
        var u = (((byte, byte), int))((big, p), (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CastNestedLiteralOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int big = 300 + t;
        var u = (((byte, byte), int))((big, p), (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    // A split in parentheses, in a literal
    [GpuKernel]
    public static void ParenthesizedElementKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p), (Raise(ref p)));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel]
    public static void ParenthesizedElementWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p), (Raise(ref p)));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedElementOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        var u = ((p), (Raise(ref p)));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    // A split in parentheses, as an argument
    [GpuKernel]
    public static void ParenthesizedArgumentKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (Raise(ref p)));
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedArgumentWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (Raise(ref p)));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedArgumentOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (Raise(ref p)));
        data[t] = r;
    }

    // A split in two pairs of parentheses
    [GpuKernel]
    public static void ParenthesizedTwiceKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, ((Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedTwiceWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, ((Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedTwiceOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, ((Raise(ref p))));
        data[t] = r;
    }

    // A split in parentheses, as the right operand
    [GpuKernel]
    public static void ParenthesizedOperandKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = p * 100 + (Raise(ref p));
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedOperandWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = p * 100 + (Raise(ref p));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedOperandOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = p * 100 + (Raise(ref p));
        data[t] = r;
    }

    // A cast of a split in parentheses
    [GpuKernel]
    public static void ParenthesizedCastKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (int)(long)(Raise(ref p)));
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedCastWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (int)(long)(Raise(ref p)));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedCastOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (int)(long)(Raise(ref p)));
        data[t] = r;
    }

    // A split in parentheses in checked(...)
    [GpuKernel]
    public static void ParenthesizedCheckedKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, checked((Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedCheckedWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, checked((Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedCheckedOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, checked((Raise(ref p))));
        data[t] = r;
    }

    // Arithmetic outside checked(...), beside operands inside it
    [GpuKernel]
    public static void CheckedBesideArithmeticKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p * 2, checked(Weigh(p, Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel]
    public static void CheckedBesideArithmeticWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p * 2, checked(Weigh(p, Raise(ref p))));
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void CheckedBesideArithmeticOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p * 2, checked(Weigh(p, Raise(ref p))));
        data[t] = r;
    }

    // A split in parentheses with an out variable
    [GpuKernel]
    public static void ParenthesizedOutKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (RaiseOut(ref p, out int w))) * 100 + w;
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedOutWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (RaiseOut(ref p, out int w))) * 100 + w;
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedOutOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, (RaiseOut(ref p, out int w))) * 100 + w;
        data[t] = r;
    }

    // A split in parentheses in a branch of a conditional
    [GpuKernel]
    public static void ParenthesizedBranchKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, t >= 0 ? (Raise(ref p)) : 0);
        data[t] = r;
    }

    [GpuKernel]
    public static void ParenthesizedBranchWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, t >= 0 ? (Raise(ref p)) : 0);
        data[t] = r;
    }

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void ParenthesizedBranchOnStateMachineKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int p = 1;
        int r = Weigh(p, t >= 0 ? (Raise(ref p)) : 0);
        data[t] = r;
    }
}

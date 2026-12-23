using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

#if CURIUS_BOTH_STACKS
/// <summary>A struct with a field and a property that sets it, the variables that a ref local names.</summary>
public partial struct ReboundTargetPlain
{
    public int X;

    public int Value
    {
        get => X;
        set => X = value;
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
/// across the split, so the kernels are built only with both CPU paths on stacks. Each kernel reads
/// <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models, and writes the values
/// of the variables as the digits of one number.
/// </summary>
[SkipSnapshotConsistency("Built only with both CPU paths on stacks, where the state machine would reject it")]
public static partial class ReboundTargetStackDifferentialKernels
{
#if CURIUS_BOTH_STACKS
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
#endif
}

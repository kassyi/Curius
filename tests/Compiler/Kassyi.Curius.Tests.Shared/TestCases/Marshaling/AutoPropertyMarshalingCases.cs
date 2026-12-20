using System;
using Kassyi.Curius.Core;

namespace AutoPropertyMarshaling;

// Structs that the launcher converts and that hold their arrays, a struct or a view behind an auto-property: the
// generated code uses such a member as a variable (ref, in, assignment), which a property is not
public struct Pair
{
    public int[] A { get; set; }
    public int[] B { get; set; }
}

public struct Inner
{
    public int[] Items;
}

public struct Outer
{
    public Inner I { get; set; }
    public int N;
}

public struct MemHolder
{
    public Memory<int> M { get; set; }
}

public struct GetOnly
{
    public GetOnly(int[] a)
    {
        A = a;
    }

    public int[] A { get; }
}

public static partial class AutoPropertyKernels
{
    [GpuKernel]
    public static void AutoPropertyKernel(ref int[] x, Pair h, int[] o)
    {
        o[0] = x == h.A ? 1 : 0;
        o[1] = h.A == h.B ? 1 : 0;
    }

    [GpuKernel]
    public static void NestedKernel(ref int[] x, Outer h, int[] o)
    {
        o[0] = h.I.Items[0];
    }

    [GpuKernel]
    public static void NestedNoRefKernel(Outer h, int[] o)
    {
        o[0] = h.I.Items[0];
    }

    [GpuKernel]
    public static void MemoryKernel(ref int[] x, MemHolder h, int[] o)
    {
        o[0] = h.M.Span[0];
    }

    [GpuKernel]
    public static void RefStructKernel(ref int[] x, ref Pair h, int[] o)
    {
        h.A[0] = 1;
        o[0] = 1;
    }

    [GpuKernel]
    public static void GetOnlyKernel(ref int[] x, GetOnly h, int[] o)
    {
        o[0] = h.A[0];
    }

    [GpuKernel]
    public static void RefGetOnlyKernel(ref GetOnly h, int[] o)
    {
        o[0] = h.A[0];
    }

    [GpuKernel]
    public static void SpanBesideKernel(Span<int> s, Pair h, int[] o)
    {
        o[0] = s[0] + h.A[0];
    }
}

#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>An element that holds a <see cref="HeldRefBag"/>, which an argument may refer to by itself.</summary>
public struct HeldOuterBag
{
    public int Id;
    public HeldRefBag Inner;
}

/// <summary>A struct that holds an array of <see cref="HeldOuterBag"/>.</summary>
public struct HeldOuterBagHolder
{
    public HeldOuterBag[] Outers;
}

/// <summary>Two references and nothing else, so any two neighbors in an array of references are one.</summary>
public struct ShiftedPair
{
    public int[] A;
    public int[] B;
}

/// <summary>Two views of <see cref="ShiftedPair"/>, which may start one reference apart.</summary>
public struct ShiftedPairViews
{
    public Memory<ShiftedPair> First;
    public Memory<ShiftedPair> Second;
}

/// <summary>Two values whose layout the host chooses, so the launcher converts them; both layouts are the same.</summary>
[StructLayout(LayoutKind.Auto)]
public struct HeldAutoPair
{
    public int First;
    public int Second;
}

/// <summary>A struct that holds an array of <see cref="HeldAutoPair"/>.</summary>
public struct HeldAutoPairHolder
{
    public HeldAutoPair[] Pairs;
}

/// <summary>
/// Two fields of one struct type, each of which holds an array of converted elements that hold no arrays themselves.
/// </summary>
public struct HeldAutoPairHolderPair
{
    public HeldAutoPairHolder First;
    public HeldAutoPairHolder Second;
}

/// <summary>A struct that holds an array of values.</summary>
public struct HeldValues
{
    public int[] Items;
}

/// <summary>Two views of values.</summary>
public struct HeldValueViews
{
    public Memory<int> First;
    public Memory<int> Second;
}

/// <summary>Views of values in a struct of the argument.</summary>
public struct HeldInnerValueViews
{
    public int Id;
    public HeldValueViews Inner;
}

/// <summary>Views of values that may be missing.</summary>
public struct HeldOptionalValueViews
{
    public Memory<int>? First;
    public Memory<int>? Second;
}

/// <summary>An array of views of values that may be missing.</summary>
public struct HeldValueViewRows
{
    public Memory<int>?[] Rows;
}

/// <summary>
/// Kernels with an argument that is a part of an element (a field, an inner struct) beside a struct that holds the array of
/// the element, and with views of elements that start inside an element of each other.
/// </summary>
public static partial class HeldAliasPartKernels
{
    [GpuKernel]
    public static void InTagReadKernel(HeldRefBagHolder h, in int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = tag + h.Bags[1].Tag;
        }
    }

    [GpuKernel]
    public static void RefTagWriteKernel(HeldRefBagHolder h, ref int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            observed[0] = h.Bags[0].Tag;
            observed[1] = h.Bags[1].Tag;
        }
    }

    [GpuKernel]
    public static void HeldWriteInTagKernel(HeldRefBagHolder h, in int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags[0].Tag += 10;
            observed[0] = tag;
        }
    }

    [GpuKernel]
    public static void HeldWriteRefTagKernel(HeldRefBagHolder h, ref int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags[0].Tag += 10;
            observed[0] = tag;
            tag += 100;
            observed[1] = h.Bags[0].Tag;
        }
    }

    [GpuKernel]
    public static void InBagsAndInTagKernel([In] HeldRefBag[] bags, in int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            bags[0].Tag += 10;
            bags[0].Data[0] += 100;
            observed[0] = tag;
            observed[1] = bags[0].Data[0];
        }
    }

    [GpuKernel]
    public static void InOutersAndInInnerKernel([In] HeldOuterBag[] outers, in HeldRefBag inner, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            outers[1].Inner.Tag += 10;
            outers[0].Inner.Data[0] += 100;
            outers[1].Inner.Data[0] += 100;
            observed[0] = inner.Tag;
            observed[1] = inner.Data[0];
        }
    }

    [GpuKernel]
    public static void RefTagAndHeldDataKernel(HeldRefBagHolder h, ref int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            h.Bags[1].Data[0] += 100;
            h.Bags[2].Data = h.Bags[3].Data;
            observed[0] = h.Bags[0].Tag;
            observed[1] = h.Bags[2].Data[0];
        }
    }

    [GpuKernel]
    public static void InBagAndRefTagKernel(HeldRefBagHolder h, in HeldRefBag bag, ref int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            h.Bags[0].Data[0] += 100;
            observed[0] = bag.Tag;
            observed[1] = h.Bags[0].Tag;
            observed[2] = bag.Data[0];
        }
    }

    [GpuKernel]
    public static void RefBagAndInTagKernel(HeldRefBagHolder h, ref HeldRefBag bag, in int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            bag.Tag += 10;
            observed[0] = tag;
            h.Bags[1].Tag += 100;
            observed[1] = tag;
            observed[2] = bag.Tag;
        }
    }

    [GpuKernel]
    public static void SpanRefTagAndHolderKernel(HeldRefBagHolder h, Span<HeldRefBag> bags, ref int tag,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            observed[0] = bags[0].Tag;
            bags[0].Tag += 100;
            observed[1] = h.Bags[1].Tag;
            h.Bags[1].Tag += 1000;
            observed[2] = tag;
        }
    }

    [GpuKernel]
    public static void SpanAndRefTagKernel(Span<HeldRefBag> bags, ref int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            observed[0] = bags[1].Tag;
            bags[1].Tag += 100;
            observed[1] = tag;
        }
    }

    [GpuKernel]
    public static void TwoRefTagsKernel(HeldRefBagHolder h, ref int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first += 10;
            second += 100;
            observed[0] = h.Bags[0].Tag;
            observed[1] = h.Bags[2].Tag;
            observed[2] = h.Bags[1].Tag;
        }
    }

    [GpuKernel]
    public static void RefInnerKernel(HeldOuterBagHolder h, ref HeldRefBag inner, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            inner.Tag += 10;
            inner.Data[0] += 100;
            observed[0] = h.Outers[1].Inner.Tag;
            observed[1] = h.Outers[1].Inner.Data[0];
            h.Outers[1].Id += 1000;
            h.Outers[1].Inner.Tag += 100;
            observed[2] = inner.Tag;
        }
    }

    [GpuKernel]
    public static void InInnerKernel(HeldOuterBagHolder h, in HeldRefBag inner, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Outers[1].Inner.Tag += 10;
            h.Outers[1].Inner.Data[0] += 100;
            observed[0] = inner.Tag;
            observed[1] = inner.Data[0];
        }
    }

    [GpuKernel]
    public static void OuterInnerAndTagKernel(ref HeldOuterBag outer, ref HeldRefBag inner, ref int tag,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            tag += 10;
            observed[0] = inner.Tag;
            inner.Tag += 100;
            observed[1] = outer.Inner.Tag;
            outer.Inner.Tag += 1000;
            observed[2] = tag;
        }
    }

    [GpuKernel]
    public static void PairReadKernel(ShiftedPairViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.First.Span[0].B[0] + h.Second.Span[0].A[0];
        }
    }

    [GpuKernel]
    public static void PairWriteInnerKernel(ShiftedPairViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.First.Span[0].B[0] += 10;
            observed[0] = h.Second.Span[0].A[0];
        }
    }

    [GpuKernel]
    public static void PairWriteOtherKernel(ShiftedPairViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.First.Span[0].A = h.First.Span[0].B;
            observed[0] = h.Second.Span[0].A[0];
        }
    }

    [GpuKernel]
    public static void PairWriteSameKernel(ShiftedPairViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.First.Span[0].B = h.First.Span[0].A;
            observed[0] = h.Second.Span[0].A[0];
        }
    }

    [GpuKernel]
    public static void ValueViewsKernel(HeldValueViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.First.Span[1] += 10;
            observed[0] = h.Second.Span[0];
            h.Second.Span[1] += 100;
            observed[1] = h.First.Span[2];
        }
    }

    [GpuKernel]
    public static void TwoViewHoldersKernel(HeldValueViews first, HeldValueViews second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = first.First.Span[0] + second.First.Span[0];
        }
    }

    [GpuKernel]
    public static void InnerValueViewsKernel(HeldInnerValueViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Inner.First.Span[1] += 10;
            observed[0] = h.Inner.Second.Span[0];
            h.Inner.Second.Span[1] += 100;
            observed[1] = h.Inner.First.Span[2];
        }
    }
#pragma warning disable CS8629 // Reading a Nullable view through Value, without a test for null, is the form under test
    [GpuKernel]
    public static void OptionalValueViewsKernel(HeldOptionalValueViews h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.First.Value.Span[1] += 10;
            observed[0] = h.Second.Value.Span[0];
            h.Second.Value.Span[1] += 100;
            observed[1] = h.First.Value.Span[2];
        }
    }

    [GpuKernel]
    public static void ValueViewRowsKernel(HeldValueViewRows h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Rows[0].Value.Span[1] += 10;
            observed[0] = h.Rows[1].Value.Span[0];
            h.Rows[1].Value.Span[1] += 100;
            observed[1] = h.Rows[0].Value.Span[2];
        }
    }
#pragma warning restore CS8629
    [GpuKernel]
    public static void ValueViewArgumentsKernel(Memory<int> first, Memory<int> second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first.Span[1] += 10;
            observed[0] = second.Span[0];
            second.Span[1] += 100;
            observed[1] = first.Span[2];
        }
    }

    [GpuKernel]
    public static void HolderPairOfArraysKernel(HeldAutoPairHolderPair pair, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            pair.First.Pairs[1].Second += 10;
            observed[0] = pair.Second.Pairs[1].Second;
        }
    }

    // The span covers the first values of the held array as converted elements; the last value belongs to the array only
    [GpuKernel]
    public static void HeldValuesAndPairsKernel(HeldValues h, Span<HeldAutoPair> pairs, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items[4];
            pairs[0].Second += 10;
            observed[1] = h.Items[1];
            h.Items[0] += 1000;
            observed[2] = pairs[0].First;
            h.Items[4] += 100;
        }
    }
}

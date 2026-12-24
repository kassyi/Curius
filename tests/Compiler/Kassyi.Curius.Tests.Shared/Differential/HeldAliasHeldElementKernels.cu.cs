#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct with two fields of one struct type, each of which holds a view.</summary>
public struct HeldRefBagMemoryPair
{
    public HeldRefBagMemory First;
    public HeldRefBagMemory Second;
}

/// <summary>Holds views as the elements of an array.</summary>
public struct HeldRefBagRows
{
    // The generated C++ declares HeldRefBag before this struct only when a field has that type
    public HeldRefBag Own;
    public Memory<HeldRefBag>?[] Rows;
}

/// <summary>A struct with a field of a struct type that holds an array.</summary>
public struct HeldRefBagOuter
{
    public HeldRefBag Bag;
    public int Id;
}

/// <summary>A struct that holds an array of <see cref="HeldRefBagOuter"/>.</summary>
public struct HeldRefBagOuterHolder
{
    public HeldRefBagOuter[] Outers;
}

/// <summary>
/// Kernels in which only struct arguments hold the elements that overlap: no argument has their type, so that the
/// launcher takes the conversion of the elements from the structs.
/// </summary>
public static partial class HeldAliasHeldElementKernels
{
    // An element by ref beside the span that contains it
    [GpuKernel]
    public static void RefHolderAndHoldersKernel(
        ref HeldRefBagMemory one,
        Span<HeldRefBagMemory> all,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            one.Bags.Span[1].Tag += 10;
            observed[0] = all[0].Bags.Span[1].Tag;
            all[0].Bags.Span[2].Data[0] += 100;
            observed[1] = one.Bags.Span[2].Data[0];
        }
    }

    [GpuKernel]
    public static void InHoldersAndInHolderKernel(
        [In] HeldRefBagMemory[] all,
        in HeldRefBagMemory one,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            all[0].Bags.Span[1].Tag += 10;
            observed[0] = one.Bags.Span[1].Tag;
        }
    }

    [GpuKernel]
    public static void TwoInHoldersKernel(in HeldRefBagMemory a, in HeldRefBagMemory b, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a.Bags.Span[1].Tag += 10;
            observed[0] = b.Bags.Span[1].Tag;
        }
    }

    // Two elements of one argument hold overlapping views
    [GpuKernel]
    public static void HoldersKernel(Span<HeldRefBagMemory> all, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            all[0].Bags.Span[1].Tag += 10;
            observed[0] = all[1].Bags.Span[0].Tag;
            all[1].Bags.Span[1].Tag += 100;
            observed[1] = all[0].Bags.Span[2].Tag;
        }
    }

    [GpuKernel]
    public static void HolderPairKernel(HeldRefBagMemoryPair pair, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            pair.First.Bags.Span[1].Tag += 10;
            observed[0] = pair.Second.Bags.Span[1].Tag;
        }
    }

    // The [In] holders are written in the kernel only; the arrays under the view of the other holder are the caller's
    [GpuKernel]
    public static void ReadOnlyHolderAndInHoldersKernel(
        HeldRefBagReadOnlyMemory h,
        [In] HeldRefBagMemory[] holders,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags.Span[1].Tag += 10;
            observed[0] = h.Bags.Span[1].Tag;
            h.Bags.Span[2].Data[0] += 100;
            observed[1] = holders[0].Bags.Span[2].Data[0];
        }
    }

    // Two groups of one element type: First and Second hold different arrays, which both arguments share
    [GpuKernel]
    public static void TwoTwinsKernel(HeldRefBagMemoryTwin a, HeldRefBagMemoryTwin b, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a.First.Span[1].Tag += 10;
            observed[0] = b.First.Span[1].Tag;
            b.Second.Span[2].Tag += 100;
            observed[1] = a.Second.Span[2].Tag;
        }
    }

    // Two elements of one array field are overlapping views
    [GpuKernel]
    public static void RowsKernel(HeldRefBagRows h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Rows[0].GetValueOrDefault().Span[1].Tag += 10;
            observed[0] = h.Rows[1].GetValueOrDefault().Span[0].Tag;
            h.Rows[1].GetValueOrDefault().Span[1].Data[0] += 100;
            observed[1] = h.Rows[0].GetValueOrDefault().Span[2].Data[0];
        }
    }

    [GpuKernel]
    public static void RowsAndSliceKernel(HeldRefBagRows h, Span<HeldRefBag> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Tag += 10;
            observed[0] = h.Rows[0].GetValueOrDefault().Span[1].Tag;
        }
    }

    // The ref argument is a field of an element of the held array: the kernel uses different elements and the array that
    // both hold
    [GpuKernel]
    public static void OuterHolderAndInnerKernel(HeldRefBagOuterHolder h, ref HeldRefBag bag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            bag.Tag += 10;
            observed[0] = h.Outers[1].Bag.Tag;
            bag.Data[0] += 100;
            observed[1] = h.Outers[0].Bag.Data[0];
        }
    }
}

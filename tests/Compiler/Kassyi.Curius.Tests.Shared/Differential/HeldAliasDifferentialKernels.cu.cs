#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>An element that holds an array beside a value, so the launcher converts it and the CLR moves its references.</summary>
public struct HeldRefBag
{
    public int[] Data;
    public int Tag;
}

/// <summary>A struct that holds an array of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagHolder
{
    public HeldRefBag[] Bags;
    public int Tag;
}

/// <summary>A struct that holds two arrays of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagTwin
{
    public HeldRefBag[] First;
    public HeldRefBag[] Second;
}

/// <summary>A struct that holds a <see cref="Memory{T}"/> of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagMemory
{
    public Memory<HeldRefBag> Bags;
}

/// <summary>A struct that holds two <see cref="Memory{T}"/> views of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagMemoryTwin
{
    public Memory<HeldRefBag> First;
    public Memory<HeldRefBag> Second;
}

/// <summary>A struct that holds a <see cref="ReadOnlyMemory{T}"/> of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagReadOnlyMemory
{
    public ReadOnlyMemory<HeldRefBag> Bags;
}

/// <summary>A struct that holds an <see cref="ArraySegment{T}"/> of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagSegment
{
    public ArraySegment<HeldRefBag> Bags;
}

/// <summary>A struct that holds a nullable <see cref="Memory{T}"/> of <see cref="HeldRefBag"/>.</summary>
public struct HeldRefBagOptMemory
{
    public Memory<HeldRefBag>? Bags;
}

/// <summary>An element whose layout the host chooses (auto layout), so the launcher converts it; it holds no reference.</summary>
[StructLayout(LayoutKind.Auto)]
public struct HeldAutoLeaf
{
    public byte Small;
    public int Tag;
}

/// <summary>A struct that holds an array of <see cref="HeldAutoLeaf"/>.</summary>
public struct HeldAutoLeafHolder
{
    public HeldAutoLeaf[] Leaves;
}

/// <summary>A struct that holds two arrays of <see cref="HeldAutoLeaf"/>.</summary>
public struct HeldAutoLeafTwin
{
    public HeldAutoLeaf[] First;
    public HeldAutoLeaf[] Second;
}

/// <summary>A struct that holds a <see cref="Memory{T}"/> of <see cref="HeldAutoLeaf"/>.</summary>
public struct HeldAutoLeafMemory
{
    public Memory<HeldAutoLeaf> Leaves;
}

/// <summary>
/// Kernels that reach one array of converted elements through a field of a struct argument and through another argument
/// or field. Each writes through one and reads through the other: element 1 of the array through the field, element 2
/// through the slice, which starts at element 1.
/// </summary>
public static partial class HeldAliasDifferentialKernels
{
    [GpuKernel]
    public static void RefArrayFieldAndSliceKernel(HeldRefBagHolder h, Span<HeldRefBag> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Bags[2].Tag;
        }
    }

    [GpuKernel]
    public static void RefMemoryFieldAndSliceKernel(HeldRefBagMemory h, Span<HeldRefBag> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags.Span[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Bags.Span[2].Tag;
        }
    }

    [GpuKernel]
    public static void RefSegmentFieldAndSliceKernel(HeldRefBagSegment h, Span<HeldRefBag> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            var bag = h.Bags[1];
            bag.Tag += 10;
            h.Bags[1] = bag;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Bags[2].Tag;
        }
    }

    // The field only reads: it must see what the slice wrote
    [GpuKernel]
    public static void RefReadOnlyMemoryFieldAndSliceKernel(
        HeldRefBagReadOnlyMemory h,
        Span<HeldRefBag> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Tag += 10;
            observed[0] = h.Bags.Span[1].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Bags.Span[2].Tag;
        }
    }

    // The other argument is one element of the array, passed by ref
    [GpuKernel]
    public static void RefArrayFieldAndRefElementKernel(
        HeldRefBagHolder h,
        ref HeldRefBag element,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags[1].Tag += 10;
            observed[0] = element.Tag;
            element.Tag += 100;
            observed[1] = h.Bags[1].Tag;
        }
    }

    [GpuKernel]
    public static void TwoRefArrayFieldsKernel(HeldRefBagTwin t, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            t.First[1].Tag += 10;
            observed[0] = t.Second[1].Tag;
            t.Second[2].Tag += 100;
            observed[1] = t.First[2].Tag;
        }
    }

    // The kernel assigns an array field of an element through the slice
    [GpuKernel]
    public static void RefArrayFieldAndAssignedElementArrayKernel(
        HeldRefBagHolder h,
        Span<HeldRefBag> slice,
        int[] other,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Data = other;
            h.Bags[2].Tag += 100;
            observed[0] = slice[1].Tag;
        }
    }

    // Every holder is [In]: the kernel writes one copy, elements and the arrays that they hold included
    [GpuKernel]
    public static void InRefArrayFieldAndInSliceKernel(
        [In] HeldRefBagHolder[] holders,
        [In] Span<HeldRefBag> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Data[0] += 100;
            observed[1] = holders[0].Bags[2].Data[0];
        }
    }

    [GpuKernel]
    public static void InRefMemoryFieldAndInSliceKernel(
        [In] HeldRefBagMemory[] holders,
        [In] Span<HeldRefBag> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags.Span[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Data[0] += 100;
            observed[1] = holders[0].Bags.Span[2].Data[0];
        }
    }

    // Only fields hold the elements: no argument gives the launcher their conversion
    [GpuKernel]
    public static void TwoRefMemoryFieldsKernel(HeldRefBagMemoryTwin t, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            t.First.Span[1].Tag += 10;
            observed[0] = t.Second.Span[1].Tag;
        }
    }

    [GpuKernel]
    public static void AutoArrayFieldAndSliceKernel(
        HeldAutoLeafHolder h,
        Span<HeldAutoLeaf> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Leaves[2].Tag;
        }
    }

    [GpuKernel]
    public static void AutoMemoryFieldAndSliceKernel(
        HeldAutoLeafMemory h,
        Span<HeldAutoLeaf> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = h.Leaves.Span[2].Tag;
        }
    }

    // The other argument is the array itself, which the launchers compare by identity and not by address
    [GpuKernel]
    public static void AutoArrayFieldAndArrayKernel(
        HeldAutoLeafHolder h,
        HeldAutoLeaf[] leaves,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves[1].Tag += 10;
            observed[0] = leaves[1].Tag;
            leaves[2].Tag += 100;
            observed[1] = h.Leaves[2].Tag;
        }
    }

    [GpuKernel]
    public static void InAutoArrayFieldAndInSliceKernel(
        [In] HeldAutoLeafHolder[] holders,
        [In] Span<HeldAutoLeaf> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Leaves[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = holders[0].Leaves[2].Tag;
        }
    }

    // The slice comes first, so the launcher reaches the elements before the array that holds them
    [GpuKernel]
    public static void InAutoSliceAndInArrayFieldKernel(
        [In] Span<HeldAutoLeaf> slice,
        [In] HeldAutoLeafHolder[] holders,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Leaves[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Tag += 100;
            observed[1] = holders[0].Leaves[2].Tag;
        }
    }

    [GpuKernel]
    public static void TwoAutoArrayFieldsKernel(HeldAutoLeafTwin t, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            t.First[1].Tag += 10;
            observed[0] = t.Second[1].Tag;
            t.Second[2].Tag += 100;
            observed[1] = t.First[2].Tag;
        }
    }

    [GpuKernel]
    public static void InRefOptMemoryFieldAndInSliceKernel(
        [In] HeldRefBagOptMemory[] holders,
        [In] Span<HeldRefBag> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags.GetValueOrDefault().Span[1].Tag += 10;
            observed[0] = slice[0].Tag;
            slice[1].Data[0] += 100;
            observed[1] = holders[0].Bags.GetValueOrDefault().Span[2].Data[0];
        }
    }

    // The other argument is one element of the array, passed by in; the kernel writes the array of the next element
    [GpuKernel]
    public static void InRefArrayFieldAndInElementKernel(
        [In] HeldRefBagHolder[] holders,
        in HeldRefBag element,
        int index,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags[index + 1].Data[0] += 100;
            holders[0].Bags[index].Tag += 10;
            observed[0] = element.Tag;
        }
    }

    [GpuKernel]
    public static void InAutoArrayFieldAndInElementKernel(
        [In] HeldAutoLeafHolder[] holders,
        in HeldAutoLeaf element,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Leaves[1].Tag += 10;
            observed[0] = element.Tag;
        }
    }

    [GpuKernel]
    public static void InRefArrayAndInElementKernel(
        [In] HeldRefBag[] bags,
        in HeldRefBag element,
        int index,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            bags[index + 1].Data[0] += 100;
            bags[index].Tag += 10;
            observed[0] = element.Tag;
        }
    }

    // The kernel writes the array that the in argument itself holds
    [GpuKernel]
    public static void InRefArrayFieldAndWrittenInElementKernel(
        [In] HeldRefBagHolder[] holders,
        in HeldRefBag element,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            element.Data[0] += 100;
            observed[0] = holders[0].Bags[1].Data[0];
        }
    }

    [GpuKernel]
    public static void RefArrayFieldAndInTagKernel(HeldRefBagHolder h, in int tag, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = tag + h.Bags[1].Tag;
        }
    }
}

#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that holds an array of elements that every launcher copies as they are.</summary>
public struct HeldIntHolder
{
    public int[] Items;
    public int Tag;
}

/// <summary>A struct that holds a <see cref="ReadOnlyMemory{T}"/> of elements that every launcher copies as they are.</summary>
public struct HeldIntReadOnlyMemory
{
    public ReadOnlyMemory<int> Items;
}

/// <summary>A struct that holds a <see cref="ReadOnlyMemory{T}"/> of <see cref="HeldAutoLeaf"/>.</summary>
public struct HeldAutoLeafReadOnlyMemory
{
    public ReadOnlyMemory<HeldAutoLeaf> Leaves;
}

/// <summary>A struct whose two fields hold one runtime type, tuples that differ only in the names of their elements.</summary>
public struct HeldTupleTwin
{
    public (byte A, int B)[] First;
    public (byte X, int Y)[] Second;
}

/// <summary>
/// Kernels that take a struct by value that holds the memory of another argument, most of them of an <c>[In]</c> one,
/// which the CPU launchers copy.
/// </summary>
public static unsafe partial class HeldAliasValueHolderKernels
{
    [GpuKernel]
    public static void BagHolderAndInHoldersKernel(
        HeldRefBagHolder h,
        [In] HeldRefBagHolder[] holders,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Bags[0].Tag += 10;
            observed[0] = h.Bags[0].Tag;
        }
    }

    [GpuKernel]
    public static void IntHolderAndInHoldersKernel(HeldIntHolder h, [In] HeldIntHolder[] holders, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Items[0] += 10;
            observed[0] = h.Items[0];
        }
    }

    // The writes to the elements stay in the kernel; those to the arrays that the elements of the field hold do not
    [GpuKernel]
    public static void ReadOnlyBagsAndInSliceKernel(
        HeldRefBagReadOnlyMemory h,
        [In] Span<HeldRefBag> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Tag += 10;
            observed[0] = h.Bags.Span[1].Tag;
            slice[0].Data[0] += 10;
            h.Bags.Span[1].Data[0] += 100;
            observed[1] = slice[0].Data[0];
            slice[2].Data[0] += 1000;
        }
    }

    [GpuKernel]
    public static void ReadOnlyIntsAndInSliceKernel(
        HeldIntReadOnlyMemory h,
        [In] Span<int> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0] += 10;
            observed[0] = h.Items.Span[1];
        }
    }

    [GpuKernel]
    public static void ReadOnlyLeavesAndInSliceKernel(
        HeldAutoLeafReadOnlyMemory h,
        [In] Span<HeldAutoLeaf> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Tag += 10;
            observed[0] = h.Leaves.Span[1].Tag;
        }
    }

    [GpuKernel]
    public static void ReadOnlyBagsInSliceAndInElementKernel(
        HeldRefBagReadOnlyMemory h,
        [In] Span<HeldRefBag> slice,
        in HeldRefBag element,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Bags.Span[2].Data[0] += 100;
            observed[0] = element.Data[0] + slice[0].Data[0];
        }
    }

    [GpuKernel]
    public static void TupleTwinKernel(HeldTupleTwin t, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            t.First[0].B += 10;
            observed[0] = t.Second[0].Y;
            t.Second[1].Y += 100;
        }
    }

    // The kernel writes the read-only field through a pointer
    [GpuKernel]
    public static void PinnedFieldAndReadOnlySliceKernel(
        HeldIntReadOnlyMemory h,
        ReadOnlySpan<int> view,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = h.Items.Span)
            {
                p[0] = 99;
            }

            observed[0] = view[1];
        }
    }
}

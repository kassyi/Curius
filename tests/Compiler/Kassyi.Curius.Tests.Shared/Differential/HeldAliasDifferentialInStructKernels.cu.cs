#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Kernels of <see cref="HeldAliasDifferentialInStructTests"/>.</summary>
public static partial class HeldAliasDifferentialInStructKernels
{
    [GpuKernel]
    public static void InElementAndRefFieldKernel(in HeldRefBag element, [In] HeldRefBag[] bags, ref int[] items,
        int[] other, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            items = other;
            observed[0] = element.Data[0];
            observed[1] = bags[0].Data[0];
        }
    }

    [GpuKernel]
    public static void TwoInElementsAndRefFieldKernel(in HeldRefBag first, in HeldRefBag second,
        [In] HeldRefBag[] bags, ref int[] items, int[] other, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            items = other;
            observed[0] = first.Data[0];
            observed[1] = second.Data[0];
            observed[2] = bags[1].Data[0];
        }
    }

    [GpuKernel]
    public static void ThreeInElementsAndRefFieldKernel(in HeldRefBag first, in HeldRefBag second,
        in HeldRefBag third, [In] HeldRefBag[] bags, ref int[] items, int[] other, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            items = other;
            observed[0] = first.Data[0];
            observed[1] = second.Data[0];
            observed[2] = third.Data[0];
            observed[3] = bags[2].Data[0];
        }
    }

    [GpuKernel]
    public static void ReadOnlyMemoryInSliceAndInElementKernel(HeldRefBagReadOnlyMemory holder,
        [In] Span<HeldRefBag> slice, in HeldRefBag element, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holder.Bags.Span[1].Data[0] += 100;
            slice[3].Data[0] += 1000;
            observed[0] = element.Data[0] + slice[0].Data[0];
        }
    }

    [GpuKernel]
    public static void TwoInElementsAndInArrayKernel(in HeldRefBag first, in HeldRefBag second,
        [In] HeldRefBag[] bags, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first.Data[0] += 100;
            second.Data[0] += 1000;
            bags[1].Tag += 10;
            observed[0] = first.Tag;
            observed[1] = second.Tag;
        }
    }

    [GpuKernel]
    public static void RefReadonlyElementAndInSliceKernel(ref readonly HeldRefBag element,
        [In] Span<HeldRefBag> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0].Tag += 10;
            slice[1].Data[0] += 1000;
            element.Data[0] += 100;
            observed[0] = element.Tag;
            observed[1] = slice[0].Data[0];
        }
    }
}

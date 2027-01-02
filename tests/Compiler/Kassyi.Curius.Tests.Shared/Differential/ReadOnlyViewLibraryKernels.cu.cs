#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A read-only view of cells of a library whose getter writes, and one of the cells beside it.</summary>
public struct LibraryCells
{
    public ReadOnlyMemory<LibWritingCell> Cells;
    public LibWritingCell Direct;
}

/// <summary>Kernels that only read a value of a library's cell, whose getter writes the array that it holds.</summary>
[SkipSnapshotConsistency("Verified by ReadOnlyViewHolderTests")]
public static partial class ReadOnlyViewLibraryKernels
{
    [GpuKernel]
    public static void GetterBehindSpanKernel(ReadOnlySpan<LibWritingCell> cells, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = cells[1].Mark;
        }
    }

    [GpuKernel]
    public static void GetterBehindViewKernel(LibraryCells h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Cells.Span[1].Mark;
        }
    }

    [GpuKernel]
    public static void GetterBesideViewKernel(LibraryCells h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Direct.Mark;
        }
    }

    [GpuKernel]
    public static void GetterBesideViewByRefKernel(ref LibraryCells h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Direct.Mark;
        }
    }

    [GpuKernel]
    public static void GetterBesideViewOfElementKernel(LibraryCells[] h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h[0].Direct.Mark;
        }
    }
}

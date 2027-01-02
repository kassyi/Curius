#nullable enable
using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>An element that holds an array, which a kernel may write or replace.</summary>
public struct ViewedLeaf
{
    public int Tag;
    public int[] Extra;
}

/// <summary>An element that holds an array of <see cref="ViewedLeaf"/>.</summary>
public struct ViewedBranch
{
    public ViewedLeaf[] Leaves;
}

/// <summary>A read-only view of values.</summary>
public struct ReadOnlyValues
{
    public ReadOnlyMemory<int> Items;
    public int N;
}

/// <summary>A read-only view of values in a property that has no setter.</summary>
/// <param name="Items">The view.</param>
/// <param name="N">A value beside the view.</param>
public readonly record struct GetOnlyValues(ReadOnlyMemory<int> Items, int N);

/// <summary>A read-only view of characters, which may be those of a string.</summary>
public struct ReadOnlyText
{
    public ReadOnlyMemory<char> Text;
    public int N;
}

/// <summary>An immutable array of values.</summary>
public struct ImmutableValues
{
    public ImmutableArray<int> Items;
    public int N;
}

/// <summary>A read-only view that may be missing.</summary>
public struct OptionalReadOnlyValues
{
    public ReadOnlyMemory<int>? Items;
    public int N;
}

/// <summary>A struct that holds <see cref="ReadOnlyValues"/>.</summary>
public struct NestedReadOnlyValues
{
    public int Id;
    public ReadOnlyValues Inner;
}

/// <summary>A read-only view of elements that hold arrays.</summary>
public struct ReadOnlyLeaves
{
    public ReadOnlyMemory<ViewedLeaf> Leaves;
}

/// <summary>An immutable array of elements that hold arrays.</summary>
public struct ImmutableLeaves
{
    public ImmutableArray<ViewedLeaf> Leaves;
}

/// <summary>A read-only view, which may be missing, of elements that hold arrays.</summary>
public struct OptionalReadOnlyLeaves
{
    public ReadOnlyMemory<ViewedLeaf>? Leaves;
}

/// <summary>A read-only view of elements that hold arrays of <see cref="ViewedLeaf"/>.</summary>
public struct ReadOnlyBranches
{
    public ReadOnlyMemory<ViewedBranch> Branches;
}

/// <summary>Two read-only views of elements that hold arrays, one of them in a nested struct.</summary>
public struct NestedReadOnlyLeaves
{
    public ReadOnlyLeaves Inner;
    public ReadOnlyMemory<ViewedLeaf> Second;
}

/// <summary>An element that holds an array of cells that <c>fixed</c> pins through a method.</summary>
public struct CellLeaf
{
    public DiffPinnedCell[] Cells;
}

/// <summary>A read-only view of <see cref="CellLeaf"/>.</summary>
public struct ReadOnlyCells
{
    public ReadOnlyMemory<CellLeaf> Leaves;
}

/// <summary>A writable view of elements that hold arrays.</summary>
public struct WritableLeaves
{
    public Memory<ViewedLeaf> Leaves;
}

/// <summary>Kernels that clear a read-only view, or write or replace an array behind one.</summary>
public static partial class ReadOnlyViewHolderKernels
{
    [GpuKernel]
    public static void ClearValuesKernel(ref ReadOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items.Span[0];
            h = default;
        }
    }

    [GpuKernel]
    public static void ClearViewOnlyKernel(ref ReadOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items.Span[0];
            h.Items = default;
        }
    }

    [GpuKernel]
    public static void KeepValuesKernel(ref ReadOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items.Span[0];
            h.N += 5;
        }
    }

    [GpuKernel]
    public static void ReplaceViewKernel(ref ReadOnlyValues h, in ReadOnlyValues other)
    {
        if (ThreadIndex.X == 0)
        {
            h.Items = other.Items;
        }
    }

    [GpuKernel]
    public static void KeepTextKernel(ref ReadOnlyText h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Text.Span[1];
            h.N += 5;
        }
    }

    [GpuKernel]
    public static void ReplaceTextKernel(ref ReadOnlyText h, in ReadOnlyText other)
    {
        if (ThreadIndex.X == 0)
        {
            h.Text = other.Text;
        }
    }

    [GpuKernel]
    public static void ClearGetOnlyKernel(ref GetOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items.Span[0];
            h = default;
        }
    }

    [GpuKernel]
    public static void ClearImmutableKernel(ref ImmutableValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items[0];
            h = default;
        }
    }

    [GpuKernel]
    public static void ClearOptionalKernel(ref OptionalReadOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Items!.Value.Span[0]; // The test passes a value
            h.Items = null;
        }
    }

    [GpuKernel]
    public static void ClearInnerOfOptionalKernel(ref ReadOnlyValues? h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h!.Value.Items.Span[0]; // The test passes a value
            h = new ReadOnlyValues { N = 3 };
        }
    }

    [GpuKernel]
    public static void ClearNestedKernel(ref NestedReadOnlyValues h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Inner.Items.Span[0];
            h.Inner = default;
        }
    }

    [GpuKernel]
    public static void ClearElementKernel(ReadOnlyValues[] holders, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = holders[1].Items.Span[0];
            holders[1] = default;
        }
    }

    [GpuKernel]
    public static void WriteBehindViewKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindViewOfInKernel(in ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindClearedViewKernel(ref ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
            h = default;
        }
    }

    [GpuKernel]
    public static void WriteBehindImmutableKernel(ImmutableLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves[1].Extra[0] += 100;
            observed[0] = h.Leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindOptionalKernel(OptionalReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves!.Value.Span[1].Extra[0] += 100; // The test passes a value
            observed[0] = h.Leaves!.Value.Span[1].Extra[0]; // As above
        }
    }

    [GpuKernel]
    public static void WriteBehindElementKernel(ReadOnlyLeaves[] holders, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Leaves.Span[1].Extra[0] += 100;
            observed[0] = holders[0].Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReplaceBehindViewKernel(ReadOnlyBranches h, int[] other)
    {
        if (ThreadIndex.X == 0)
        {
            h.Branches.Span[0].Leaves[1].Extra = other;
            h.Branches.Span[0].Leaves[0].Tag = 9;
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void IncrementBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0]++;
        }
    }

    [GpuKernel]
    public static void DecrementBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves)
    {
        if (ThreadIndex.X == 0)
        {
            --leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void DeconstructBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves)
    {
        if (ThreadIndex.X == 0)
        {
            (leaves[0].Extra[0], leaves[1].Extra[0]) = (5, 6);
        }
    }

    [GpuKernel]
    public static void WriteBehindMemoryKernel(ReadOnlyMemory<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves.Span[1].Extra[0] += 100;
            observed[0] = leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReplaceBehindSpanKernel(ReadOnlySpan<ViewedBranch> branches, int[] other)
    {
        if (ThreadIndex.X == 0)
        {
            branches[0].Leaves[1].Extra = other;
            branches[0].Leaves[0].Tag = 9;
        }
    }

    [GpuKernel]
    public static void ReplaceThroughMemoryKernel(WritableLeaves h, int[] other)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Extra = other;
        }
    }

    [GpuKernel]
    public static void ReplaceThroughMemoryOfElementKernel(WritableLeaves[] holders, int[] other)
    {
        if (ThreadIndex.X == 0)
        {
            holders[0].Leaves.Span[1].Extra = other;
        }
    }

    [GpuKernel]
    public static void WriteBehindTwoViewsKernel(ReadOnlyLeaves a, ReadOnlyLeaves b, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a.Leaves.Span[1].Extra[0] += 100;
            b.Leaves.Span[0].Extra[0] += 1000;
            observed[0] = b.Leaves.Span[0].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindInSpanKernel([In] ReadOnlySpan<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanBesideArrayKernel(ReadOnlySpan<ViewedLeaf> leaves, int[] extra, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            extra[0] += 1000;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindSpanBesideArrayKernel(ReadOnlySpan<ViewedLeaf> leaves, int[] extra, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            extra[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindSpanBesideInArrayKernel(ReadOnlySpan<ViewedLeaf> leaves, [In] int[] extra, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            extra[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanBesideInSliceKernel(ReadOnlySpan<ViewedLeaf> leaves, [In] Span<int> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = slice[0];
        }
    }

    [GpuKernel]
    public static void WriteInSliceBesideSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, [In] Span<int> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanBesideInLeafSliceKernel(ReadOnlySpan<ViewedLeaf> leaves,
        [In] Span<ViewedLeaf> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = slice[0].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanBesideInLeavesKernel(ReadOnlySpan<ViewedLeaf> leaves, [In] ViewedLeaf[] same, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = same[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindViewBesideInSliceKernel(ReadOnlyLeaves h, [In] Span<ViewedLeaf> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Leaves.Span[1].Extra[0] += 100;
            observed[0] = slice[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteTwoLevelsBehindSpanKernel(ReadOnlySpan<ViewedBranch> branches, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            branches[0].Leaves[1].Extra[0] += 100;
            observed[0] = branches[0].Leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteTwoLevelsBesideInSliceKernel(ReadOnlySpan<ViewedBranch> branches, [In] Span<ViewedLeaf> slice,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            branches[0].Leaves[1].Tag += 100;
            branches[0].Leaves[1].Extra[0] += 100;
            observed[0] = slice[0].Tag;
            observed[1] = slice[0].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteTwoLevelsBehindViewKernel(ReadOnlyBranches h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Branches.Span[0].Leaves[1].Extra[0] += 100;
            observed[0] = h.Branches.Span[0].Leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void DescribeSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = leaves.Length;
            observed[1] = leaves.Length > 0 && leaves[0].Extra == null ? 1 : 0;
            if (leaves.Length > 1)
            {
                leaves[1].Extra[0] += 100;
            }
        }
    }

    [GpuKernel]
    public static void DescribeViewKernel(ref ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Leaves.Length;
            h = default;
        }
    }

    [GpuKernel]
    public static void ReadBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSpanBesideSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlySpan<ViewedLeaf> same,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            leaves[1].Extra[0] += 100;
            observed[0] = same[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewOfInKernel(in ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindElementKernel(ReadOnlyLeaves[] holders, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = holders[0].Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideArrayKernel(ReadOnlyLeaves h, int[] extra, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideInArrayKernel(ReadOnlyLeaves h, [In] int[] extra, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static unsafe void ReadBehindViewBesidePinnedSpanKernel(ReadOnlyLeaves h, ReadOnlySpan<int> extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra)
            {
                p[0] += 100;
            }

            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideWrittenViewKernel(ReadOnlyLeaves h, ReadOnlyLeaves written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindElementBesideWrittenElementKernel(ReadOnlyLeaves[] holders, ReadOnlyLeaves[] written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[0].Leaves.Span[1].Extra[0] += 100;
            observed[0] = holders[0].Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteThroughLocalArrayKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            var extra = h.Leaves.Span[1].Extra;
            extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteThroughLocalSpanKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            var leaves = h.Leaves.Span;
            leaves[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteThroughForEachKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            foreach (var leaf in h.Leaves.Span)
            {
                if (leaf.Tag == 2)
                {
                    leaf.Extra[0] += 100;
                }
            }

            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteThroughFunctionKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            AddToSecond(h);
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuDeviceFunction]
    private static void AddToSecond(ReadOnlyLeaves h) => h.Leaves.Span[1].Extra[0] += 100;

    [GpuKernel]
    public static void ReadBehindViewOfRefKernel(ref ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewOfRefBesideWrittenRefKernel(ref ReadOnlyLeaves h, ref ReadOnlyLeaves written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    // The view h starts one element before the view written
    [GpuKernel]
    public static void ReadBehindViewBesideWrittenSliceKernel(ReadOnlyLeaves h, ReadOnlyLeaves written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written.Leaves.Span[0].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindSpanBesideWrittenViewKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlyLeaves written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written.Leaves.Span[1].Extra[0] += 100;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideWrittenElementsKernel(ReadOnlyLeaves h, ViewedLeaf[] written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[1].Extra[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideClearedElementsKernel(ReadOnlyLeaves h, ViewedLeaf[] written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[1].Extra[0] += 100;
            written[1] = default;
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindSpanBesideClearedElementsKernel(ReadOnlySpan<ViewedLeaf> leaves, ViewedLeaf[] written,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[1].Extra[0] += 100;
            written[1] = default;
            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideWrittenSpanKernel(ReadOnlyLeaves h, Span<int> part,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            part[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[1];
        }
    }

    [GpuKernel]
    public static void ReadBehindViewBesideWrittenMemoryKernel(ReadOnlyLeaves h, Memory<int> part,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            part.Span[0] += 100;
            observed[0] = h.Leaves.Span[1].Extra[1];
        }
    }

    [GpuKernel]
    public static void ReadBehindElementBesideWrittenSpanKernel(ReadOnlyLeaves[] holders, Span<int> part,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            part[0] += 100;
            observed[0] = holders[0].Leaves.Span[1].Extra[1];
        }
    }

    // The struct held nothing before the launch, and no other argument holds a view
    [GpuKernel]
    public static void AssignViewOfOutKernel(ReadOnlyMemory<int> source, out ReadOnlyValues h)
    {
        h = default;
        if (ThreadIndex.X == 0)
        {
            h.Items = source;
        }
    }

    [GpuDeviceFunction]
    private static void AddHundred(ref int value) => value += 100;

    [GpuDeviceFunction]
    private static void SetTo(out int value) => value = 102;

    // The ! stands between the argument and the element that it passes
    [GpuKernel]
    public static void PassRefBehindViewKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            AddHundred(ref h.Leaves.Span[1].Extra[0]!);
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void PassOutBehindViewKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            SetTo(out h.Leaves.Span[1].Extra[0]!);
            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void PassRefBehindSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            AddHundred(ref leaves[1].Extra[0]!);
            observed[0] = leaves[1].Extra[0];
        }
    }

#if CURIUS_CUDA
    // GetPinnableReference takes the cell by reference; the managed path cannot compile it (CS1510)
    [GpuKernel]
    public static unsafe void PinCellBehindViewKernel(ReadOnlyCells h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = h.Leaves.Span[0].Cells[0])
            {
                p[0] += 100;
            }

            observed[0] = h.Leaves.Span[0].Cells[0].Value;
        }
    }
#endif

    // The launch has no other argument whose copy back would wait for the kernel. A divisor of 0 fails it
    [GpuKernel]
    public static void ReadViewOfRefAloneKernel(ref ReadOnlyLeaves h, int divisor)
    {
        if (h.Leaves.Span[0].Extra[0] / divisor == 77)
        {
            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void ReadBehindNestedViewsKernel(NestedReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = h.Inner.Leaves.Span[1].Extra[0] + h.Second.Span[0].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindInnerViewKernel(NestedReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Inner.Leaves.Span[1].Extra[0] += 100;
            observed[0] = h.Second.Span[0].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteBehindSecondViewKernel(NestedReadOnlyLeaves h, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            h.Second.Span[0].Extra[0] += 100;
            observed[0] = h.Inner.Leaves.Span[1].Extra[0];
        }
    }

    [GpuKernel]
    public static void WriteThroughLibraryFunctionKernel(ReadOnlyLeaves h, [Out] int[] observed)
    {
        observed[ThreadIndex.X] = LibMath.Exchange(h.Leaves.Span[1].Extra, ThreadIndex.X, 102);
    }

    // --- The write goes through a pointer into another read-only argument, which gives nothing back itself ---

    [GpuKernel]
    public static unsafe void ReadBehindSpanBesidePinnedSpanKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlySpan<int> extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra)
            {
                p[0] += 100;
            }

            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static unsafe void ReadBehindSpanBesidePinnedMemoryKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlyMemory<int> extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra.Span)
            {
                p[0] += 100;
            }

            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static unsafe void ReadBehindSpanBesidePinnedViewKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlyValues extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra.Items.Span)
            {
                p[0] += 100;
            }

            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static unsafe void ReadBehindSpanBesidePinnedViewOfElementKernel(ReadOnlySpan<ViewedLeaf> leaves, ReadOnlyValues[] extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra[0].Items.Span)
            {
                p[0] += 100;
            }

            observed[0] = leaves[1].Extra[0];
        }
    }

    [GpuKernel]
    public static unsafe void ReadBehindViewBesidePinnedViewOfElementKernel(ReadOnlyLeaves h, ReadOnlyValues[] extra,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = extra[0].Items.Span)
            {
                p[0] += 100;
            }

            observed[0] = h.Leaves.Span[1].Extra[0];
        }
    }
}

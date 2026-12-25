#nullable enable
using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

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
}

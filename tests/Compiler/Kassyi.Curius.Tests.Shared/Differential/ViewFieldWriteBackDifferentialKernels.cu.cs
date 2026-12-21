#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>An element that the CPU launcher converts (auto layout), so its view goes through a shadow array.</summary>
[StructLayout(LayoutKind.Auto)]
public struct ViewWriteLeaf
{
    public byte Small;
    public int Tag;
}

/// <summary>A struct that holds an array and a <c>Memory</c> of converted elements.</summary>
public struct ViewWriteBag
{
    public int[] Keep;
    public Memory<ViewWriteLeaf> Items;
}

/// <summary>A struct that holds only a <c>Memory</c> of blittable elements.</summary>
public struct ViewWriteIntBag
{
    public Memory<int> Items;
}

/// <summary>A struct that holds only an <c>ArraySegment</c> of blittable elements.</summary>
public struct ViewWriteSegmentBag
{
    public ArraySegment<int> Items;
}

/// <summary>A struct that holds only a <c>Memory</c> of converted elements.</summary>
public struct ViewWriteLeafBag
{
    public Memory<ViewWriteLeaf> Items;
}

/// <summary>A struct that holds only a nullable <c>Memory</c>.</summary>
public struct ViewWriteOptBag
{
    public Memory<int>? Items;
}

/// <summary>A struct that holds a struct that holds only a <c>Memory</c> of converted elements (depth 2).</summary>
public struct ViewWriteOuter
{
    public int Tag;
    public ViewWriteLeafBag Inner;
}

/// <summary>
/// Kernels that write through a view field of a <c>ref</c> struct argument and then clear or assign the struct or the
/// field. Every kernel runs on one thread.
/// </summary>
public static partial class ViewFieldWriteBackDifferentialKernels
{
    /// <summary>Writes through the view, then sets the <c>Nullable</c> to <see langword="null"/>.</summary>
    [GpuKernel]
    public static void ClearNullableBagKernel(ref ViewWriteBag? bag)
    {
        bag.GetValueOrDefault().Items.Span[0].Tag = 5;
        bag = null;
    }

    /// <summary>Writes through the view and keeps the <c>Nullable</c>.</summary>
    [GpuKernel]
    public static void KeepNullableBagKernel(ref ViewWriteBag? bag)
    {
        bag.GetValueOrDefault().Items.Span[0].Tag = 5;
    }

    /// <summary>Writes through the view, then sets the struct to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void DefaultBagKernel(ref ViewWriteBag bag)
    {
        bag.Items.Span[0].Tag = 5;
        bag = default;
    }

    /// <summary>Writes through a blittable view, then sets the <c>Nullable</c> to <see langword="null"/>.</summary>
    [GpuKernel]
    public static void ClearNullableIntBagKernel(ref ViewWriteIntBag? bag)
    {
        bag.GetValueOrDefault().Items.Span[0] = 5;
        bag = null;
    }

    /// <summary>Writes through an <c>ArraySegment</c>, then sets the <c>Nullable</c> to <see langword="null"/>.</summary>
    [GpuKernel]
    public static void ClearNullableSegmentBagKernel(ref ViewWriteSegmentBag? bag)
    {
        var segment = bag.GetValueOrDefault().Items;
        segment[0] = 5;
        bag = null;
    }

    /// <summary>Assigns <see langword="default"/> to the view field.</summary>
    [GpuKernel]
    public static void DefaultViewFieldKernel(ref ViewWriteBag bag)
    {
        bag.Items = default;
    }

    /// <summary>Assigns the view of another struct to the view field.</summary>
    [GpuKernel]
    public static void ReassignViewFieldKernel(ref ViewWriteBag bag, ViewWriteBag other)
    {
        bag.Items = other.Items;
    }

    /// <summary>Assigns <see langword="default"/> to the view of a nullable view field (it keeps its value).</summary>
    [GpuKernel]
    public static void OptDefaultValueKernel(ref ViewWriteOptBag bag)
    {
        bag.Items = default(Memory<int>);
    }

    /// <summary>Assigns a slice of the view to a nullable view field.</summary>
    [GpuKernel]
    public static void OptSliceKernel(ref ViewWriteOptBag bag)
    {
        bag.Items = bag.Items.GetValueOrDefault().Slice(1);
    }

    /// <summary>Assigns <see langword="null"/> to a nullable view field.</summary>
    [GpuKernel]
    public static void OptNullKernel(ref ViewWriteOptBag bag)
    {
        bag.Items = null;
    }

    /// <summary>Writes through the view of element 0 of an array, then sets the element to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void ArrayElementClearKernel(ViewWriteIntBag[] bags)
    {
        bags[0].Items.Span[0] = 5;
        bags[0] = default;
    }

    /// <summary>The same with converted elements.</summary>
    [GpuKernel]
    public static void ArrayElementLeafClearKernel(ViewWriteLeafBag[] bags)
    {
        bags[0].Items.Span[0].Tag = 5;
        bags[0] = default;
    }

    /// <summary>The same through a span of the elements.</summary>
    [GpuKernel]
    public static void SpanElementClearKernel(Span<ViewWriteIntBag> bags)
    {
        bags[0].Items.Span[0] = 5;
        bags[0] = default;
    }

    /// <summary>The same through a memory of the elements.</summary>
    [GpuKernel]
    public static void MemoryElementClearKernel(Memory<ViewWriteIntBag> bags)
    {
        bags.Span[0].Items.Span[0] = 5;
        bags.Span[0] = default;
    }

    /// <summary>Assigns <see langword="default"/> to the view field of element 0 of an array.</summary>
    [GpuKernel]
    public static void ArrayElementDefaultFieldKernel(ViewWriteIntBag[] bags)
    {
        bags[0].Items = default;
    }

    /// <summary>Assigns a slice of the view to the view field of element 0 of an array.</summary>
    [GpuKernel]
    public static void ArrayElementSliceKernel(ViewWriteIntBag[] bags)
    {
        bags[0].Items = bags[0].Items.Slice(1);
    }

    /// <summary>The same with converted elements.</summary>
    [GpuKernel]
    public static void ArrayElementLeafSliceKernel(ViewWriteLeafBag[] bags)
    {
        bags[0].Items = bags[0].Items.Slice(1);
    }

    /// <summary>Assigns <see langword="default"/> to an <c>ArraySegment</c> field.</summary>
    [GpuKernel]
    public static void SegmentDefaultKernel(ref ViewWriteSegmentBag bag)
    {
        bag.Items = default;
    }

    /// <summary>Sets an <c>out</c> struct to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void OutDefaultKernel(out ViewWriteIntBag bag)
    {
        bag = default;
    }

    /// <summary>Writes through the view two levels down, then sets the outer struct to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void NestedClearKernel(ref ViewWriteOuter outer)
    {
        outer.Inner.Items.Span[0].Tag = 5;
        outer = default;
    }

    /// <summary>Assigns a slice of the view two levels down.</summary>
    [GpuKernel]
    public static void NestedSliceKernel(ref ViewWriteOuter outer)
    {
        outer.Inner.Items = outer.Inner.Items.Slice(1);
    }

    /// <summary>Sets a struct that holds only a view to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void ClearIntBagKernel(ref ViewWriteIntBag bag)
    {
        bag = default;
    }

    /// <summary>Assigns an empty slice of <paramref name="other"/>, which is not <see langword="default"/>.</summary>
    [GpuKernel]
    public static void AssignEmptyViewKernel(ref ViewWriteIntBag bag, Memory<int> other)
    {
        bag.Items = other.Slice(0, 0);
    }

    /// <summary>Reads the length of the view and assigns nothing.</summary>
    [GpuKernel]
    public static void UntouchedKernel(ref ViewWriteIntBag bag, int[] sink)
    {
        sink[0] = bag.Items.Length;
    }

    /// <summary>Reads the length of the view of converted elements and assigns nothing.</summary>
    [GpuKernel]
    public static void UntouchedLeafKernel(ref ViewWriteLeafBag bag, int[] sink)
    {
        sink[0] = bag.Items.Length;
    }
}

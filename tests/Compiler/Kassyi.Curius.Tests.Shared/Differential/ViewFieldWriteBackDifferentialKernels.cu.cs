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
}

#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that holds a nullable <see cref="Memory{T}"/>.</summary>
public struct ClearedOptView
{
    public Memory<int>? Items;
}

/// <summary>A struct that holds an array.</summary>
public struct ClearedArrayBag
{
    public int[] Items;
}

/// <summary>A struct that holds a nullable struct with an array.</summary>
public struct ClearedOptBag
{
    public ClearedArrayBag? Inner;
}

/// <summary>An element whose layout the host chooses (auto layout), so the launcher converts it.</summary>
[StructLayout(LayoutKind.Auto)]
public struct ClearedLeaf
{
    public byte Small;
    public int Tag;
}

/// <summary>A struct that holds a nullable <see cref="Memory{T}"/> of converted elements.</summary>
public struct ClearedOptLeafView
{
    public Memory<ClearedLeaf>? Items;
}

/// <summary>
/// Kernels that write an element through an array or a view held by a nullable field of a nullable argument, and then
/// set the argument to <see langword="null"/>.
/// </summary>
public static partial class ClearedNullableDifferentialKernels
{
    [GpuKernel]
    public static void WriteViewThenClearKernel(ref ClearedOptView? bag)
    {
        if (ThreadIndex.X == 0)
        {
            bag.GetValueOrDefault().Items.GetValueOrDefault().Span[0] = 5;
            bag = null;
        }
    }

    [GpuKernel]
    public static void WriteArrayThenClearKernel(ref ClearedOptBag? bag)
    {
        if (ThreadIndex.X == 0)
        {
            bag.GetValueOrDefault().Inner.GetValueOrDefault().Items[1] = 5;
            bag = null;
        }
    }

    [GpuKernel]
    public static void WriteConvertedViewThenClearKernel(ref ClearedOptLeafView? bag)
    {
        if (ThreadIndex.X == 0)
        {
            bag.GetValueOrDefault().Items.GetValueOrDefault().Span[0].Tag = 5;
            bag = null;
        }
    }

    // The launch passes an inner null: there is nothing to give back
    [GpuKernel]
    public static void ClearKernel(ref ClearedOptView? bag)
    {
        if (ThreadIndex.X == 0)
        {
            bag = null;
        }
    }
}

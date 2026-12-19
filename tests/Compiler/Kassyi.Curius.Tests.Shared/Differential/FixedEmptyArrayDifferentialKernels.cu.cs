#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels that pin arrays and spans with <c>fixed</c> and store what the pointers are: 1 for <c>p == null</c>, 2 for
/// <c>q == null</c> and 4 for <c>p == q</c>, plus 8 times the first element of each array that has one.
/// </summary>
public static unsafe partial class FixedEmptyArrayDifferentialKernels
{
    /// <summary>Pins two array parameters.</summary>
    [GpuKernel]
    public static void ArrayKernel(int[]? x, int[]? y, int[] o)
    {
        fixed (int* p = x, q = y)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins two arrays beside a <c>ref</c> array, where each empty argument has its own address.</summary>
    [GpuKernel]
    public static void RefArrayKernel(int[]? x, int[]? y, ref int[] r, int[] o)
    {
        fixed (int* p = x, q = y)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }

        r = o;
    }

    /// <summary>Pins a span and a read-only span parameter.</summary>
    [GpuKernel]
    public static void SpanKernel(Span<int> x, ReadOnlySpan<int> y, int[] o)
    {
        fixed (int* p = x, q = y)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins an empty or a full slice, and a slice call that no local holds.</summary>
    [GpuKernel]
    public static void SliceKernel(int[] x, int count, int[] o)
    {
        var slice = x.AsSpan(1, count);
        fixed (int* p = slice, q = x.AsSpan(1, count))
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins a stack array and an empty stack span.</summary>
    [GpuKernel]
    public static void StackKernel(int[] o)
    {
        Span<int> full = stackalloc int[2];
        Span<int> empty = stackalloc int[0];
        full[0] = 5;
        fixed (int* p = full, q = empty)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins a choice between two arrays, and between an array and null.</summary>
    [GpuKernel]
    public static void ConditionalKernel(int[]? x, int[]? y, bool first, int[] o)
    {
        fixed (int* p = first ? x : y, q = first ? x : null)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>
    /// Pins an array chosen by a conditional whose operand holds a warp vote, which lowering moves into a temporary.
    /// </summary>
    [GpuKernel]
    public static void WarpConditionalKernel(int[]? x, int[]? y, bool first, int[] o)
    {
        fixed (int* p = first ? (Warp.AnySync(0xFFFFFFFFu, true) ? x : null) : y)
        {
            o[ThreadIndex.X] = p == null ? 1 : p[0] * 8;
        }
    }

    /// <summary>Pins a null array and a default span.</summary>
    [GpuKernel]
    public static void NullKernel(int[] o)
    {
        fixed (int* p = (int[]?)null, q = default(Span<int>))
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins one local array twice.</summary>
    [GpuKernel]
    public static void LocalArrayKernel(int[] o)
    {
        int[] local = [5, 6];
        fixed (int* p = local, q = local)
        {
            o[0] = (p == null ? 1 : 0) | (q == null ? 2 : 0) | (p == q ? 4 : 0);
            o[0] += (p == null ? 0 : p[0] * 8) + (q == null ? 0 : q[0] * 8);
        }
    }

    /// <summary>Pins a read-only array parameter, whose elements are <c>const</c> on the device.</summary>
    [GpuKernel]
    public static void ReadOnlyArrayKernel([GpuReadOnly] int[] x, int[] o)
    {
        fixed (int* p = x)
        {
            o[0] = p == null ? 1 : p[0] * 8;
        }
    }

    /// <summary>Pins the array that a struct argument holds, in a device function.</summary>
    [GpuKernel]
    public static void HeldArrayKernel(FixedEmptyArrayHolder holder, int[] o)
    {
        o[0] = Pin(holder);
    }

    [GpuDeviceFunction]
    private static int Pin(FixedEmptyArrayHolder holder)
    {
        fixed (int* p = holder.Items)
        {
            return p == null ? 1 : p[0] * 8;
        }
    }
}

/// <summary>A struct argument that holds an array.</summary>
public struct FixedEmptyArrayHolder
{
    /// <summary>The held array.</summary>
    public int[]? Items;
}

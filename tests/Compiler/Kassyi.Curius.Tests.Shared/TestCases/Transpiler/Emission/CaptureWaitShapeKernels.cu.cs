#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

/// <summary>A struct that holds an array, which a launcher copies without waiting.</summary>
public struct CaptureWaitHolder
{
    public int[] Items;
}

/// <summary>A struct of values, which an <c>in</c> parameter takes.</summary>
public struct CaptureWaitPair
{
    public int First;
    public int Second;
}

[SkipSnapshotConsistency("Launcher shapes of the wait during a capture checked line by line by EmissionShapeTests")]
public static partial class CaptureWaitShapeKernels
{
    [GpuKernel]
    public static void ScalarKernel(int value)
    {
    }

    [GpuKernel]
    public static void ArraysKernel(int value, int[] a, Memory<int> b)
    {
        a[0] = value;
        b.Span[0] = value;
    }

    [GpuKernel]
    public static void HeldKernel(CaptureWaitHolder holder)
    {
        holder.Items[0] = 1;
    }

    [GpuKernel]
    public static void RefKernel(int[] a, ref int total)
    {
        total = a[0];
    }

    [GpuKernel]
    public static void InKernel(int[] a, in int value)
    {
        a[0] = value;
    }

    [GpuKernel]
    public static void InStructKernel(int[] a, in CaptureWaitPair pair)
    {
        a[0] = pair.First + pair.Second;
    }

    [GpuKernel]
    public static void HeldInKernel(CaptureWaitHolder holder, in int value)
    {
        holder.Items[0] = value;
    }

    // Its epoch on a captured stream adds a node to the graph
    [GpuKernel(Cooperative = true)]
    public static void HeldInBarrierKernel(CaptureWaitHolder holder, in int value)
    {
        holder.Items[0] = value;
        Gpu.SyncGrid();
    }

    [GpuKernel]
    public static int ResultKernel(int value)
    {
        return value;
    }

    [GpuKernel]
    public static void SlotKernel(int[] first, ref int[] a)
    {
        a = first;
    }

    [GpuKernel]
    public static void ArrayOrderKernel(int[] a)
    {
        a[0] = 1;
    }

    [GpuKernel]
    public static void SpanOrderKernel(Span<int> a)
    {
        a[0] = 1;
    }

    [GpuKernel]
    public static void SegmentOrderKernel(ArraySegment<int> a)
    {
        a[0] = 1;
    }

    [GpuKernel]
    public static void MemoryOrderKernel(Memory<int> a)
    {
        a.Span[0] = 1;
    }

    [GpuKernel]
    public static void ConvertedOrderKernel(Span<CaptureWaitHolder> a)
    {
        a[0].Items[0] = 1;
    }
}

#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

/// <summary>A struct that holds an array, which a launcher copies without waiting.</summary>
public struct CaptureWaitHolder
{
    public int[] Items;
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

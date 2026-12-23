using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>
/// Device functions that bind a by-reference parameter to another variable (<c>x = ref y</c>): what is written through
/// the parameter afterwards is in the other variable. The kernels marked "not reported" write the same value in every
/// thread.
/// </summary>
[SkipSnapshotConsistency("Analyzer case")]
public static partial class ReboundRefParameterKernels
{
    // y holds the thread index that is written through x
    [GpuDeviceFunction]
    private static void WriteThenBranchOnOther(ref int x, ref int y)
    {
        x = ref y;
        x = ThreadIndex.X;
        if (y < 2)
        {
            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void WriteThroughParameterKernel()
    {
        int a = 0;
        int b = 0;
        WriteThenBranchOnOther(ref a, ref b);
        Gpu.SyncThreads();
    }

    // x reads the thread index that is written to y
    [GpuDeviceFunction]
    private static void WriteOtherThenBranch(ref int x, ref int y)
    {
        x = ref y;
        y = ThreadIndex.X;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void ReadThroughParameterKernel()
    {
        int a = 0;
        int b = 0;
        WriteOtherThenBranch(ref a, ref b);
        Gpu.SyncThreads();
    }

    // The variable that the caller passed keeps the thread index that was written before the ref assignment
    [GpuDeviceFunction]
    private static void WriteThenBind(ref int x, ref int y)
    {
        x = ThreadIndex.X;
        x = ref y;
        x = 0;
    }

    [GpuKernel]
    public static void CallerKeepsValueKernel()
    {
        int a = 0;
        int b = 0;
        WriteThenBind(ref a, ref b);
        if (a < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The element of an array that is written through x
    [GpuDeviceFunction]
    private static void WriteElement(ref int x, int[] values)
    {
        x = ref values[0];
        x = ThreadIndex.X;
        if (values[0] < 2)
        {
            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void WriteElementKernel(int[] values)
    {
        int a = 0;
        WriteElement(ref a, values);
        Gpu.SyncThreads();
    }

    // Not reported: every thread writes the same value
    [GpuDeviceFunction]
    private static void WriteUniform(ref int x, ref int y, int n)
    {
        x = ref y;
        x = n;
        if (y < 2)
        {
            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void UniformKernel(int n)
    {
        int a = 0;
        int b = 0;
        WriteUniform(ref a, ref b, n);
        Gpu.SyncThreads();
    }
}

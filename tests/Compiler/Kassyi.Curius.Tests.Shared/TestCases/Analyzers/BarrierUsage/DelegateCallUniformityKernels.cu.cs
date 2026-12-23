using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// A barrier under a condition that a call through a delegate makes thread-variant, or leaves uniform
public static partial class DelegateCallUniformityKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void WrittenByCallKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        k = n;
        set();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The write after the call is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformAfterCallKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        set();
        k = n;
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The delegate that is called does not write k; the one that does is not called
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void OtherDelegateCalledKernel(int[] buffer, int n)
    {
        int k = 0;
        int j = 0;
        Action set = () => k = ThreadIndex.X;
        Action other = () => j = ThreadIndex.X;
        k = n;
        other();
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k + j;
    }

    // What the body writes is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformBodyKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () =>
        {
            int own = ThreadIndex.X;
            own = n;
            k = own;
        };
        set();
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The value j has at the call is thread-variant; where the lambda is created it is uniform, and so is k there
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReadsValueAtCallKernel(int[] buffer, int n)
    {
        int j = n;
        int k = n;
        Action copy = () => k = j;
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        j = ThreadIndex.X;
        copy();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }
}

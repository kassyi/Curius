using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public ref struct ArgumentCursor
{
    public int Position;
}

// The value of a ref struct argument is made once and passed again on every resume of the callee. A state machine cannot
// hold it, so without CPU stacks it is CURI0039 at the argument
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class RefStructArgumentKernels
{
    [GpuDeviceFunction]
    public static int Read(ArgumentCursor c)
    {
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    public static int First(Span<int> s)
    {
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuKernel]
    public static void CreatedInTheArgument(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Read(new ArgumentCursor
        {
            Position = t
        });
    }

    [GpuKernel]
    public static void SlicedInTheArgument(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = First(data.AsSpan(t, 1));
    }

    // Nothing to hold: the array and the default value are written again on the resume
    [GpuKernel]
    public static void WrittenAgainOnTheResume(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = First(data) + Read(default);
    }
}

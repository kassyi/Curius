using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct RefConditionalPair
{
    public int A;
    public int B;
}

public struct RefConditionalHolder
{
    public int[] Data;
}

/// <summary>
/// Targets of the form <c>(c ? ref a : ref b)</c> whose value holds a split. The first kernel keeps the C# order on the
/// CPU state machine and is accepted; each statement of the second one could choose another variable after the split, or
/// throw after the value has written.
/// </summary>
[SkipSnapshotConsistency("Analyzer test case: BarrierUsageAnalyzerTests")]
public static partial class RefConditionalTargetSplitKernels
{
    private const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static int SyncStore(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    [GpuKernel]
    public static void StaysInPlaceKernel(int[] a, int[] b, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        int x = 1;
        int y = 2;
        RefConditionalPair pair = default;

        // A warp collective writes no memory of the program, so the check of the element may follow it
        (c ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (i > 1 && c ? ref a[i + 1] : ref b[i]) = Warp.ReduceAddSync(Full, a[i]) + 1;
        (c ? ref a[i] : ref b[i]) += (int)Warp.BallotSync(Full, c);

        // A local is the same place before and after the split, whatever its value
        (c ? ref x : ref y) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref x : ref y) = SyncStore(log, i);
        (true ? ref x : ref y) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref pair.A : ref pair.B) = SyncStore(log, i);
        (c ? ref x : ref y) += Warp.ShuffleXorSync(Full, x, 0);
        a[i] = x + y + pair.A + pair.B;
    }

    [GpuKernel]
    public static void ReportedKernel(int[] a, int[] b, int[] log, RefConditionalHolder[] holders, bool c, int divisor)
    {
        int i = ThreadIndex.X;
        int x = 1;
        int y = 2;
        int k = 0;
        (log[i] > 0 ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref a[log[i]] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref holders[i].Data[0] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (k == 0 ? ref x : ref y) = Warp.ShuffleXorSync(Full, k = 1, 0);
        (c ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, log[i] = 1, 0);
        (c ? ref a[i] : ref b[i]) = SyncStore(log, i);
        (1 / divisor == 0 ? ref x : ref y) = SyncStore(log, i);
        (c ? ref x : ref y) += SyncStore(log, i);
        (c ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0) + SyncStore(log, i);
        (c ? ref a[i] : ref b[log[i]]) = Warp.ShuffleXorSync(Full, i, 0);
        (log[i] > 0 ? ref x : ref y) = SyncOnly(i);
        (IsFirst(i) ? ref x : ref y) = Warp.ShuffleXorSync(Full, i, 0);
        a[i] = x + y;
    }

    // A barrier alone: the function writes no memory, but the other threads may
    [GpuDeviceFunction]
    public static int SyncOnly(int v)
    {
        Gpu.SyncThreads();
        return v;
    }

    [GpuDeviceFunction]
    public static bool IsFirst(int i) => i == 0;
}

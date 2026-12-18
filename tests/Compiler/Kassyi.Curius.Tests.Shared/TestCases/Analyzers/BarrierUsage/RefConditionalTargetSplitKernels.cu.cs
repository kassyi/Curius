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

    // Getters, operators and calls of the target, the index outside the conditional, ??=, a ref argument of a collective
    // and a pattern other than a null test: C# evaluates each before the value, or not at all
    [GpuKernel]
    public static void ReportedOperationsKernel(int[] a, int[] b, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        int k = 0;
        int? m = null;
        int? n = 5;
        RefConditionalInline u = default;
        RefConditionalInline v = default;
        RefConditionalCursor h = new RefConditionalCursor { Data = a, At = i };
        RefConditionalCursor g = h;
        (c ? ref h.Next : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref a[h.Step] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (h ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (Math.Max(i, 3) > 2 ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref u : ref v)[k] = Warp.ShuffleXorSync(Full, (k = 1) + 6, 0);
        (c ? ref u : ref v)[log[i]] = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref u : ref v)[i] = SyncStore(log, i);
        (c ? ref h : ref g).Total += Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref n : ref m) ??= Warp.ShuffleXorSync(Full, k = 3, 0);
        (c ? ref a[i] : ref b[i]) += (int)Gpu.MatchAllSync(Full, i, ref a[i]);
        (i is 5 ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i, 0);
        b[i] = u[0] + v[0] + k + n.GetValueOrDefault() + m.GetValueOrDefault() + h.At + g.At;
    }

    // The same places with operations that only read locals, null tests included
    [GpuKernel]
    public static void PlainOperationsKernel(int[] a, int[] b, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        int k = 0;
        RefConditionalInline u = default;
        RefConditionalInline v = default;
        RefConditionalCursor h = new RefConditionalCursor { Data = a, At = i };
        RefConditionalCursor g = h;
        int? m = null;
        (c ? ref u : ref v)[k] = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref u : ref v)[1] = SyncStore(log, i);
        (c ? ref h : ref g).Total = Warp.ShuffleXorSync(Full, i, 0);
        (c ? ref h : ref g).Stored += Warp.ShuffleXorSync(Full, i, 0);
        (ThreadIndex.X > 1 && !c ? ref a[-k + i] : ref b[(int)(uint)i]) = Warp.ShuffleXorSync(Full, i, 0);
        (a is null ? ref u : ref v)[0] = Warp.ShuffleXorSync(Full, i, 0);
        (m is not null ? ref h : ref g).Total = Warp.ShuffleXorSync(Full, i, 0);
        b[i] = u[0] + v[0] + h.At + g.At + h.Stored;
    }
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct RefConditionalInline
{
    private int _element;
}

public struct RefConditionalCursor
{
    public int[] Data;
    public int At;

    public int Stored { get; set; }

    public ref int Next => ref Data[At++];

    public int Step => At++;

    public int Total
    {
        get => At++;
        set => At = value;
    }

    public static implicit operator bool(RefConditionalCursor cursor) => cursor.At > 0;
}

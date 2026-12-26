using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// Parameters that a device function changes in a state of the CPU state machine and reads in a state after a split that
// only the lowered body shows. A resume passes the argument of the caller again, so the change is lost
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterAcrossStatesKernels
{
    public struct Pair
    {
        public int X;
        public int Y;
    }

    [GpuDeviceFunction]
    private static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Join(int first, int second) => first * 10 + second;

    // Reported: bound in the target, read after the statement
    [GpuDeviceFunction]
    private static int ElementTarget(ref Pair x, ref Pair y, int[] values)
    {
        values[(x = ref y).X] = Suspend(5);
        return x.Y;
    }

    // Reported: bound in the target, read by the value after the call
    [GpuDeviceFunction]
    private static void OperandAfterCall(ref Pair x, ref Pair y, int[] values) =>
        values[(x = ref y).X] = Suspend(5) + x.Y;

    // Reported: bound in the argument in front of the call
    [GpuDeviceFunction]
    private static int EarlierArgument(ref int x, ref int y)
    {
        int joined = Join(x = ref y, Suspend(2));
        return joined + x;
    }

    // Reported: a span parameter
    [GpuDeviceFunction]
    private static int SlicedInTarget(Span<int> s, int[] values)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        return s[0];
    }

    // Reported: read where the lanes have met again after the if
    [GpuDeviceFunction]
    private static int AfterActiveMask(ref int x, ref int y, bool bind)
    {
        uint seen = 1u;
        if (bind)
        {
            seen = Warp.ActiveMask();
            x = ref y;
        }

        return seen == 0u ? 0 : x;
    }

    // Reported: replaced on one of two paths only
    [GpuDeviceFunction]
    private static int BoundAgainOnOnePath(ref Pair x, ref Pair y, int[] values, bool c)
    {
        values[(x = ref y).X] = Suspend(5);
        if (c)
        {
            x = ref y;
        }

        return x.Y;
    }

    // Reported: replaced in an operand that may not run
    [GpuDeviceFunction]
    private static int BoundAgainInAnArm(ref Pair x, ref Pair y, int[] values, bool c)
    {
        values[(x = ref y).X] = Suspend(5);
        int first = c && (x = ref y).X > 0 ? 1 : 0;
        return first + x.Y;
    }

    // Reported: read in a later state that goto case leads to when c is false; the other path binds x again
    [GpuDeviceFunction]
    private static int ReadBehindABranch(ref Pair x, ref Pair y, int[] values, bool c)
    {
        values[(x = ref y).X] = Suspend(5);
        if (c)
        {
            Gpu.SyncThreads();
            x = ref y;
        }

        return x.Y;
    }

    // Not reported: not used after the statement
    [GpuDeviceFunction]
    private static void NotUsedAfter(ref Pair x, ref Pair y, int[] values)
    {
        x.Y = 1;
        values[(x = ref y).X] = Suspend(5);
    }

    // Not reported: bound again first
    [GpuDeviceFunction]
    private static int BoundAgain(ref Pair x, ref Pair y, int[] values)
    {
        values[(x = ref y).X] = Suspend(5);
        x = ref y;
        return x.Y;
    }

    // Not reported: the call comes before the ref assignment
    [GpuDeviceFunction]
    private static int BoundAfterCall(ref int x, ref int y)
    {
        int joined = Join(Suspend(2), x = ref y);
        return joined + x;
    }

    // Not reported: the span is read, never changed
    [GpuDeviceFunction]
    private static int OnlyRead(Span<int> s, int[] values)
    {
        values[s[0]] = Suspend(5);
        return s[0];
    }

    // Not reported: the span is replaced as a whole after the call, by an assignment, a deconstruction or an out argument
    [GpuDeviceFunction]
    private static int ReplacedWhole(Span<int> s, int[] values, int way)
    {
        int first = 0;
        values[(s = s.Slice(1))[0]] = Suspend(5);
        if (way == 0)
        {
            s = values;
            return s[0];
        }

        if (way == 1)
        {
            (s, first) = (values, 2);
            return s[0] + first;
        }

        Take(values, out s);
        return s[0];
    }

    [GpuDeviceFunction]
    private static void Take(int[] values, out Span<int> s) => s = values;

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        var a = new Pair { X = r[0], Y = r[1] };
        var b = new Pair { X = r[2], Y = r[3] };
        int sum = ElementTarget(ref a, ref b, r);
        OperandAfterCall(ref a, ref b, r);
        sum += EarlierArgument(ref a.X, ref b.X);
        sum += SlicedInTarget(r.AsSpan(4, 2), r);
        sum += AfterActiveMask(ref a.X, ref b.X, r[6] > 0);
        sum += BoundAgainOnOnePath(ref a, ref b, r, true);
        sum += BoundAgainInAnArm(ref a, ref b, r, true);
        sum += ReadBehindABranch(ref a, ref b, r, true);
        NotUsedAfter(ref a, ref b, r);
        sum += BoundAgain(ref a, ref b, r);
        sum += BoundAfterCall(ref a.X, ref b.X);
        sum += OnlyRead(r.AsSpan(4, 2), r);
        sum += ReplacedWhole(r.AsSpan(4, 2), r, 1);
        var first = new Cells();
        var second = new Cells();
        sum += ElementWrittenBeforeBound(ref first, ref second);
        r[ThreadIndex.X] = sum + a.X + b.X;
    }

    [System.Runtime.CompilerServices.InlineArray(2)]
    public struct Cells
    {
        private int _element;
    }

    // Not reported: the write changes the variable of the caller, and the parameter is bound after the split
    [GpuDeviceFunction]
    private static int ElementWrittenBeforeBound(ref Cells x, ref Cells y)
    {
        x[0] = 1;
        Gpu.SyncThreads();
        int before = x[0];
        x = ref y;
        return before + x[0];
    }
}

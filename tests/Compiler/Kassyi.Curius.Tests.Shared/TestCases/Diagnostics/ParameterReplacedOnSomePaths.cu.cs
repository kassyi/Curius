using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A span parameter that is changed before a split that only the lowered body shows, and replaced after it on some of
// the paths to a read. The other paths read the argument of the caller, so each function marked "Reported" is CURI0039
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterReplacedOnSomePathsKernels
{
    [GpuDeviceFunction]
    private static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    // Reported: the goto leads past the replacement
    [GpuDeviceFunction]
    private static int SkippedByGoto(Span<int> s, int[] values, bool c)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        if (c)
        {
            goto read;
        }

        s = values;
    read:
        return s[0];
    }

    // Reported: no section matches the other values
    [GpuDeviceFunction]
    private static int NoDefaultSection(Span<int> s, int[] values, int way)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        switch (way)
        {
            case 0:
                s = values;
                break;
            case 1:
                s = values.AsSpan(1);
                break;
        }

        return s[0];
    }

    // Reported: the loop body may not run
    [GpuDeviceFunction]
    private static int LoopBody(Span<int> s, int[] values, int count)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        while (count > 0)
        {
            s = values;
            count--;
        }

        return s[0];
    }

    // Reported: the continue leads past the replacement
    [GpuDeviceFunction]
    private static int SkippedByContinue(Span<int> s, int[] values, int count)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        do
        {
            count--;
            if (count > 2)
            {
                continue;
            }

            s = values;
        }
        while (count > 5);

        return s[0];
    }

    // Reported: replaced only when c is false
    [GpuDeviceFunction]
    private static int RightOfOr(Span<int> s, int[] values, bool c)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        if (c || (s = values)[0] > 0)
        {
            return s[0];
        }

        return 0;
    }

    // Reported: the call reads the old span for its last argument before it writes the new one
    [GpuDeviceFunction]
    private static int ReadBesideOut(Span<int> s, int[] values)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        Take(out s, values, s[0]);
        return s[0];
    }

    // Not reported: the branch that changes the span returns before the split
    [GpuDeviceFunction]
    private static int ChangeThatReturns(Span<int> s, int[] values, bool c)
    {
        if (c)
        {
            s = s.Slice(1);
            return s[0];
        }

        values[0] = Suspend(5);
        return s[0];
    }

    // Not reported: every path to the read replaces the span
    [GpuDeviceFunction]
    private static int EveryPath(Span<int> s, int[] values, int way)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        switch (way)
        {
            case 0:
                s = values;
                goto case 2;
            case 1:
                return way;
            case 2:
                s = values.AsSpan(1);
                break;
            default:
                s = values.AsSpan(2);
                break;
        }

        return s[0];
    }

    [GpuDeviceFunction]
    private static void Take(out Span<int> s, int[] values, int start) => s = values.AsSpan(start);

    // Reported: replaced only when c is false, by an operand of || that is a value and not a condition
    [GpuDeviceFunction]
    private static int RightOfOrInAValue(Span<int> s, int[] values, bool c)
    {
        values[(s = s.Slice(1))[0]] = Suspend(5);
        bool any = c || (s = values)[0] > 0;
        values[1] = any ? 1 : 0;
        return s[0];
    }

    // Not reported: only passed by value before the split, and replaced after it
    [GpuDeviceFunction]
    private static int ReadBeforeReplacedAfter(Span<int> s, int[] values)
    {
        values[Second(s)] = Suspend(5);
        int first = s[0];
        s = values;
        return first + s[0];
    }

    [GpuDeviceFunction]
    private static int Second(Span<int> s) => s[1];

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        int sum = SkippedByGoto(r, r, true);
        sum += NoDefaultSection(r, r, 1);
        sum += LoopBody(r, r, 1);
        sum += SkippedByContinue(r, r, 1);
        sum += RightOfOr(r, r, true);
        sum += ReadBesideOut(r, r);
        sum += ChangeThatReturns(r, r, true);
        sum += EveryPath(r, r, 1);
        sum += RightOfOrInAValue(r, r, true);
        sum += ReadBeforeReplacedAfter(r, r);
        r[ThreadIndex.X] = sum;
    }
}

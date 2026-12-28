#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A value with a field, read through parentheses in a comparison.</summary>
public struct DiffParenthesizedPoint
{
    public int C;
}

/// <summary>A parenthesized member and name in comparisons that read as a generic call without the parentheses.</summary>
[SkipSnapshotConsistency("Verified by ManagedParenthesizedComparisonDifferentialTests, which compares every path with a reference")]
public static partial class ManagedParenthesizedComparisonDifferentialKernels
{
    public static readonly string[] LoggedColumns = ["logged"];

    /// <summary>A device function that the comparison kernels call with two comparisons.</summary>
    [GpuDeviceFunction]
    public static int Pick(bool first, bool second) => (first ? 1 : 0) + (second ? 2 : 0);

    // a < (b).C, d > (e) reads as two comparisons; without the parentheses of the member it reads as a generic call
    [GpuKernel]
    public static void ParenthesizedMemberInComparison(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int a = inputs[tid] % 1000;
        int d = a + 3;
        int e = a + 2;
        var b = new DiffParenthesizedPoint { C = 500 };
        r[tid] = Pick(a < (b).C, d > (e));
    }

    // The same line after a barrier, where the locals live in the context of the state machine
    [GpuKernel]
    public static void ParenthesizedMemberInComparisonAfterBarrier(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int a = tid < inputs.Length ? inputs[tid] % 1000 : 0;
        int d = a + 3;
        int e = a + 2;
        var b = new DiffParenthesizedPoint { C = 500 };
        Gpu.SyncThreads();
        if (tid < inputs.Length)
        {
            r[tid] = Pick(a < (b).C, d > (e));
        }
    }

    /// <summary>A device function that waits at a barrier and returns a point.</summary>
    [GpuDeviceFunction]
    public static DiffParenthesizedPoint WaitPoint(int c)
    {
        Gpu.SyncThreads();
        return new DiffParenthesizedPoint { C = c };
    }

    // The member of a call that waits: the managed path reads it from a temporary of its own
    [GpuKernel]
    public static void ParenthesizedWaitingCallInComparison(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int a = tid < inputs.Length ? inputs[tid] % 1000 : 0;
        int d = a + 3;
        int e = a + 2;
        int picked = Pick(a < (WaitPoint(500)).C, d > (e));
        if (tid < inputs.Length)
        {
            r[tid] = picked;
        }
    }

    /// <summary>A device function that waits at a barrier and returns its argument.</summary>
    [GpuDeviceFunction]
    public static int WaitValue(int c)
    {
        Gpu.SyncThreads();
        return c;
    }

    // A call that waits without parentheses of its own: its temporary is a name, which could be a type argument
    [GpuKernel]
    public static void WaitingCallInComparison(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int a = tid < inputs.Length ? inputs[tid] % 1000 : 0;
        int d = a + 3;
        int e = a + 2;
        int picked = Pick(a < WaitValue(500), d > (e));
        if (tid < inputs.Length)
        {
            r[tid] = picked;
        }
    }

    // The same in a tuple, where C# reads a < temp, d > e as the declaration of a variable e; a stack keeps the
    // temporary in a local, whose name is a type argument
    [GpuKernel]
    public static void WaitingCallInComparisonOfATuple(int[] inputs, int[] r)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int a = tid < inputs.Length ? inputs[tid] % 1000 : 0;
        int d = a + 3;
        int e = a + 2;
        var pair = (a < WaitValue(500), d > e, 0);
        if (tid < inputs.Length)
        {
            r[tid] = Pick(pair.Item1, pair.Item2) + pair.Item3;
        }
    }
}

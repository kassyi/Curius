using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public ref struct PairOfSpans
{
    public Span<int> First;
    public Span<int> Second;
}

/// <summary>
/// Only the functions of this type reach the type of its private field, so that their frames keep a parameter of it and
/// the frame of a function of another class does not.
/// </summary>
public ref partial struct HiddenPartCursor
{
    public Span<int> Data;
    public PairOfSpans Pair;
    public int Position;
    private Hidden _hidden;

    private struct Hidden
    {
        public int Value;
    }

    [GpuDeviceFunction]
    private static int ReadInside(HiddenPartCursor x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Position + x._hidden.Value;
    }

    [GpuDeviceFunction]
    private static int PassOn(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x.Position);

    // Reported: every resume passes the changed variable to a callee that did not keep the value
    [GpuDeviceFunction]
    public static int LostInACallee(HiddenPartCursor c)
    {
        c.Position = 4;
        return UnkeptArgumentFunctions.Read(c, ref c.Position);
    }

    [GpuDeviceFunction]
    public static int LostBehindAReference(HiddenPartCursor c)
    {
        c.Position = 4;
        return PassOn(ref c);
    }

    // Not reported: the callee keeps the value, has no value to keep, or does not wait
    [GpuDeviceFunction]
    public static int KeptByTheCallee(HiddenPartCursor c)
    {
        c.Position = 4;
        return ReadInside(c, ref c.Position);
    }

    [GpuDeviceFunction]
    public static int SpansAlone(HiddenPartCursor c)
    {
        c.Position = 4;
        return UnkeptArgumentFunctions.ReadPair(c.Pair, ref c.Position);
    }

    [GpuDeviceFunction]
    public static int CalleeWithoutABarrier(HiddenPartCursor c)
    {
        c.Position = 4;
        Gpu.SyncThreads();
        return UnkeptArgumentFunctions.ReadAtOnce(c) + c.Position;
    }
}

/// <summary>A captured parameter of the primary constructor is a field that the members replace by its name.</summary>
public ref partial struct CapturedArrayCursor(int[] data, int position)
{
    [GpuDeviceFunction]
    public void Replace(int[] other) => data = other;

    [GpuDeviceFunction]
    public void Move(int by) => position += by;

    [GpuDeviceFunction]
    public readonly int Current() => data[position];
}

[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class UnkeptArgumentFunctions
{
    [GpuDeviceFunction]
    public static int Read(HiddenPartCursor x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Position;
    }

    [GpuDeviceFunction]
    public static int ReadPair(PairOfSpans x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.First[0] + x.Second[0];
    }

    [GpuDeviceFunction]
    public static int ReadAtOnce(HiddenPartCursor x) => x.Position;

    // Reported: the array is not the one that the resume passes
    [GpuDeviceFunction]
    public static int LostCapturedArray(CapturedArrayCursor c, int[] other)
    {
        c.Replace(other);
        Gpu.SyncThreads();
        return c.Current();
    }

    // Not reported: a value
    [GpuDeviceFunction]
    public static int KeptCapturedValue(CapturedArrayCursor c)
    {
        c.Move(1);
        Gpu.SyncThreads();
        return c.Current();
    }
}

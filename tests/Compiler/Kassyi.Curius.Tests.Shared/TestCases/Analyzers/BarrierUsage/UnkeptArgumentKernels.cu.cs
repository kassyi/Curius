using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public ref struct PairOfSpans
{
    public Span<int> First;
    public Span<int> Second;
}

/// <summary>A value that points at an int elsewhere.</summary>
public ref struct CellReference
{
    public ref int Target;

    public CellReference(ref int target) => Target = ref target;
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
    private static int PassOn(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x._hidden.Value);

    [GpuDeviceFunction]
    private static int PassOnPosition(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x.Position);

    // Reported: the callee cannot name the type of _hidden, so every resume passes it again from the variable, which
    // the other argument changes
    [GpuDeviceFunction]
    public static int LostInACallee(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.Read(c, ref c._hidden.Value);

    [GpuDeviceFunction]
    public static int LostBehindAReference(HiddenPartCursor c) => PassOn(ref c);

    // Reported: the other argument, passed by value, points at _hidden, and the callee writes through it
    [GpuDeviceFunction]
    public static int LostThroughARefField(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadThrough(c, new CellReference(ref c._hidden.Value));

    // Not reported: the callee keeps the value of Position and passes _hidden again, which nothing changes; or the
    // callee keeps the whole value, has no value to keep, or does not wait
    [GpuDeviceFunction]
    public static int PositionKeptByACallee(HiddenPartCursor c)
    {
        c.Position = 4;
        return UnkeptArgumentFunctions.Read(c, ref c.Position);
    }

    [GpuDeviceFunction]
    public static int PositionKeptBehindAReference(HiddenPartCursor c)
    {
        c.Position = 4;
        return PassOnPosition(ref c);
    }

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

    [GpuDeviceFunction]
    public static int ReadThrough(HiddenPartCursor x, CellReference cell)
    {
        cell.Target = 9;
        Gpu.SyncThreads();
        return x.Position;
    }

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

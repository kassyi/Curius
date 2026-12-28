using System;
using Kassyi.Curius.Core;

#pragma warning disable CS0420 // A reference to a volatile field: the point of these functions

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

/// <summary>A value that carries an address.</summary>
public unsafe struct CellAddress
{
    public int* Target;
}

/// <summary>
/// Only the functions of this type reach the type of its private field, so that their frames keep a parameter of it and
/// the frame of a function of another class does not.
/// </summary>
public unsafe ref partial struct HiddenPartCursor
{
    public Span<int> Data;
    public PairOfSpans Pair;
    public int Position;
    private Hidden _hidden;
    private volatile int _flag;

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
    private static int PassOn(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x._flag);

    [GpuDeviceFunction]
    private static int PassOnPosition(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x.Position);

    // Reported: neither frame can hold a volatile field, so every resume passes it again from the variable, which the
    // other argument changes
    [GpuDeviceFunction]
    public static int LostInACallee(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.Read(c, ref c._flag);

    [GpuDeviceFunction]
    public static int LostBehindAReference(HiddenPartCursor c) => PassOn(ref c);

    // Reported: the other argument, passed by value, points at _flag, and the callee writes through it
    [GpuDeviceFunction]
    public static int LostThroughARefField(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadThrough(c, new CellReference(ref c._flag));

    [GpuDeviceFunction]
    private static int PassOnBeside(ref HiddenPartCursor x, ref int p) => UnkeptArgumentFunctions.Read(x, ref p);

    [GpuDeviceFunction]
    private static void Save(ref HiddenPartCursor x, ref CellAddress cell)
    {
        fixed (int* p = &x._flag)
        {
            cell.Target = p;
        }
    }

    [GpuDeviceFunction]
    private static void SavePosition(ref HiddenPartCursor x, ref CellAddress cell)
    {
        fixed (int* p = &x.Position)
        {
            cell.Target = p;
        }
    }

    [GpuDeviceFunction]
    private static int AddTo(ref int value) => value + 2;

    [GpuDeviceFunction]
    private static void Change(ref HiddenPartCursor x) => x._hidden.Value++;

    // Reported: the address of _flag goes to the callee before the parameter, as a pointer, in a struct or as a number,
    // or a function that gets the parameter by reference stores it
    [GpuDeviceFunction]
    public static int LostToAnEarlierPointer(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadAddress(&c._flag, c);

    [GpuDeviceFunction]
    public static int LostToAnEarlierNumber(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadNumber((long)&c._flag, c);

    [GpuDeviceFunction]
    public static int LostToASavedAddress(HiddenPartCursor c)
    {
        CellAddress cell = default;
        Save(ref c, ref cell);
        return UnkeptArgumentFunctions.ReadCell(cell, c);
    }

    // Reported: the function between gets _flag also by another name, which it passes on
    [GpuDeviceFunction]
    public static int LostBesideAReference(HiddenPartCursor c) => PassOnBeside(ref c, ref c._flag);

    // Not reported: the callee cannot name the type of _hidden either, but this function can, so that its frame keeps the
    // value for the call
    [GpuDeviceFunction]
    private static int PassOnHidden(ref HiddenPartCursor x) => UnkeptArgumentFunctions.Read(x, ref x._hidden.Value);

    [GpuDeviceFunction]
    public static int KeptInACallee(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.Read(c, ref c._hidden.Value);

    [GpuDeviceFunction]
    public static int KeptBehindAReference(HiddenPartCursor c) => PassOnHidden(ref c);

    [GpuDeviceFunction]
    private static void SaveHidden(ref HiddenPartCursor x, ref CellAddress cell)
    {
        fixed (int* p = &x._hidden.Value)
        {
            cell.Target = p;
        }
    }

    [GpuDeviceFunction]
    public static int KeptDespiteAnEarlierPointer(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadAddress(&c._hidden.Value, c);

    [GpuDeviceFunction]
    public static int KeptDespiteAnEarlierNumber(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadNumber((long)&c._hidden.Value, c);

    [GpuDeviceFunction]
    public static int KeptDespiteASavedAddress(HiddenPartCursor c)
    {
        CellAddress cell = default;
        SaveHidden(ref c, ref cell);
        return UnkeptArgumentFunctions.ReadCell(cell, c);
    }

    [GpuDeviceFunction]
    public static int KeptBesideAReference(HiddenPartCursor c) => PassOnBeside(ref c, ref c._hidden.Value);

    // Reported: the later argument holds a reference, which no frame can keep
    [GpuDeviceFunction]
    public static int LostToALaterConstructor(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadThrough(c, new CellReference(ref c._hidden.Value));

    // Reported: C# reads the value before the later argument writes it, and a resume reads it after
    [GpuDeviceFunction]
    public static int LostToALaterWrite(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadValue(c, c._flag = 9) + c.Position;

    [GpuDeviceFunction]
    public static int LostToALaterWriteOfAnAlias(HiddenPartCursor c)
    {
        ref int value = ref c._flag;
        return UnkeptArgumentFunctions.ReadValue(c, value = 9) + c.Position;
    }

    // Not reported: the caller keeps the value that it read before the later argument
    [GpuDeviceFunction]
    public static int KeptBeforeALaterWrite(HiddenPartCursor c) =>
        UnkeptArgumentFunctions.ReadValue(c, c._hidden.Value = 9) + c.Position;

    [GpuDeviceFunction]
    public static int KeptBeforeALaterWriteOfAnAlias(HiddenPartCursor c)
    {
        ref int value = ref c._hidden.Value;
        return UnkeptArgumentFunctions.ReadValue(c, value = 9) + c.Position;
    }

    // Not reported: only the address of the part that the callee keeps is out of sight
    [GpuDeviceFunction]
    public static int AddressOfAKeptPart(HiddenPartCursor c)
    {
        CellAddress cell = default;
        SavePosition(ref c, ref cell);
        return UnkeptArgumentFunctions.ReadCell(cell, c);
    }

    [GpuDeviceFunction]
    public static int PositionBesideAReference(HiddenPartCursor c) => PassOnBeside(ref c, ref c.Position);

    // Not reported: a function that changes _hidden ends before the call, and nothing keeps a reference to it
    [GpuDeviceFunction]
    public static int ChangedBeforeTheCall(HiddenPartCursor c)
    {
        Change(ref c);
        int sum = AddTo(ref c._hidden.Value);
        return UnkeptArgumentFunctions.ReadValue(c, sum);
    }

    // Not reported: the later argument only reads
    [GpuDeviceFunction]
    public static int ReadByALaterArgument(HiddenPartCursor c)
    {
        ref readonly int value = ref c._hidden.Value;
        return UnkeptArgumentFunctions.ReadValue(c, value + c._hidden.Value);
    }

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
        return UnkeptArgumentFunctions.ReadAtOnce(c, ref c._hidden.Value) + c.Position;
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
public static unsafe partial class UnkeptArgumentFunctions
{
    [GpuDeviceFunction]
    public static int ReadAddress(int* p, HiddenPartCursor x)
    {
        *p = 9;
        Gpu.SyncThreads();
        return x.Position;
    }

    [GpuDeviceFunction]
    public static int ReadNumber(long p, HiddenPartCursor x)
    {
        *(int*)p = 9;
        Gpu.SyncThreads();
        return x.Position;
    }

    [GpuDeviceFunction]
    public static int ReadCell(CellAddress cell, HiddenPartCursor x)
    {
        *cell.Target = 9;
        Gpu.SyncThreads();
        return x.Position;
    }

    [GpuDeviceFunction]
    public static int ReadValue(HiddenPartCursor x, int value)
    {
        Gpu.SyncThreads();
        return x.Position + value;
    }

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
    public static int ReadAtOnce(HiddenPartCursor x, ref int p) => x.Position + p++;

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

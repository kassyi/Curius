#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A fixed-size buffer that only the members of the struct name, beside a span and values.</summary>
public unsafe ref partial struct HiddenBufferCursor
{
    private fixed int _buffer[2];
    public Span<int> Data;
    public KeptInts Cells;
    public int N;

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator HiddenBufferCursor(int[] data)
    {
        HiddenBufferCursor cursor = default;
        cursor.Data = data;
        cursor.Cells[0] = 1;
        cursor.Cells[1] = 2;
        cursor.N = 4;
        cursor._buffer[0] = 5;
        cursor._buffer[1] = 6;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden() => _buffer[0] * 10 + _buffer[1];
}

/// <summary>A field of a type that only the struct names, beside a span and values.</summary>
public ref partial struct HiddenTypeCursor
{
    public Span<int> Data;
    public KeptInts Cells;
    private HiddenValue _hidden;
    public int N;

    private struct HiddenValue
    {
        public int V;
    }

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator HiddenTypeCursor(int[] data)
    {
        HiddenTypeCursor cursor = default;
        cursor.Data = data;
        cursor.Cells[0] = 1;
        cursor.Cells[1] = 2;
        cursor.N = 4;
        cursor._hidden.V = 7;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden() => _hidden.V;

    [GpuDeviceFunction]
    private static void Change(ref HiddenTypeCursor c) => c._hidden.V++;

    [GpuDeviceFunction]
    private static int Twice(ref int v) => v * 2;

    // The changes of the hidden part end before the call: 8 * 100 + 8 + 16
    [GpuDeviceFunction]
    public static int ChangedBeforeTheCall(HiddenTypeCursor c)
    {
        Change(ref c);
        ref readonly int v = ref c._hidden.V;
        int twice = Twice(ref c._hidden.V);
        return PassedAgainParameterKernels.ReadHidden(c, v + twice);
    }
}

/// <summary>A ref struct of a type that only the struct names, which holds a span and a value.</summary>
public ref partial struct HiddenSpanCursor
{
    public KeptInts Cells;
    private HiddenPart _hidden;
    public int N;

    private ref struct HiddenPart
    {
        public Span<int> S;
        public int V;
    }

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator HiddenSpanCursor(int[] data)
    {
        HiddenSpanCursor cursor = default;
        cursor._hidden.S = data;
        cursor._hidden.V = 3;
        cursor.Cells[0] = 1;
        cursor.Cells[1] = 2;
        cursor.N = 4;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden(int t) => _hidden.S[t] + _hidden.V;
}

/// <summary>A volatile field, which the frame of the managed path cannot hold, beside a span and values.</summary>
public ref struct VolatileCursor
{
    public Span<int> Data;
    public volatile int W;
    public KeptInts Cells;
    public int N;

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator VolatileCursor(int[] data)
    {
        VolatileCursor cursor = default;
        cursor.Data = data;
        cursor.W = 8;
        cursor.Cells[0] = 1;
        cursor.Cells[1] = 2;
        cursor.N = 4;
        return cursor;
    }
}

/// <summary>
/// By-value parameters with a part that the frame of the CPU paths does not keep: a part that the function cannot name
/// or that the frame cannot hold (a volatile field). Every resume passes that part again from the argument, which nothing changes, and the
/// frame keeps the values beside it. The data of thread t is t * 10.
/// </summary>
public static unsafe partial class PassedAgainParameterKernels
{
    public const int FormCount = 8;

    [GpuKernel]
    public static void PassedAgainKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t * FormCount] = HiddenBufferChanged(data, t);
        o[t * FormCount + 1] = HiddenTypeChanged(data, t);
        o[t * FormCount + 2] = HiddenSpanChanged(data, t);
        o[t * FormCount + 3] = VolatileBesideChanged(data, t);
        o[t * FormCount + 4] = SiblingChangesAKeptPart(data);
        o[t * FormCount + 5] = TwoBarriers(data);
        o[t * FormCount + 6] = HiddenTypeCursor.ChangedBeforeTheCall(data);
        o[t * FormCount + 7] = KeptPartBesideAReference(data);
    }

    // 3 * 100 + 9 * 10 + 56
    [GpuDeviceFunction]
    private static int HiddenBufferChanged(HiddenBufferCursor c, int t)
    {
        c.Cells[0] = 3;
        c.N = 9;
        Gpu.SyncThreads();
        return c.Cells[0] * 100 + c.N * 10 + c.Hidden() + c.Data[t] * 0;
    }

    // 3 * 100 + 9 * 10 + 7
    [GpuDeviceFunction]
    private static int HiddenTypeChanged(HiddenTypeCursor c, int t)
    {
        c.Cells[0] = 3;
        c.N = 9;
        Gpu.SyncThreads();
        return c.Cells[0] * 100 + c.N * 10 + c.Hidden() + c.Data[t] * 0;
    }

    // 3 * 100 + 9 * 10 + t * 10 + 3
    [GpuDeviceFunction]
    private static int HiddenSpanChanged(HiddenSpanCursor c, int t)
    {
        c.Cells[0] = 3;
        c.N = 9;
        Gpu.SyncThreads();
        return c.Cells[0] * 100 + c.N * 10 + c.Hidden(t);
    }

    // 3 * 100 + 9 * 10 + 8 + t * 10
    [GpuDeviceFunction]
    private static int VolatileBesideChanged(VolatileCursor c, int t)
    {
        c.Cells[0] = 3;
        c.N = 9;
        Gpu.SyncThreads();
        return c.Cells[0] * 100 + c.N * 10 + c.W + c.Data[t];
    }

    // n is the N of the caller's variable, which the callee's copy of c does not share: 4 * 100 + 40
    [GpuDeviceFunction]
    private static int ReadLate(HiddenBufferCursor c, ref int n)
    {
        n = 40;
        Gpu.SyncThreads();
        return c.N * 100 + n;
    }

    [GpuDeviceFunction]
    private static int SiblingChangesAKeptPart(HiddenBufferCursor c) => ReadLate(c, ref c.N);

    [GpuDeviceFunction]
    public static int ReadHidden(HiddenTypeCursor c, int value)
    {
        Gpu.SyncThreads();
        return c.Hidden() * 100 + value;
    }

    // n is a second name of the N of c, which the copy of the callee does not share: 4 * 100 + 40
    [GpuDeviceFunction]
    private static int PassOnBeside(ref HiddenBufferCursor c, ref int n) => ReadLate(c, ref n);

    [GpuDeviceFunction]
    private static int KeptPartBesideAReference(HiddenBufferCursor c) => PassOnBeside(ref c, ref c.N);

    // 56 + 9 + 3
    [GpuDeviceFunction]
    private static int TwoBarriers(HiddenBufferCursor c)
    {
        c.N = 8;
        Gpu.SyncThreads();
        c.N++;
        c.Cells[0] = 3;
        Gpu.SyncThreads();
        return c.Hidden() + c.N + c.Cells[0];
    }
}

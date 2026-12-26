#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A fixed-size buffer that only the members of the struct name, beside a span.</summary>
public unsafe ref partial struct PrivateBufferCursor
{
    private fixed int _buffer[2];
    public Span<int> Data;

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator PrivateBufferCursor(int[] data)
    {
        PrivateBufferCursor cursor = default;
        cursor.Data = data;
        cursor._buffer[0] = 5;
        cursor._buffer[1] = 6;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden() => _buffer[0] * 10 + _buffer[1];

    // 56 before the write of the callee, whose 2 stays in the variable: 562
    [GpuDeviceFunction]
    public static int BesideAPointer(PrivateBufferCursor c)
    {
        int read = KeptArgumentKernels.WriteAndRead(c._buffer, c);
        return read * 10 + c._buffer[0];
    }

    // The callee reads its own copy and, through the pointer, the variable: 562
    [GpuDeviceFunction]
    public static int BothNamesInTheCallee(PrivateBufferCursor c) => KeptArgumentKernels.ReadBothNames(c._buffer, c);

    // Each turn passes the value of that turn, whatever number of barriers the one before ran: 56, 66, 76
    [GpuDeviceFunction]
    public static int EveryTurnOfALoop(PrivateBufferCursor c)
    {
        int read = 0;
        for (int i = 0; i < 3; i++)
        {
            read = read * 100 + KeptArgumentKernels.Advance(c._buffer, c, 3 - i);
        }

        return read;
    }

    // 56, 66
    [GpuDeviceFunction]
    public static int TwoCallsInAStatement(PrivateBufferCursor c) =>
        KeptArgumentKernels.Advance(c._buffer, c, 1) * 100 + KeptArgumentKernels.Advance(c._buffer, c, 2);

    [GpuDeviceFunction]
    private static int Middle(int* p, PrivateBufferCursor x)
    {
        *p = 3;
        int read = KeptArgumentKernels.WriteAndRead(x._buffer, x);
        return read * 10 + x._buffer[0];
    }

    // The function between has a copy of its own, which its callee changes, and the variable gets its 3: 562, 3
    [GpuDeviceFunction]
    public static int TwoLevels(PrivateBufferCursor c)
    {
        int read = Middle(c._buffer, c);
        return read * 10 + c._buffer[0];
    }

    // The turn without the call keeps nothing for the next one: 56, then 16
    [GpuDeviceFunction]
    public static int AfterATurnWithoutTheCall(PrivateBufferCursor c)
    {
        int read = 0;
        for (int i = 0; i < 3; i++)
        {
            if (i % 2 == 0)
            {
                read = read * 100 + KeptArgumentKernels.Advance(c._buffer, c, 1);
            }
            else
            {
                Gpu.SyncThreads();
            }

            c._buffer[0] = 1;
        }

        return read;
    }

    // A call that returned without a barrier, or before the last one, is over: 56, then 16 twice
    [GpuDeviceFunction]
    public static int AfterAnEarlyReturn(PrivateBufferCursor c)
    {
        int read = 0;
        for (int i = 0; i < 3; i++)
        {
            read = read * 100 + KeptArgumentKernels.ReturnEarly(c._buffer, c, i);
            c._buffer[0] = 1;
            Gpu.SyncThreads();
        }

        return read;
    }
}

/// <summary>
/// The later arguments of a call write the variable that an earlier one passes by value: C# reads the value before them.
/// </summary>
public unsafe ref partial struct EarlierValueCursor
{
    public Span<int> Data;
    public int Position;
    private HiddenBuffer _hidden;

    private struct HiddenBuffer
    {
        public fixed int F[2];
    }

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator EarlierValueCursor(int[] data)
    {
        EarlierValueCursor cursor = default;
        cursor.Data = data;
        cursor.Position = 4;
        cursor._hidden.F[0] = 7;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Both() => _hidden.F[0] * 10 + Position;

    [GpuDeviceFunction]
    public static int WrittenElement(EarlierValueCursor c) =>
        KeptArgumentKernels.ReadTwice(c, c._hidden.F[0] = 9);

    [GpuDeviceFunction]
    public static int WrittenByACall(EarlierValueCursor c) =>
        KeptArgumentKernels.ReadTwice(c, KeptArgumentKernels.Store(c._hidden.F));

    [GpuDeviceFunction]
    public static int WrittenThroughAPointer(EarlierValueCursor c)
    {
        int* p = c._hidden.F;
        return KeptArgumentKernels.ReadTwice(c, *p = 9);
    }

    // 7474, and the variable has both writes afterwards: 95
    [GpuDeviceFunction]
    public static int ReadAfterwards(EarlierValueCursor c)
    {
        int read = KeptArgumentKernels.ReadTwice(c, (c.Position = 5) + (c._hidden.F[0] = 9));
        return read * 100 + c.Both();
    }

    // The value before the writes, and the one after them: 74, 95
    [GpuDeviceFunction]
    public static int PassedOnBothSides(EarlierValueCursor c) =>
        KeptArgumentKernels.ReadPair(c, (c.Position = 5) + (c._hidden.F[0] = 9), c);

    // 7474 + 8484 + 9494
    [GpuDeviceFunction]
    public static int EveryTurnOfALoop(EarlierValueCursor c)
    {
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += KeptArgumentKernels.ReadTwice(c, c._hidden.F[0]++);
        }

        return sum;
    }
}

/// <summary>A field of a type that only the struct names, beside a span.</summary>
public ref partial struct PrivateTypeCursor
{
    public Span<int> Data;
    private HiddenValue _hidden;

    private struct HiddenValue
    {
        public int V;
    }

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator PrivateTypeCursor(int[] data)
    {
        PrivateTypeCursor cursor = default;
        cursor.Data = data;
        cursor._hidden.V = 7;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden() => _hidden.V;

    // 7, and the 9 of the callee in the variable
    [GpuDeviceFunction]
    public static int BesideAReference(PrivateTypeCursor c)
    {
        int read = KeptArgumentKernels.WriteAndRead(ref c._hidden.V, c);
        return read * 10 + c._hidden.V;
    }

    [GpuDeviceFunction]
    private static int PassOn(ref PrivateTypeCursor c) => KeptArgumentKernels.WriteAndRead(ref c._hidden.V, c);

    // 7, 9
    [GpuDeviceFunction]
    public static int BehindAReference(PrivateTypeCursor c)
    {
        int read = PassOn(ref c);
        return read * 10 + c._hidden.V;
    }

    // 7, 7
    [GpuDeviceFunction]
    public static int TwoArguments(PrivateTypeCursor c) => KeptArgumentKernels.ReadTwo(ref c._hidden.V, c, c);

    // Every argument runs once, in the written order: 1, 2 and 7, and n is 2
    [GpuDeviceFunction]
    public static int ArgumentOrder(PrivateTypeCursor c)
    {
        int n = 0;
        int read = KeptArgumentKernels.ReadCounted(ref c._hidden.V, KeptArgumentKernels.Count(ref n), c,
            KeptArgumentKernels.Count(ref n));
        return read * 10 + n;
    }

    // 7 + t, 9
    [GpuDeviceFunction]
    public static int ValueOfEachThread(PrivateTypeCursor c, int t)
    {
        c._hidden.V += t;
        int read = KeptArgumentKernels.WriteAndRead(ref c._hidden.V, c);
        return read * 10 + c._hidden.V;
    }
}

/// <summary>A ref struct of a type that only the struct names, which holds a span and a value.</summary>
public ref partial struct PrivateSpanCursor
{
    private HiddenPart _hidden;

    private ref struct HiddenPart
    {
        public Span<int> S;
        public int V;
    }

    /// <summary>The data of all threads, which every resume passes again.</summary>
    public static implicit operator PrivateSpanCursor(int[] data)
    {
        PrivateSpanCursor cursor = default;
        cursor._hidden.S = data;
        cursor._hidden.V = 3;
        return cursor;
    }

    [GpuDeviceFunction]
    public readonly int Hidden(int t) => _hidden.S[t] + _hidden.V;

    // The value beside the span is kept, and the span is passed again: t * 10 + 3, 9
    [GpuDeviceFunction]
    public static int ValueBesideASpan(PrivateSpanCursor c, int t)
    {
        int read = KeptArgumentKernels.WriteAndReadSpan(ref c._hidden.V, c, t);
        return read * 10 + c._hidden.V;
    }
}

/// <summary>
/// By-value arguments with a part that the suspending callee cannot name and that something else changes during the call:
/// the caller, which can name it, keeps the value that it passed. The hidden values are 5 and 6 of
/// <see cref="PrivateBufferCursor"/>, 7 of <see cref="PrivateTypeCursor"/>, 3 of <see cref="PrivateSpanCursor"/> and 7
/// of <see cref="EarlierValueCursor"/>, whose position is 4.
/// </summary>
public static unsafe partial class KeptArgumentKernels
{
    public const int FormCount = 13;

    [GpuKernel]
    public static void KeptArgumentKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t * FormCount] = PrivateBufferCursor.BesideAPointer(data);
        o[t * FormCount + 1] = PrivateBufferCursor.BothNamesInTheCallee(data);
        o[t * FormCount + 2] = PrivateBufferCursor.EveryTurnOfALoop(data);
        o[t * FormCount + 3] = PrivateBufferCursor.TwoCallsInAStatement(data);
        o[t * FormCount + 4] = PrivateBufferCursor.TwoLevels(data);
        o[t * FormCount + 5] = PrivateBufferCursor.AfterATurnWithoutTheCall(data);
        o[t * FormCount + 6] = PrivateBufferCursor.AfterAnEarlyReturn(data);
        o[t * FormCount + 7] = PrivateTypeCursor.BesideAReference(data);
        o[t * FormCount + 8] = PrivateTypeCursor.BehindAReference(data);
        o[t * FormCount + 9] = PrivateTypeCursor.TwoArguments(data);
        o[t * FormCount + 10] = PrivateTypeCursor.ArgumentOrder(data);
        o[t * FormCount + 11] = PrivateTypeCursor.ValueOfEachThread(data, t);
        o[t * FormCount + 12] = PrivateSpanCursor.ValueBesideASpan(data, t);
    }

    public const int LaterFormCount = 6;

    [GpuKernel]
    public static void LaterArgumentKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t * LaterFormCount] = EarlierValueCursor.WrittenElement(data);
        o[t * LaterFormCount + 1] = EarlierValueCursor.WrittenByACall(data);
        o[t * LaterFormCount + 2] = EarlierValueCursor.WrittenThroughAPointer(data);
        o[t * LaterFormCount + 3] = EarlierValueCursor.ReadAfterwards(data);
        o[t * LaterFormCount + 4] = EarlierValueCursor.PassedOnBothSides(data);
        o[t * LaterFormCount + 5] = EarlierValueCursor.EveryTurnOfALoop(data);
    }

    [GpuDeviceFunction]
    public static int Store(int* p)
    {
        *p = 9;
        return 1;
    }

    // The data is 0 in every thread; a resume has to pass the span again to reach it
    [GpuDeviceFunction]
    public static int ReadTwice(EarlierValueCursor x, int later)
    {
        int before = x.Both();
        Gpu.SyncThreads();
        return before * 100 + x.Both() + x.Data[ThreadIndex.X];
    }

    [GpuDeviceFunction]
    public static int ReadPair(EarlierValueCursor x, int later, EarlierValueCursor y)
    {
        Gpu.SyncThreads();
        return x.Both() * 100 + y.Both();
    }

    [GpuDeviceFunction]
    public static int WriteAndRead(int* p, PrivateBufferCursor x)
    {
        *p = 2;
        Gpu.SyncThreads();
        return x.Hidden();
    }

    [GpuDeviceFunction]
    public static int ReadBothNames(int* p, PrivateBufferCursor x)
    {
        *p = 2;
        Gpu.SyncThreads();
        return x.Hidden() * 10 + *p;
    }

    [GpuDeviceFunction]
    public static int Advance(int* p, PrivateBufferCursor x, int barriers)
    {
        *p += 1;
        for (int i = 0; i < barriers; i++)
        {
            Gpu.SyncThreads();
        }

        return x.Hidden();
    }

    [GpuDeviceFunction]
    public static int ReturnEarly(int* p, PrivateBufferCursor x, int barriers)
    {
        *p = 2;
        if (barriers == 0)
        {
            return x.Hidden();
        }

        Gpu.SyncThreads();
        if (barriers == 1)
        {
            return x.Hidden();
        }

        Gpu.SyncThreads();
        return x.Hidden();
    }

    [GpuDeviceFunction]
    public static int WriteAndRead(ref int p, PrivateTypeCursor x)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Hidden();
    }

    [GpuDeviceFunction]
    public static int ReadTwo(ref int p, PrivateTypeCursor x, PrivateTypeCursor y)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Hidden() * 10 + y.Hidden();
    }

    [GpuDeviceFunction]
    public static int Count(ref int n)
    {
        n++;
        return n;
    }

    [GpuDeviceFunction]
    public static int ReadCounted(ref int p, int first, PrivateTypeCursor x, int second)
    {
        p = 9;
        Gpu.SyncThreads();
        return first * 100 + second * 10 + x.Hidden();
    }

    [GpuDeviceFunction]
    public static int WriteAndReadSpan(ref int p, PrivateSpanCursor x, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Hidden(t);
    }
}

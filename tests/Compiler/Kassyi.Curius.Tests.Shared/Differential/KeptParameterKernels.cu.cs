#nullable enable
using System.Runtime.CompilerServices;
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial struct KeptCounter
{
    public int N;

    public int P
    {
        readonly get => N;
        set => N = value;
    }

    /// <summary>A getter that changes the counter.</summary>
    public int Next => ++N;

    [GpuDeviceFunction]
    public void Bump() => N++;
}

[InlineArray(2)]
public struct KeptInts
{
    private int _element;
}

[InlineArray(2)]
public struct KeptCounters
{
    private KeptCounter _element;
}

public struct KeptInner
{
    public int A;
    public KeptInts Cells;
}

[InlineArray(2)]
public struct KeptInners
{
    private KeptInner _element;
}

/// <summary>A ref struct of values alone: all of it is kept across a barrier.</summary>
public unsafe ref struct KeptCursor
{
    public int Position;
    public KeptInts Cells;
    public KeptCounters Items;
    public KeptInner In;
    public KeptInners Rows;
    public fixed int Buffer[2];
}

/// <summary>A ref struct with a span beside values, some of them private: the values are kept beside it.</summary>
public ref partial struct KeptReader
{
    public Span<int> Data;
    public int Position;
    private int _secret;
    public int Auto { get; set; }
    public KeptInts Cells;

    /// <summary>
    /// The data of all threads. The conversion is part of the argument, so every resume builds the same span again.
    /// </summary>
    public static implicit operator KeptReader(int[] data) =>
        new() { Data = data, Position = 1, _secret = 0, Auto = 0, Cells = default };

    [GpuDeviceFunction]
    public void Advance(int by)
    {
        Position += by;
        _secret += by;
        Cells[1] += by;
        Auto = Auto + by;
    }

    [GpuDeviceFunction]
    public readonly int Sum(int t) => Data[t] * 10000 + Position * 1000 + _secret * 100 + Cells[1] * 10 + Auto;
}

/// <summary>A ref struct that holds the span and the values one level deeper.</summary>
public ref struct KeptOuter
{
    public KeptReader In;
    public int Tag;

    /// <summary>
    /// The data of all threads. The conversion is part of the argument, so every resume builds the same span again.
    /// </summary>
    public static implicit operator KeptOuter(int[] data) =>
        new() { In = data, Tag = 0 };
}

/// <summary>A span, a fixed-size buffer and a pointer in one ref struct.</summary>
public unsafe ref struct KeptBufferReader
{
    public Span<int> Data;
    public fixed int Buffer[3];
    public int* P;

    /// <summary>
    /// The data of all threads. The conversion is part of the argument, so every resume builds the same span again.
    /// </summary>
    public static implicit operator KeptBufferReader(int[] data)
    {
        var reader = new KeptBufferReader { Data = data, P = null };
        reader.Buffer[0] = 0;
        reader.Buffer[1] = 0;
        reader.Buffer[2] = 0;
        return reader;
    }
}

public ref struct KeptBox<T> where T : unmanaged
{
    public T Value;
    public Span<T> Data;
}

/// <summary>A readonly field, which only a new value of the whole struct changes.</summary>
public ref struct KeptReadOnlyCursor
{
    private readonly int _start;
    public int N;

    public KeptReadOnlyCursor(int start)
    {
        _start = start;
        N = 0;
    }

    public readonly int Sum => _start * 10 + N;
}

/// <summary>
/// Changes of an element or a member of a by-value ref struct parameter before a barrier: the parameter is a variable
/// of the function, so the change is still there after it.
/// </summary>
public static partial class KeptParameterElementKernels
{
    /// <summary>The number of forms, each of which returns 1 when its change is kept.</summary>
    public const int FormCount = 21;

    [GpuKernel]
    public static void ElementChangeKernel(int[] o)
    {
        int i = ThreadIndex.X * FormCount;
        o[i] = AssignChange(default, 0);
        o[i + 1] = IncrementChange(default, 0);
        o[i + 2] = CompoundChange(default, 0);
        o[i + 3] = RefArgChange(default, 0);
        o[i + 4] = OutArgChange(default, 0);
        o[i + 5] = MethodChange(default, 0);
        o[i + 6] = ItemFieldChange(default, 0);
        o[i + 7] = ItemFieldRefChange(default, 0);
        o[i + 8] = ItemSetterChange(default, 0);
        o[i + 9] = ItemWholeChange(default, 0);
        o[i + 10] = NestedChange(default, 0);
        o[i + 11] = NestedArrayChange(default, 0);
        o[i + 12] = WholeCellsChange(default, 0);
        o[i + 13] = ForwardChange(default, 0);
        o[i + 14] = DeconstructChange(default, 0);
        o[i + 15] = RefTernaryChange(default, 0);
        o[i + 16] = CondValueChange(default, 0);
        o[i + 17] = CondIndexChange(default, 0);
        o[i + 18] = CondRefArgChange(default, 0);
        o[i + 19] = GetterChange(default, 0);
        o[i + 20] = FieldChange(default, 0);
    }

    [GpuDeviceFunction]
    private static int AssignChange(KeptCursor c, int zero)
    {
        c.Cells[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int IncrementChange(KeptCursor c, int zero)
    {
        c.Cells[0]++;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int CompoundChange(KeptCursor c, int zero)
    {
        c.Cells[0] += 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefArgChange(KeptCursor c, int zero)
    {
        Inc(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int OutArgChange(KeptCursor c, int zero)
    {
        Set(out c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int MethodChange(KeptCursor c, int zero)
    {
        c.Items[0].Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int ItemFieldChange(KeptCursor c, int zero)
    {
        c.Items[0].N = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int ItemFieldRefChange(KeptCursor c, int zero)
    {
        Inc(ref c.Items[0].N);
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int ItemSetterChange(KeptCursor c, int zero)
    {
        c.Items[0].P = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int ItemWholeChange(KeptCursor c, int zero)
    {
        c.Items[0] = new KeptCounter { N = 1 };
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int NestedChange(KeptCursor c, int zero)
    {
        Inc(ref c.In.Cells[0]);
        Gpu.SyncThreads();
        return c.In.Cells[0];
    }

    [GpuDeviceFunction]
    private static int NestedArrayChange(KeptCursor c, int zero)
    {
        c.Rows[0].Cells[0]++;
        Gpu.SyncThreads();
        return c.Rows[0].Cells[0];
    }

    [GpuDeviceFunction]
    private static int WholeCellsChange(KeptCursor c, int zero)
    {
        KeptInts k = default;
        k[0] = 1;
        c.Cells = k;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int ForwardChange(KeptCursor c, int zero)
    {
        IncVia(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int DeconstructChange(KeptCursor c, int zero)
    {
        int x;
        (c.Cells[0], x) = (1, 2);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefTernaryChange(KeptCursor c, int zero)
    {
        (zero == 0 ? ref c.Cells[0] : ref c.Cells[1]) = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int CondValueChange(KeptCursor c, int zero)
    {
        c.Cells[0] = zero == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int CondIndexChange(KeptCursor c, int zero)
    {
        c.Cells[zero == 0 ? 0 : 1] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int CondRefArgChange(KeptCursor c, int zero)
    {
        Inc2(ref c.Cells[0], zero == 0 ? 1 : 2);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int GetterChange(KeptCursor c, int zero)
    {
        _ = c.Items[0].Next;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int FieldChange(KeptCursor c, int zero)
    {
        Inc(ref c.Position);
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    private static void Inc(ref int v) => v++;

    [GpuDeviceFunction]
    private static void Inc2(ref int v, int by) => v += by;

    [GpuDeviceFunction]
    private static void Set(out int v) => v = 1;

    [GpuDeviceFunction]
    private static void IncVia(ref int v)
    {
        ref int w = ref v;
        Inc(ref w);
    }
}

/// <summary>
/// Changes of a by-value ref struct parameter through a reference to a part of it, before a barrier or around a
/// call that suspends.
/// </summary>
public static partial class KeptParameterAliasKernels
{
    /// <summary>The number of forms, each of which returns 1 when its change is kept.</summary>
    public const int FormCount = 10;

    [GpuKernel]
    public static void AliasChangeKernel(int[] o)
    {
        int i = ThreadIndex.X * FormCount;
        o[i] = RefLocalChange(default, 0);
        o[i + 1] = RefLocalArgChange(default, 0);
        o[i + 2] = RefLocalChainChange(default, 0);
        o[i + 3] = RefLocalItemChange(default, 0);
        o[i + 4] = RefLocalCondChange(default, 0);
        o[i + 5] = RefLocalFieldChange(default, 0);
        o[i + 6] = ForeachRefChange(default, 0);
        o[i + 7] = BackEdgeChange(default, 0);
        o[i + 8] = AfterSuspendChange(default, 0);
        o[i + 9] = AfterSuspendTakenChange(default, 0);
    }

    [GpuDeviceFunction]
    private static int RefLocalChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Cells[0];
        z = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefLocalArgChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Cells[0];
        Inc(ref z);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefLocalChainChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Cells[0];
        ref int y = ref z;
        y = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefLocalItemChange(KeptCursor c, int zero)
    {
        ref KeptCounter z = ref c.Items[0];
        z.Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int RefLocalCondChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Cells[0];
        z = zero == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int RefLocalFieldChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Position;
        z = 1;
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    private static int ForeachRefChange(KeptCursor c, int zero)
    {
        foreach (ref int e in c.Cells)
        {
            e = 1;
        }
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int BackEdgeChange(KeptCursor c, int zero)
    {
        int r = 0;
        for (int i = 0; i < 2; i++)
        {
            r = c.Cells[0];
            Gpu.SyncThreads();
            c.Cells[0]++;
        }
        Gpu.SyncThreads();
        return r;
    }

    [GpuDeviceFunction]
    private static int AfterSuspendChange(KeptCursor c, int zero)
    {
        c.Cells[0] = zero == 0 ? 1 : Broadcast(1);
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int AfterSuspendTakenChange(KeptCursor c, int zero)
    {
        c.Cells[0] = zero == 1 ? 5 : Broadcast(1);
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static void Inc(ref int v) => v++;

    [GpuDeviceFunction]
    private static int Broadcast(int value) => Warp.ShuffleSync(0xFFFFFFFFu, value, 0);
}

/// <summary>
/// Changes of a fixed-size buffer of a by-value ref struct parameter, and changes through a pointer to a part of it.
/// </summary>
public static unsafe partial class KeptParameterPointerKernels
{
    /// <summary>The number of forms, each of which returns 1 when its change is kept.</summary>
    public const int FormCount = 13;

    [GpuKernel]
    public static void BufferChangeKernel(int[] o)
    {
        int i = ThreadIndex.X * FormCount;
        o[i] = PointerChange(default, 0);
        o[i + 1] = PointerCopyChange(default, 0);
        o[i + 2] = PointerArgChange(default, 0);
        o[i + 3] = BufAssignChange(default, 0);
        o[i + 4] = BufIncrementChange(default, 0);
        o[i + 5] = BufRefArgChange(default, 0);
        o[i + 6] = BufDerefChange(default, 0);
        o[i + 7] = BufPlusChange(default, 0);
        o[i + 8] = BufRefLocalChange(default, 0);
        o[i + 9] = CondBufChange(default, 0);
        o[i + 10] = PtrElemChange(default, 0);
        o[i + 11] = PtrArrowChange(default, 0);
        o[i + 12] = PtrArrowCallChange(default, 0);
    }

    [GpuDeviceFunction]
    private static int PointerChange(KeptCursor c, int zero)
    {
        int* q = c.Buffer;
        q[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int PointerCopyChange(KeptCursor c, int zero)
    {
        int* q = c.Buffer;
        int* r = q;
        *r = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int PointerArgChange(KeptCursor c, int zero)
    {
        ByPtr(c.Buffer);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufAssignChange(KeptCursor c, int zero)
    {
        c.Buffer[0] = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufIncrementChange(KeptCursor c, int zero)
    {
        c.Buffer[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufRefArgChange(KeptCursor c, int zero)
    {
        Inc(ref c.Buffer[0]);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufDerefChange(KeptCursor c, int zero)
    {
        *c.Buffer = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufPlusChange(KeptCursor c, int zero)
    {
        *(c.Buffer + 0) = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int BufRefLocalChange(KeptCursor c, int zero)
    {
        ref int z = ref c.Buffer[0];
        z = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int CondBufChange(KeptCursor c, int zero)
    {
        c.Buffer[0] = zero == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int PtrElemChange(KeptCursor c, int zero)
    {
        int* q = &c.Cells[0];
        *q = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int PtrArrowChange(KeptCursor c, int zero)
    {
        KeptCounter* q = &c.Items[0];
        q->N = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static int PtrArrowCallChange(KeptCursor c, int zero)
    {
        KeptCounter* q = &c.Items[0];
        q->Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    private static void Inc(ref int v) => v++;

    [GpuDeviceFunction]
    private static void ByPtr(int* p) => p[0] = 1;
}

/// <summary>
/// By-value ref struct parameters whose changes meet several barriers: values beside a span, a buffer and a pointer,
/// a generic struct, a callee that suspends, two parameters. Every thread changes its own values.
/// </summary>
public static unsafe partial class KeptParameterMixedKernels
{
    /// <summary>Changes the values and the span's element before each of two barriers.</summary>
    [GpuKernel]
    public static void SpanBesideValuesKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = SpanBesideValues(data, t);
    }

    [GpuKernel]
    public static void NestedRefStructKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = NestedRefStruct(data, t);
    }

    [GpuKernel]
    public static void BufferBesideSpanKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = BufferBesideSpan(data, t);
    }

    /// <summary>The forms without a span: a generic struct, a readonly field, a new value of the whole.</summary>
    [GpuKernel]
    public static void WholeValueKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t * 3] = (int)Boxed(default, t + 70L);
        o[t * 3 + 1] = Constructed(default, t + 1);
        o[t * 3 + 2] = Reset(default, t);
    }

    /// <summary>The forms whose callee suspends, or that run the same function again after a change.</summary>
    [GpuKernel]
    public static void SuspendingCalleeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t * 5] = CalleeSuspends(default);
        o[t * 5 + 1] = PassOn(default, t);
        o[t * 5 + 2] = CalledInLoop(default);
        o[t * 5 + 3] = TwoParameters(default, default);
        o[t * 5 + 4] = SuspendsInAnArgument(default, t);
    }

    /// <summary>A change around an operation that suspends only the threads of one branch.</summary>
    [GpuKernel]
    public static void ActiveMaskKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ActiveMaskInABranch(default, t);
    }

    [GpuDeviceFunction]
    private static int SpanBesideValues(KeptReader r, int t)
    {
        r.Advance(t + 1);
        r.Data[t]++;
        Gpu.SyncThreads();
        AdvanceByReference(ref r, t + 1);
        r.Data[t]++;
        Gpu.SyncThreads();
        return r.Sum(t);
    }

    [GpuDeviceFunction]
    private static void AdvanceByReference(ref KeptReader r, int by) => r.Advance(by);

    [GpuDeviceFunction]
    private static int NestedRefStruct(KeptOuter r, int t)
    {
        r.In.Advance(t + 1);
        r.Tag = 5;
        Gpu.SyncThreads();
        r.In.Data[t] += r.Tag;
        Gpu.SyncThreads();
        return r.In.Sum(t) + r.Tag;
    }

    [GpuDeviceFunction]
    private static int BufferBesideSpan(KeptBufferReader r, int t)
    {
        r.Buffer[2] = t + 1;
        int x = 3;
        r.Data[t] = 7;
        Gpu.SyncThreads();
        r.Buffer[1] = r.Buffer[2] + x;
        Gpu.SyncThreads();
        return r.Buffer[0] * 100 + r.Buffer[1] * 10 + r.Buffer[2] + r.Data[t] * 1000;
    }

    [GpuDeviceFunction]
    private static long Boxed(KeptBox<long> b, long value)
    {
        b.Value = value;
        Gpu.SyncThreads();
        return b.Value;
    }

    [GpuDeviceFunction]
    private static int Constructed(KeptReadOnlyCursor c, int by)
    {
        c = new KeptReadOnlyCursor(by);
        c.N++;
        Gpu.SyncThreads();
        c.N++;
        Gpu.SyncThreads();
        return c.Sum;
    }

    [GpuDeviceFunction]
    private static int Reset(KeptCursor c, int by)
    {
        c = default;
        c.Position = by;
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    private static int CalleeSuspends(KeptCursor c)
    {
        IncrementAroundABarrier(ref c.Cells[0]);
        IncrementAroundABarrier(ref c.Position);
        return c.Cells[0] * 10 + c.Position;
    }

    [GpuDeviceFunction]
    private static void IncrementAroundABarrier(ref int v)
    {
        v++;
        Gpu.SyncThreads();
        v++;
    }

    [GpuDeviceFunction]
    private static int PassOn(KeptCursor c, int by)
    {
        c.Position = 4;
        int a = ChangeOwnCopy(c, by);
        Gpu.SyncThreads();
        return a * 10 + c.Position;
    }

    [GpuDeviceFunction]
    private static int ChangeOwnCopy(KeptCursor c, int by)
    {
        c.Position += by;
        Gpu.SyncThreads();
        c.Position++;
        return c.Position;
    }

    [GpuDeviceFunction]
    private static int CalledInLoop(KeptCursor c)
    {
        int r = 0;
        for (int i = 0; i < 3; i++)
        {
            r = r * 10 + ChangeOwnCopy(c, i);
            c.Position++;
        }

        return r;
    }

    [GpuDeviceFunction]
    private static int TwoParameters(KeptCursor a, KeptCursor b)
    {
        a.Position = 1;
        b.Cells[1] = 2;
        Gpu.SyncThreads();
        (a.Position, b.Cells[1]) = (b.Cells[1], a.Position);
        Gpu.SyncThreads();
        return a.Position * 10 + b.Cells[1];
    }

    [GpuDeviceFunction]
    private static int SuspendsInAnArgument(KeptCursor c, int t)
    {
        Add(ref c.Cells[0], t == 99 ? 7 : Warp.ShuffleSync(0xFFFFFFFFu, t + 1, 0));
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static void Add(ref int v, int by) => v += by;

    [GpuDeviceFunction]
    private static int ActiveMaskInABranch(KeptCursor c, int t)
    {
        if ((t & 1) == 0)
        {
            c.Position = (int)(Warp.ActiveMask() & 3);
        }
        else
        {
            c.Position = 9;
        }

        return c.Position + c.Cells[0];
    }
}

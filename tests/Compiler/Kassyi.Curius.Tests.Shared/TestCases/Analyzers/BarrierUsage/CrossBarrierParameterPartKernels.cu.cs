using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage.PartHelpers;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public partial struct PartCounter
{
    public int N;

    public int P { readonly get => N; set => N = value; }

    public int Next => ++N;

    // Not readonly, but changes nothing
    public int Twice => N * 2;

    [GpuDeviceFunction]
    public void Bump() => N++;

    [GpuDeviceFunction]
    public void Add(int by) => N += by;

    [GpuDeviceFunction]
    public readonly int Get() => N;

    // Not readonly, but changes nothing
    [GpuDeviceFunction]
    public int GetPlain() => N;
}

[InlineArray(2)]
public struct PartInts
{
    private int _element;
}

[InlineArray(2)]
public struct PartCounters
{
    private PartCounter _element;
}

[InlineArray(2)]
public struct PartChars
{
    private char _element;
}

public struct PartInner
{
    public int A;
    public PartInts Cells;
}

[InlineArray(2)]
public struct PartInners
{
    private PartInner _element;
}

/// <summary>
/// A ref struct whose value has inline arrays and a fixed-size buffer. The frame of the CPU paths keeps every part of
/// the value, and the ref field, which the frame of the managed path cannot hold, comes again from the argument with
/// every resume: a change of the value is kept, and only a change of the ref field would be lost.
/// </summary>
public unsafe ref struct PartCursor
{
    public int Position;
    public PartInts Cells;
    public PartCounters Items;
    public PartInner In;
    public PartInners Rows;
    public PartChars Chars;
    public fixed int Buffer[2];
    public ref int Anchor;
}

/// <summary>A ref struct that refers to other memory.</summary>
public ref struct SpanHolder
{
    public Span<int> Data;
}

public static partial class PartFunctions
{
    [GpuDeviceFunction]
    public static void IncExt(this ref int v) => v++;
}

[SkipSnapshotConsistency("Analyzer-only case")]
public static unsafe partial class PartHelpers
{
    [GpuDeviceFunction]
    public static void Inc(ref int v) => v++;

    [GpuDeviceFunction]
    public static void Inc2(ref int v, int by) => v += by;

    [GpuDeviceFunction]
    public static void Set(out int v) => v = 1;

    [GpuDeviceFunction]
    public static void Step(Span<int> s) => s[0] = 1;

    [GpuDeviceFunction]
    public static void ByPtr(int* p) => p[0] = 1;

    // Writes through a ref local, in another function
    [GpuDeviceFunction]
    public static void IncVia(ref int v)
    {
        ref int w = ref v;
        Inc(ref w);
    }

    [GpuDeviceFunction]
    public static int PeekPtr(int* p) => p[0];

    [GpuDeviceFunction]
    public static int SumRos(ReadOnlySpan<int> s) => s[0];

    [GpuDeviceFunction]
    public static int SumSpan(Span<int> s) => s[0];

    [GpuDeviceFunction]
    public static int Peek(in int v) => v;

    [GpuDeviceFunction]
    public static int PeekRef(ref int v) => v;

    [GpuDeviceFunction]
    public static int PeekVia(ref int v) => PeekRef(ref v);

    [GpuDeviceFunction]
    public static void Into(Span<int> from, Span<int> to) => to[0] = from[0];

    [GpuDeviceFunction]
    public static int PeekDeep(ref int v, int n) => n == 0 ? v : PeekDeep(ref v, n - 1);

    // Suspends after its write, so its caller is resumed with the parameter that it had before
    [GpuDeviceFunction]
    public static void IncAndSync(ref int v)
    {
        v++;
        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    public static int Broadcast(int value) => Warp.ShuffleSync(0xFFFFFFFFu, value, 0);
}

/// <summary>
/// Each function changes an element of an inline array or of a fixed-size buffer inside its parameter before a barrier
/// and reads it after. The frame keeps those parts, so none is reported; a frame that kept none of them would lose each
/// change.
/// </summary>
[SkipSnapshotConsistency("Analyzer-only case")]
public static unsafe partial class ChangedParameterPartKernels
{
    [GpuDeviceFunction]
    public static int SuspendingCallee(PartCursor c, int o)
    {
        IncAndSync(ref c.Cells[0]);
        return c.Cells[0];
    }

    // A method of a library that fills a span, and has an out parameter beside it
    [GpuDeviceFunction]
    public static int LibraryFill(PartCursor c, int o)
    {
        o.TryFormat(c.Chars, out int written);
        Gpu.SyncThreads();
        return c.Chars[0] + written;
    }

    [GpuDeviceFunction]
    public static int Assign(PartCursor c, int o)
    {
        c.Cells[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Increment(PartCursor c, int o)
    {
        c.Cells[0]++;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Compound(PartCursor c, int o)
    {
        c.Cells[0] += 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int RefArg(PartCursor c, int o)
    {
        Inc(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int OutArg(PartCursor c, int o)
    {
        Set(out c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Method(PartCursor c, int o)
    {
        c.Items[0].Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int ItemField(PartCursor c, int o)
    {
        c.Items[0].N = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int ItemSetter(PartCursor c, int o)
    {
        c.Items[0].P = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int Pointer(PartCursor c, int o)
    {
        int* q = c.Buffer;
        q[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int PointerCopy(PartCursor c, int o)
    {
        int* q = c.Buffer;
        int* r = q;
        *r = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int PointerArg(PartCursor c, int o)
    {
        ByPtr(c.Buffer);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int BufAssign(PartCursor c, int o)
    {
        c.Buffer[0] = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int BufRefArg(PartCursor c, int o)
    {
        Inc(ref c.Buffer[0]);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int BufDeref(PartCursor c, int o)
    {
        *c.Buffer = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int BufPlus(PartCursor c, int o)
    {
        *(c.Buffer + 0) = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int BufRefLocal(PartCursor c, int o)
    {
        ref int z = ref c.Buffer[0];
        z = 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int SpanArg(PartCursor c, int o)
    {
        Step(c.Cells);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int SpanLocal(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        s[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int SpanCopy(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        Span<int> t = s;
        t[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int SpanSlice(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        Span<int> t = s.Slice(0, 1);
        t[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int SpanLocalArg(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        Step(s);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int SpanFill(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        s.Fill(1);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Cast(PartCursor c, int o)
    {
        ((Span<int>)c.Cells)[0] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int RefLocal(PartCursor c, int o)
    {
        ref int z = ref c.Cells[0];
        z = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int RefLocalArg(PartCursor c, int o)
    {
        ref int z = ref c.Cells[0];
        Inc(ref z);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int RefLocalChain(PartCursor c, int o)
    {
        ref int z = ref c.Cells[0];
        ref int y = ref z;
        y = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int RefLocalItem(PartCursor c, int o)
    {
        ref PartCounter z = ref c.Items[0];
        z.Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int RefLocalField(PartCursor c, int o)
    {
        ref int z = ref c.Position;
        z = 1;
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    public static int ForeachRef(PartCursor c, int o)
    {
        foreach (ref int e in c.Cells)
        {
            e = 1;
        }

        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ForeachRefSpan(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        foreach (ref int e in s)
        {
            e = 1;
        }

        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int CondValue(PartCursor c, int o)
    {
        c.Cells[0] = o == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int CondIndex(PartCursor c, int o)
    {
        c.Cells[o == 0 ? 0 : 1] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int CondRefArg(PartCursor c, int o)
    {
        Inc2(ref c.Cells[0], o == 0 ? 1 : 2);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int CondBuf(PartCursor c, int o)
    {
        c.Buffer[0] = o == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    public static int RefTernary(PartCursor c, int o)
    {
        (o == 0 ? ref c.Cells[0] : ref c.Cells[1]) = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Deconstruct(PartCursor c, int o)
    {
        int x;
        (c.Cells[0], x) = (1, 2);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int FromEnd(PartCursor c, int o)
    {
        c.Cells[^2] = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int FromEndArg(PartCursor c, int o)
    {
        Inc(ref c.Cells[^2]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Nested(PartCursor c, int o)
    {
        Inc(ref c.In.Cells[0]);
        Gpu.SyncThreads();
        return c.In.Cells[0];
    }

    [GpuDeviceFunction]
    public static int NestedArray(PartCursor c, int o)
    {
        c.Rows[0].Cells[0]++;
        Gpu.SyncThreads();
        return c.Rows[0].Cells[0];
    }

    [GpuDeviceFunction]
    public static int Extension(PartCursor c, int o)
    {
        c.Cells[0].IncExt();
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int WholeCells(PartCursor c, int o)
    {
        PartInts k = default;
        k[0] = 1;
        c.Cells = k;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int Field(PartCursor c, int o)
    {
        Inc(ref c.Position);
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    public static int Getter(PartCursor c, int o)
    {
        int g = c.Items[0].Next;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int Forward(PartCursor c, int o)
    {
        IncVia(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int PtrElem(PartCursor c, int o)
    {
        int* q = &c.Cells[0];
        *q = 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int PtrArrow(PartCursor c, int o)
    {
        PartCounter* q = &c.Items[0];
        q->N = 1;
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int PtrArrowCall(PartCursor c, int o)
    {
        PartCounter* q = &c.Items[0];
        q->Bump();
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int ItemWhole(PartCursor c, int o)
    {
        c.Items[0] = new PartCounter { N = 1 };
        Gpu.SyncThreads();
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int CopyInto(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        Span<int> f = stackalloc int[2];
        f.Fill(1);
        f.CopyTo(s);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int BackEdge(PartCursor c, int o)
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
}

/// <summary>
/// No function changes its parameter before a barrier that it reads the change after: it only reads, writes other
/// memory through a span, or changes the parameter after the last split point. The functions that write through a span
/// take a <see cref="PartCursor"/> as well, because elements are looked for only next to a parameter that can contain
/// one.
/// </summary>
[SkipSnapshotConsistency("Analyzer-only case")]
public static unsafe partial class UnchangedParameterPartKernels
{
    [GpuDeviceFunction]
    public static int Read(PartCursor c, int o)
    {
        int x = c.Cells[0];
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRefReadonly(PartCursor c, int o)
    {
        ref readonly int z = ref c.Cells[0];
        int x = z;
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadForeach(PartCursor c, int o)
    {
        int x = 0;
        foreach (int e in c.Cells)
        {
            x += e;
        }

        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRos(PartCursor c, int o)
    {
        ReadOnlySpan<int> s = c.Cells;
        int x = s[0];
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRosArg(PartCursor c, int o)
    {
        int x = SumRos(c.Cells);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadIn(PartCursor c, int o)
    {
        int x = Peek(in c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadSpan(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        int x = s[0] + s.Length - 2;
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRefLocal(PartCursor c, int o)
    {
        ref int z = ref c.Cells[0];
        int x = z;
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadSpanArg(PartCursor c, int o)
    {
        int x = SumSpan(c.Cells);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRefArg(PartCursor c, int o)
    {
        int x = PeekRef(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadMethod(PartCursor c, int o)
    {
        int x = c.Items[0].Get();
        Gpu.SyncThreads();
        return c.Items[0].N + x;
    }

    [GpuDeviceFunction]
    public static int ReadPlainMethod(PartCursor c, int o)
    {
        int x = c.Items[0].GetPlain();
        Gpu.SyncThreads();
        return c.Items[0].N + x;
    }

    [GpuDeviceFunction]
    public static int ReadPointer(PartCursor c, int o)
    {
        int* q = c.Buffer;
        int x = q[0];
        Gpu.SyncThreads();
        return c.Buffer[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadPointerArg(PartCursor c, int o)
    {
        int x = PeekPtr(c.Buffer);
        Gpu.SyncThreads();
        return c.Buffer[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadForeachRef(PartCursor c, int o)
    {
        int x = 0;
        foreach (ref int e in c.Cells)
        {
            x += e;
        }

        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int WriteCopy(PartCursor c, int o)
    {
        PartInts k = c.Cells;
        k[0] = 5;
        int x = k[0] - 5;
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadPlus(PartCursor c, int o)
    {
        int x = *(c.Buffer + 0);
        Gpu.SyncThreads();
        return c.Buffer[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadForward(PartCursor c, int o)
    {
        int x = PeekVia(ref c.Cells[0]);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadGetter(PartCursor c, int o)
    {
        int x = c.Items[0].Twice;
        Gpu.SyncThreads();
        return c.Items[0].N + x;
    }

    [GpuDeviceFunction]
    public static int ReadPtrElem(PartCursor c, int o)
    {
        int* q = &c.Cells[0];
        int x = *q;
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadArrow(PartCursor c, int o)
    {
        PartCounter* q = &c.Items[0];
        int x = q->N + q->Get();
        Gpu.SyncThreads();
        return c.Items[0].N + x;
    }

    [GpuDeviceFunction]
    public static int ReadSlice(PartCursor c, int o)
    {
        Span<int> s = c.Cells;
        Span<int> t = s.Slice(0, 1);
        int x = t[0];
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadInto(PartCursor c, int o)
    {
        Span<int> f = stackalloc int[2];
        Into(c.Cells, f);
        int x = f[0];
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadCopyTo(PartCursor c, int o)
    {
        Span<int> f = stackalloc int[2];
        Span<int> s = c.Cells;
        s.CopyTo(f);
        int x = f[0];
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int ReadRecursive(PartCursor c, int o)
    {
        int x = PeekDeep(ref c.Cells[0], 2);
        Gpu.SyncThreads();
        return c.Cells[0] + x;
    }

    [GpuDeviceFunction]
    public static int SpanElem(Span<int> s, PartCursor c, int o)
    {
        s[0] = 1;
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanForeach(Span<int> s, PartCursor c, int o)
    {
        foreach (ref int e in s)
        {
            e = 1;
        }

        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanRefArg(Span<int> s, PartCursor c, int o)
    {
        Inc(ref s[0]);
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanStep(Span<int> s, PartCursor c, int o)
    {
        Step(s);
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanRefLocal(Span<int> s, PartCursor c, int o)
    {
        ref int z = ref s[0];
        z = 1;
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanLocalCopy(Span<int> s, PartCursor c, int o)
    {
        Span<int> t = s;
        t[0] = 1;
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanSliceLocal(Span<int> s, PartCursor c, int o)
    {
        Span<int> t = s.Slice(0);
        t[0] = 1;
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanFillP(Span<int> s, PartCursor c, int o)
    {
        s.Fill(1);
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int SpanCond(Span<int> s, PartCursor c, int o)
    {
        s[0] = o == 0 ? 1 : 2;
        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    public static int HoldElem(SpanHolder h, int o)
    {
        h.Data[0] = 1;
        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int HoldRefArg(SpanHolder h, int o)
    {
        Inc(ref h.Data[0]);
        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int HoldStep(SpanHolder h, int o)
    {
        Step(h.Data);
        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int HoldLocal(SpanHolder h, int o)
    {
        Span<int> t = h.Data;
        t[0] = 1;
        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int HoldForeach(SpanHolder h, int o)
    {
        foreach (ref int e in h.Data)
        {
            e = 1;
        }

        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int HoldRefLocal(SpanHolder h, int o)
    {
        ref int z = ref h.Data[0];
        z = 1;
        Gpu.SyncThreads();
        return h.Data[0];
    }

    [GpuDeviceFunction]
    public static int AfterSuspend(PartCursor c, int o)
    {
        c.Cells[0] = o == 0 ? 1 : Broadcast(1);
        return c.Cells[0];
    }

    // The callee runs after the argument that suspends
    [GpuDeviceFunction]
    public static int CallAfterSuspend(PartCursor c, int o)
    {
        Inc2(ref c.Cells[0], Broadcast(1));
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReceiverAfterSuspend(PartCursor c, int o)
    {
        c.Items[0].Add(Broadcast(1));
        return c.Items[0].N;
    }

    // The split is in another block than the reference to the element
    [GpuDeviceFunction]
    public static int CallAfterConditionalSuspend(PartCursor c, int o)
    {
        Inc2(ref c.Cells[0], o == 0 ? 1 : Broadcast(1));
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReceiverAfterConditionalSuspend(PartCursor c, int o)
    {
        c.Items[0].Add(o == 0 ? 1 : Broadcast(1));
        return c.Items[0].N;
    }

    [GpuDeviceFunction]
    public static int AfterSuspendTaken(PartCursor c, int o)
    {
        c.Cells[0] = o == 1 ? 5 : Broadcast(1);
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int AfterSync(PartCursor c, int o)
    {
        Gpu.SyncThreads();
        c.Cells[0] = 1;
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int ReadBefore(PartCursor c, int o)
    {
        Inc(ref c.Cells[0]);
        int x = c.Cells[0];
        Gpu.SyncThreads();
        return x;
    }

    [GpuDeviceFunction]
    public static int AssignSuspend(PartCursor c, int o)
    {
        c.Cells[0] = Broadcast(1);
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    public static int AliasAfter(PartCursor c, int o)
    {
        Gpu.SyncThreads();
        Span<int> s = c.Cells;
        s[0] = 1;
        return c.Cells[0];
    }
}

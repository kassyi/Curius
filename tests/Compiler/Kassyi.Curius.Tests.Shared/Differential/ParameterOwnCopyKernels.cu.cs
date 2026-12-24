#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial struct OwnCopyCounter
{
    public int N;
}

[InlineArray(4)]
public struct OwnCopyInts
{
    private int _element;
}

[InlineArray(2)]
public struct OwnCopyCounters
{
    private OwnCopyCounter _element;
}

/// <summary>A ref struct of values alone.</summary>
public unsafe ref struct OwnCopyCursor
{
    public int Position;
    public int Other;
    public OwnCopyInts Cells;
    public OwnCopyCounters Items;
    public fixed int Buffer[4];
}

/// <summary>A ref struct with a span beside a value, and a function that waits inside the type.</summary>
public ref partial struct OwnCopyReader
{
    public Span<int> Data;
    public int Position;

    public static implicit operator OwnCopyReader(int[] data) => new() { Data = data, Position = 0 };

    [GpuDeviceFunction]
    public static int Inside(OwnCopyReader c, int t)
    {
        c.Position += t + 1;
        Gpu.SyncThreads();
        return c.Data[t] + c.Position;
    }
}

// Without nullable annotations: a non-nullable array field adds a null check to each argument, which does not compile
// with the conversions below
#nullable disable
public struct OwnCopyArrayValue
{
    public int[] Data;
    public int Position;
}

/// <summary>A ref struct with an array beside a value.</summary>
public ref struct OwnCopyArrayCursor
{
    public int[] Data;
    public int Position;

    public static implicit operator OwnCopyArrayCursor(int[] data) => new() { Data = data, Position = 0 };
}

/// <summary>A ref struct whose array is in a plain struct inside it.</summary>
public ref struct OwnCopyArrayHolder
{
    public OwnCopyArrayValue In;

    public static implicit operator OwnCopyArrayHolder(int[] data) =>
        new() { In = new OwnCopyArrayValue { Data = data, Position = 0 } };
}
#nullable enable

public ref struct OwnCopyBox<T>
    where T : unmanaged
{
    public T Value;
    public Span<T> Data;
}

public ref partial struct OwnCopyInner
{
    private Span<int> _data;
    private int _position;

    public OwnCopyInner(Span<int> data)
    {
        _data = data;
        _position = 0;
    }

    [GpuDeviceFunction]
    public void Add(int by) => _position += by;

    [GpuDeviceFunction]
    public readonly int Sum(int t) => _data[t] + _position;
}

/// <summary>A ref struct whose only field is a private ref struct with private fields.</summary>
public ref partial struct OwnCopyOuter
{
    private OwnCopyInner _in;

    public OwnCopyOuter(Span<int> data)
    {
        _in = new OwnCopyInner(data);
    }

    public static implicit operator OwnCopyOuter(int[] data) => new(data);

    [GpuDeviceFunction]
    public void Move(int by) => _in.Add(by);

    [GpuDeviceFunction]
    public readonly int Sum(int t) => _in.Sum(t);
}

/// <summary>A ref struct whose value is a captured parameter of its primary constructor.</summary>
public ref partial struct OwnCopyPrimary(int start, Span<int> data)
{
    private Span<int> _data = data;

    public static implicit operator OwnCopyPrimary(int[] data) => new(3, data);

    [GpuDeviceFunction]
    public void Next(int by) => start += by;

    [GpuDeviceFunction]
    public readonly int Sum(int t) => _data[t] + start;
}

public static partial class OwnCopyExtensions
{
    [GpuDeviceFunction]
    public static void Move(this ref OwnCopyCursor c, int by) => c.Position += by;
}

// A by-value parameter is a variable of its own from the moment the function starts (#3065). Every kernel writes one
// block of Threads values per form, in the order of the calls; data[i] is 10 * i.

/// <summary>The caller passes a parameter and a reference to the same variable, or changes it while passing it.</summary>
public static partial class OwnCopyAliasKernels
{
    private const int Threads = 32;

    [GpuDeviceFunction]
    private static int Next(ref int value) => ++value;

    [GpuDeviceFunction]
    private static int ReadAfterWrite(OwnCopyCursor x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Position * 10 + p;
    }

    [GpuDeviceFunction]
    private static int ReadElementAfterWrite(OwnCopyCursor x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Cells[0] * 10 + p;
    }

    [GpuDeviceFunction]
    private static int ReadAfterTwoWrites(OwnCopyCursor x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        p--;
        Gpu.SyncThreads();
        return x.Position * 10 + p;
    }

    [GpuDeviceFunction]
    private static int PassOn(OwnCopyCursor x, ref int p) => ReadAfterWrite(x, ref p);

    [GpuDeviceFunction]
    private static int ReadAfterReceiverWrite(ref OwnCopyCursor s, OwnCopyCursor x)
    {
        s.Position = 9;
        Gpu.SyncThreads();
        return x.Position * 10 + s.Position;
    }

    [GpuDeviceFunction]
    private static int ReadInt(int x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x * 10 + p;
    }

    [GpuDeviceFunction]
    private static int ReadCounter(OwnCopyCounter x, ref int p)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.N * 10 + p;
    }

    [GpuDeviceFunction]
    private static int ReadBesideSpan(OwnCopyReader x, ref int p, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Position * 10 + p + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int ReadPrimary(OwnCopyPrimary x, ref OwnCopyPrimary p, int t)
    {
        p.Next(100);
        Gpu.SyncThreads();
        return x.Sum(t);
    }

    [GpuDeviceFunction]
    private static int ReadWithValue(OwnCopyCursor x, int value)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value;
    }

    [GpuDeviceFunction]
    private static int Field(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadAfterWrite(c, ref c.Position);
    }

    [GpuDeviceFunction]
    private static int FieldOfAnUnchangedParameter(OwnCopyCursor c) => ReadAfterWrite(c, ref c.Position);

    [GpuDeviceFunction]
    private static int Element(OwnCopyCursor c)
    {
        c.Cells[0] = 4;
        return ReadElementAfterWrite(c, ref c.Cells[0]);
    }

    [GpuDeviceFunction]
    private static int TwoBarriers(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadAfterTwoWrites(c, ref c.Position);
    }

    [GpuDeviceFunction]
    private static int Nested(OwnCopyCursor c)
    {
        c.Position = 4;
        return PassOn(c, ref c.Position);
    }

    [GpuDeviceFunction]
    private static int WholeVariable(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadAfterReceiverWrite(ref c, c);
    }

    [GpuDeviceFunction]
    private static int BesideSpan(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReadBesideSpan(c, ref c.Position, t);
    }

    [GpuDeviceFunction]
    private static int Primary(OwnCopyPrimary c, int t)
    {
        c.Next(t);
        return ReadPrimary(c, ref c, t);
    }

    [GpuDeviceFunction]
    private static int ChangedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, Next(ref c.Position));
    }

    [GpuDeviceFunction]
    private static int ReadSpanWithValue(OwnCopyReader x, int value, int t)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int SpanChangedByALaterArgument(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReadSpanWithValue(c, Next(ref c.Position), t);
    }

    [GpuDeviceFunction]
    private static int IncrementedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, c.Position++);
    }

    [GpuKernel]
    public static void AliasKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        int i = 4;
        OwnCopyCounter counter = default;
        counter.N = 4;
        o[t] = Field(default);
        o[Threads + t] = FieldOfAnUnchangedParameter(default);
        o[2 * Threads + t] = Element(default);
        o[3 * Threads + t] = TwoBarriers(default);
        o[4 * Threads + t] = Nested(default);
        o[5 * Threads + t] = WholeVariable(default);
        o[6 * Threads + t] = BesideSpan(data, t);
        o[7 * Threads + t] = Primary(data, t);
        o[8 * Threads + t] = ReadInt(i, ref i);
        o[9 * Threads + t] = ReadCounter(counter, ref counter.N);
    }

    // The copy of the first argument lives across the suspending call, which only the stack model can hold: a kernel of
    // its own, so that AliasKernel stays on the state machine
    [GpuKernel]
    public static void ArgumentOrderKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ChangedByALaterArgument(default);
        o[Threads + t] = IncrementedByALaterArgument(default);
        o[2 * Threads + t] = SpanChangedByALaterArgument(data, t);
    }
}

/// <summary>A pointer into a fixed-size buffer of the parameter is moved in the expression that writes through it.</summary>
public static unsafe partial class OwnCopyPointerKernels
{
    private const int Threads = 32;

    [GpuDeviceFunction]
    private static void Write(int* p, int value) => *p = value;

    [GpuDeviceFunction]
    private static int ReadBufferAfterWrite(OwnCopyCursor x, int* p)
    {
        *p = 9;
        Gpu.SyncThreads();
        return x.Buffer[0] * 10 + 9;
    }

    [GpuDeviceFunction]
    private static int PostIncrement(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        *p++ = t + 1;
        *p++ = 2;
        Gpu.SyncThreads();
        return c.Buffer[0] * 10 + c.Buffer[1];
    }

    [GpuDeviceFunction]
    private static int PreIncrement(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        *++p = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[1];
    }

    [GpuDeviceFunction]
    private static int CompoundAssignment(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        *(p += 1) = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[1];
    }

    [GpuDeviceFunction]
    private static int AssignmentExpression(OwnCopyCursor c, int t)
    {
        int* p;
        *(p = c.Buffer) = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int IncrementedArgument(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        Write(p++, t + 1);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int SwitchExpression(OwnCopyCursor c, int t)
    {
        int* p = (t & 1) switch
        {
            0 => c.Buffer,
            _ => c.Buffer + 1
        };
        *p = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[0] * 100 + c.Buffer[1];
    }

    [GpuDeviceFunction]
    private static int Decrement(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer + 2;
        *--p = t + 1;
        *p-- = t + 2;
        *p = 3;
        Gpu.SyncThreads();
        return c.Buffer[1] * 10 + c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int Loop(OwnCopyCursor c, int t)
    {
        for (int* p = c.Buffer, e = c.Buffer + 4; p < e; p++)
        {
            *p = t;
        }

        Gpu.SyncThreads();
        return c.Buffer[0] + c.Buffer[3];
    }

    [GpuDeviceFunction]
    private static int ChainedAssignment(OwnCopyCursor c, int t)
    {
        int* p;
        int* q = p = c.Buffer;
        *q = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int StoredIncrement(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        int* q = p++;
        *q = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int IndexedIncrement(OwnCopyCursor c, int t)
    {
        int* p = c.Buffer;
        (++p)[1] = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[2];
    }

    [GpuDeviceFunction]
    private static void AddToFirst(Span<int> values, int by) => values[0] += by;

    [GpuDeviceFunction]
    private static int SpanElement(OwnCopyCursor c, int t)
    {
        Span<int> s = new Span<int>(c.Buffer, 4);
        s[2] = t + 1;
        Gpu.SyncThreads();
        return c.Buffer[2];
    }

    [GpuDeviceFunction]
    private static int SpanFill(OwnCopyCursor c, int t)
    {
        Span<int> s = new Span<int>(c.Buffer, 4);
        s.Slice(1).Fill(t + 1);
        Gpu.SyncThreads();
        return c.Buffer[0] + c.Buffer[1] + c.Buffer[3];
    }

    [GpuDeviceFunction]
    private static int SpanArgument(OwnCopyCursor c, int t)
    {
        AddToFirst(new Span<int>(c.Buffer, 4), t + 1);
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int PassedToACallee(OwnCopyCursor c)
    {
        c.Buffer[0] = 4;
        return ReadBufferAfterWrite(c, c.Buffer);
    }

    [GpuKernel]
    public static void PointerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = PostIncrement(default, t);
        o[Threads + t] = PreIncrement(default, t);
        o[2 * Threads + t] = CompoundAssignment(default, t);
        o[3 * Threads + t] = AssignmentExpression(default, t);
        o[4 * Threads + t] = IncrementedArgument(default, t);
        o[5 * Threads + t] = SwitchExpression(default, t);
        o[6 * Threads + t] = Decrement(default, t);
        o[7 * Threads + t] = Loop(default, t);
        o[8 * Threads + t] = ChainedAssignment(default, t);
        o[9 * Threads + t] = StoredIncrement(default, t);
        o[10 * Threads + t] = IndexedIncrement(default, t);
        o[11 * Threads + t] = PassedToACallee(default);
        o[12 * Threads + t] = SpanElement(default, t);
        o[13 * Threads + t] = SpanFill(default, t);
        o[14 * Threads + t] = SpanArgument(default, t);
    }
}

/// <summary>The kinds of types whose values are kept, and what stays shared with the caller.</summary>
public static partial class OwnCopyTypeKernels
{
    private const int Threads = 32;

    [GpuDeviceFunction]
    private static int ArrayBesideValue(OwnCopyArrayCursor c, int t)
    {
        c.Position += t + 1;
        Gpu.SyncThreads();
        return c.Data[t] + c.Position;
    }

    [GpuDeviceFunction]
    private static int ArrayInAPlainStruct(OwnCopyArrayHolder c, int t)
    {
        c.In.Position += t + 1;
        Gpu.SyncThreads();
        return c.In.Data[t] + c.In.Position;
    }

    [GpuDeviceFunction]
    private static int PlainStruct(OwnCopyArrayValue c, int t)
    {
        c.Position += t + 1;
        Gpu.SyncThreads();
        return c.Data[t] + c.Position;
    }

    [GpuDeviceFunction]
    private static int Generic(OwnCopyBox<long> c, int t)
    {
        c.Value = t + 1L;
        Gpu.SyncThreads();
        return (int)c.Value;
    }

    [GpuDeviceFunction]
    private static int PrivateRefStruct(OwnCopyOuter c, int t)
    {
        c.Move(t + 1);
        Gpu.SyncThreads();
        return c.Sum(t);
    }

    [GpuDeviceFunction]
    private static int PrimaryConstructor(OwnCopyPrimary c, int t)
    {
        c.Next(t);
        Gpu.SyncThreads();
        return c.Sum(t);
    }

    [GpuDeviceFunction]
    private static int SetCursor(OwnCopyCursor x)
    {
        x.Position = 7;
        x.Cells[1] = 8;
        Gpu.SyncThreads();
        return x.Position + x.Cells[1];
    }

    [GpuDeviceFunction]
    private static int ValuesOfTheCaller(OwnCopyCursor c)
    {
        c.Position = 4;
        c.Cells[1] = 5;
        int r = SetCursor(c);
        return r * 100 + c.Position * 10 + c.Cells[1];
    }

    [GpuDeviceFunction]
    private static int SetArray(OwnCopyArrayCursor x, int t)
    {
        x.Position = 7;
        x.Data[t] = t;
        Gpu.SyncThreads();
        return x.Position + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int ArrayElementOfTheCaller(OwnCopyArrayCursor c, int t)
    {
        c.Position = 4;
        int r = SetArray(c, t);
        return r * 1000 + c.Position * 100 + c.Data[t];
    }

    [GpuDeviceFunction]
    private static int SetSpan(OwnCopyReader x, int t)
    {
        x.Position = 7;
        x.Data[t] = t;
        Gpu.SyncThreads();
        return x.Position + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int SpanElementOfTheCaller(OwnCopyReader c, int t)
    {
        c.Position = 4;
        int r = SetSpan(c, t);
        return r * 1000 + c.Position * 100 + c.Data[t];
    }

    [GpuKernel]
    public static void TypeKernel(int[] data, int[] first, int[] second, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ArrayBesideValue(data, t);
        o[Threads + t] = ArrayInAPlainStruct(data, t);
        o[2 * Threads + t] = PlainStruct(new OwnCopyArrayValue { Data = data, Position = 0 }, t);
        o[3 * Threads + t] = Generic(default, t);
        o[4 * Threads + t] = PrivateRefStruct(data, t);
        o[5 * Threads + t] = PrimaryConstructor(data, t);
        o[6 * Threads + t] = OwnCopyReader.Inside(data, t);
        o[7 * Threads + t] = ValuesOfTheCaller(default);
        o[8 * Threads + t] = ArrayElementOfTheCaller(first, t);
        o[9 * Threads + t] = SpanElementOfTheCaller(second, t);
    }
}

/// <summary>The ways to change a parameter, and the control flow around the barrier.</summary>
public static partial class OwnCopyChangeKernels
{
    private const int Threads = 32;

    [GpuDeviceFunction]
    private static void Add(ref int value, int by) => value += by;

    [GpuDeviceFunction]
    private static int Next(ref int value) => ++value;

    [GpuDeviceFunction]
    private static int Broadcast(int value) => Warp.ShuffleSync(0xFFFFFFFFu, value, 0);

    [GpuDeviceFunction]
    private static void StepAndWait(ref OwnCopyCursor c, int by)
    {
        c.Position += by;
        Gpu.SyncThreads();
        c.Position += 1;
    }

    [GpuDeviceFunction]
    private static int Extension(OwnCopyCursor c, int t)
    {
        c.Move(t + 1);
        Gpu.SyncThreads();
        return c.Position;
    }

    [GpuDeviceFunction]
    private static int RefConditional(OwnCopyCursor c, int t)
    {
        ((t & 1) == 0 ? ref c.Position : ref c.Other) = t + 1;
        Gpu.SyncThreads();
        return c.Position * 100 + c.Other;
    }

    [GpuDeviceFunction]
    private static int RefConditionalArgument(OwnCopyCursor c, int t)
    {
        Add(ref ((t & 1) == 0 ? ref c.Position : ref c.Other), t + 1);
        Gpu.SyncThreads();
        return c.Position * 100 + c.Other;
    }

    [GpuDeviceFunction]
    private static int MemberOfARefConditional(OwnCopyCursor c, int t)
    {
        ((t & 1) == 0 ? ref c.Items[0] : ref c.Items[1]).N = t + 1;
        Gpu.SyncThreads();
        return c.Items[0].N * 100 + c.Items[1].N;
    }

    [GpuDeviceFunction]
    private static int LocalFunction(OwnCopyCursor c, int t)
    {
        static void AddTo(ref int value, int by) => value += by;
        AddTo(ref c.Cells[0], t + 1);
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static partial int PartialFunction(OwnCopyCursor c, int t);

    private static partial int PartialFunction(OwnCopyCursor c, int t)
    {
        c.Cells[0] = t + 1;
        Gpu.SyncThreads();
        return c.Cells[0];
    }

    [GpuDeviceFunction]
    private static int ExpressionBody(OwnCopyCursor c, int t) =>
        Next(ref c.Position) + Broadcast(1) + t + (c.Position - 1);

    [GpuDeviceFunction]
    private static int SuspendingRefCallee(OwnCopyCursor c, int t)
    {
        StepAndWait(ref c, t);
        StepAndWait(ref c, 1);
        c.Cells[1]++;
        Gpu.SyncThreads();
        return c.Position * 10 + c.Cells[1];
    }

    [GpuDeviceFunction]
    private static int ChangeInALoop(OwnCopyCursor c, int t)
    {
        for (int i = 0; i < 4; i++)
        {
            if (((t >> i) & 1) == 1)
            {
                c.Cells[i] += 1;
            }

            Gpu.SyncThreads();
        }

        return c.Cells[0] + 2 * c.Cells[1] + 4 * c.Cells[2] + 8 * c.Cells[3];
    }

    [GpuDeviceFunction]
    private static int EarlyReturn(OwnCopyCursor c, int t)
    {
        c.Position = t;
        Gpu.SyncThreads();
        if (t < 5)
        {
            return c.Position;
        }

        c.Position++;
        return c.Position + c.Cells[0];
    }

    [GpuKernel]
    public static void ChangeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Extension(default, t);
        o[Threads + t] = RefConditional(default, t);
        o[2 * Threads + t] = RefConditionalArgument(default, t);
        o[3 * Threads + t] = MemberOfARefConditional(default, t);
        o[4 * Threads + t] = LocalFunction(default, t);
        o[5 * Threads + t] = PartialFunction(default, t);
        o[6 * Threads + t] = ExpressionBody(default, t);
        o[7 * Threads + t] = SuspendingRefCallee(default, t);
        o[8 * Threads + t] = ChangeInALoop(default, t);
        o[9 * Threads + t] = EarlyReturn(default, t);
    }
}

/// <summary>Forms that a state machine cannot keep: they run on the stack model, in a kernel of their own so that the
/// other kernels stay on the state machine.</summary>
public static unsafe partial class OwnCopyStackKernels
{
    private const int Threads = 32;

    // C# allows this form of a by-value parameter only in an unsafe context (CS8167)
    [GpuDeviceFunction]
    private static int RefAssignment(OwnCopyCursor c, int t)
    {
        ref int z = ref c.Cells[1];
        (z = ref c.Cells[0]) = t + 1;
        Gpu.SyncThreads();
        return c.Cells[0] * 10 + c.Cells[1];
    }

    [GpuDeviceFunction]
    private static int HeldPointer(OwnCopyCursor c, int t)
    {
        int* q = c.Buffer;
        q[0] = t + 1;
        Gpu.SyncThreads();
        q[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int ReplacedArray(OwnCopyArrayCursor c, int[] other, int t)
    {
        c.Position = t;
        c.Data = other;
        Gpu.SyncThreads();
        return c.Position + c.Data[t];
    }

    [GpuDeviceFunction]
    private static int ReplaceAfterWrite(OwnCopyReader x, ref int p, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        int r = x.Position * 10 + p + x.Data[t];
        x.Data = default;
        return r + x.Data.Length;
    }

    [GpuDeviceFunction]
    private static int ReplacedSpanOfAnAlias(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReplaceAfterWrite(c, ref c.Position, t);
    }

    [GpuKernel]
    public static void StackKernel(int[] data, int[] other, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = HeldPointer(default, t);
        o[Threads + t] = ReplacedArray(new OwnCopyArrayCursor { Data = data, Position = 0 }, other, t);
        o[2 * Threads + t] = ReplacedSpanOfAnAlias(data, t);
        o[3 * Threads + t] = RefAssignment(default, t);
    }
}

using Kassyi.Curius.Core;

namespace EffectCases;

public struct Counter
{
    public int Value;

    public Counter(int start)
    {
        Value = start;
    }

    public void Increment() => Value++;

    public int Peek() => Value;
}

public struct Seeded(int seed)
{
    public int X = seed + 1;
}

public struct InitializerWrites(int[] log)
{
    public int X = Effects.WriteElement(log, 0);
}

public ref struct LogScope
{
    public int[] Log;

    public void Dispose() => Log[0] += 1;
}

public ref struct QuietScope
{
    public int Closed;

    public void Dispose() => Closed = 1;
}

public struct Box
{
    public int[] Data;

    public int First
    {
        get => Data[0];
        set => Data[0] = value;
    }

    public static implicit operator int(Box box)
    {
        box.Data[1] += 1;
        return 0;
    }
}

public struct Chained
{
    public int V;

    public Chained(int[] log, int v)
    {
        log[0] = v;
        V = v;
    }

    // Writes memory only through the constructor it chains to
    public Chained(int[] log) : this(log, 7)
    {
    }
}

// A struct with Add that a collection expression or a collection initializer fills: C# calls Add for each element
public struct LogBag : System.Collections.Generic.IEnumerable<int>
{
    private static int s_added;

    public int Sum;

    public void Add(int value) => s_added += value;

    System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() =>
        throw new System.NotSupportedException();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
        throw new System.NotSupportedException();
}

public struct SumBag : System.Collections.Generic.IEnumerable<int>
{
    public int Sum;

    public void Add(int value) => Sum += value;

    System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() =>
        throw new System.NotSupportedException();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
        throw new System.NotSupportedException();
}

public static class CounterExtensions
{
    [GpuDeviceFunction]
    public static void Advance(this ref Counter counter) => counter.Value++;
}

public static class Effects
{
    private static int s_total;

    // --- None ---

    [GpuDeviceFunction]
    public static int Square(int x) => x * x;

    [GpuDeviceFunction]
    public static int LocalsOnly(int x)
    {
        int sum = 0;
        for (int i = 0; i < x; i++)
        {
            sum += i;
        }

        x += sum;
        return x;
    }

    [GpuDeviceFunction]
    public static int CallsNone(int x)
    {
        int y = Square(x);
        Increment(ref y);
        return System.Math.Max(y, 2);
    }

    [GpuDeviceFunction]
    public static int ReadsMemory(int[] data, int index) => data[index] + 1;

    [GpuDeviceFunction]
    public static int LambdaLocal(int x)
    {
        int captured = 0;
        System.Func<int, int> add = v => captured += v;
        return x;
    }

    [GpuDeviceFunction]
    public static Counter InitializerOnly(int x) => new Counter { Value = x };

    [GpuDeviceFunction]
    public static int CollectionExpressionAddWritingMemory(int x)
    {
        LogBag bag = [x, 2];
        return bag.Sum;
    }

    [GpuDeviceFunction]
    public static int CollectionInitializerAddWritingMemory(int x)
    {
        var bag = new LogBag { x, 2 };
        return bag.Sum;
    }

    [GpuDeviceFunction]
    public static int CollectionExpressionAddOnLocal(int x)
    {
        SumBag bag = [x, 2];
        return bag.Sum;
    }

    [GpuDeviceFunction]
    public static int QuietUsing()
    {
        using var scope = new QuietScope();
        return 0;
    }

    [GpuDeviceFunction]
    public static int GetterRead(Box box) => box.First;

    [GpuDeviceFunction]
    public static int ExtensionOnLocal(int x)
    {
        var counter = new Counter(x);
        counter.Advance();
        return counter.Value;
    }

    // The local functions write a by-value parameter: their own (None), or the one of this function (Memory to them,
    // None to this function)
    [GpuDeviceFunction]
    public static int CapturedParameter(int p)
    {
        int BumpOwn(int v)
        {
            v++;
            return v;
        }

        int BumpCaptured()
        {
            p++;
            return 0;
        }

        return BumpOwn(p) + BumpCaptured();
    }

    // --- RefParameters ---

    [GpuDeviceFunction]
    public static void Increment(ref int value) => value++;

    [GpuDeviceFunction]
    public static void WriteOut(out int value)
    {
        value = 3;
    }

    [GpuDeviceFunction]
    public static void BumpField(ref Counter counter) => counter.Value += 1;

    [GpuDeviceFunction]
    public static void ForwardsRef(ref int value) => Increment(ref value);

    [GpuDeviceFunction]
    public static void ExtensionWrite(ref Counter counter) => counter.Advance();

    [GpuDeviceFunction]
    public static void CarryIntrinsic(uint a, uint b, ref ulong carry)
    {
        Gpu.AddWithCarry(a, b, ref carry);
    }

    // using (<expression>) disposes a copy of the value (C# spec §13.14), so the variable of the caller keeps its value
    [GpuDeviceFunction]
    public static void CloseByExpression(ref QuietScope scope)
    {
        using (scope)
        {
        }
    }

    // --- Memory ---

    [GpuDeviceFunction]
    public static int WriteElement(int[] data, int index)
    {
        data[index] = 1;
        return 0;
    }

    // The write goes to the element that the parameter names, not to the argument of the caller
    [GpuDeviceFunction]
    public static void WriteBoundElement(ref int x, int[] data)
    {
        x = ref data[0];
        x = 1;
    }

    [GpuDeviceFunction]
    public static int WriteStatic(int x)
    {
        s_total += x;
        return x;
    }

    [GpuDeviceFunction]
    public static int UsesSharedMemory(int x)
    {
        var scratch = new SharedMemory<int>(32);
        return x;
    }

    [GpuDeviceFunction]
    public static void Barrier() => Gpu.SyncThreads();

    [GpuDeviceFunction]
    public static int Atomic(int[] data) => Gpu.AtomicAdd(ref data[0], 1);

    [GpuDeviceFunction]
    public static int CallsMemory(int[] data) => WriteElement(data, 0);

    [GpuDeviceFunction]
    public static int LoggingUsing(int[] log)
    {
        using var scope = new LogScope { Log = log };
        return 0;
    }

    [GpuDeviceFunction]
    public static void SetterWrite(Box box) => box.First = 3;

    [GpuDeviceFunction]
    public static void PropertyIncrement(Box box) => box.First++;

    [GpuDeviceFunction]
    public static void PropertyPrefixDecrement(Box box) => --box.First;

    [GpuDeviceFunction]
    public static int ConversionWrite(Box box)
    {
        int value = box;
        return value;
    }

    [GpuDeviceFunction]
    public static void ForwardsElement(int[] data) => Increment(ref data[0]);

    [GpuDeviceFunction]
    public static int Ping(int x) => x > 0 ? Pong(x - 1) : 0;

    [GpuDeviceFunction]
    public static int Pong(int x) => x > 0 ? Ping(x - 1) : 0;

    // --- Local functions that reach one another ---

    // CallsSibling calls a local function declared next to it, not inside it: it writes what WriteCaptured writes, a
    // local of this function that is captured
    [GpuDeviceFunction]
    public static int SiblingWriteCaller()
    {
        int x = 1;

        void WriteCaptured()
        {
            x = 10;
        }

        int CallsSibling()
        {
            WriteCaptured();
            return 1;
        }

        return x + CallsSibling();
    }

    // OwnsNested calls a local function declared inside it, which writes a local of OwnsNested only
    [GpuDeviceFunction]
    public static int NestedLocalFunctionOwner()
    {
        int OwnsNested()
        {
            int own = 0;

            void Nested()
            {
                own = 5;
            }

            Nested();
            return own;
        }

        return OwnsNested();
    }

    // A local function that calls itself and writes nothing
    [GpuDeviceFunction]
    public static int SelfRecursionWritingNothingOwner(int start)
    {
        int CountDown(int n) => n == 0 ? 0 : CountDown(n - 1);

        return CountDown(start);
    }

    // A local function that calls itself with a captured local as its ref argument
    [GpuDeviceFunction]
    public static int SelfRecursionPassingCapturedByRefOwner()
    {
        int x = 0;

        void PassesCaptured(ref int a)
        {
            a = 1;
            PassesCaptured(ref x);
        }

        int total = 0;
        PassesCaptured(ref total);
        return total + x;
    }

    // A local function that calls itself and writes a captured local, before and after the call
    [GpuDeviceFunction]
    public static int SelfRecursionWritingCapturedOwner()
    {
        int x = 1;

        int WritesFirst(int n)
        {
            x = 10;
            return n > 0 ? WritesFirst(n - 1) : 1;
        }

        int WritesAfter(int n)
        {
            int below = n > 0 ? WritesAfter(n - 1) : 1;
            x = 10;
            return below;
        }

        return WritesFirst(2) + WritesAfter(2);
    }

    // Two local functions that call each other: AnswersEven calls AnswersOdd, which writes a captured local
    [GpuDeviceFunction]
    public static int MutualRecursionWritingCapturedOwner()
    {
        int x = 1;

        int AnswersEven(int n) => n == 0 ? 1 : AnswersOdd(n - 1);

        int AnswersOdd(int n)
        {
            int below = n == 0 ? 0 : AnswersEven(n - 1);
            x = 10;
            return below;
        }

        return AnswersEven(3);
    }

    // Two local functions that call each other and write nothing
    [GpuDeviceFunction]
    public static int MutualRecursionWritingNothingOwner(int start)
    {
        int PingLocal(int n) => n > 0 ? PongLocal(n - 1) : 0;

        int PongLocal(int n) => n > 0 ? PingLocal(n - 1) : 0;

        return PingLocal(start);
    }

    // A local function that takes a captured local by ref, called from a sibling
    [GpuDeviceFunction]
    public static int SiblingWritesThroughRefOwner()
    {
        int x = 1;

        void SetThrough(ref int target)
        {
            target = 10;
        }

        int CallsSetThrough()
        {
            SetThrough(ref x);
            return 1;
        }

        return x + CallsSetThrough();
    }

    // A sibling that only reads a captured local
    [GpuDeviceFunction]
    public static int SiblingReadsCapturedOwner()
    {
        int x = 1;

        int ReadsCaptured() => x + 1;

        int CallsReader() => ReadsCaptured();

        return x + CallsReader();
    }

    // A static local function writes only through its ref parameter, called by a sibling with a local of its own
    [GpuDeviceFunction]
    public static int StaticSiblingWritesThroughRefOwner()
    {
        static void Store(ref int target) => target = 10;

        int CallsStore()
        {
            int own = 0;
            Store(ref own);
            return own;
        }

        return CallsStore();
    }
}

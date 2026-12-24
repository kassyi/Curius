using System;
using Kassyi.Curius.Core;

namespace StackBlockPlanCases;

// StackBlockPlanTests reads where the block of the local s of each method belongs from the class that declares it

public unsafe struct Element
{
    public int Value;
    public fixed int Buffer[2];

    public readonly int Get() => Value;

    public readonly int this[int index] => Value + index;

    public static int operator ~(in Element element) => element.Value;

    public static implicit operator int(in Element element) => element.Value;
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct Row
{
    private int _first;
}

public unsafe ref struct Keeper
{
    public int* P;

    public static Keeper operator +(Keeper keeper, Span<int> s)
    {
        fixed (int* p = s)
        {
            keeper.P = p;
        }

        return keeper;
    }
}

// Every use reads or writes an element by value, or moves or compares the pointer, and none follows the barrier
public static unsafe class InState
{
    public static int Index(int n)
    {
        int* s = stackalloc int[4];
        s[n] = n;
        int r = s[n] + *s + *(s + 1);
        Gpu.SyncThreads();
        return r;
    }

    public static int Move(int n)
    {
        int* s = stackalloc int[4];
        int r = 0;
        for (int i = 0; i < 2; s++, i++)
        {
            r += *s;
        }

        s -= 2;
        *s++ = n;
        s += n - n;
        Gpu.SyncThreads();
        return r;
    }

    public static bool Compare(int n)
    {
        int* s = stackalloc int[4];
        bool r = s != null && s[0] == n;
        Gpu.SyncThreads();
        return r;
    }

    public static int Field(int n)
    {
        Element* s = stackalloc Element[2];
        s->Value = n;
        (s[1]).Value = s[0].Value;
        Gpu.SyncThreads();
        return n;
    }

    public static int ValueArgument(int n)
    {
        int* s = stackalloc int[4];
        int[] data = [1, 2, 3];
        int r = Math.Abs(s[n]) + data[s[0]];
        Gpu.SyncThreads();
        return r;
    }

    public static int InlineArrayElement(int n)
    {
        Row* s = stackalloc Row[2];
        s[1][2] = n;
        int r = s[1][2] + (*s)[0];
        Gpu.SyncThreads();
        return r;
    }

    public static int WrittenAgainAfterwards(int n)
    {
        int r = 0;
        for (int i = 0; i < n; i++)
        {
            int* s = stackalloc int[4];
            s[0] = i;
            r += s[0];
            Gpu.SyncThreads();
        }

        return r;
    }
}

// The same uses, but the element is read after the barrier
public static unsafe class ReadAfterSplit
{
    public static int Index(int n)
    {
        int* s = stackalloc int[4];
        s[0] = n;
        Gpu.SyncThreads();
        return s[0];
    }

    public static int FilledOnceBeforeLoop(int n)
    {
        int* s = stackalloc int[4];
        int r = 0;
        for (int i = 0; i < n; i++)
        {
            r += s[0];
            Gpu.SyncThreads();
        }

        return r;
    }
}

// The address may be kept somewhere else
public static unsafe class Escaping
{
    private static int* s_kept;

    public static int Copy(int n)
    {
        int* s = stackalloc int[4];
        int* p = s;
        Gpu.SyncThreads();
        return *p;
    }

    public static int Cast(int n)
    {
        int* s = stackalloc int[4];
        nint a = (nint)s;
        Gpu.SyncThreads();
        return *(int*)a;
    }

    public static int Argument(int n)
    {
        int* s = stackalloc int[4];
        int* p = Same(s);
        Gpu.SyncThreads();
        return *p;
    }

    public static int AddressOfElement(int n)
    {
        int* s = stackalloc int[4];
        int* p = &s[1];
        Gpu.SyncThreads();
        return *p;
    }

    public static int AddressOfField(int n)
    {
        Element* s = stackalloc Element[2];
        int* p = &s->Value;
        Gpu.SyncThreads();
        return *p;
    }

    public static int RefLocal(int n)
    {
        int* s = stackalloc int[4];
        ref int r = ref s[1];
        r = n;
        Gpu.SyncThreads();
        return n;
    }

    public static int RefArgument(int n)
    {
        int* s = stackalloc int[4];
        KeepRef(ref s[1]);
        Gpu.SyncThreads();
        return *s_kept;
    }

    public static int InArgument(int n)
    {
        int* s = stackalloc int[4];
        KeepIn(s[1]);
        Gpu.SyncThreads();
        return *s_kept;
    }

    public static int Method(int n)
    {
        Element* s = stackalloc Element[2];
        int r = s[1].Get();
        Gpu.SyncThreads();
        return r;
    }

    public static int Indexer(int n)
    {
        Element* s = stackalloc Element[2];
        int r = s[1][n];
        Gpu.SyncThreads();
        return r;
    }

    public static int Operator(int n)
    {
        Element* s = stackalloc Element[2];
        int r = ~s[1];
        Gpu.SyncThreads();
        return r;
    }

    public static int Conversion(int n)
    {
        Element* s = stackalloc Element[2];
        int r = s[1];
        Gpu.SyncThreads();
        return r;
    }

    public static int FixedBuffer(int n)
    {
        Element* s = stackalloc Element[2];
        int* p = s->Buffer;
        Gpu.SyncThreads();
        return *p;
    }

    public static int FixedBufferOfElement(int n)
    {
        Element* s = stackalloc Element[2];
        int* p = s[1].Buffer;
        Gpu.SyncThreads();
        return *p;
    }

    public static int InlineArrayAsSpan(int n)
    {
        Row* s = stackalloc Row[2];
        Keep(s[1]);
        Gpu.SyncThreads();
        return *s_kept;
    }

    public static int InlineArraySlice(int n)
    {
        Row* s = stackalloc Row[2];
        Keep(s[1][1..]);
        Gpu.SyncThreads();
        return *s_kept;
    }

    public static int Difference(int n)
    {
        int* o = &n;
        int* s = stackalloc int[4];
        long d = s - o;
        Gpu.SyncThreads();
        return *(o + d);
    }

    public static int AddedToAnotherPointer(int n)
    {
        int* s = stackalloc int[4];
        int* p = null;
        p += (long)s / 4;
        Gpu.SyncThreads();
        return *p;
    }

    public static int AddedByOperator(int n)
    {
        Span<int> s = stackalloc int[4];
        scoped Keeper keeper = default;
        keeper += s;
        Gpu.SyncThreads();
        return *keeper.P;
    }

    public static int ValueOfMove(int n)
    {
        int* s = stackalloc int[4];
        int* p = s += 1;
        Gpu.SyncThreads();
        return *p;
    }

    public static int Capture(int n)
    {
        int* s = stackalloc int[4];
        Func<int> read = () => s[0];
        Gpu.SyncThreads();
        return read();
    }

    public static int SpanSlice(int n)
    {
        Span<int> s = stackalloc int[4];
        Keep(s[1..]);
        Gpu.SyncThreads();
        return *s_kept;
    }

    public static int SpanFixed(int n)
    {
        Span<int> s = stackalloc int[4];
        fixed (int* p = s)
        {
            s_kept = p;
        }

        Gpu.SyncThreads();
        return *s_kept;
    }

    private static int* Same(int* p) => p;

    private static void Keep(Span<int> s)
    {
        fixed (int* p = s)
        {
            s_kept = p;
        }
    }

    private static void KeepRef(ref int r)
    {
        fixed (int* p = &r)
        {
            s_kept = p;
        }
    }

    private static void KeepIn(in int r)
    {
        fixed (int* p = &r)
        {
            s_kept = p;
        }
    }
}

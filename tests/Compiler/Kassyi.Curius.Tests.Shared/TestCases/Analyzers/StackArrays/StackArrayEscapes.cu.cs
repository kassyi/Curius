using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

public struct EscapeHolder
{
    public int[] Field;
}

// CURI0091: a stack array (a local array, the stack array of a span, the storage of a stackalloc) used where it would
// outlive the C++ scope that holds it
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static unsafe partial class StackArrayEscapeKernels
{
    // X1: returned from a device function
    [GpuDeviceFunction]
    public static int[] ReturnStackArray()
    {
        int[] a = new int[4];
        return a;
    }

    [GpuDeviceFunction]
    public static void Fill(ref int[] target) => target[0] = 1;

    // X2: reassigned, and passed by ref
    [GpuKernel]
    public static void ReassignKernel(int[] other, int[] output)
    {
        int[] a = new int[4];
        a = other;
        Fill(ref a);
        output[0] = a[0];
    }

    // X3: stored in a field of an element and in an element of a jagged array that the kernel receives
    [GpuKernel]
    public static void StoreKernel(int[][] jagged, EscapeHolder[] holders, int[] output)
    {
        int[] a = { 1, 2 };
        holders[0].Field = a;
        jagged[0] = a;
        output[0] = holders[0].Field[0];
    }

    // X4: assigned to a variable of the enclosing block
    [GpuKernel]
    public static void OuterBlockKernel(int[] output)
    {
        scoped Span<int> prev = default;
        {
            Span<int> cur = stackalloc int[4];
            prev = cur;
        }

        output[0] = prev[0];
    }

    // X4b: a stackalloc in the single-statement body of an if
    [GpuKernel]
    public static void IfBodyKernel(int[] output, int c)
    {
        scoped Span<int> s = default;
        if (c > 0) s = stackalloc int[4];
        output[0] = s.Length;
    }

    // X4c: a local array of a switch section assigned to a variable outside the switch
    [GpuKernel]
    public static void SwitchSectionKernel(int[] output, int k)
    {
        int[] outer = default;
        switch (k)
        {
            case 0:
                int[] a = new int[4];
                outer = a;
                break;
        }

        output[0] = outer[0];
    }

    // X9: through a local of the same scope that holds the stack array
    [GpuKernel]
    public static void AliasKernel(int[] output, int[] seed)
    {
        int[] outer = seed;
        for (int it = 0; it < 2; it++)
        {
            int[] a = { 11 * (it + 1), 0, 0, 0 };
            int[] b = a;
            if (it == 0) outer = b;
        }

        output[0] = outer[0];
    }

    [GpuDeviceFunction]
    public static void KeepIn(int[] x, ref int[] slot) => slot = x;

    // X10: through a callee that may store one argument in a ref argument that outlives it
    [GpuKernel]
    public static void CalleeKernel(int[] output, int[] seed)
    {
        int[] outer = seed;
        for (int it = 0; it < 2; it++)
        {
            int[] a = { 11 * (it + 1), 0, 0, 0 };
            if (it == 0) KeepIn(a, ref outer);
        }

        output[0] = outer[0];
    }

    // X11: a ref to an element, a tuple element and a struct that holds the array
    [GpuDeviceFunction]
    public static ref int RefToElement()
    {
        int[] a = new int[4];
        return ref a[0];
    }

    [GpuKernel]
    public static void TupleAndStructKernel(int[] output, int[] seed)
    {
        int[] outer = seed;
        EscapeHolder held = default;
        int x = 0;
        {
            int[] a = new int[4];
            (outer, x) = (a, 1);
            held = new EscapeHolder { Field = a };
        }

        output[0] = outer[0] + held.Field[0] + x;
    }

    // X12: a parameter, a ref local and the target of a pointer
    [GpuKernel]
    public static void ReferenceTargetsKernel(int[] output, int** slot)
    {
        int[] a = new int[4];
        output = a;
        ref int[] alias = ref output;
        alias = a;
        *slot = &a[0];
    }

    // X14: through the value parameter of a local function that writes a captured variable
    [GpuKernel]
    public static void LocalFunctionKernel(int[] output, int[] seed)
    {
        int[] outer = seed;

        void Put(int[] v)
        {
            outer = v;
        }

        for (int it = 0; it < 2; it++)
        {
            int[] a = { 11 * (it + 1), 0 };
            if (it == 0) Put(a);
        }

        output[0] = outer[0];
    }

    // X15: through a local that a ref argument filled, and through a pointer offset
    [GpuKernel]
    public static void RefAndPointerKernel(int[] output, int[] seed)
    {
        int[] outer = seed;
        int* p = null;
        {
            int[] a = new int[4];
            int[] inner = seed;
            KeepIn(a, ref inner);
            outer = inner;
            fixed (int* q = a)
            {
                p = q + 1;
            }
        }

        output[0] = outer[0] + *p;
    }

    // Not reported: a value parameter given a stack array of its own body
    [GpuDeviceFunction]
    public static int OwnArray(int[] p)
    {
        int[] a = { 1, 2 };
        p = a;
        return p[0];
    }

    // Not reported: uses that stay within the scope of the storage, and indices or lengths taken from a stack array
    [GpuKernel]
    public static void SameScopeKernel(int[] output, int* basePtr)
    {
        int[] a = new int[4];
        int[] b = a;
        scoped Span<int> s = stackalloc int[4];
        scoped Span<int> t = default;
        t = s;
        var holder = new EscapeHolder();
        holder.Field = a;
        {
            scoped Span<int> inner = default;
            inner = s;
            output[1] = inner.Length;
        }

        Span<int> o = output;
        scoped Span<int> w = default;
        int* q = null;
        {
            int[] idx = { 1, 2 };
            w = o.Slice(idx[0], idx.Length);
            q = basePtr + idx[0];
        }

        // The parameter of a local function ends before the stack array it is given
        int Peek(int[] p)
        {
            p = a;
            return p[0];
        }

        int OwnLocal(int[] p)
        {
            int[] own = { 3, 4 };
            p = own;
            return p[0];
        }

        int x = 0;
        x = a[0];
        output[0] = b[0] + t[0] + x + w[0] + *q + holder.Field[0] + Peek(output) + OwnLocal(output);
    }

    [GpuDeviceFunction]
    public static void Shift(ref Span<int> values) => values = values.Slice(1);

    // X13: the stack array of a span is a C++ array as well, so it cannot be reassigned or passed by ref
    [GpuKernel]
    public static void SpanReassignKernel(int[] output)
    {
        Span<int> s = stackalloc int[4];
        s = s.Slice(1);
        Shift(ref s);
        output[0] = s.Length;
    }

    // X16: a collection expression created in an argument, kept by a local function in a captured variable
    [GpuKernel]
    public static void ArgumentStorageLocalFunctionKernel(int[] output, int[] seed)
    {
        int[] outer = seed;

        void Put(int[] v)
        {
            outer = v;
        }

        for (int it = 0; it < 2; it++)
        {
            if (it == 0) Put([11 * (it + 1), 0]);
        }

        output[0] = outer[0];
    }

    // X17: a collection expression created in an argument, kept through a ref argument that outlives it
    [GpuKernel]
    public static void ArgumentStorageRefKernel(int[] output, int[] seed)
    {
        int[] outer = seed;
        for (int it = 0; it < 2; it++)
        {
            if (it == 0) KeepIn([11, 0], ref outer);
        }

        output[0] = outer[0];
    }

    // X18: a pointer stackalloc of an inner block (C# keeps it until the method returns)
    [GpuKernel]
    public static void PointerStackAllocKernel(int[] output)
    {
        int* p = null;
        {
            p = stackalloc int[4];
        }

        output[0] = p[0];
    }

    // X19: a stack array kept through a with expression, on a struct that holds an array and on a ref struct that holds
    // a span
    [GpuKernel]
    public static void WithExpressionKernel(int[] output)
    {
        EscapeHolder outer = default;
        EscapeHolder holder = default;
        scoped EscapeSpanHolder outerSpan = default;
        EscapeSpanHolder spanHolder = default;
        {
            int[] a = new int[4];
            outer = holder with { Field = a };
            Span<int> s = stackalloc int[4];
            outerSpan = spanHolder with { Data = s };
        }

        output[0] = outer.Field[0] + outerSpan.Data[0];
    }

    [GpuDeviceFunction]
    public static int* AtFixed(ref int x)
    {
        fixed (int* p = &x)
        {
            return p;
        }
    }

    [GpuDeviceFunction]
    public static int* AtUnsafe(ref int x) => (int*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref x);

    // X20: a pointer that a callee makes from a ref argument into a stack array
    [GpuKernel]
    public static void PointerFromRefKernel(int[] output)
    {
        int* outer = null;
        int* other = null;
        {
            int[] a = new int[4];
            outer = AtFixed(ref a[0]);
            other = AtUnsafe(ref a[1]);
        }

        output[0] = *outer + *other;
    }

    [GpuDeviceFunction]
    public static int* SamePointer(in int* x) => x;

    // X21: a stack array that is kept through a reference to the pointer or to the span that points into it
    [GpuKernel]
    public static void VariableByReferenceKernel(int[] output)
    {
        int* outer = null;
        Span<int> other = default;
        int kept = 0;
        {
            int[] a = new int[4];
            fixed (int* start = a)
            {
                int* p = start;
                outer = SamePointer(in p);
                // Not reported: an element is a value, and a pointer kept in the block of the array lives as long as it
                kept = *SamePointer(in p);
                int* inner = SamePointer(in p);
                kept += inner[1];
            }

            Span<int> s = a;
            ref Span<int> r = ref s;
            other = r;
        }

        output[0] = outer[0] + other[0] + kept;
    }

    // X22: a reference to an element of a stack array that is returned through a ref local
    [GpuDeviceFunction]
    public static ref int RefLocalToElement()
    {
        int[] a = new int[4];
        ref int r = ref a[0];
        return ref r;
    }

    [GpuDeviceFunction]
    public static void SumTo(int[] values, out int sum) => sum = values[0] + values[1];

    [GpuDeviceFunction]
    public static int* Advance(int* start, in int count) => start + count;

    // X23: not reported: an int that a call with a stack array writes holds no reference to the array
    [GpuDeviceFunction]
    public static int* ValueFromCallWithStackArray(int* start)
    {
        int[] a = [1, 2];
        SumTo(a, out int sum);
        int* next = Advance(start, in sum);
        return next;
    }

    // X24: not reported: the same for the address of the int
    [GpuKernel]
    public static void AddressOfValueFromCallWithStackArrayKernel(int[] output)
    {
        int sum;
        int* kept = null;
        {
            int[] a = [1, 2];
            SumTo(a, out sum);
            kept = &sum;
        }

        output[0] = *kept;
    }

    [GpuDeviceFunction]
    public static void StartOf(int* values, out int* start) => start = values;

    // X25: a pointer into a stack array that a call hands back through an out variable
    [GpuKernel]
    public static void PointerFromOutVariableKernel(int[] output)
    {
        int* outer = null;
        int* other = null;
        {
            int[] a = new int[4];
            fixed (int* p = a)
            {
                StartOf(p, out int* start);
                outer = start;
                StartOf(p, out var next);
                other = next;
            }
        }

        output[0] = *outer + *other;
    }

    [GpuDeviceFunction]
    public static int* AdvanceByPointer(int* start, int* count) => start + *count;

    // X26: not reported: an int beside a pointer into the array holds no reference to the array
    [GpuDeviceFunction]
    public static int* CountBesidePointer(int* start, int form)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            EscapePointerHolder c = new EscapePointerHolder { Start = p, Count = 1 };
            EscapePointerOuter nested = new EscapePointerOuter { Inner = c };
            ref int n = ref c.Count;
            ref EscapePointerHolder r = ref c;
            return form switch
            {
                0 => Advance(start, in c.Count),
                1 => AdvanceByPointer(start, &c.Count),
                2 => Advance(start, in n),
                3 => Advance(start, in r.Count),
                _ => Advance(start, in nested.Inner.Count)
            };
        }
    }

    // Not reported: the same for the int of a value parameter that a local function reads
    [GpuDeviceFunction]
    public static int* CountOfParameter(int* start)
    {
        int* kept = start;
        {
            int[] a = [1, 2];
            fixed (int* p = a)
            {
                Keep(new EscapePointerHolder { Start = p, Count = 1 });
            }
        }

        return kept;

        void Keep(EscapePointerHolder h) => kept = Advance(start, in h.Count);
    }

    [GpuDeviceFunction]
    public static int* PointerTo(in int value)
    {
        fixed (int* p = &value)
        {
            return p;
        }
    }

    // X27: an int of a struct that lives in the array, reached through a pointer, an element or a ref local
    [GpuKernel]
    public static void CountInsideArrayKernel(int[] output)
    {
        int* byPointer = null;
        int* byElement = null;
        int* byRefLocal = null;
        {
            EscapePointerHolder[] a = new EscapePointerHolder[2];
            fixed (EscapePointerHolder* p = a)
            {
                byPointer = &p->Count;
                byElement = PointerTo(in a[0].Count);
                ref EscapePointerHolder r = ref a[1];
                byRefLocal = PointerTo(in r.Count);
            }
        }

        output[0] = *byPointer + *byElement + *byRefLocal;
    }

    [GpuDeviceFunction]
    public static void StartDeep(int* values, out EscapeDeep1 deep)
    {
        deep = default;
        deep.Next.Next.Next.Next.Start = values;
    }

    [GpuDeviceFunction]
    public static int* ReadDeep(in EscapeDeep1 deep) => deep.Next.Next.Next.Next.Start;

    // X28: a pointer five structs deep
    [GpuDeviceFunction]
    public static int* PointerInDeepStruct()
    {
        int[] a = new int[4];
        fixed (int* p = a)
        {
            StartDeep(p, out EscapeDeep1 deep);
            return ReadDeep(in deep);
        }
    }

    // X29: a ref field refers to the element that it is set to
    [GpuKernel]
    public static void RefFieldKernel(int[] output)
    {
        int* outer = null;
        {
            int[] a = new int[4];
            EscapeRefHolder holder = default;
            holder.Value = ref a[0];
            outer = PointerTo(in holder.Value);
        }

        output[0] = *outer;
    }

    // Not reported: an int of the struct that a conditional ref selects
    [GpuDeviceFunction]
    public static int* CountOfConditionalRef(int* start, int form)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            EscapePointerHolder c = new EscapePointerHolder { Start = p, Count = 1 };
            EscapePointerHolder d = new EscapePointerHolder { Start = p, Count = 2 };
            ref EscapePointerHolder r = ref (form == 0 ? ref c : ref d);
            return Advance(start, in r.Count);
        }
    }
}

public unsafe struct EscapePointerHolder
{
    public int* Start;
    public int Count;
}

public struct EscapePointerOuter
{
    public EscapePointerHolder Inner;
}

public struct EscapeDeep1
{
    public EscapeDeep2 Next;
}

public struct EscapeDeep2
{
    public EscapeDeep3 Next;
}

public struct EscapeDeep3
{
    public EscapeDeep4 Next;
}

public struct EscapeDeep4
{
    public EscapeDeep5 Next;
}

public unsafe struct EscapeDeep5
{
    public int* Start;
}

public ref struct EscapeRefHolder
{
    public ref int Value;
}

public ref struct EscapeSpanHolder
{
    public Span<int> Data;
}

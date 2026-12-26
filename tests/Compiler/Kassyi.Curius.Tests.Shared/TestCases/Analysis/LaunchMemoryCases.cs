// Each method of Kept and Refused passes its case as the first argument of Take, the last call of the method;
// LaunchMemoryReferencesTests asks whether the variable lies in memory that the caller passed in
using System;
using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace LaunchMemoryCases;

public struct Box
{
    public int[] Values;

    public int Number;

    public int[] Property { get; set; }

    public void Replace() => Values = new int[4];

    public readonly ref int At(int i) => ref Values[i];

    [UnscopedRef]
    public ref int Own() => ref Number;
}

public struct Counter
{
    public int Number;

    [UnscopedRef]
    public ref int Own() => ref Number;
}

public struct Outer
{
    public Box Inner;
}

public ref struct View
{
    public Span<int> Cells;

    public View(Span<int> cells) => Cells = cells;

    public readonly ref int this[int i] => ref Cells[i];
}

public readonly struct Handle
{
    public static implicit operator int[](Handle handle) => new int[4];
}

public interface IPicker
{
    ref int Pick(int[] values);
}

public interface IStaticPicker
{
    static abstract ref int Pick(int[] values);
}

public static unsafe class Calls
{
    public static readonly int[] Table = new int[4];

    public static void Take(in int x)
    {
    }

    public static void Take(in int* x)
    {
    }

    public static ref int Pick(int[] values, int i) => ref values[i];

    public static ref int PickSpan(Span<int> values, int i) => ref values[i];

    public static ref int PickBox(Box box, int i) => ref box.Values[i];

    public static ref int* PickPointer(int*[] values, int i) => ref values[i];

    public static ref int PickEither(ref int a, ref int b) => ref a;

    public static ref int PickScoped(int[] values, scoped ref int i) => ref values[i];

    public static ref int PickOut(int[] values, out int i)
    {
        i = 0;
        return ref values[0];
    }

    public static Span<int> Part(Span<int> values) => values.Slice(1);

    public static void Fill(out int[] values) => values = new int[4];

    public static void Change(ref int[] values) => values = new int[4];

    public static int Length(int[] values) => values.Length;

    [GpuDeviceFunction]
    public static int Wait(int i)
    {
        Gpu.SyncThreads();
        return i;
    }

    [GpuDeviceFunction]
    public static ref int PickAfterWait(int[] values, int i)
    {
        Gpu.SyncThreads();
        return ref values[i];
    }
}

public static unsafe class Kept
{
    public static void Element(int[] a, int i) => Calls.Take(in a[i]);

    public static void ElementOfASpan(Span<int> a, int i) => Calls.Take(in Calls.PickSpan(a, i));

    public static void Call(int[] a, int i) => Calls.Take(in Calls.Pick(a, a[i]));

    public static void CallWithASpanOfAnArray(int[] a, int i) => Calls.Take(in Calls.PickSpan(a, i));

    public static void CallWithTwoReferences(int[] a, int i) =>
        Calls.Take(in Calls.PickEither(ref a[i], ref a[0]));

    public static void ScopedReferenceToALocal(int[] a, int i) => Calls.Take(in Calls.PickScoped(a, ref i));

    public static void OutLocal(int[] a) => Calls.Take(in Calls.PickOut(a, out int i));

    public static void Shared(int i)
    {
        var shared = new SharedMemory<int>(4);
        Calls.Take(in shared[i]);
    }

    public static void Conditional(int[] a, int[] b, int i) => Calls.Take(in (i > 0 ? ref a[i] : ref b[i]));

    public static void CallWithASplitArgument(int[] a, int i) => Calls.Take(in Calls.Pick(a, Calls.Wait(i)));

    public static void ConditionalWithASplitCondition(int[] a, int[] b, int i) =>
        Calls.Take(in (Calls.Wait(i) > 0 ? ref a[i] : ref b[i]));

    public static void LocalOfASource(int[] a, int i)
    {
        Span<int> s = a;
        s = s.Slice(1);
        Calls.Take(in Calls.PickSpan(s, i));
    }

    public static void ChosenSource(int[] a, int[] b, int i) => Calls.Take(in Calls.Pick(i > 0 ? a : b, i));

    public static void ReturnedSpan(int[] a, int i) => Calls.Take(in Calls.PickSpan(Calls.Part(a), i));

    public static void StructWithSources(int[] a, int i)
    {
        var box = new Box { Values = a };
        box.Number = i;
        Calls.Take(in Calls.PickBox(box, i));
    }

    public static void NestedStructWithSources(int[] a, int i)
    {
        Outer outer = default;
        outer.Inner.Values = a;
        Calls.Take(in Calls.PickBox(outer.Inner, i));
    }

    public static void MemberOfAStruct(Box box, int i) => Calls.Take(in box.At(i));

    public static void IndexerOfARefStruct(int[] a, int i)
    {
        var view = new View(a);
        Calls.Take(in view[i]);
    }

    public static void ReadByAnotherCall(int[] a, int i)
    {
        int n = Calls.Length(a);
        Calls.Take(in Calls.Pick(a, n - i));
    }

    public static void NewArray(int i) => Calls.Take(in Calls.Pick(new int[4], i));

    public static void LocalOfANewArray(int i)
    {
        int[] a = new int[4];
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void ParameterWithANewArray(int[] a, int i)
    {
        if (i > 0)
        {
            a = new int[4];
        }

        Calls.Take(in Calls.Pick(a, i));
    }

    public static void ParameterWrittenLater(int[] a, int i)
    {
        while (i-- > 0)
        {
            Calls.Take(in Calls.Pick(a, i));
            a = new int[4];
        }
    }

    public static void OneOfTwoIsNew(int[] a, int i) => Calls.Take(in Calls.Pick(i > 0 ? a : new int[4], i));

    public static void StructWithANewArray(int i)
    {
        var box = new Box { Values = new int[4] };
        Calls.Take(in Calls.PickBox(box, i));
    }

    public static void StructFieldWithANewArray(Box box, int i)
    {
        box.Values = new int[4];
        Calls.Take(in Calls.PickBox(box, i));
    }

    public static void StructPropertyWithANewArray(Box box, int i)
    {
        box.Property = new int[4];
        Calls.Take(in Calls.PickBox(box, i));
    }
}

public static unsafe class Refused
{
    public static void Local(int i) => Calls.Take(in i);

    public static void CallWithALocal(int[] a, int i) => Calls.Take(in Calls.PickEither(ref a[0], ref i));

    // The managed frame cannot keep a reference to a pointer
    public static void NewArrayOfPointers(int i)
    {
        int*[] a = new int*[4];
        Calls.Take(in Calls.PickPointer(a, i));
    }

    public static void Stack(int i)
    {
        Span<int> s = stackalloc int[4];
        Calls.Take(in Calls.PickSpan(s, i));
    }

    public static void StaticArray(int i) => Calls.Take(in Calls.Pick(Calls.Table, i));

    public static void ConditionalWithALocal(int[] a, int i) => Calls.Take(in (i > 0 ? ref a[i] : ref i));

    public static void PointerElement(int* p, int i) => Calls.Take(in p[i]);

    public static void PointerTarget(int* p) => Calls.Take(in *p);

    public static void WrittenThroughOut(int[] a, int i)
    {
        Calls.Fill(out a);
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void WrittenThroughRef(int[] a, int i)
    {
        Calls.Change(ref a);
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void WrittenThroughARefLocal(int[] a, int i)
    {
        ref int[] alias = ref a;
        alias = new int[4];
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void WrittenByALambda(int[] a, int i)
    {
        Action change = () => a = new int[4];
        change();
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void WrittenByADeconstruction(int[] a, int i)
    {
        (a, i) = (new int[4], 0);
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void WrittenByCoalescing(int[] a, int i)
    {
        a ??= new int[4];
        Calls.Take(in Calls.Pick(a, i));
    }

    public static void Pattern(object o, int i)
    {
        if (o is int[] a)
        {
            Calls.Take(in Calls.Pick(a, i));
        }
    }

    public static void StructThatAMemberChanges(Box box, int i)
    {
        box.Replace();
        Calls.Take(in Calls.PickBox(box, i));
    }

    public static void MemberThatReturnsItsOwnField(Box box) => Calls.Take(in box.Own());

    public static void MemberThatReturnsAFieldOfALocal(int i)
    {
        var counter = new Counter { Number = i };
        Calls.Take(in counter.Own());
    }

    public static void RefStructOfTheStack(int i)
    {
        Span<int> s = stackalloc int[4];
        var view = new View(s);
        Calls.Take(in view[i]);
    }

    public static void OperatorOfTheUser(Handle handle, int i) => Calls.Take(in Calls.Pick(handle, i));

    // The caller gets a copy of the variable
    public static void FunctionThatSuspends(int[] a, int i) => Calls.Take(in Calls.PickAfterWait(a, i));

    public static void ConditionalWithASplitBranch(int[] a, int[] b, int i) =>
        Calls.Take(in (i > 0 ? ref Calls.Pick(a, Calls.Wait(i)) : ref b[i]));

    public static void InterfaceMember(IPicker picker, int[] a) => Calls.Take(in picker.Pick(a));

    public static void StaticInterfaceMember<T>(int[] a) where T : IStaticPicker => Calls.Take(in T.Pick(a));

    // The array is a captured variable there, not an argument of the function that runs
    public static void CapturedByALambda(int[] a, int i)
    {
        Action run = () => Calls.Take(in Calls.Pick(a, i));
        run();
    }

    public static void ParameterOfALambda(int[] a, int i)
    {
        Action<int[]> run = b => Calls.Take(in Calls.Pick(b, i));
        run(new int[4]);
    }
}

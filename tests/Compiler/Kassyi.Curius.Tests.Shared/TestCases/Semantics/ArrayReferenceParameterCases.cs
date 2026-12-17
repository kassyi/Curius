#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace ArrayReferences;

// Kernels whose ref / out array parameters the kernel may or may not assign, for ArrayReferenceParameters
public static class Kernels
{
    // A local function's own parameter of the same name is another variable: the kernel never assigns data
    [GpuKernel]
    public static void ShadowedByLocalFunction(ref int[] data, int[] source)
    {
        Reset(source, source);
        data[0] = 1;

        static void Reset(int[] data, int[] source)
        {
            data = source;
        }
    }

    // A lambda's own parameter of the same name is another variable as well
    [GpuKernel]
    public static void ShadowedByLambda(ref int[] data, int[] source)
    {
        Action<int[]> reset = data => { data = source; };
        reset(source);
        data[0] = 1;
    }

    // A local function without a parameter of that name assigns the kernel's parameter
    [GpuKernel]
    public static void AssignedInLocalFunction(ref int[] data, int[] source)
    {
        Reset();

        void Reset()
        {
            data = source;
        }
    }

    // The null-forgiving operator leaves the target the variable (C# rejects it on the left of a simple assignment,
    // CS8598, but takes it in a deconstruction, a ref or out argument and a ref expression)
    [GpuKernel]
    public static void SuppressedDeconstruction(ref int[]? data, int[] source, int[] other)
    {
        (data!, other) = (source, source);
    }

    [GpuKernel]
    public static void SuppressedRefArgument(ref int[]? data, int[] source)
    {
        Assign(ref data!, source);
    }

    [GpuKernel]
    public static void SuppressedOutArgument(ref int[]? data, int[] source)
    {
        Replace(out data!, source);
    }

    [GpuKernel]
    public static void SuppressedRefLocal(ref int[]? data, int[] source)
    {
        ref int[]? alias = ref (data!);
        alias = source;
    }

    private static void Assign(ref int[]? target, int[] value)
    {
        target = value;
    }

    private static void Replace(out int[]? target, int[] value)
    {
        target = value;
    }

    // One caller variable may be passed for both: read sees what the kernel assigns to assigned
    [GpuKernel]
    public static void ReadBesideAssigned(ref int[] read, ref int[] assigned, int[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    [GpuKernel]
    public static void ReadBesideOut(ref int[] read, out int[] assigned, int[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    // A variable of another type cannot be passed for both
    [GpuKernel]
    public static void ReadBesideOtherType(ref int[] read, ref float[] assigned, float[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    // Neither is assigned, so neither can see an assignment through the other
    [GpuKernel]
    public static void TwoRead(ref int[] first, ref int[] second)
    {
        first[0] = second[0];
    }

    // The caller may pass ref holder.Items for data; a write to another field of the struct leaves Items as it was
    [GpuKernel]
    public static void OtherFieldWritten(ref CountedItems holder, ref int[] data, int[] output)
    {
        holder.Count++;
        output[0] = data[0];
    }

    // The same, for a field of a struct beside the one that holds the array
    [GpuKernel]
    public static void SiblingStructFieldWritten(ref TwoCounted holder, ref int[] data, int[] output)
    {
        holder.Second.Count = 2;
        output[0] = data[0];
    }

    // A write to the field the caller may pass for data, or to a struct on its path, or to the struct, is what data reads
    [GpuKernel]
    public static void PathFieldWritten(ref CountedItems holder, ref int[] data, int[] source, int[] output)
    {
        holder.Items = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void HolderOnPathWritten(ref TwoCounted holder, ref int[] data, CountedItems source, int[] output)
    {
        holder.Second = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void WholeStructWritten(ref CountedItems holder, ref int[] data, CountedItems source, int[] output)
    {
        holder = source;
        output[0] = data[0];
    }

    // A method of the struct may assign Items; the syntax cannot tell
    [GpuKernel]
    public static void MethodOfHolderCalled(ref CountedItems holder, ref int[] data, int[] output)
    {
        holder.Clear();
        output[0] = data[0];
    }

    // A setter, an indexer, a getter that is not readonly, an extension property and a Deconstruct method of the struct
    // run its code, which may assign Items, as a method does
    [GpuKernel]
    public static void PropertyOfHolderSet(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        holder.Wrapped = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void PropertyOfNestedHolderSet(ref OuterWrapped holder, ref int[] data, int[] source, int[] output)
    {
        (holder.Inner).Wrapped = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void PropertyOfHolderDeconstructed(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        (holder.Wrapped, output[1]) = (source, 1);
        output[0] = data[0];
    }

    [GpuKernel]
    public static void RefPropertyOfHolderSet(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        holder.ByReference = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void IndexerOfHolderSet(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        holder[0] = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void WritingGetterOfHolderRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        output[1] = holder.Taken;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void ExtensionPropertyOfHolderSet(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        holder.Extended = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void HolderDeconstructed(ref WrappedItems holder, ref int[] data, int[] output)
    {
        var (first, second) = holder;
        output[0] = data[0] + first + second;
    }

    // The GetEnumerator of a foreach runs code of the struct, and a pointer to the struct or to its field writes it out
    // of sight of the syntax
    [GpuKernel]
    public static void HolderEnumerated(ref WrappedItems holder, ref int[] data, int[] output)
    {
        foreach (var item in holder)
        {
            output[1] += item;
        }

        output[0] = data[0];
    }

    [GpuKernel]
    public static void HolderEnumeratedIntoTuple(ref PairedItems holder, ref int[] data, int[] output)
    {
        foreach (var (first, second) in holder)
        {
            output[1] += first + second;
        }

        output[0] = data[0];
    }

    [GpuKernel]
    public static unsafe void PointerToHolderTaken(ref WrappedItems holder, ref int[] data, int[] source, int[] output)
    {
        fixed (WrappedItems* pointer = &holder)
        {
            pointer->Items = source;
        }

        output[0] = data[0];
    }

    // A getter that reads a writing getter writes as that one does
    [GpuKernel]
    public static void GetterOfWritingGetterRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        output[0] = data[0] + holder.TakenThroughGetter + holder.First;
    }

    // The body of a partial getter is in the other part, which the symbol of a constructed type does not name
    [GpuKernel]
    public static void PartialGetterOfGenericHolderRead(ref PartialItems<int> holder, ref int[] data, int[] output)
    {
        output[0] = data[0] + holder.Taken;
    }

    // A member that an extension adds may write its receiver
    [GpuKernel]
    public static void ExtensionThroughGetterOfHolderRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        output[0] = data[0] + holder.ExtendedThroughGetter;
    }

    // A getter without readonly whose body only reads is a read
    [GpuKernel]
    public static void PlainGettersOfHolderRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        output[0] = data[0] + holder.Count + holder.CountOrZero + holder.Last + holder.CountThroughGetter +
            holder.AutoThroughGetter;
    }

    // An auto-property assigns its own backing field, a readonly getter nothing, and the members of a struct beside the
    // path, or of the array itself, not the field: data stays a value
    [GpuKernel]
    public static void AutoPropertyOfHolderSet(ref WrappedItems holder, ref int[] data, int[] output)
    {
        holder.Auto = 1;
        output[0] = data[0] + holder.Auto;
    }

    [GpuKernel]
    public static void ReadOnlyGetterOfHolderRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        output[0] = data[0] + holder.Wrapped[0] + holder.First;
    }

    [GpuKernel]
    public static void PropertyOfSiblingSet(ref OuterWrapped holder, ref int[] data, int[] output)
    {
        holder.Beside.Doubled = 1;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void ArrayOfHolderRead(ref WrappedItems holder, ref int[] data, int[] output)
    {
        holder.Items[0] = holder.Items.Length;
        output[0] = data[0];
    }

    // A named tuple element is one field under two names: a write through the name the tuple gives it (Items) reaches
    // the field that ArrayFieldPaths spells by its ValueTuple field (Item1); a write to another element does not
    [GpuKernel]
    public static void TupleFieldWritten(ref (int[] Items, int Count) holder, ref int[] data, int[] source, int[] output)
    {
        holder.Items = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void TupleOtherFieldWritten(ref (int[] Items, int Count) holder, ref int[] data, int[] output)
    {
        holder.Count = 1;
        output[0] = data[0];
    }

    // The field the caller may pass for data lies 18 struct fields deep: the walk has no depth limit
    [GpuKernel]
    public static void DeepFieldWritten(ref Deep0 holder, ref int[] data, int[] source, int[] output)
    {
        holder.N.N.N.N.N.N.N.N.N.N.N.N.N.N.N.N.N.N.Items = source;
        output[0] = data[0];
    }

    // A nested named tuple element is named either way at each level, and a write may mix the two spellings
    // (holder.Item1.Items, holder.Inner.Item1 for Item1.Item1)
    [GpuKernel]
    public static void NestedTupleFieldWrittenMixed(ref ((int[] Items, int Count) Inner, int Count) holder, ref int[] data,
        int[] source, int[] output)
    {
        holder.Item1.Items = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void NestedTupleFieldWrittenMixedOther(ref ((int[] Items, int Count) Inner, int Count) holder,
        ref int[] data, int[] source, int[] output)
    {
        holder.Inner.Item1 = source;
        output[0] = data[0];
    }

    // 26 nested named tuples give the array field 2^26 mixes of the two spellings; a write to another element is
    // matched segment by segment, so the mixes are never listed
    [GpuKernel]
    public static void DeepNamedTupleOtherFieldWritten(
        ref ((((((((((((((((((((((((((int[] Items, int Count)
            Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count)
            Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count)
            Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count)
            Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count)
            Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) Inner, int Count) holder,
        ref int[] data, int[] output)
    {
        holder.Count = 1;
        output[0] = data[0];
    }

    // An element past the seventh is one field that ArrayFieldPaths spells through Rest (Rest.Item1 for the eighth),
    // and source names it by its name, by its position or through Rest; each reaches the field the caller may pass
    [GpuKernel]
    public static void EighthTupleFieldWrittenByName(
        ref (int A, int B, int C, int D, int E, int F, int G, (int[] Items, int Count) Eighth) holder, ref int[] data,
        int[] source, int[] output)
    {
        holder.Eighth.Items = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void EighthTupleFieldWrittenByPosition(
        ref (int A, int B, int C, int D, int E, int F, int G, (int[] Items, int Count) Eighth) holder, ref int[] data,
        int[] source, int[] output)
    {
        holder.Item8.Item1 = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void EighthTupleRestWritten(
        ref (int A, int B, int C, int D, int E, int F, int G, (int[] Items, int Count) Eighth) holder, ref int[] data,
        ValueTuple<(int[] Items, int Count)> rest, int[] output)
    {
        holder.Rest = rest;
        output[0] = data[0];
    }

    // The sixteenth element is Rest.Rest.Item2, which source may also spell as Rest.Item9 or by its name
    [GpuKernel]
    public static void SixteenthTupleFieldWrittenThroughRest(
        ref (int A, int B, int C, int D, int E, int F, int G, int H, int I, int J, int K, int L, int M, int N, int O,
            (int[] Items, int Count) Last) holder, ref int[] data, int[] source, int[] output)
    {
        holder.Rest.Item9.Items = source;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void SixteenthTupleFieldWrittenByName(
        ref (int A, int B, int C, int D, int E, int F, int G, int H, int I, int J, int K, int L, int M, int N, int O,
            (int[] Items, int Count) Last) holder, ref int[] data, int[] source, int[] output)
    {
        holder.Last.Items = source;
        output[0] = data[0];
    }

    // A write to another field of the eighth element, or to another element through Rest, leaves the array as it was
    [GpuKernel]
    public static void EighthTupleOtherFieldWritten(
        ref (int A, int B, int C, int D, int E, int F, int G, (int[] Items, int Count) Eighth) holder, ref int[] data,
        int[] output)
    {
        holder.Eighth.Count = 1;
        holder.Rest.Item1.Count = 2;
        output[0] = data[0];
    }

    [GpuKernel]
    public static void SixteenthTupleOtherElementWritten(
        ref (int A, int B, int C, int D, int E, int F, int G, int H, int I, int J, int K, int L, int M, int N, int O,
            (int[] Items, int Count) Last) holder, ref int[] data, int[] output)
    {
        holder.Rest.Item8 = 1;
        holder.Rest.Rest.Item1 = 2;
        holder.Item15 = 3;
        output[0] = data[0];
    }
}

public partial struct CountedItems
{
    public int Count;
    public int[] Items;

    [GpuDeviceFunction]
    public void Clear()
    {
        Count = 0;
    }
}

public struct WrappedItems
{
    public int[] Items;

    public int Auto { get; set; }

    public int[] Wrapped
    {
        readonly get => Items;
        set => Items = value;
    }

    public readonly int First => Items[0];

    [UnscopedRef]
    public ref int[] ByReference => ref Items;

    public int Count => Items.Length;

    public int AutoThroughGetter => Auto;

    public int ExtendedThroughGetter => this.Extended.Length;

    public int CountOrZero
    {
        get
        {
            if (Items == null)
            {
                return 0;
            }

            return this.Items is null ? -1 : (Items).Length;
        }
    }

    public int Last => Items[Items.Length - 1];

    public int CountThroughGetter => -this.Count + Auto;

    public int TakenThroughGetter => Count + (this).Taken;

    public Enumerator GetEnumerator() => new Enumerator();

    public struct Enumerator
    {
        public int Current => 0;

        public bool MoveNext() => false;
    }

    public int Taken
    {
        get
        {
            Items = null!;
            return 1;
        }
    }

    public int[] this[int index]
    {
        readonly get => Items;
        set => Items = value;
    }

    public void Deconstruct(out int first, out int second)
    {
        first = second = 1;
        Items = null!;
    }
}

public partial struct PartialItems<T>
{
    public int[] Items;
    public int[] Other;
    public T Tag;

    public partial int Taken { get; }
}

public partial struct PartialItems<T>
{
    public partial int Taken
    {
        get
        {
            Items = Other;
            return 1;
        }
    }
}

public struct PairedItems
{
    public int[] Items;

    public Enumerator GetEnumerator() => new Enumerator();

    public struct Enumerator
    {
        public (int, int) Current => (0, 0);

        public bool MoveNext() => false;
    }
}

public static class WrappedItemsExtensions
{
    extension(ref WrappedItems holder)
    {
        public int[] Extended
        {
            get => holder.Items;
            set => holder.Items = value;
        }
    }
}

public struct Doubling
{
    public int Value;

    public int Doubled
    {
        readonly get => Value;
        set => Value = value * 2;
    }
}

public struct OuterWrapped
{
    public WrappedItems Inner;
    public Doubling Beside;
}

public struct TwoCounted
{
    public CountedItems First;
    public CountedItems Second;
}

public struct Deep0
{
    public Deep1 N;
}

public struct Deep1
{
    public Deep2 N;
}

public struct Deep2
{
    public Deep3 N;
}

public struct Deep3
{
    public Deep4 N;
}

public struct Deep4
{
    public Deep5 N;
}

public struct Deep5
{
    public Deep6 N;
}

public struct Deep6
{
    public Deep7 N;
}

public struct Deep7
{
    public Deep8 N;
}

public struct Deep8
{
    public Deep9 N;
}

public struct Deep9
{
    public Deep10 N;
}

public struct Deep10
{
    public Deep11 N;
}

public struct Deep11
{
    public Deep12 N;
}

public struct Deep12
{
    public Deep13 N;
}

public struct Deep13
{
    public Deep14 N;
}

public struct Deep14
{
    public Deep15 N;
}

public struct Deep15
{
    public Deep16 N;
}

public struct Deep16
{
    public Deep17 N;
}

public struct Deep17
{
    public Deep18 N;
}

public struct Deep18
{
    public int[] Items;
}

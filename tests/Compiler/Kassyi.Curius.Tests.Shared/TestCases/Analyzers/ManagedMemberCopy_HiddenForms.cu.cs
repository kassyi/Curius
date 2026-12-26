using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace MemberCopyForms;

public partial struct Money
{
    public int Cents;

    [GpuOperatorMacro(typeof(Money), nameof(Add))]
    public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;

    [GpuDeviceFunction]
    public static int Twice(int value)
    {
        Money c = default;
        c = new Money { Cents = value } + new Money { Cents = value };
        return c.Cents;
    }
}

public partial struct Wide
{
    public int V;
    public static implicit operator Wide(int v) => new Wide { V = Money.Twice(v) };
    public static implicit operator int(Wide w) => Money.Twice(w.V);
    public void Deconstruct(out int a, out int b) => a = b = Money.Twice(V);
}

public partial struct Pair
{
    public int V;
    public void Deconstruct(out int a, out int b) => a = b = V;
}

public partial struct Narrow
{
    public int V;
    public static explicit operator short(Narrow n) => (short)n.V;
    public static explicit operator checked short(Narrow n) => (short)Money.Twice(n.V);
}

public partial struct CountedList
{
    public int V;
    public int Length => Money.Twice(V);
    public int this[int index] => index;
    public int Slice(int start, int length) => length;
}

public partial struct IndexedList
{
    public int V;
    public int Length => V;
    public int this[int index] => Money.Twice(index);
    public int Slice(int start, int length) => length;
}

public partial struct SlicedList
{
    public int V;
    public int Length => V;
    public int this[int index] => index;
    public int Slice(int start, int length) => Money.Twice(length);
}

public interface IPrice
{
    int Price { get; }
}

public interface ITagged : IPrice
{
    int Tag { get; }
}

public partial struct Item : ITagged
{
    public int V;
    public int Tag => V;
    public int Price => Money.Twice(V);
}

public partial struct Named
{
    public int V;
    public override int GetHashCode() => Money.Twice(V);
}

public partial struct Convertible : IPrice
{
    public int V;
    public int Price => V;
    public static implicit operator int(Convertible c) => Money.Twice(c.V);
}

public partial struct Truth
{
    public int V;
    public static bool operator true(Truth t) => Money.Twice(t.V) != 0;
    public static bool operator false(Truth t) => Money.Twice(t.V) == 0;
    public static Truth operator ==(Truth left, Truth right) => left;
    public static Truth operator !=(Truth left, Truth right) => left;
}

public partial struct Demanded
{
    public int V;
    public required int Price { get => Money.Twice(V); set => V = value; }
}

public partial struct Later : IDisposable
{
    public int V;

    public void Dispose()
    {
        async Task Wait() => await Task.CompletedTask;
        V = Money.Twice(V);
    }
}

public partial struct Fresh
{
    public int V;
    public Fresh() => V = Money.Twice(4);
}

public partial struct Maker<T> where T : struct
{
    public T Made => new T();
}

public partial struct MakerOfMaker<T> where T : struct
{
    public Maker<T> Inner;
    public T Made => Inner.Made;
}

public static class Factory
{
    public static T New<T>() where T : new() => new T();
    public static T Raw<T>() where T : unmanaged => new T();
    public static int Keep<T>(T item) => 1;
}

public ref struct Total
{
    public Span<float> Values;
    public float Sum => Values.AsStackEnumerable().Sum();
}

public static class Shop<T> where T : struct, IPrice
{
    public static int Tag(T item) => 1;
}

public partial struct Box<T> where T : struct, IPrice
{
    public T Inner;
    public Box(int seed) => Inner = default;
    public int Total => 1;
    public int this[int index] => index;
    public static implicit operator int(Box<T> box) => 1;
    public struct Nested
    {
        public int Total => 1;
    }
}

public static class Shop
{
    public static int Through<T, TBase>(T item) where T : struct, TBase where TBase : IPrice => 1;
    public static int Price<T>(T item) where T : struct, IPrice => 1;
    public static int Tag<T>(T item) where T : struct, ITagged => 1;
    public static int Any<T>(T item) where T : struct => 1;
}

public static partial class Kernels
{
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Reported(int[] log)
    {
        Wide wide = default;
        Wide? maybe = wide;
        Pair pair = default;
        Item item = default;
        CountedList counted = default;
        IndexedList indexed = default;
        SlicedList sliced = default;
        (Narrow, int) narrows = default;
        Truth truth = default;
        Demanded demanded = default;
        Span<(int, int)> pairs = stackalloc (int, int)[2];
        Span<Wide> wides = stackalloc Wide[2];
        Wide target;
        int other;
        long coalesced = maybe ?? 1L; // form: coalesce
        if (wide is (1, 2)) { } // form: positional pattern
        if (counted is [1, ..]) { } // form: length of a list pattern
        if (indexed is [1, ..]) { } // form: element of a list pattern
        if (sliced is [.. var rest]) { } // form: slice pattern
        log[0] = counted[^1]; // form: length of an index
        log[0] = indexed[^1]; // form: element of an index
        log[0] = counted[1..2]; // form: length of a range
        log[0] = sliced[1..2]; // form: slice of a range
        log[0] = Shop.Price(item); // form: constraint of a method
        log[0] = Shop.Tag(item); // form: constraint that inherits
        log[0] = Shop<Item>.Tag(item); // form: constraint of a type
        foreach ((Wide, int) each in pairs) { } // form: tuple element of foreach
        foreach (var (a, b) in wides) { } // form: deconstruction in foreach
        (target, other) = (3, 4); // form: conversion in a deconstruction
        (target, other) = pair; // form: conversion after a Deconstruct
        var ((c, d), e) = (wide, 5); // form: nested deconstruction
        var narrowed = checked(((short, int))narrows); // form: checked conversion
        object boxed = new Named(); // form: boxed override
        var same = (truth, 1) == (truth, 1); // form: truth of a tuple comparison
        log[0] = demanded.Price; // form: required property
        using var later = new Later(); // form: async local function
        Box<Item> box = default;
        log[0] = new Box<Item>(1).Inner.V; // form: constraint of a constructor
        log[0] = box.Total; // form: constraint of a property
        log[0] = box[0]; // form: constraint of an indexer
        log[0] = box; // form: constraint of a conversion
        log[0] = default(Box<Item>.Nested).Total; // form: constraint of an outer type
        log[0] = Shop.Through<Item, IPrice>(item); // form: constraint that is a type parameter
        log[0] = Local(item); // form: constraint of a local function
        log[0] = Factory.New<Fresh>().V; // form: new under a constructor constraint
        log[0] = Factory.Raw<Fresh>().V; // form: new under an unmanaged constraint
        log[0] = default(Maker<Fresh>).Made.V; // form: new in a property
        log[0] = default(MakerOfMaker<Fresh>).Made.V; // form: new behind another generic type
        log[0] = Made<Fresh>().V; // form: new in a local function
        static T Made<T>() where T : struct => new T();
        static int Local<T>(T value) where T : struct, IPrice => 1;
    }

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void NotReported(int[] log)
    {
        Item item = default;
        log[0] = Shop.Any(item) + Shop.Price(new Convertible());
        IPrice price = new Convertible();
        Span<float> values = stackalloc float[4];
        log[1] = (int)new Total { Values = values }.Sum;
        log[2] = new Box<Convertible>(1).Total;
        Fresh? none = null;
        SharedMemory<Fresh> shared = new(4);
        log[4] = none.HasValue ? 1 : Factory.Keep(shared[0]);
        log[5] = Factory.New<Wide>().V + Factory.Raw<int>();
        foreach (var wide in Yielded())
        {
            log[3] = wide.V;
        }
    }

    // A yield converts nothing
    [GpuDeviceFunction]
    public static IEnumerable<Wide> Yielded()
    {
        yield return new Wide { V = 1 };
    }
}

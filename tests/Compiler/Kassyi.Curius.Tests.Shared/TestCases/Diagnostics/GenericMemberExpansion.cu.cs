#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// The members of a generic struct that name another construction of it. Every C# declaration here is valid. The structs
// under "Finite" make a finite set of constructions, so the launcher can name each one; the structs under "Endless" name
// a larger construction for each construction, and C++ would need a type of its own for every one of them

public struct ShapeBox<T>
{
    public T V;
}

public struct ShapeSecondBox<T>
{
    public T V;
}

// Does not use its type argument
public struct ShapeTag<T>
{
    public int Z;
}

// Uses its type argument through another struct
public struct ShapeCarrier<T>
{
    public int Z;
    public ShapeBox<T> B;
}

// Names its type argument but holds nothing of it
public struct ShapeDead<T>
{
    public int Z;
    public ShapeTag<T> B;
}

// ---- Finite ----

public struct FinitePropertyOfSelf<T>
{
    public int X;
    public FinitePropertyOfSelf<T> Same => default;
}

public struct FiniteConstantArgument<T>
{
    public int X;
    public FiniteConstantArgument<ShapeBox<int>>[] Next;
}

public struct FiniteSwap<T, U>
{
    public int X;
    public FiniteSwap<U, T>[] Next;
}

public struct FiniteUnusedArgument<T>
{
    public int X;
    public ShapeTag<FiniteUnusedArgument<FiniteUnusedArgument<T>>>[] Next;
}

public unsafe struct FinitePointer<T>
    where T : unmanaged
{
    public int X;
    public FinitePointer<T>* Next;
    public ShapeTag<FinitePointer<FinitePointer<T>>>* Unused;
    public T** Indirect;
}

public struct FiniteStatic<T>
{
    public int X;
    public static FiniteStatic<FiniteStatic<T>>[]? Next;

    public static FiniteStatic<FiniteStatic<T>> Make() => default;
}

public struct FiniteNonGrowingArgument
{
    public int X;
    public ShapeBox<FiniteNonGrowingArgument>[] Next;
}

public struct FiniteLateDead<T>
{
    public int X;
    public ShapeDead<FiniteLateDead<T[]>>[] Next;
}

public struct FiniteArrayOfOtherStruct<T>
{
    public int X;
    public ShapeBox<T[]>[] Next;
}

public struct FiniteMemoryOfConstant<T>
{
    public int X;
    public Memory<FiniteMemoryOfConstant<int>> Next;
}

// ---- Endless ----

public struct EndlessArray<T>
{
    public int X;
    public EndlessArray<EndlessArray<T>>[] Next;
}

public struct EndlessMemory<T>
{
    public int X;
    public Memory<EndlessMemory<EndlessMemory<T>>> Next;
}

public struct EndlessReadOnlyMemory<T>
{
    public int X;
    public ReadOnlyMemory<EndlessReadOnlyMemory<T[]>> Next;
}

public struct EndlessJagged<T>
{
    public int X;
    public EndlessJagged<T[]>[] Next;
}

public struct EndlessMutualFirst<T>
{
    public int X;
    public EndlessMutualSecond<(T, T)>[] Next;
}

public struct EndlessMutualSecond<T>
{
    public int Y;
    public EndlessMutualFirst<T>[] Back;
}

public struct EndlessTwoArguments<T, U>
{
    public int X;
    public EndlessTwoArguments<ShapeBox<T>, ShapeSecondBox<T>>[] Next;
}

public struct EndlessSwapGrow<T, U>
{
    public int X;
    public EndlessSwapGrow<U, ShapeBox<T>>[] Next;
}

public static class EndlessContainer<T>
{
    public struct Inner
    {
        public int X;
        public EndlessContainer<T[]>.Inner[] Next;
    }
}

public unsafe struct EndlessPointer<T>
    where T : unmanaged
{
    public int X;
    public EndlessPointer<EndlessPointer<T>>* Next;
}

public struct EndlessProperty<T>
{
    public int X;
    public EndlessProperty<EndlessProperty<T>> Up => default;
}

public struct EndlessIndexerType<T>
{
    public int X;
    public EndlessIndexerType<EndlessIndexerType<T>> this[int i] => default;
}

public struct EndlessIndexerArgument<T>
{
    public int X;
    public int this[EndlessIndexerArgument<EndlessIndexerArgument<T>>[] i] => 1;
}

public struct EndlessThroughOtherStruct<T>
{
    public int X;
    public ShapeCarrier<EndlessThroughOtherStruct<T[]>>[] Next;
}

public struct EndlessTuple<T>
{
    public int X;
    public (int, EndlessTuple<EndlessTuple<T>>)[] Next;
}

public struct EndlessNullableArray<T>
    where T : struct
{
    public int X;
    public EndlessNullableArray<EndlessNullableArray<T>>?[] Next;
}

public struct EndlessHeld<T>
{
    public int X;
    public EndlessHeld<EndlessHeld<T>>[] Next;
}

// Finite itself; the endless struct is the one it holds
public struct HoldsEndless
{
    public int X;
    public EndlessHeld<int>[] Held;
}

public struct EndlessUnaligned<T>
{
    public int X;
    public EndlessUnaligned<T[]>[] Next;

    public int Add(int a)
    {
        X += a;
        return X;
    }
}

public partial struct UnalignedMember
{
    public int X;

    // The isolation of the receiver reads the members that it holds, this one included
    public EndlessUnaligned<int> Held;

    [GpuDeviceFunction]
    public int Use(EndlessUnaligned<int> g)
    {
        X += g.X;
        return X;
    }
}

// A delegate type argument is not a member of the struct, but a walk over the type arguments meets it
public struct EndlessDelegate<T>
{
    public int X;
    public Func<EndlessDelegate<EndlessDelegate<T>>, int> Next;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedHolder
{
    public byte B;
    public UnalignedMember Member;
}

public static unsafe partial class GenericMemberExpansionKernels
{
    // The launcher names every construction of each parameter
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FiniteKernel(
        int[] o,
        FinitePropertyOfSelf<int> a,
        FinitePropertyOfSelf<long> b,
        FiniteConstantArgument<int> c,
        FiniteSwap<int, long> d,
        FiniteUnusedArgument<int> e,
        FinitePointer<int> f,
        FiniteStatic<int> g,
        FiniteNonGrowingArgument h,
        FiniteLateDead<int> i,
        FiniteArrayOfOtherStruct<int> j,
        FiniteMemoryOfConstant<float> k)
    {
        o[0] = a.X + b.X + c.X + d.X + e.X + f.X + g.X + h.X + i.X + j.X + k.X;
    }

    // The launcher is not written for any of these: the members are reported, and the build shows nothing else
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void EndlessKernel(
        int[] o,
        EndlessArray<int> a,
        EndlessMemory<int> b,
        EndlessReadOnlyMemory<int> c,
        EndlessJagged<int> d,
        EndlessMutualFirst<int> e,
        EndlessTwoArguments<int, long> f,
        EndlessSwapGrow<int, long> g,
        EndlessContainer<int>.Inner h,
        EndlessPointer<int> i,
        EndlessProperty<int> j,
        EndlessIndexerType<int> k,
        EndlessIndexerArgument<int> l,
        EndlessThroughOtherStruct<int> m,
        EndlessTuple<int> n,
        EndlessNullableArray<int> p,
        HoldsEndless q,
        UnalignedHolder[] r,
        EndlessUnaligned<int> s)
    {
        o[0] = a.X + b.X + c.X + d.X + e.X + f.X + g.X + h.X + i.X + j.X + k.X + l.X + m.X + n.X + p.X + q.X + s.X +
               r[0].Member.Use(s);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DelegateKernel(int[] o)
    {
        var h = new EndlessDelegate<int> { X = 3 };
        o[0] = h.X;
    }

    // The kernel takes no endless struct, so it is launched and its body is analyzed: the call on the unaligned
    // member reads the fields of the receiver and of the argument
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnalignedKernel(int[] o)
    {
        var r = new UnalignedHolder[1];
        var s = new EndlessUnaligned<int>();
        o[0] = r[0].Member.Use(s);
    }
}

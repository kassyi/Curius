using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct TruthLayer<T>
{
    public T Inner;
}

// The operator of TruthGrow<T> tests TruthGrow<TruthLayer<T>>, whose operator tests a larger construction again
public struct TruthGrow<T>
{
    public int N;

    public static bool operator true(TruthGrow<T> g) => g.N > 1 && (Next(g) ? true : false);

    public static bool operator false(TruthGrow<T> g) => g.N <= 1;

    public static TruthGrow<TruthLayer<T>> Next(TruthGrow<T> g) => new TruthGrow<TruthLayer<T>> { N = g.N - 1 };
}

// The same growth through a second struct: TruthLeft<T> tests TruthRight<TruthLayer<T>>, which tests TruthLeft<T>
public struct TruthLeft<T>
{
    public int N;

    public static bool operator true(TruthLeft<T> l) => l.N > 1 && (new TruthRight<TruthLayer<T>> { N = l.N - 1 } ? true : false);

    public static bool operator false(TruthLeft<T> l) => l.N <= 1;
}

public struct TruthRight<U>
{
    public int N;

    public static bool operator true(TruthRight<U> r) => r.N > 1 && (new TruthLeft<U> { N = r.N - 1 } ? true : false);

    public static bool operator false(TruthRight<U> r) => r.N <= 1;
}

// Two constructions that a body tests with constant type arguments: both are emitted
public struct TruthFlat<T>
{
    public int N;

    public static bool operator true(TruthFlat<T> f) => f.N > 0;

    public static bool operator false(TruthFlat<T> f) => f.N <= 0;
}

public static partial class GenericTruthExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void GrowKernel(int[] d)
    {
        var g = new TruthGrow<int> { N = d[0] };
        d[1] = g ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MutualKernel(int[] d)
    {
        var l = new TruthLeft<int> { N = d[0] };
        d[1] = l ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FlatKernel(int[] d)
    {
        var a = new TruthFlat<int> { N = d[0] };
        var b = new TruthFlat<TruthLayer<int>> { N = d[0] };
        d[1] = (a ? 1 : 0) + (b ? 1 : 0);
    }
}

// operator true is finite; operator false, which no condition tests and which is not emitted, calls a member of a
// larger construction: two constructions that a kernel tests with constant type arguments are both emitted
public struct TruthUntestedFalse<T>
{
    public int N;

    public static bool operator true(TruthUntestedFalse<T> u) => u.N > 0;

    public static bool operator false(TruthUntestedFalse<T> u) => TruthUntestedFalse<TruthLayer<T>>.HostFalse();

    public static bool HostFalse() => false;
}

public static partial class GenericTruthExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UntestedFalseKernel(int[] d)
    {
        var a = new TruthUntestedFalse<int> { N = d[0] };
        var b = new TruthUntestedFalse<TruthLayer<int>> { N = d[0] };
        d[1] = (a ? 1 : 0) + (b ? 1 : 0);
    }
}

// TruthChain<T> tests TruthChainEnd<TruthLayer<T>>, whose operator true is finite; only the operator false of
// TruthChainEnd<U>, which no condition tests, names TruthChain<U> again
public struct TruthChain<T>
{
    public int N;

    public static bool operator true(TruthChain<T> c) => new TruthChainEnd<TruthLayer<T>> { N = c.N } ? true : false;

    public static bool operator false(TruthChain<T> c) => c.N <= 0;

    public static bool HostFalse() => false;
}

public struct TruthChainEnd<U>
{
    public int N;

    public static bool operator true(TruthChainEnd<U> e) => e.N > 0;

    public static bool operator false(TruthChainEnd<U> e) => TruthChain<U>.HostFalse();
}

public static partial class GenericTruthExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FiniteChainKernel(int[] d)
    {
        var a = new TruthChain<int> { N = d[0] };
        var b = new TruthChain<TruthLayer<int>> { N = d[0] };
        d[1] = (a ? 1 : 0) + (b ? 1 : 0);
    }
}

// The getter of TruthMember<U> closes the cycle: nothing calls it, but the definition of the struct writes it
public struct TruthOwner<T>
{
    public int N;

    public static bool operator true(TruthOwner<T> o) => new TruthMember<TruthLayer<T>>(o.N).N > 0;

    public static bool operator false(TruthOwner<T> o) => o.N <= 0;
}

public struct TruthMember<U>
{
    public int N;

    public TruthMember(int n) => N = n;

    public int Unused => new TruthOwner<U> { N = N } ? 1 : 0;
}

public static partial class GenericTruthExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnusedGetterKernel(int[] d)
    {
        var o = new TruthOwner<int> { N = d[0] };
        d[1] = o ? 1 : 0;
    }
}

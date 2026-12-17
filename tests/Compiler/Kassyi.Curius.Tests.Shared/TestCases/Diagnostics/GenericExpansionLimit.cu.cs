using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct LimitLayer<T>
{
    public T Inner;
}

public struct LimitOther<T>
{
    public T Inner;
}

// The operator reads a field of default(LimitMember<...>): no call leads to the getter, which the definition writes
public struct LimitOwner<T>
{
    public int N;

    public static bool operator true(LimitOwner<T> o) => default(LimitMember<LimitLayer<T>>).N > o.N;

    public static bool operator false(LimitOwner<T> o) => o.N <= 0;
}

public struct LimitMember<U>
{
    public int N;

    public int Unused => new LimitOwner<U> { N = N } ? 1 : 0;
}

// No type argument holds the earlier one at its place: LimitPair<L<int>, O<int>> after LimitPair<int, int> does, the
// next one (L<O<int>>, O<L<int>>) does not
public struct LimitPair<A, B>
{
    public int N;

    public static bool operator true(LimitPair<A, B> p) =>
        p.N > 1 && (new LimitPair<LimitLayer<B>, LimitOther<A>> { N = p.N - 1 } ? true : false);

    public static bool operator false(LimitPair<A, B> p) => p.N <= 1;
}

// The expansion branches at every turn
public struct LimitFork<A, B>
{
    public int N;

    public static bool operator true(LimitFork<A, B> f) =>
        (new LimitFork<LimitLayer<B>, LimitOther<A>> { N = f.N } ? f.N > 1 : false) ||
        (new LimitFork<LimitOther<B>, LimitLayer<A>> { N = f.N } ? f.N > 2 : false);

    public static bool operator false(LimitFork<A, B> f) => f.N <= 1;
}

// The same exchange in a constructor
public struct LimitCreate<A, B>
{
    public int N;

    public LimitCreate(int n)
    {
        N = n;
        if (n > 0)
        {
            N += new LimitCreate<LimitLayer<B>, LimitOther<A>>(n - 1).N;
        }
    }
}

// Finite: only the operator false of LimitFiniteEnd, which no condition tests, names LimitFinite again
public struct LimitFinite<T>
{
    public int N;

    public int P => new LimitFiniteEnd<LimitLayer<T>> { N = N }.N;

    public static bool HostFalse() => false;
}

public struct LimitFiniteEnd<U>
{
    public int N;

    public static bool operator true(LimitFiniteEnd<U> e) => e.N > 0;

    public static bool operator false(LimitFiniteEnd<U> e) => LimitFinite<U>.HostFalse();
}

public static partial class GenericExpansionLimitKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OwnerKernel(int[] d)
    {
        var o = new LimitOwner<int> { N = d[0] };
        d[1] = o ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PairKernel(int[] d)
    {
        var p = new LimitPair<int, int> { N = d[0] };
        d[1] = p ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ForkKernel(int[] d)
    {
        var f = new LimitFork<int, int> { N = d[0] };
        d[1] = f ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void CreateKernel(int[] d)
    {
        d[1] = new LimitCreate<int, int>(d[0]).N;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FiniteKernel(int[] d)
    {
        var a = new LimitFinite<int> { N = d[0] };
        var b = new LimitFinite<LimitLayer<int>> { N = d[0] };
        d[1] = a.P + b.P;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void LocalKernel(int[] d)
    {
        d[1] = new LimitLocal<int> { N = d[0] }.P;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void TupleKernel(int[] d)
    {
        d[1] = new LimitTuple<int, int> { N = d[0] }.P;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void SignatureKernel(int[] d)
    {
        d[1] = new LimitSignature<int, int> { N = d[0] }.N;
    }
}

// The definition of each construction declares a local of the next one
public struct LimitLocal<T>
{
    public int N;

    public int P
    {
        get
        {
            var next = default(LimitLocal<LimitLayer<T>>);
            return next.N + N;
        }
    }
}

// The same with type arguments that double at every turn
public struct LimitTuple<A, B>
{
    public int N;

    public int P
    {
        get
        {
            var next = default(LimitTuple<(A, B), (B, A)>);
            return next.N + N;
        }
    }
}

// The definition names the next construction in a signature
public struct LimitSignature<A, B>
{
    public int N;

    public int this[LimitSignature<LimitLayer<B>, LimitOther<A>> index] => N;
}

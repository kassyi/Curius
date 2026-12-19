using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct WrittenLayer<T>
{
    public T Inner;
}

public struct WrittenOther<T>
{
    public T Inner;
}

// The getter names two larger constructions
public struct WrittenLocalFork<T>
{
    public int N;

    public int P
    {
        get
        {
            var first = default(WrittenLocalFork<WrittenLayer<T>>);
            var second = default(WrittenLocalFork<WrittenOther<T>>);
            return first.N + second.N + N;
        }
    }
}

// The Dispose disposes a larger construction
public struct WrittenDispose<T> : IDisposable
{
    public int N;

    public void Dispose()
    {
        using var next = new WrittenDispose<WrittenLayer<T>> { N = 1 };
    }
}

// The Dispose disposes two larger constructions
public struct WrittenDisposeFork<T> : IDisposable
{
    public int N;

    public void Dispose()
    {
        using var first = new WrittenDisposeFork<WrittenLayer<T>> { N = 1 };
        using var second = new WrittenDisposeFork<WrittenOther<T>> { N = 2 };
    }
}

public static partial class GenericExpansionLimitInDefinitionsKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void LocalForkKernel(int[] d)
    {
        d[1] = new WrittenLocalFork<int> { N = d[0] }.P;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DisposeKernel(int[] d)
    {
        using var resource = new WrittenDispose<int> { N = d[0] };
        d[1] = resource.N;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DisposeForkKernel(int[] d)
    {
        using var resource = new WrittenDisposeFork<int> { N = d[0] };
        d[1] = resource.N;
    }
}

// The constructor takes a larger construction
public struct WrittenParameter<T>
{
    public int N;

    public WrittenParameter(WrittenParameter<WrittenLayer<T>> next)
    {
        N = 1;
    }
}

// The constructor takes two larger constructions
public struct WrittenParameterFork<T>
{
    public int N;

    public WrittenParameterFork(WrittenParameterFork<WrittenLayer<T>> a, WrittenParameterFork<WrittenOther<T>> b)
    {
        N = 1;
    }
}

// The primary constructor does
public struct WrittenPrimary<T>(WrittenPrimary<WrittenLayer<T>> a, WrittenPrimary<WrittenOther<T>> b)
{
    public int N = 1;
}

public static partial class GenericExpansionLimitInSignaturesKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ParameterKernel(int[] d)
    {
        d[1] = default(WrittenParameter<int>).N;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ParameterForkKernel(int[] d)
    {
        d[1] = default(WrittenParameterFork<int>).N;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PrimaryKernel(int[] d)
    {
        d[1] = default(WrittenPrimary<int>).N;
    }
}

// Each turn doubles the types that the construction names
public struct WrittenDouble<T>
{
    public int N;

    public WrittenDouble(WrittenDouble<(T, T)> next)
    {
        N = 1;
    }
}

public static partial class GenericExpansionLimitByDoublingKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DoublingKernel(int[] d)
    {
        d[1] = default(WrittenDouble<int>).N;
    }
}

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

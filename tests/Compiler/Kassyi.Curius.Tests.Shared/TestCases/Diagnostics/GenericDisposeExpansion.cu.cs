using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A using statement runs Dispose on the device. Two structs whose Dispose creates and disposes a larger construction of the
// other make an endless row of constructions, although no struct names a larger construction of itself

public struct DisposeFirst<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeSecond<T>())
        {
            X = next.X;
        }
    }
}

public struct DisposeSecond<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeFirst<DisposeSecond<T>>())
        {
            X = next.X;
        }
    }
}

public struct DisposeRingFirst<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeRingSecond<T>())
        {
            X = next.X;
        }
    }
}

public struct DisposeRingSecond<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeRingThird<T>())
        {
            X = next.X;
        }
    }
}

public struct DisposeRingThird<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeRingFirst<DisposeRingSecond<T>>())
        {
            X = next.X;
        }
    }
}

public struct DisposeUnsyncedFirst<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeUnsyncedSecond<T>())
        {
            X = next.X;
        }
    }
}

public struct DisposeUnsyncedSecond<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeUnsyncedFirst<DisposeUnsyncedSecond<T>>())
        {
            X = next.X;
        }
    }
}

// The constructions end: the second struct disposes a constant construction
public struct DisposeFiniteFirst<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        using (var next = new DisposeFiniteSecond<int>())
        {
            X = next.X;
        }
    }
}

public struct DisposeFiniteSecond<T> : IDisposable
{
    public int X;

    public void Dispose()
    {
        X = 5;
    }
}

public static partial class GenericDisposeExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void TwoStructsKernel(int[] o)
    {
        using (var d = new DisposeFirst<int>())
        {
            o[0] = 1;
        }

        Gpu.SyncThreads();
        o[1] = 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RingOfThreeKernel(int[] o)
    {
        using (var d = new DisposeRingFirst<int>())
        {
            o[0] = 1;
        }

        Gpu.SyncThreads();
        o[1] = 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithoutBarrierKernel(int[] o)
    {
        using (var d = new DisposeUnsyncedFirst<int>())
        {
            o[0] = 1;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FiniteKernel(int[] o)
    {
        using (var d = new DisposeFiniteFirst<DisposeFiniteSecond<DisposeFiniteFirst<int>>>())
        {
            o[0] = 1;
        }

        using (var d = new DisposeFiniteFirst<int>())
        {
            o[0] = 1;
        }

        Gpu.SyncThreads();
        o[1] = 2;
    }
}

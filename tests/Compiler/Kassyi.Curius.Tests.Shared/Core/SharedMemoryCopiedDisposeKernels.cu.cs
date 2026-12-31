// ReSharper disable All
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// <see cref="SharedGenericResource{T}"/> whose <c>Dispose</c> also expands an operator macro, so that the managed path
/// runs a copy of it: the copy needs the type-key scope of the closed struct too.
/// </summary>
public partial struct SharedCopiedResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;

    public void Dispose()
    {
        MemberCopyValue a = default;
        a.V = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
        MemberCopyValue zero = default;
        MemberCopyValue c = default;
        c = a + zero;
        Output[Lane] = c.V;
    }
}

/// <summary><see cref="SharedCopiedResource{T}"/> as a ref struct.</summary>
public ref partial struct SharedCopiedRefResource<T> where T : unmanaged
{
    public int Lane;
    public int Write;
    public Span<int> Output;

    public void Dispose()
    {
        MemberCopyValue a = default;
        a.V = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
        MemberCopyValue zero = default;
        MemberCopyValue c = default;
        c = a + zero;
        Output[Lane] = c.V;
    }
}

/// <summary>
/// A property that declares shared memory and expands an operator macro, and a <c>Dispose</c> that reads it by its name
/// alone.
/// </summary>
public partial struct SharedCopiedPropertyResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;

    public int Value
    {
        get
        {
            MemberCopyValue a = default;
            a.V = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
            MemberCopyValue zero = default;
            MemberCopyValue c = default;
            c = a + zero;
            return c.V;
        }
    }

    public void Dispose() => Output[Lane] = Value;
}

/// <summary>
/// A resource whose <c>Dispose</c> disposes one of another closed type before it uses shared memory of its own.
/// </summary>
public partial struct SharedCopiedOuterResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;
    public int[] Inner;

    public void Dispose()
    {
        using (new SharedCopiedResource<long> { Lane = Lane, Write = 300 + Lane, Output = Inner })
        {
        }

        MemberCopyValue a = default;
        a.V = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
        MemberCopyValue zero = default;
        MemberCopyValue c = default;
        c = a + zero;
        Output[Lane] = c.V;
    }
}

/// <summary>
/// The forms of <see cref="SharedMemoryGenericDisposeKernels"/> for members that the managed path copies: the first closed
/// type gives <c>100 + lane</c> when each closed type keeps its own buffer, and <c>200 + lane</c> when they share one.
/// </summary>
[SkipSnapshotConsistency]
public static partial class SharedMemoryCopiedDisposeKernels
{
    [GpuKernel]
    public static void StatementKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedCopiedResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (new SharedCopiedResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        var use3 = new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output };
        using (use3)
        {
        }
    }

    // The label is before the declaration, and the block holds a using of each kind: one without a copy, one with
    [GpuKernel]
    public static void DeclarationKernel(int[] output, int[] other, int[] plain)
    {
        int lane = ThreadIndex.X;
        {
            if (lane > 16)
            {
                goto Open;
            }

        Open: ;
            using var use1 = new SharedCopiedResource<byte> { Lane = lane, Write = 100 + lane, Output = output };
            using var plain1 = new SharedGenericResource<byte> { Lane = lane, Write = 300 + lane, Output = plain };
        }

        Gpu.SyncThreads();
        {
            using var plain2 = new SharedGenericResource<short> { Lane = lane, Write = 400 + lane, Output = other };
            using var use2 = new SharedCopiedResource<short> { Lane = lane, Write = 200 + lane, Output = other };
        }

        Gpu.SyncThreads();
        {
            using var use3 = new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output };
            using var plain3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = plain };
        }
    }

    [GpuKernel]
    public static void RefStructKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedCopiedRefResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedCopiedRefResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedCopiedRefResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    [GpuKernel]
    public static void PropertyKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        var first = new SharedCopiedPropertyResource<byte> { Lane = lane, Write = 100 + lane };
        output[lane] = first.Value;

        Gpu.SyncThreads();
        var second = new SharedCopiedPropertyResource<short> { Lane = lane, Write = 200 + lane };
        other[lane] = second.Value;

        Gpu.SyncThreads();
        output[lane] = new SharedCopiedPropertyResource<byte> { Lane = lane }.Value;
    }

    [GpuKernel]
    public static void PropertyOfDisposeKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedCopiedPropertyResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedCopiedPropertyResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedCopiedPropertyResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // The body of a using runs in the scope around it, not in the one of its Dispose
    [GpuKernel]
    public static void UseInBodyKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedCopiedResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
            using (var inner = new SharedCopiedResource<short> { Lane = lane, Write = 200 + lane, Output = other })
            {
            }
        }

        Gpu.SyncThreads();
        using (SharedCopiedResource<byte> use2 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output },
               use3 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // The scope of the inner Dispose ends before the outer one declares its memory
    [GpuKernel]
    public static void DisposeInDisposeKernel(int[] output, int[] other, int[] inner)
    {
        int lane = ThreadIndex.X;
        using (new SharedCopiedOuterResource<byte> { Lane = lane, Write = 100 + lane, Output = output, Inner = inner })
        {
        }

        Gpu.SyncThreads();
        using (new SharedCopiedOuterResource<short> { Lane = lane, Write = 200 + lane, Output = other, Inner = inner })
        {
        }

        Gpu.SyncThreads();
        using (new SharedCopiedOuterResource<byte> { Lane = lane, Write = 0, Output = output, Inner = inner })
        {
        }
    }

    // Each scope holds a yield, across which the managed path keeps no disposer
    [GpuDeviceFunction]
    private static IEnumerable<int> YieldInUsing(int lane, int[] output, int[] other)
    {
        using (var use1 = new SharedCopiedResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
            yield return 1;
        }

        using (new SharedCopiedResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
            yield return 2;
        }

        using SharedCopiedResource<byte> use3 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output },
               use4 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output };
        yield return 3;
    }

    [GpuKernel]
    public static void IteratorKernel(int[] output, int[] other, int[] sum)
    {
        foreach (int value in YieldInUsing(ThreadIndex.X, output, other))
        {
            sum[ThreadIndex.X] = sum[ThreadIndex.X] * 10 + value;
        }
    }

    // The initializer of the second variable throws: the first one is disposed in its scope
    [GpuKernel]
    public static void ThrowingVariableKernel(int[] output, int[] other, int zero)
    {
        int lane = ThreadIndex.X;
        using (new SharedCopiedResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        using (new SharedCopiedResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        using SharedCopiedResource<byte> use1 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 0, Output = output },
               use2 =
                   new SharedCopiedResource<byte> { Lane = lane, Write = 1 / zero, Output = other };
    }
}

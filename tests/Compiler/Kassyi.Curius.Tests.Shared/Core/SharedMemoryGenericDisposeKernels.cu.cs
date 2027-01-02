// ReSharper disable All
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A generic struct whose <c>Dispose</c> declares a <c>SharedMemory&lt;int&gt;</c>, one buffer for each closed type.
/// It stores <c>Write</c> in the lane of the buffer when <c>Write</c> is not 0, and gives <c>Output</c> what the lane
/// holds.
/// </summary>
public struct SharedGenericResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;

    public void Dispose() =>
        Output[Lane] = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
}

/// <summary><see cref="SharedGenericResource{T}"/> with an explicit implementation of the interface.</summary>
public struct SharedGenericExplicitResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;

    void IDisposable.Dispose() =>
        Output[Lane] = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
}

/// <summary>
/// <see cref="SharedGenericResource{T}"/> whose <c>Dispose</c> uses a property that has the declaration.
/// </summary>
public struct SharedGenericPropertyResource<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int Write;
    public int[] Output;

    public int Value => SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);

    public void Dispose() => Output[Lane] = Value;
}

/// <summary>
/// <see cref="SharedGenericResource{T}"/> as a ref struct, which a using disposes without an interface.
/// </summary>
public ref struct SharedGenericRefResource<T> where T : unmanaged
{
    public int Lane;
    public int Write;
    public Span<int> Output;

    public void Dispose() =>
        Output[Lane] = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
}

public struct SharedGenericOwner<T> where T : unmanaged
{
    /// <summary><see cref="SharedGenericResource{T}"/> that is generic only through the struct around it.</summary>
    public struct Resource : IDisposable
    {
        public int Lane;
        public int Write;
        public int[] Output;

        public void Dispose() =>
            Output[Lane] = SharedMemoryGenericDisposeKernels.Exchange(new SharedMemory<int>(32), Lane, Write);
    }
}

/// <summary>A struct whose <c>Dispose</c> declares an <c>out</c> variable in its expression body.</summary>
public struct OutVariableResource : IDisposable
{
    public int Lane;
    public int[] Output;

    public void Dispose() => Output[Lane] = SharedMemoryGenericDisposeKernels.Split(Lane, out var rest) * 100 + rest;
}

/// <summary>
/// Kernels that dispose one closed type of a generic resource, then another, then the first again, which reads its
/// buffer. Each thread uses its own lane, so a kernel gives <c>100 + lane</c> when each closed type keeps its own
/// buffer, and <c>200 + lane</c> when the closed types share one.
/// </summary>
[SkipSnapshotConsistency]
public static partial class SharedMemoryGenericDisposeKernels
{
    [GpuDeviceFunction]
    public static int Exchange(SharedMemory<int> memory, int lane, int write)
    {
        if (write != 0)
        {
            memory[lane] = write;
        }

        return memory[lane];
    }

    [GpuDeviceFunction]
    public static void StoreByte(int lane, int write, int[] output)
    {
        using var use = new SharedGenericResource<byte> { Lane = lane, Write = write, Output = output };
        if (lane >= 0)
        {
            return;
        }

        output[0] = -1;
    }

    [GpuDeviceFunction]
    public static void StoreShort(int lane, int write, int[] output)
    {
        using var use = new SharedGenericResource<short> { Lane = lane, Write = write, Output = output };
    }

    // A using statement with a variable
    [GpuKernel]
    public static void StatementKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    [GpuDeviceFunction]
    private static int WaitWith(int lane)
    {
        Gpu.SyncThreads();
        return lane;
    }

    // The first variable of each using is open across a barrier
    [GpuKernel]
    public static void HeldAcrossSplitKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (SharedGenericResource<byte> use1 = new SharedGenericResource<byte>
               {
                   Lane = lane, Write = 100 + lane, Output = output
               },
               later1 = new SharedGenericResource<byte> { Lane = WaitWith(lane), Write = 0, Output = output })
        {
        }

        using (SharedGenericResource<short> use2 = new SharedGenericResource<short>
               {
                   Lane = lane, Write = 200 + lane, Output = other
               },
               later2 = new SharedGenericResource<short> { Lane = WaitWith(lane), Write = 0, Output = other })
        {
        }

        using (SharedGenericResource<byte> use3 = new SharedGenericResource<byte>
               {
                   Lane = lane, Write = 0, Output = output
               },
               later3 = new SharedGenericResource<byte> { Lane = WaitWith(lane), Write = 0, Output = output })
        {
        }
    }

    // A using statement of a value without a name
    [GpuKernel]
    public static void ExpressionKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // A using statement of a variable: C# disposes a copy of it
    [GpuKernel]
    public static void VariableKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output };
        using (use1)
        {
        }

        Gpu.SyncThreads();
        var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other };
        using (use2)
        {
        }

        Gpu.SyncThreads();
        var use3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output };
        using (use3)
        {
        }
    }

    // A using declaration, whose body is the rest of the block
    [GpuKernel]
    public static void DeclarationKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        {
            using var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output };
        }

        Gpu.SyncThreads();
        {
            using var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other };
        }

        Gpu.SyncThreads();
        {
            using var use3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output };
        }
    }

    // A using declaration after a label that a goto reaches
    [GpuKernel]
    public static void LabeledDeclarationKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        {
            if (lane > 16)
            {
                goto Open1;
            }

        Open1: ;
            using var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output };
        }

        Gpu.SyncThreads();
        {
            if (lane > 16)
            {
                goto Open2;
            }

        Open2: ;
            using var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other };
        }

        Gpu.SyncThreads();
        {
            if (lane > 16)
            {
                goto Open3;
            }

        Open3: ;
            using var use3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output };
        }
    }

    // A ref struct has no interface
    [GpuKernel]
    public static void RefStructKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericRefResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericRefResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericRefResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // Dispose implements the interface explicitly
    [GpuKernel]
    public static void ExplicitImplementationKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericExplicitResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericExplicitResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericExplicitResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // A struct nested in a generic one
    [GpuKernel]
    public static void NestedStructKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericOwner<byte>.Resource { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericOwner<short>.Resource { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericOwner<byte>.Resource { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // Dispose reaches the declaration through a property of its struct
    [GpuKernel]
    public static void MemberOfDisposeKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericPropertyResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericPropertyResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericPropertyResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // Two variables of one using are both disposed in the scope
    [GpuKernel]
    public static void TwoVariablesKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (SharedGenericResource<byte> use1 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output },
               use2 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }

        Gpu.SyncThreads();
        using (SharedGenericResource<short> use3 =
                   new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other },
               use4 =
                   new SharedGenericResource<short> { Lane = lane, Write = 0, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (SharedGenericResource<byte> use5 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output },
               use6 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        {
        }
    }

    // The initializer of the second variable throws: C# disposes the first one, which reads the buffer of its type
    [GpuKernel]
    public static void ThrowingVariableKernel(int[] output, int[] other, int zero)
    {
        int lane = ThreadIndex.X;
        using (new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        using (new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        using (SharedGenericResource<byte> use1 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output },
               use2 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 1 / zero, Output = other })
        {
        }
    }

    // The same in a using declaration
    [GpuKernel]
    public static void ThrowingDeclarationVariableKernel(int[] output, int[] other, int zero)
    {
        int lane = ThreadIndex.X;
        using (new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
        }

        using (new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        using SharedGenericResource<byte> use1 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output },
               use2 =
                   new SharedGenericResource<byte> { Lane = lane, Write = 1 / zero, Output = other };
    }

    // The Dispose of each closed type runs in its own scope, from the inside out
    [GpuKernel]
    public static void NestedClosedTypesKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        using (var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
        }

        Gpu.SyncThreads();
        using (var use3 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
            using var use4 = new SharedGenericResource<int> { Lane = lane, Write = 300 + lane, Output = other };
        }

        Gpu.SyncThreads();
        using (var use5 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        using (var use6 = new SharedGenericResource<short> { Lane = lane, Write = 0, Output = other })
        {
        }
    }

    // A device function gets a managed copy for its using
    [GpuKernel]
    public static void DeviceFunctionKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        StoreByte(lane, 100 + lane, output);

        Gpu.SyncThreads();
        StoreShort(lane, 200 + lane, other);

        Gpu.SyncThreads();
        StoreByte(lane, 0, output);
    }

    // The body of a using runs in the scope around the using, not in the one of its Dispose: the property of another
    // closed type, used in the body, has the scope of its own type
    [GpuKernel]
    public static void UseInBodyKernel(int[] output, int[] other)
    {
        int lane = ThreadIndex.X;
        using (var use1 = new SharedGenericResource<byte> { Lane = lane, Write = 100 + lane, Output = output })
        {
            var first = new SharedGenericPropertyResource<byte> { Lane = lane, Write = 300 + lane };
            other[lane] = first.Value;
        }

        Gpu.SyncThreads();
        using (var use2 = new SharedGenericResource<short> { Lane = lane, Write = 200 + lane, Output = other })
        {
            var second = new SharedGenericPropertyResource<short> { Lane = lane, Write = 400 + lane };
            other[lane] = second.Value;
        }

        Gpu.SyncThreads();
        int read;
        using (var use3 = new SharedGenericResource<byte> { Lane = lane, Write = 0, Output = output })
        {
            read = new SharedGenericPropertyResource<byte> { Lane = lane }.Value;
        }

        // 300 + lane from the property of the first closed type
        other[lane] = read;
    }

    [GpuDeviceFunction]
    public static int Split(int value, out int rest)
    {
        rest = value % 10;
        return value / 10;
    }

    // The variable that the expression body of a Dispose declares
    [GpuKernel]
    public static void OutVariableKernel(int[] output)
    {
        using var use = new OutVariableResource { Lane = ThreadIndex.X, Output = output };
    }
}

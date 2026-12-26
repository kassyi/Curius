using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

// The Dispose that a using calls is one buffer per closed struct type on the GPU and the native CPU path
public struct DisposeScopeCell<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int[] Output;

    public int Value => new SharedMemory<int>(32)[Lane];

    // Not reported: the Dispose runs in the scope of its own closed struct
    public void Dispose() => Output[Lane] = Value;

    public int OwnType
    {
        get
        {
            // Not reported: the getter runs in the scope of the same closed struct
            using var own = new DisposeScopeCell<T> { Lane = Lane, Output = Output };
            return 0;
        }
    }

    public int OtherType
    {
        get
        {
            // CURI0128: the getter runs in the scope of DisposeScopeCell<T>, not of DisposeScopeCell<short>
            using DisposeScopeCell<short> other = new() { Lane = Lane, Output = Output };
            return 0;
        }
    }
}

// A Dispose that reaches no declaration needs no scope
public struct DisposePlainCell<T> : IDisposable where T : unmanaged
{
    public int Lane;

    public void Dispose() => Lane = 0;
}

public struct DisposeUser
{
    public int Lane;
    public int[] Output;

    public int Statement
    {
        get
        {
            // CURI0128: the getter of a struct that is not generic runs in the scope of its caller
            using (new DisposeScopeCell<byte> { Lane = Lane, Output = Output })
            {
            }

            using (new DisposePlainCell<byte> { Lane = Lane })
            {
            }

            // CURI0128: the getter calls the function as written, not the copy that has the scope
            TypeKeyedDisposeKernels.DisposeByte(Lane, Output);
            return 0;
        }
    }
}

public static partial class TypeKeyedDisposeKernels
{
    // Not reported: the copy of a device function or a kernel opens the scope
    [GpuDeviceFunction]
    public static void DisposeByte(int lane, int[] output)
    {
        using var cell = new DisposeScopeCell<byte> { Lane = lane, Output = output };
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer-only case")]
    public static void DisposeKernel(int[] output)
    {
        using (var cell = new DisposeScopeCell<byte> { Lane = ThreadIndex.X, Output = output })
        {
            DisposeByte(ThreadIndex.X, output);
        }
    }
}

public partial struct DisposeScopeValue
{
    public int V;

    [GpuOperatorMacro(typeof(DisposeScopeValue), nameof(Add))]
    public static DisposeScopeValue operator +(DisposeScopeValue left, DisposeScopeValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref DisposeScopeValue result, DisposeScopeValue left, DisposeScopeValue right) =>
        result.V = left.V + right.V;
}

// The managed path runs a copy of this Dispose, for its operator macro
public partial struct DisposeCopiedCell<T> : IDisposable where T : unmanaged
{
    public int Lane;
    public int[] Output;

    public int Value => new SharedMemory<int>(32)[Lane];

    public void Dispose()
    {
        // Not reported: the copy opens the scope of the other closed struct
        using (new DisposeScopeCell<short> { Lane = Lane, Output = Output })
        {
        }

        // Not reported: a using runs the copy in the scope of its own closed struct
        var a = new DisposeScopeValue { V = Value };
        DisposeScopeValue sum = default;
        sum = a + a;
        Output[Lane] = sum.V;
    }
}

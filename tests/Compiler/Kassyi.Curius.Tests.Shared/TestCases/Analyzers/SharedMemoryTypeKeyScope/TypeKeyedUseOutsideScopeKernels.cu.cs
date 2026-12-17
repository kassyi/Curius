using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

// Each property is one buffer per closed struct type on the GPU and the native CPU path (#543)
public partial struct OutsideScopeCell<T> where T : unmanaged
{
    public int Lane;

    public int Value
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            return memory[Lane];
        }
        set
        {
            var memory = new SharedMemory<int>(32);
            memory[Lane] = value;
        }
    }

    public int ByteValue
    {
        get
        {
            var other = new OutsideScopeCell<byte> { Lane = Lane };
            // CURI0128: the getter runs in the scope of OutsideScopeCell<T>, not of OutsideScopeCell<byte>
            return other.Value;
        }
    }

    // CURI0128: a method of the struct runs in the scope of whatever called it
    public int Read() => Value;

    // CURI0128: the initializer runs the setter in the scope of whatever called the method
    public static OutsideScopeCell<byte> Create() => new OutsideScopeCell<byte> { Value = 1 };

    // CURI0128: the managed copy wraps a use with a receiver, and a member named alone has none
    [GpuDeviceFunction]
    public int ReadOnDevice() => Value;
}

public struct OutsideScopeHolder
{
    public int Lane;

    public int ShortValue
    {
        get
        {
            var cell = new OutsideScopeCell<short> { Lane = Lane };
            // CURI0128: an accessor of another struct runs in the scope of its caller
            return cell.Value;
        }
    }
}

public struct OutsideScopePair
{
    public OutsideScopeCell<byte> First;
    public OutsideScopeCell<short> Second;
}

public static partial class TypeKeyedUseOutsideScopeKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void MixedInitializerKernel(int[] output)
    {
        // CURI0128: one scope serves one closed type, so the creation runs without one
        var pair = new OutsideScopePair { First = { Value = 1 }, Second = { Value = 2 } };
        output[ThreadIndex.X] = pair.First.Lane + pair.Second.Lane;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void MixedDeconstructionKernel(int[] output)
    {
        OutsideScopeCell<byte> first = default; first.Lane = ThreadIndex.X;
        OutsideScopeCell<short> second = default; second.Lane = ThreadIndex.X;
        // CURI0128: one scope serves one closed type, so the deconstruction runs without one
        (first.Value, second.Value) = (1, 2);
        output[ThreadIndex.X] = first.Value + second.Value;
    }
}

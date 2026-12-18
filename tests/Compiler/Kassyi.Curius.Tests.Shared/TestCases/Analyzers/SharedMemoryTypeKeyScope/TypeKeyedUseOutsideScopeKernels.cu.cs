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

// CURI0128 at each call: the member runs the device function as written, without the scopes of its managed copy
public struct OutsideScopeCaller
{
    public int Lane;

    public int Direct => OutsideScopeFunctions.ReadByte(Lane);

    public int ThroughAnother() => OutsideScopeFunctions.ReadThrough(Lane);

    public int OfTypeArgument => OutsideScopeFunctions.ReadAny<short>(Lane);

    public int ThroughGeneric => OutsideScopeFunctions.ReadAnyThrough<short>(Lane);

    public int OfPartial => OutsideScopeGeneric<short>.ReadPartial(Lane);
}

// The body is in the part that the symbol of OutsideScopeGeneric<short>.ReadPartial does not name
public static partial class OutsideScopeGeneric<T> where T : unmanaged
{
    [GpuDeviceFunction]
    public static partial int ReadPartial(int lane);
}

public static partial class OutsideScopeGeneric<T>
{
    public static partial int ReadPartial(int lane)
    {
        var cell = new OutsideScopeCell<T> { Lane = lane };
        return cell.Value;
    }
}

public static partial class OutsideScopeFunctions
{
    [GpuDeviceFunction]
    public static int ReadByte(int lane)
    {
        var cell = new OutsideScopeCell<byte> { Lane = lane };
        return cell.Value;
    }

    [GpuDeviceFunction]
    public static int ReadThrough(int lane) => ReadByte(lane);

    [GpuDeviceFunction]
    public static int ReadAnyThrough<T>(int lane) where T : unmanaged => ReadAny<T>(lane);

    [GpuDeviceFunction]
    public static int ReadAny<T>(int lane) where T : unmanaged
    {
        var cell = new OutsideScopeCell<T> { Lane = lane };
        return cell.Value;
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

public struct OutsideScopeLeft<T> where T : unmanaged
{
    public T Item;
}

public struct OutsideScopeRight<T> where T : unmanaged
{
    public T Item;
}

public interface IOutsideScopeReader
{
    static abstract int ReadLane(int lane);
}

public partial struct OutsideScopeByteReader : IOutsideScopeReader
{
    [GpuDeviceFunction]
    public static int ReadLane(int lane) => OutsideScopeFunctions.ReadByte(lane);
}

// CURI0128 at each call
public struct OutsideScopeIndirectCaller
{
    public int Lane;

    public int AfterManyFunctions => OutsideScopeManyFunctions.ReadLast(Lane);

    public int ThroughTypeParameter => OutsideScopeManyFunctions.ReadBy<OutsideScopeByteReader>(Lane);

    public int AfterEndlessNesting => OutsideScopeManyFunctions.ReadAfterNesting(Lane);

    public int AfterEndlessForks => OutsideScopeManyFunctions.ReadAfterForks(Lane);
}

public static partial class OutsideScopeManyFunctions
{
    [GpuDeviceFunction]
    public static int ReadBy<TReader>(int lane) where TReader : struct, IOutsideScopeReader => TReader.ReadLane(lane);

    // Calls 511 constructed functions before the one that uses OutsideScopeCell<byte>
    [GpuDeviceFunction]
    public static int ReadLast(int lane) => Fork1<int>(lane) + OutsideScopeFunctions.ReadAny<byte>(lane);

    [GpuDeviceFunction]
    public static int Fork1<T>(int lane) where T : unmanaged =>
        Fork2<OutsideScopeLeft<T>>(lane) + Fork2<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork2<T>(int lane) where T : unmanaged =>
        Fork3<OutsideScopeLeft<T>>(lane) + Fork3<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork3<T>(int lane) where T : unmanaged =>
        Fork4<OutsideScopeLeft<T>>(lane) + Fork4<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork4<T>(int lane) where T : unmanaged =>
        Fork5<OutsideScopeLeft<T>>(lane) + Fork5<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork5<T>(int lane) where T : unmanaged =>
        Fork6<OutsideScopeLeft<T>>(lane) + Fork6<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork6<T>(int lane) where T : unmanaged =>
        Fork7<OutsideScopeLeft<T>>(lane) + Fork7<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork7<T>(int lane) where T : unmanaged =>
        Fork8<OutsideScopeLeft<T>>(lane) + Fork8<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork8<T>(int lane) where T : unmanaged =>
        Fork9<OutsideScopeLeft<T>>(lane) + Fork9<OutsideScopeRight<T>>(lane);

    [GpuDeviceFunction]
    public static int Fork9<T>(int lane) where T : unmanaged => lane;

    [GpuDeviceFunction]
    public static int ReadAfterNesting(int lane) => Nest<int>(lane) + OutsideScopeFunctions.ReadAny<byte>(lane);

    // Calls itself with a larger type at every turn
    [GpuDeviceFunction]
    public static int Nest<T>(int lane) where T : unmanaged => lane == 0 ? 0 : Nest<OutsideScopeLeft<T>>(lane - 1);

    [GpuDeviceFunction]
    public static int ReadAfterForks(int lane) => Fork<int>(lane) + OutsideScopeFunctions.ReadByte(lane);

    // Two larger types at every turn
    [GpuDeviceFunction]
    public static int Fork<T>(int lane) where T : unmanaged =>
        lane == 0 ? 0 : Fork<OutsideScopeLeft<T>>(lane - 1) + Fork<OutsideScopeRight<T>>(lane - 1);
}

public struct OutsideScopeBag<T> : System.Collections.IEnumerable where T : unmanaged
{
    public OutsideScopeBag()
    {
        var memory = new SharedMemory<int>(32);
        memory[ThreadIndex.X] = 1;
    }

    public void Add(int value)
    {
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
        throw new System.NotSupportedException();
}

public struct OutsideScopeBagMaker
{
    // CURI0128: the collection expression runs the constructor in the scope of whatever called the method
    public static OutsideScopeBag<byte> Create() => [];
}

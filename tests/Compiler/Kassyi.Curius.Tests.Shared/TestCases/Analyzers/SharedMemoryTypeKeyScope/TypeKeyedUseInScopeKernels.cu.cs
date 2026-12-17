using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

public partial struct InScopeCell<T> where T : unmanaged
{
    public int Lane;

    public InScopeCell(int lane)
    {
        Lane = lane;
        // A constructor runs in the scope of its own closed struct
        Value = 0;
    }

    // An auto-property runs no code, so a method may read it
    public int Count { get; set; }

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

    public int Other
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

    // An accessor runs in the scope of its own closed struct, so it may use the struct's own type
    public int Sum => Value + this.Other;

    public int GetCount() => Count;

    // A computed property that reaches no declaration needs no scope
    public int Doubled => Lane * 2;

    public int GetDoubled() => Doubled;

    public static InScopeCell<T> operator +(InScopeCell<T> a, InScopeCell<T> b)
    {
        int lane = a.Doubled + b.Doubled;
        return new InScopeCell<T> { Lane = lane };
    }

    // The device function uses the closed struct whose scope the getter runs in
    public int ValueThroughFunction => TypeKeyedUseInScopeKernels.ReadAny<T>(Lane);

    // The device function uses no member that needs a scope, and nameof runs nothing
    public int DoubledThroughFunction() => TypeKeyedUseInScopeKernels.Double(Lane);

    public string FunctionName() => nameof(TypeKeyedUseInScopeKernels.ReadByte);

    public string Name() => nameof(Value);

    // The operand of nameof runs nothing, qualified or as the receiver of another name
    public string QualifiedName() => nameof(this.Value);

    public string ReceiverName() => nameof(Value.CompareTo);

    // The managed copy of a device function wraps a use with a receiver
    [GpuDeviceFunction]
    public int ReadOnDevice() => this.Value;
}

public static partial class TypeKeyedUseInScopeKernels
{
    [GpuDeviceFunction]
    public static int Double(int lane) => new InScopeCell<int> { Lane = lane }.Doubled;

    [GpuDeviceFunction]
    public static int ReadAny<T>(int lane) where T : unmanaged
    {
        InScopeCell<T> cell = default;
        cell.Lane = lane;
        return cell.Value;
    }

    [GpuDeviceFunction]
    public static int ReadByte(int lane)
    {
        var cell = new InScopeCell<byte>(lane);
        return cell.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer-only case")]
    public static void InScopeKernel(int[] output)
    {
        var cell = new InScopeCell<short>(ThreadIndex.X);
        // A deconstruction that writes one closed type is wrapped as a whole
        (cell.Value, cell.Other) = (1, 2);
        // An auto-property of another closed type reaches no buffer, so it leaves the deconstruction one closed type
        var other = new InScopeCell<int>(ThreadIndex.X);
        (cell.Value, other.Count) = (3, 4);
        // An initializer and a with that write one closed type are wrapped as a whole
        int lane = ThreadIndex.X;
        var created = new InScopeCell<byte> { Lane = lane, Value = 5, Other = 6 };
        created = created with { Value = 7 };
        output[ThreadIndex.X] = created.Value + cell.Value + cell.Sum + ReadByte(ThreadIndex.X);
    }
}

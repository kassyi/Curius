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
        output[ThreadIndex.X] = cell.Value + cell.Sum + ReadByte(ThreadIndex.X);
    }
}

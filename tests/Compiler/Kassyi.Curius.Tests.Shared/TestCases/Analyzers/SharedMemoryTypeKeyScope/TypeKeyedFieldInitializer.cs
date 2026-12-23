using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

// The initializer of an instance field runs in the scope of its own closed struct, like a constructor
public struct FieldInitializerCell<T> where T : unmanaged
{
    public int Lane;

    // The conversion of the struct's own closed type: no diagnostic
    public long Cached = default(FieldInitializerCell<T>);

    // The conversion of another closed type runs in the scope of that one: CURI0128
    public long Other = default(FieldInitializerCell<short>);

    public FieldInitializerCell()
    {
    }

    public static implicit operator long(FieldInitializerCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }
}

// The same conversion in a constructor: no diagnostic
public struct ConstructorInitializerCell<T> where T : unmanaged
{
    public int Lane;
    public long Cached;

    public ConstructorInitializerCell()
    {
        Cached = default(ConstructorInitializerCell<T>);
    }

    public static implicit operator long(ConstructorInitializerCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }
}

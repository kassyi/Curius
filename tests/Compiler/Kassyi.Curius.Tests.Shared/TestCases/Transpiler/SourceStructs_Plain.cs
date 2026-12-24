using Kassyi.Curius.Core;

// No generic struct creates a SharedMemory<T>: a plain struct and a generic class do, and a generic struct creates
// something else
public struct PlainHolder
{
    private int _stored;

    public int WithBody => _stored + 1;

    public int WithSetter
    {
        get => _stored;
        set => _stored = value;
    }

    public int Auto { get; set; }

    public int Method() => new SharedMemory<int>(4)[0];
}

public record struct RecordHolder(int Positional)
{
    public int InRecord => Positional;

    public readonly partial struct Nested
    {
        public int @checked => 1;
    }
}

public sealed class GenericClass<T> where T : unmanaged
{
    public int InClass => 1;

    public int Method() => new SharedMemory<int>(4)[0];
}

public struct GenericWithoutMemory<T> where T : unmanaged
{
    public object Create() => new();
}

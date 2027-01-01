namespace Kassyi.Curius.Core;

/// <summary>What an access of a body remembers, for one range of bytes of an element.</summary>
internal struct RaceBody
{
    /// <summary>The first byte of the range in the element.</summary>
    public int Offset;

    /// <summary>The number of bytes of the range.</summary>
    public int Length;

    /// <summary>The plain writes: always one access, the last write.</summary>
    public RaceSet Write;

    /// <summary>The plain reads since the last write.</summary>
    public RaceSet Read;

    /// <summary>The atomic reads since the last plain write.</summary>
    public RaceSet Load;

    /// <summary>The atomic updates since the last plain write.</summary>
    public RaceSet Atomic;

    /// <summary>The key of the atomic updates, when they all have the same one.</summary>
    public AtomicKey Key;

    /// <summary>Whether atomic updates with different keys are in <see cref="Atomic"/>.</summary>
    public bool KeyMixed;

    /// <summary>Whether an atomic update in <see cref="Atomic"/> used its result.</summary>
    public bool AnyUsesResult;

    /// <summary>Whether the body covers the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public readonly bool Overlaps(int offset, int length) => Offset < offset + length && offset < Offset + Length;

    /// <summary>Whether the body is the very range [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public readonly bool Is(int offset, int length) => Offset == offset && Length == length;
}

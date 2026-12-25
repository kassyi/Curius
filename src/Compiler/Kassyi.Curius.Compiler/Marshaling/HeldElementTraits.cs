namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>How the structs of a parameter hold the elements of one type (<see cref="HeldElementWalk"/>).</summary>
[Flags]
internal enum HeldElementTraits
{
    /// <summary>One <c>T[]</c> field.</summary>
    None = 0,

    /// <summary>
    /// Several fields may hold them, one field of several structs, or several elements of one field: two of these may
    /// be one memory.
    /// </summary>
    Repeated = 1,

    /// <summary>A view that is not a <c>T[]</c> holds them, so that a holder is found by its address only.</summary>
    View = 2,

    /// <summary>A view that the kernel cannot write (<c>ReadOnlyMemory</c>, <c>ImmutableArray</c>) holds them.</summary>
    ReadOnlyView = 4
}

namespace Kassyi.Curius.Core;

/// <summary>Which set of an element the other access of a race was found in.</summary>
internal enum RaceWitnessKind
{
    /// <summary>A plain write.</summary>
    Write,

    /// <summary>A plain read.</summary>
    Read,

    /// <summary>An atomic read.</summary>
    AtomicRead,

    /// <summary>An atomic update.</summary>
    AtomicUpdate
}

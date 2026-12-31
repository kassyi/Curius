namespace Kassyi.Curius.Core;

/// <summary>The kind of a set of accesses an element remembers.</summary>
internal enum RaceSetForm : byte
{
    /// <summary>No access.</summary>
    Empty = 0,

    /// <summary>One access: <see cref="RaceSet.Warp"/>, <see cref="RaceSet.Lane"/>, <see cref="RaceSet.Clock"/>.</summary>
    Single = 1,

    /// <summary>Several lanes of one warp, kept in the set <see cref="RaceSet.SetIndex"/> of the extension.</summary>
    LaneSet = 2,

    /// <summary>Accesses of two or more warps: no later access of the epoch is ordered after all of them.</summary>
    Multi = 3
}

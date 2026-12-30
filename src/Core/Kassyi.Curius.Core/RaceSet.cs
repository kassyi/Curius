namespace Kassyi.Curius.Core;

/// <summary>
/// The accesses of one kind (read, write, atomic read, atomic update) that an element remembers in the epoch, or just
/// enough of them to tell that a later access is not ordered after all of them.
/// </summary>
internal struct RaceSet
{
    /// <summary>What the set holds.</summary>
    public RaceSetForm Form;

    /// <summary>The warp of the single access, of the lane set, and of the first witness of a multi set.</summary>
    public byte Warp;

    /// <summary>The lane of the single access, and of the first witness of a multi set.</summary>
    public byte Lane;

    /// <summary>The clock of the thread at the single access.</summary>
    public uint Clock;

    /// <summary>The site of the single access, and of the first witness of a multi set.</summary>
    public int Site;

    /// <summary>The index of the lane set in the extension.</summary>
    public int SetIndex;

    /// <summary>The warp of the second witness of a multi set: another warp than <see cref="Warp"/>.</summary>
    public byte Warp2;

    /// <summary>The lane of the second witness of a multi set.</summary>
    public byte Lane2;

    /// <summary>The site of the second witness of a multi set.</summary>
    public int Site2;

    /// <summary>Whether the set holds no access.</summary>
    public readonly bool IsEmpty => Form == RaceSetForm.Empty;

    /// <summary>A set that holds the one access.</summary>
    public static RaceSet OfSingle(int warp, int lane, uint clock, int site) => new()
    {
        Form = RaceSetForm.Single,
        Warp = (byte)warp,
        Lane = (byte)lane,
        Clock = clock,
        Site = site
    };
}

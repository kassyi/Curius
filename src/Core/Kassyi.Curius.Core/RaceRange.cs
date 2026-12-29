namespace Kassyi.Curius.Core;

/// <summary>
/// A range of memory that the detector checks: one registered range, or several overlapping ones merged into one. Its
/// pages are the shadow of its elements and are taken the first time an element of the page is touched.
/// </summary>
internal sealed class RaceRange
{
#pragma warning disable SA1401 // Read for every checked access (range search, element loop): fields for speed
    /// <summary>The address of the first byte.</summary>
    public nint Start;

    /// <summary>The address after the last byte.</summary>
    public nint End;

    /// <summary>The unit that a race is told apart in, in bytes.</summary>
    public int Granule;
#pragma warning restore SA1401

    /// <summary>The ranges that were registered, which a merged range names the element by.</summary>
    public RaceRangePart[] Parts { get; init; } = [];

#pragma warning disable SA1401 // Read for every checked access (page lookup): a field for speed
    /// <summary>The pages of the shadow, one for each 1024 elements; a page is null until an element of it is touched.</summary>
    public RacePage?[] Pages = [];
#pragma warning restore SA1401

    /// <summary>The kind of the first part.</summary>
    public RaceRangeKind Kind => Parts[0].Kind;

    /// <summary>The range of the part that names the byte at <paramref name="address"/>: the innermost one.</summary>
    /// <param name="address">An address in the range.</param>
    /// <returns>The part with the greatest start among those that hold the address.</returns>
    public RaceRangePart FindPart(nint address)
    {
        var best = default(RaceRangePart);
        var found = false;
        foreach (var part in Parts)
        {
            if (part.Start <= address && address < part.End && (!found || part.Start > best.Start))
            {
                best = part;
                found = true;
            }
        }

        return found ? best : Parts[0];
    }

    /// <summary>Whether <paramref name="other"/> is the same range: the same bytes, unit and parts.</summary>
    public bool SameAs(RaceRange other)
    {
        if (Start != other.Start || End != other.End || Granule != other.Granule || Parts.Length != other.Parts.Length)
        {
            return false;
        }

        for (var i = 0; i < Parts.Length; i++)
        {
            if (Parts[i] != other.Parts[i])
            {
                return false;
            }
        }

        return true;
    }
}

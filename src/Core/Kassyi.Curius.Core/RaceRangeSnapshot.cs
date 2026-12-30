namespace Kassyi.Curius.Core;

/// <summary>
/// The ranges that the detector checks, sorted by start with the overlapping ones merged, as the detector reads them
/// without a lock: it never changes one, it replaces it.
/// </summary>
internal sealed class RaceRangeSnapshot(RaceRange[] ranges)
{
    /// <summary>The empty table.</summary>
    public static readonly RaceRangeSnapshot Empty = new([]);

#pragma warning disable SA1401 // Read for every memory access (bounds test, range search): fields for speed
    /// <summary>The ranges, sorted by start, none overlapping another.</summary>
    public readonly RaceRange[] Ranges = ranges;

    /// <summary>The lowest address of any range, <see cref="nint.MaxValue"/> when there is none.</summary>
    public readonly nint Min = ranges.Length == 0 ? nint.MaxValue : ranges[0].Start;

    /// <summary>The address after the highest byte of any range, 0 when there is none.</summary>
    public readonly nint Max = ranges.Length == 0 ? 0 : ranges[^1].End;
#pragma warning restore SA1401

    /// <summary>Finds the first range that ends after <paramref name="address"/>: the one that holds it, or the next one.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The range, or null when every range ends at or before the address.</returns>
    public RaceRange? FindFrom(nint address)
    {
        int low = 0, high = Ranges.Length;
        while (low < high)
        {
            var mid = (low + high) >> 1;
            if (Ranges[mid].End <= address)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low < Ranges.Length ? Ranges[low] : null;
    }

    /// <summary>Finds the range that holds <paramref name="address"/>.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The range, or null when no range holds it.</returns>
    public RaceRange? Find(nint address)
    {
        int low = 0, high = Ranges.Length - 1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            var range = Ranges[mid];
            if (address < range.Start)
            {
                high = mid - 1;
            }
            else if (address >= range.End)
            {
                low = mid + 1;
            }
            else
            {
                return range;
            }
        }

        return null;
    }
}

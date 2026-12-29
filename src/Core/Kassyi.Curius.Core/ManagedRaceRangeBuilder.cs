namespace Kassyi.Curius.Core;

/// <summary>
/// Builds the table of ranges from the ranges that were registered: sorts them by start and merges the ones that overlap
/// (<c>Fill(a, a)</c> passes the same array twice, and <c>a</c> with <c>a.AsSpan(2, 4)</c> overlap) into one range, whose
/// unit is the greatest common divisor of the units and of the distances between the starts, so that every element of
/// every part is a whole number of its elements. The parts of a range are sorted by start, and the ones with the same
/// start stay in the order they were registered in.
/// </summary>
/// <remarks>
/// The table changes by one part at a time too (<see cref="FindOverlap"/>, <see cref="MergeWith"/>,
/// <see cref="WithoutPart"/>): only the ranges that the part touches are built again, the others are the same objects,
/// so a registration or a removal costs the copy of the table, not the build of all of it.
/// </remarks>
internal static class ManagedRaceRangeBuilder
{
    /// <summary>Whether the table keeps <paramref name="part"/>: a range of no bytes, at address 0 or with no unit is left out.</summary>
    /// <param name="part">The registered range.</param>
    /// <returns>Whether it is kept.</returns>
    public static bool IsValid(in RaceRangePart part) => part.Start != 0 && part.End > part.Start && part.Granule > 0;

    /// <summary>Builds the ranges of <paramref name="parts"/>.</summary>
    /// <param name="parts">The registered ranges, in any order; a range of no bytes is left out.</param>
    /// <returns>The merged ranges, sorted by start, with no pages yet.</returns>
    public static RaceRange[] Build(List<RaceRangePart> parts)
    {
        var valid = new List<RaceRangePart>(parts.Count);
        foreach (var part in parts)
        {
            if (IsValid(part))
            {
                valid.Add(part);
            }
        }

        // The registration order breaks the tie of two parts with the same start
        var order = new int[valid.Count];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) =>
        {
            var byStart = valid[a].Start.CompareTo(valid[b].Start);
            return byStart != 0 ? byStart : a.CompareTo(b);
        });
        var sorted = new List<RaceRangePart>(order.Length);
        foreach (var index in order)
        {
            sorted.Add(valid[index]);
        }

        return Group(sorted);
    }

    /// <summary>Finds the ranges of a table that a part with the bytes [<paramref name="start"/>, <paramref name="end"/>) overlaps.</summary>
    /// <param name="ranges">The table: sorted by start, none overlapping another.</param>
    /// <param name="start">The address of the first byte of the part.</param>
    /// <param name="end">The address after its last byte.</param>
    /// <param name="first">The index of the first range that ends after <paramref name="start"/>: the first one that overlaps, or the place the part goes to when none does.</param>
    /// <param name="last">The index after the last range that starts before <paramref name="end"/> (equal to <paramref name="first"/> when none overlaps).</param>
    public static void FindOverlap(RaceRange[] ranges, nint start, nint end, out int first, out int last)
    {
        first = FirstEndingAfter(ranges, start);
        last = first;
        while (last < ranges.Length && ranges[last].Start < end)
        {
            last++;
        }
    }

    /// <summary>Finds the index of the first range of a table that ends after <paramref name="address"/>.</summary>
    /// <param name="ranges">The table.</param>
    /// <param name="address">The address.</param>
    /// <returns>The index, which is the length of the table when every range ends at or before the address.</returns>
    public static int FirstEndingAfter(RaceRange[] ranges, nint address)
    {
        int low = 0, high = ranges.Length;
        while (low < high)
        {
            var mid = (low + high) >> 1;
            if (ranges[mid].End <= address)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    /// <summary>Builds the one range that <paramref name="part"/> and the ranges [<paramref name="first"/>, <paramref name="last"/>) make together.</summary>
    /// <param name="ranges">The table.</param>
    /// <param name="first">The index of the first range that the part overlaps.</param>
    /// <param name="last">The index after the last one.</param>
    /// <param name="part">The part that is added.</param>
    /// <returns>The merged range, with no pages yet.</returns>
    public static RaceRange MergeWith(RaceRange[] ranges, int first, int last, in RaceRangePart part)
    {
        var group = new List<RaceRangePart>();
        for (var i = first; i < last; i++)
        {
            group.AddRange(ranges[i].Parts);
        }

        // After the parts that start at or before it: the newest of the parts with the same start
        var at = group.Count;
        while (at > 0 && group[at - 1].Start > part.Start)
        {
            at--;
        }

        group.Insert(at, part);
        return Merge(group);
    }

    /// <summary>Finds the part of a range that starts at <paramref name="start"/>.</summary>
    /// <param name="range">The range.</param>
    /// <param name="start">The address that the part was registered at.</param>
    /// <returns>The index of the first of the parts that start there (the one registered first), or -1 when there is none.</returns>
    public static int IndexOfPart(RaceRange range, nint start)
    {
        for (var i = 0; i < range.Parts.Length; i++)
        {
            if (range.Parts[i].Start == start)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Builds the ranges that the parts of <paramref name="range"/> make without one of them (the rest may no longer touch).</summary>
    /// <param name="range">The range.</param>
    /// <param name="partIndex">The index of the part that goes.</param>
    /// <returns>The ranges that take its place, sorted by start, with no pages yet; none when it was the only part.</returns>
    public static RaceRange[] WithoutPart(RaceRange range, int partIndex)
    {
        var rest = new List<RaceRangePart>(range.Parts.Length - 1);
        for (var i = 0; i < range.Parts.Length; i++)
        {
            if (i != partIndex)
            {
                rest.Add(range.Parts[i]);
            }
        }

        return Group(rest);
    }

    // The parts, sorted by start: one range for each run of parts that overlap
    private static RaceRange[] Group(List<RaceRangePart> sorted)
    {
        var ranges = new List<RaceRange>();
        var group = new List<RaceRangePart>();
        var end = nint.Zero;
        foreach (var part in sorted)
        {
            if (group.Count > 0 && part.Start >= end)
            {
                ranges.Add(Merge(group));
                group.Clear();
            }

            end = group.Count == 0 ? part.End : (part.End > end ? part.End : end);
            group.Add(part);
        }

        if (group.Count > 0)
        {
            ranges.Add(Merge(group));
        }

        return [.. ranges];
    }

    private static RaceRange Merge(List<RaceRangePart> group)
    {
        var start = group[0].Start;
        var end = start;
        var granule = 0L;
        foreach (var part in group)
        {
            end = part.End > end ? part.End : end;
            granule = Gcd(granule, part.Granule);
            granule = Gcd(granule, (long)(part.Start - start));
        }

        var range = new RaceRange
        {
            Start = start,
            End = end,
            Granule = (int)granule,
            Parts = [.. group]
        };
        // Wide: a merged range can hold more elements than an int does, and the count plus a page rounds past int.MaxValue
        // for an argument that is nearly that large
        var elements = ((long)(end - start) + granule - 1) / granule;
        range.Pages = new RacePage?[checked((int)((elements + RacePage.Elements - 1) / RacePage.Elements))];
        return range;
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
}

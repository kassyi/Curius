namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A table in which every feasible combination of values of any <c>strength</c> axes appears in some
/// row.</summary>
/// <param name="Rows">The rows, one value index per axis.</param>
/// <param name="CoveredTuples">The number of combinations the rows cover.</param>
/// <param name="InfeasibleTuples">The number of combinations that no row can hold because of the constraints.</param>
internal sealed record CoveringArray(IReadOnlyList<int[]> Rows, int CoveredTuples, int InfeasibleTuples)
{
    // Rows tried per uncovered combination; the one that covers the most is kept
    private const int CandidatesPerRow = 20;

    /// <summary>
    /// Builds the table greedily. The result depends only on the arguments.
    /// </summary>
    /// <param name="axisSizes">The number of values of each axis.</param>
    /// <param name="strength">The number of axes in a combination.</param>
    /// <param name="seed">The seed of the row choice.</param>
    /// <param name="areCompatible">Whether two values (axis, value, axis, value) can stand in one row.</param>
    /// <param name="extra">More axes whose combinations the table covers, and which of them it needs; a free axis of the
    /// tested row is -1.</param>
    internal static CoveringArray Build(
        IReadOnlyList<int> axisSizes,
        int strength,
        ulong seed,
        Func<int, int, int, int, bool> areCompatible,
        (int[] Axes, Func<int[], bool> IsNeeded)? extra = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(strength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(strength, axisSizes.Count);
        var random = new FuzzRandom(seed);
        var axisSets = Combinations(axisSizes.Count, strength);
        if (extra is { } added)
        {
            axisSets.Add(added.Axes);
        }

        var pending = new List<int[]>();
        var uncovered = new HashSet<long>();
        int infeasible = 0;
        foreach (int[] axes in axisSets)
        {
            foreach (int[] row in PartialRows(axisSizes, axes))
            {
                if (axes == extra?.Axes && !extra.Value.IsNeeded(row))
                {
                    continue;
                }

                if (TryComplete(row, axisSizes, areCompatible, random) is null)
                {
                    infeasible++;
                    continue;
                }

                pending.Add(row);
                uncovered.Add(Key(row, axes, axisSizes));
            }
        }

        int covered = uncovered.Count;
        Shuffle(pending, random);
        var rows = new List<int[]>();
        foreach (int[] partial in pending)
        {
            if (!uncovered.Contains(Key(partial, AssignedAxes(partial), axisSizes)))
            {
                continue;
            }

            int[] best = [];
            int bestGain = 0;
            for (int candidate = 0; candidate < CandidatesPerRow; candidate++)
            {
                int[] row = TryComplete(partial, axisSizes, areCompatible, random)
                    ?? throw new InvalidOperationException("A feasible combination could not be completed.");
                int gain = CountUncovered(row, axisSets, axisSizes, uncovered);
                if (gain > bestGain)
                {
                    (best, bestGain) = (row, gain);
                }
            }

            rows.Add(best);
            foreach (int[] axes in axisSets)
            {
                uncovered.Remove(Key(best, axes, axisSizes));
            }
        }

        return new CoveringArray(rows, covered, infeasible);
    }

    /// <summary>Returns every set of <paramref name="size"/> axes out of <paramref name="count"/>, each
    /// ascending.</summary>
    internal static List<int[]> Combinations(int count, int size)
    {
        var result = new List<int[]>();
        int[] current = new int[size];
        Extend(0, 0);
        return result;

        void Extend(int position, int next)
        {
            if (position == size)
            {
                result.Add((int[])current.Clone());
                return;
            }

            for (int axis = next; axis < count; axis++)
            {
                current[position] = axis;
                Extend(position + 1, axis + 1);
            }
        }
    }

    // Every assignment of values to the given axes; -1 marks a free axis
    private static IEnumerable<int[]> PartialRows(IReadOnlyList<int> axisSizes, int[] axes)
    {
        int[] row = new int[axisSizes.Count];
        Array.Fill(row, -1);
        foreach (int axis in axes)
        {
            row[axis] = 0;
        }

        while (true)
        {
            yield return (int[])row.Clone();
            int position = axes.Length - 1;
            while (position >= 0 && ++row[axes[position]] == axisSizes[axes[position]])
            {
                row[axes[position--]] = 0;
            }

            if (position < 0)
            {
                yield break;
            }
        }
    }

    // Fills the free axes with random values that fit the constraints, or returns null when no values fit
    private static int[]? TryComplete(
        int[] partial,
        IReadOnlyList<int> axisSizes,
        Func<int, int, int, int, bool> areCompatible,
        FuzzRandom random)
    {
        foreach (int axis in AssignedAxes(partial))
        {
            if (!Fits(partial, axis, areCompatible))
            {
                return null;
            }
        }

        var free = new List<int>();
        for (int axis = 0; axis < partial.Length; axis++)
        {
            if (partial[axis] < 0)
            {
                free.Add(axis);
            }
        }

        Shuffle(free, random);
        int[] row = (int[])partial.Clone();
        return Fill(0) ? row : null;

        bool Fill(int position)
        {
            if (position == free.Count)
            {
                return true;
            }

            int axis = free[position];
            int start = random.NextBelow(axisSizes[axis]);
            for (int offset = 0; offset < axisSizes[axis]; offset++)
            {
                row[axis] = (start + offset) % axisSizes[axis];
                if (Fits(row, axis, areCompatible) && Fill(position + 1))
                {
                    return true;
                }
            }

            row[axis] = -1;
            return false;
        }
    }

    private static bool Fits(int[] row, int axis, Func<int, int, int, int, bool> areCompatible)
    {
        for (int other = 0; other < row.Length; other++)
        {
            if (other != axis && row[other] >= 0 && !areCompatible(axis, row[axis], other, row[other]))
            {
                return false;
            }
        }

        return true;
    }

    private static int[] AssignedAxes(int[] row)
    {
        var axes = new List<int>();
        for (int axis = 0; axis < row.Length; axis++)
        {
            if (row[axis] >= 0)
            {
                axes.Add(axis);
            }
        }

        return [.. axes];
    }

    private static int CountUncovered(
        int[] row,
        List<int[]> axisSets,
        IReadOnlyList<int> axisSizes,
        HashSet<long> uncovered)
    {
        int count = 0;
        foreach (int[] axes in axisSets)
        {
            count += uncovered.Contains(Key(row, axes, axisSizes)) ? 1 : 0;
        }

        return count;
    }

    // A mixed-radix number with one digit per axis; 0 stands for an axis outside the combination
    private static long Key(int[] row, int[] axes, IReadOnlyList<int> axisSizes)
    {
        long key = 0;
        int next = 0;
        for (int axis = 0; axis < row.Length; axis++)
        {
            bool isMember = next < axes.Length && axes[next] == axis;
            key = checked((key * (axisSizes[axis] + 1)) + (isMember ? row[axis] + 1 : 0));
            next += isMember ? 1 : 0;
        }

        return key;
    }

    private static void Shuffle<T>(List<T> items, FuzzRandom random)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int other = random.NextBelow(i + 1);
            (items[i], items[other]) = (items[other], items[i]);
        }
    }
}

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A table in which every feasible combination of values of any <c>strength</c> axes appears in some
/// row.</summary>
/// <param name="Rows">The rows, one value index per axis.</param>
/// <param name="Combinations">The covered combinations: rows in which -1 marks the axes outside the combination.</param>
/// <param name="InfeasibleTuples">The number of combinations that no row can hold because of the constraints.</param>
internal sealed record CoveringArray(
    IReadOnlyList<int[]> Rows,
    IReadOnlyList<int[]> Combinations,
    int InfeasibleTuples)
{
    // Rows tried per uncovered combination; the one that covers the most is kept
    private const int CandidatesPerRow = 20;

    /// <summary>The number of combinations the rows cover.</summary>
    internal int CoveredTuples => Combinations.Count;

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
        var search = new CoveringRowSearch(axisSizes, areCompatible, random);
        var axisSets = AxisSets(axisSizes.Count, strength);
        if (extra is { } added)
        {
            axisSets.Add(added.Axes);
        }

        var feasible = new List<int[]>();
        int infeasible = 0;
        foreach (int[] axes in axisSets)
        {
            foreach (int[] row in PartialRows(axisSizes, axes))
            {
                if (axes == extra?.Axes && !extra.Value.IsNeeded(row))
                {
                    continue;
                }

                if (search.Find(search.ChoicesOf(row), []) is not null)
                {
                    feasible.Add(row);
                }
                else if (search.GaveUp)
                {
                    throw new InvalidOperationException("The search for a row that holds a combination gave up.");
                }
                else
                {
                    infeasible++;
                }
            }
        }

        var rows = Cover(axisSizes, feasible, static _ => [], search, random);
        return new CoveringArray(rows, feasible, infeasible);
    }

    /// <summary>Returns rows that hold every one of <paramref name="combinations"/>, except the ones for which the search
    /// finds no row.</summary>
    /// <param name="axisSizes">The number of values of each axis.</param>
    /// <param name="combinations">The combinations: rows in which -1 marks a free axis.</param>
    /// <param name="forbiddenFor">The combinations that a row for the given one must not hold.</param>
    /// <param name="search">The search for a row.</param>
    /// <param name="random">The source of the order.</param>
    internal static List<int[]> Cover(
        IReadOnlyList<int> axisSizes,
        IReadOnlyList<int[]> combinations,
        Func<int[], IReadOnlyList<IReadOnlyList<(int Axis, int Value)>>> forbiddenFor,
        CoveringRowSearch search,
        FuzzRandom random)
    {
        var uncovered = new HashSet<long>();
        var axisSets = new Dictionary<int, int[]>();
        foreach (int[] combination in combinations)
        {
            int[] axes = AssignedAxes(combination);
            int set = 0;
            foreach (int axis in axes)
            {
                set |= 1 << axis;
            }

            axisSets.TryAdd(set, axes);
            uncovered.Add(Key(combination, axes, axisSizes));
        }

        var pending = new List<int[]>(combinations);
        Shuffle(pending, random);
        var rows = new List<int[]>();
        foreach (int[] combination in pending)
        {
            if (!uncovered.Contains(Key(combination, AssignedAxes(combination), axisSizes)))
            {
                continue;
            }

            int[] best = [];
            int bestGain = 0;
            ulong[] choices = search.ChoicesOf(combination);
            var forbidden = forbiddenFor(combination);
            for (int candidate = 0; candidate < CandidatesPerRow; candidate++)
            {
                if (search.Find(choices, forbidden) is not { } row)
                {
                    break;
                }

                int gain = 0;
                foreach (int[] axes in axisSets.Values)
                {
                    gain += uncovered.Contains(Key(row, axes, axisSizes)) ? 1 : 0;
                }

                if (gain > bestGain)
                {
                    (best, bestGain) = (row, gain);
                }
            }

            if (bestGain == 0)
            {
                continue;
            }

            rows.Add(best);
            foreach (int[] axes in axisSets.Values)
            {
                uncovered.Remove(Key(best, axes, axisSizes));
            }
        }

        return rows;
    }

    /// <summary>Returns every set of <paramref name="size"/> axes out of <paramref name="count"/>, each
    /// ascending.</summary>
    internal static List<int[]> AxisSets(int count, int size)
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

    /// <summary>Returns the axes on which <paramref name="row"/> has a value.</summary>
    internal static int[] AssignedAxes(int[] row)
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

    /// <summary>
    /// Returns a number for the values of <paramref name="row"/> on <paramref name="axes"/>: mixed radix with one digit
    /// per axis, where 0 stands for an axis outside the combination.
    /// </summary>
    internal static long Key(int[] row, int[] axes, IReadOnlyList<int> axisSizes)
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

    private static void Shuffle<T>(List<T> items, FuzzRandom random)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int other = random.NextBelow(i + 1);
            (items[i], items[other]) = (items[other], items[i]);
        }
    }
}

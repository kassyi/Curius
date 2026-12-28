namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A combination of axis values whose rows all fail.</summary>
/// <param name="Values">The axis and value indices, by axis.</param>
/// <param name="Rows">The indices of the failing rows that hold the combination.</param>
internal sealed record MatrixGroup(IReadOnlyList<(int Axis, int Value)> Values, IReadOnlyList<int> Rows);

/// <summary>Finds the smallest combinations of axis values that explain the failing rows of a run.</summary>
internal static class MatrixCluster
{
    /// <summary>The largest number of axes in a combination.</summary>
    internal const int MaxAxes = 3;

    /// <summary>
    /// Returns combinations that cover every failing row, chosen greedily: the one that covers the most rows first, and
    /// the one with fewer axes among equals. No passing row holds a returned combination. A failing row that shares each of its
    /// combinations with a passing row comes back as a group of its own with all its values.
    /// </summary>
    /// <param name="rows">The rows, one value index per axis.</param>
    /// <param name="failed">Whether each row failed.</param>
    internal static List<MatrixGroup> Find(IReadOnlyList<int[]> rows, IReadOnlyList<bool> failed)
    {
        var groups = new List<MatrixGroup>();
        if (rows.Count == 0)
        {
            return groups;
        }

        var candidates = Candidates(rows, failed);
        var open = new HashSet<int>();
        for (int row = 0; row < rows.Count; row++)
        {
            if (failed[row])
            {
                open.Add(row);
            }
        }

        while (open.Count > 0)
        {
            MatrixGroup? best = null;
            int bestGain = 0;
            foreach (var candidate in candidates)
            {
                int gain = 0;
                foreach (int row in candidate.Rows)
                {
                    gain += open.Contains(row) ? 1 : 0;
                }

                // Candidates come in the order of their size, so an equal gain keeps the smaller one
                if (gain > bestGain)
                {
                    (best, bestGain) = (candidate, gain);
                }
            }

            best ??= WholeRow(rows, Smallest(open));
            groups.Add(best);
            open.ExceptWith(best.Rows);
        }

        return groups;
    }

    private static List<MatrixGroup> Candidates(IReadOnlyList<int[]> rows, IReadOnlyList<bool> failed)
    {
        var candidates = new List<MatrixGroup>();
        for (int size = 1; size <= Math.Min(MaxAxes, rows[0].Length); size++)
        {
            foreach (int[] axes in CoveringArray.Combinations(rows[0].Length, size))
            {
                var failing = new SortedDictionary<long, List<int>>();
                var passing = new HashSet<long>();
                for (int row = 0; row < rows.Count; row++)
                {
                    long key = 0;
                    foreach (int axis in axes)
                    {
                        key = (key << 16) | (uint)rows[row][axis];
                    }

                    if (!failed[row])
                    {
                        passing.Add(key);
                    }
                    else if (failing.TryGetValue(key, out var members))
                    {
                        members.Add(row);
                    }
                    else
                    {
                        failing[key] = [row];
                    }
                }

                foreach (var (key, members) in failing)
                {
                    if (!passing.Contains(key))
                    {
                        candidates.Add(new MatrixGroup(ValuesOf(rows[members[0]], axes), members));
                    }
                }
            }
        }

        return candidates;
    }

    private static MatrixGroup WholeRow(IReadOnlyList<int[]> rows, int row)
    {
        int[] axes = new int[rows[row].Length];
        for (int axis = 0; axis < axes.Length; axis++)
        {
            axes[axis] = axis;
        }

        return new MatrixGroup(ValuesOf(rows[row], axes), [row]);
    }

    private static List<(int Axis, int Value)> ValuesOf(int[] row, int[] axes)
    {
        var values = new List<(int Axis, int Value)>(axes.Length);
        foreach (int axis in axes)
        {
            values.Add((axis, row[axis]));
        }

        return values;
    }

    private static int Smallest(HashSet<int> items)
    {
        int smallest = int.MaxValue;
        foreach (int item in items)
        {
            smallest = Math.Min(smallest, item);
        }

        return smallest;
    }
}

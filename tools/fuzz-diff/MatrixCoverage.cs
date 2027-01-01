using System.Globalization;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>What a run compared of the combinations that its table holds.</summary>
/// <param name="Compared">The combinations of each lowering that a matching kernel holds: the state machine, then the
/// stack.</param>
/// <param name="Combinations">The number of combinations of the table.</param>
/// <param name="AddedCells">The cells added for combinations that the table did not compare.</param>
/// <param name="Rounds">The rounds in which they were added.</param>
/// <param name="Gaps">The combinations that no kernel compared, counted by reason.</param>
internal sealed record MatrixCoverage(
    (int StateMachine, int Stack) Compared,
    int Combinations,
    int AddedCells,
    int Rounds,
    IReadOnlyDictionary<string, int> Gaps)
{
    private const int MaxRounds = 3;

    // A combination is left alone as one that always fails only when this many kernels with it failed. With fewer, the
    // failure may be that of another combination in the same cells, and the next round tells them apart
    private const int MinFailures = 3;

    /// <summary>
    /// Counts the combinations that a matching kernel holds, for each lowering of the CPU paths, and adds cells for the
    /// others: a kernel that fails hides every combination it holds. The new cells keep away from the combinations that
    /// always failed. It stops after three rounds or when a round adds nothing.
    /// </summary>
    /// <param name="session">The results of the whole table; the new cells are added to it.</param>
    /// <param name="combinations">The combinations of the table: rows in which -1 marks a free axis.</param>
    /// <param name="axisSizes">The number of values of each axis.</param>
    /// <param name="areCompatible">Whether two values (axis, value, axis, value) can stand in one row.</param>
    /// <param name="seed">The seed of the row choice.</param>
    internal static MatrixCoverage Extend(
        MatrixSession session,
        IReadOnlyList<int[]> combinations,
        IReadOnlyList<int> axisSizes,
        Func<int, int, int, int, bool> areCompatible,
        ulong seed)
    {
        int tableCells = session.Cells;
        var random = new FuzzRandom(seed);
        var search = new CoveringRowSearch(axisSizes, areCompatible, random);
        int rounds = 0;
        (var stateMachine, var stack) = (Open(false), Open(true));
        while (rounds < MaxRounds)
        {
            var rows = new List<(int[] Values, bool IsStack)>();
            AddRows(stateMachine, isStack: false);
            AddRows(stack, isStack: true);
            if (rows.Count == 0)
            {
                break;
            }

            session.RunMore(rows);
            rounds++;
            int before = stateMachine.Missing.Count + stack.Missing.Count;
            (stateMachine, stack) = (Open(false), Open(true));
            if (stateMachine.Missing.Count + stack.Missing.Count == before)
            {
                break;
            }

            void AddRows(OpenCombinations open, bool isStack)
            {
                var wanted = open.Missing.FindAll(c => BlockedBy(c, open.Failing) is null);
                foreach (int[] row in CoveringArray.Cover(axisSizes, wanted, Avoid, search, random))
                {
                    rows.Add((row, isStack));
                }

                // The row must hold the combination itself, whatever failed with it
                List<IReadOnlyList<(int Axis, int Value)>> Avoid(int[] combination)
                {
                    var avoided = new List<IReadOnlyList<(int Axis, int Value)>>();
                    foreach (var group in open.Failing)
                    {
                        if (!CoveringRowSearch.Holds(combination, group.Values))
                        {
                            avoided.Add(group.Values);
                        }
                    }

                    return avoided;
                }
            }
        }

        var gaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        CountGaps(stateMachine, "state machine");
        CountGaps(stack, "stack");
        return new MatrixCoverage(
            (combinations.Count - stateMachine.Missing.Count, combinations.Count - stack.Missing.Count),
            combinations.Count,
            session.Cells - tableCells,
            rounds,
            gaps);

        OpenCombinations Open(bool onStack) => Find(session.Results, combinations, axisSizes, onStack);

        void CountGaps(OpenCombinations open, string lowering)
        {
            foreach (int[] combination in open.Missing)
            {
                string reason = BlockedBy(combination, open.Failing) is { } group
                    ? $"{lowering}: always {open.Outcome(group)} with {MatrixAxes.Describe(group.Values)}"
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"{lowering}: still open after {rounds} more rounds: {MatrixAxes.Describe(ValuesOf(combination))}");
                gaps[reason] = gaps.GetValueOrDefault(reason) + 1;
            }
        }
    }

    private static List<(int Axis, int Value)> ValuesOf(int[] combination)
    {
        var values = new List<(int Axis, int Value)>();
        foreach (int axis in CoveringArray.AssignedAxes(combination))
        {
            values.Add((axis, combination[axis]));
        }

        return values;
    }

    private static MatrixGroup? BlockedBy(int[] combination, List<MatrixGroup> failing)
    {
        foreach (var group in failing)
        {
            if (group.Rows.Count >= MinFailures && CoveringRowSearch.Holds(combination, group.Values))
            {
                return group;
            }
        }

        return null;
    }

    // An Auto kernel stands for the state machine and a Stack kernel for the stack. An Auto kernel that ran on a stack
    // compares nothing of the state machine, but its match counts for the stack
    private static OpenCombinations Find(
        IReadOnlyList<MatrixResult> results,
        IReadOnlyList<int[]> combinations,
        IReadOnlyList<int> axisSizes,
        bool onStack)
    {
        var rows = new List<int[]>();
        var failed = new List<bool>();
        var members = new List<MatrixResult>();
        var matching = new List<int[]>();
        foreach (var result in results)
        {
            bool isCompared = result.Outcome == MatrixOutcome.Match && result.RanOnStack == onStack;
            if (isCompared)
            {
                matching.Add(result.Kernel.Values);
            }

            if (isCompared || result.Kernel.IsStack == onStack)
            {
                rows.Add(result.Kernel.Values);
                failed.Add(!isCompared);
                members.Add(result);
            }
        }

        var held = new HashSet<long>();
        var axisSets = new Dictionary<int, int[]>();
        foreach (int[] combination in combinations)
        {
            int[] axes = CoveringArray.AssignedAxes(combination);
            int set = 0;
            foreach (int axis in axes)
            {
                set |= 1 << axis;
            }

            if (axisSets.TryAdd(set, axes))
            {
                foreach (int[] row in matching)
                {
                    held.Add(CoveringArray.Key(row, axes, axisSizes));
                }
            }
        }

        var missing = new List<int[]>();
        foreach (int[] combination in combinations)
        {
            if (!held.Contains(CoveringArray.Key(combination, CoveringArray.AssignedAxes(combination), axisSizes)))
            {
                missing.Add(combination);
            }
        }

        return new OpenCombinations(missing, MatrixCluster.Find(rows, failed), members, onStack);
    }

    /// <summary>What one lowering has not compared.</summary>
    /// <param name="Missing">The combinations that no matching kernel holds.</param>
    /// <param name="Failing">The combinations that only kernels without a match hold.</param>
    /// <param name="Members">The results that the rows of <paramref name="Failing"/> stand for.</param>
    /// <param name="OnStack">Whether the lowering is the stack.</param>
    private sealed record OpenCombinations(
        List<int[]> Missing,
        List<MatrixGroup> Failing,
        List<MatrixResult> Members,
        bool OnStack)
    {
        // Every way in which the kernels of the group failed to compare this lowering
        internal string Outcome(MatrixGroup group)
        {
            var outcomes = new SortedSet<string>(StringComparer.Ordinal);
            foreach (int row in group.Rows)
            {
                var result = Members[row];
                outcomes.Add(
                    !OnStack && result.RanOnStack == true ? "a run on a stack"
                    : result.Outcome == MatrixOutcome.Match ? "a run without a stack"
                    : $"{result.Outcome} {result.Code}");
            }

            return string.Join(" or ", outcomes);
        }
    }
}

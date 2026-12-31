namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>One cause of failures: values of a few axes with which every tried kernel failed in the same way.</summary>
/// <param name="Outcome">The outcome of the failing kernels.</param>
/// <param name="Code">Their code.</param>
/// <param name="Values">The failing values of each axis that matters; the last axis is the execution model. The kernels
/// whose cause is not settled have <see langword="null"/>.</param>
/// <param name="Plainest">The failing kernel with the fewest special values.</param>
/// <param name="Failures">The number of failing kernels with these values.</param>
internal sealed record MatrixCause(
    MatrixOutcome Outcome,
    string Code,
    IReadOnlyDictionary<int, HashSet<int>>? Values,
    MatrixResult Plainest,
    int Failures);

/// <summary>
/// Settles the causes of the failures of a run by running more cells. A covering array alone cannot tell which of the
/// values that its failing cells share is to blame.
/// </summary>
/// <remarks>
/// For each kind of failure it takes the plainest failing kernel and changes one axis after the other to every other
/// value: an axis whose values all fail does not matter. Then it tries cells that hold the rest. A passing cell disproves
/// a value; a failing cell proves nothing, since it may have another cause. The failures that a settled cause explains
/// are set aside, and the next one is looked for among the others. When the cells run out or a cell disproves what was
/// found, the failures are reported as not settled.
/// </remarks>
internal sealed class MatrixCauses
{
    /// <summary>The cells that may be added for one kind of failure.</summary>
    internal const int CellsPerKind = 600;

    private const int SamplesPerCheck = 6;
    private const int MaxChecks = 4;

    private readonly MatrixSession _session;
    private readonly int[] _sizes;
    private readonly Func<int, int, int, int, bool> _areCompatible;
    private readonly CoveringRowSearch _search;
    private readonly int[] _allAxes;
    private readonly Dictionary<long, MatrixResult> _seen = [];
    private int _read;

    private MatrixCauses(
        MatrixSession session,
        IReadOnlyList<int> axisSizes,
        Func<int, int, int, int, bool> areCompatible,
        ulong seed)
    {
        int model = axisSizes.Count;
        _session = session;
        _sizes = [.. axisSizes, 2];
        _areCompatible = (a, valueA, b, valueB) => a == model || b == model || areCompatible(a, valueA, b, valueB);
        _search = new CoveringRowSearch(_sizes, _areCompatible, new FuzzRandom(seed));
        _allAxes = new int[_sizes.Length];
        for (int axis = 0; axis < _allAxes.Length; axis++)
        {
            _allAxes[axis] = axis;
        }

        ReadResults();
    }

    private enum Verdict
    {
        // Not run, or failed in another way, which says nothing about this one
        Unknown,
        Passes,
        Fails,
    }

    /// <summary>Settles the causes of every kind of failure of <paramref name="session"/>. The cells it runs are added to
    /// the session.</summary>
    /// <param name="session">The results so far.</param>
    /// <param name="axisSizes">The number of values of each axis.</param>
    /// <param name="areCompatible">Whether two values (axis, value, axis, value) can stand in one row.</param>
    /// <param name="seed">The seed of the row choice.</param>
    internal static List<MatrixCause> Settle(
        MatrixSession session,
        IReadOnlyList<int> axisSizes,
        Func<int, int, int, int, bool> areCompatible,
        ulong seed)
    {
        var causes = new MatrixCauses(session, axisSizes, areCompatible, seed);
        var kinds = new SortedSet<(MatrixOutcome Outcome, string Code)>();
        foreach (var result in session.Results)
        {
            if (result.Outcome is not (MatrixOutcome.Match or MatrixOutcome.NotCompared))
            {
                kinds.Add((result.Outcome, result.Code));
            }
        }

        // Every kind asks for cells at the same time, so that the kinds share the builds
        var searches = new List<KindSearch>();
        var running = new List<IEnumerator<List<int[]>>>();
        foreach (var (outcome, code) in kinds)
        {
            var search = new KindSearch(causes, outcome, code);
            searches.Add(search);
            running.Add(search.Steps().GetEnumerator());
        }

        while (true)
        {
            running.RemoveAll(static steps => !steps.MoveNext());
            if (running.Count == 0)
            {
                break;
            }

            var wanted = new Dictionary<long, int[]>();
            foreach (var steps in running)
            {
                foreach (int[] row in steps.Current)
                {
                    wanted.TryAdd(causes.Key(row), row);
                }
            }

            var cells = new List<(int[] Values, bool IsStack)>();
            foreach (int[] row in wanted.Values)
            {
                cells.Add((row[..^1], row[^1] == 1));
            }

            session.RunMore(cells);
            causes.ReadResults();
        }

        // A kind that only the added cells showed was not searched; its kernels are reported as not settled
        var late = new SortedSet<(MatrixOutcome Outcome, string Code)>();
        foreach (var result in session.Results)
        {
            if (result.Outcome is not (MatrixOutcome.Match or MatrixOutcome.NotCompared) &&
                !kinds.Contains((result.Outcome, result.Code)))
            {
                late.Add((result.Outcome, result.Code));
            }
        }

        foreach (var (outcome, code) in late)
        {
            searches.Add(new KindSearch(causes, outcome, code));
        }

        var settled = new List<MatrixCause>();
        foreach (var search in searches)
        {
            search.AddTo(settled);
        }

        return settled;
    }

    private static int[] RowOf(MatrixResult result) =>
        [.. result.Kernel.Values, result.Kernel.IsStack ? 1 : 0];

    private static bool IsIn(int[] row, Dictionary<int, HashSet<int>> cause)
    {
        foreach (var (axis, values) in cause)
        {
            if (!values.Contains(row[axis]))
            {
                return false;
            }
        }

        return true;
    }

    private void ReadResults()
    {
        for (; _read < _session.Results.Count; _read++)
        {
            _seen.TryAdd(Key(RowOf(_session.Results[_read])), _session.Results[_read]);
        }
    }

    private long Key(int[] row) => CoveringArray.Key(row, _allAxes, _sizes);

    private bool IsFeasible(int[] row)
    {
        for (int a = 0; a < row.Length; a++)
        {
            for (int b = a + 1; b < row.Length; b++)
            {
                if (!_areCompatible(a, row[a], b, row[b]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // Different random cells that hold the cause
    private List<int[]> Sample(Dictionary<int, HashSet<int>> cause)
    {
        ulong[] choices = _search.AnyRow();
        foreach (var (axis, values) in cause)
        {
            choices[axis] = 0;
            foreach (int value in values)
            {
                choices[axis] |= 1UL << value;
            }
        }

        var rows = new Dictionary<long, int[]>();
        for (int attempt = 0; attempt < 60 * SamplesPerCheck && rows.Count < SamplesPerCheck; attempt++)
        {
            if (_search.Find(choices, []) is not { } row)
            {
                break;
            }

            rows.TryAdd(Key(row), row);
        }

        return [.. rows.Values];
    }

    /// <summary>The search for the causes of one kind of failure.</summary>
    private sealed class KindSearch(MatrixCauses owner, MatrixOutcome outcome, string code)
    {
        private readonly List<(Dictionary<int, HashSet<int>> Values, int[] Row)> _causes = [];
        private readonly HashSet<long> _unsettled = [];
        private int _cells;

        /// <summary>Returns the cells it needs next; the caller runs them before it goes on.</summary>
        internal IEnumerable<List<int[]>> Steps()
        {
            while (Plainest(Open(withUnsettled: false)) is { } start)
            {
                // Marked as settled only at the end, so that every way out leaves it open
                _unsettled.Add(owner.Key(start));
                var variants = new List<int[]>[start.Length];
                var wanted = new List<int[]>();
                for (int axis = 0; axis < start.Length; axis++)
                {
                    variants[axis] = Variants(start, axis);
                    wanted.AddRange(variants[axis]);
                }

                if (!TryRequest(wanted, out var request))
                {
                    yield break;
                }

                if (request.Count > 0)
                {
                    yield return request;
                }

                var cause = new Dictionary<int, HashSet<int>>();
                var untried = new List<int>();
                for (int axis = 0; axis < start.Length; axis++)
                {
                    var (passes, fails) = Count(variants[axis]);
                    if (passes == 0 && fails > 0)
                    {
                        continue;
                    }

                    cause[axis] = [start[axis]];
                    foreach (int[] row in variants[axis])
                    {
                        if (Judge(row) == Verdict.Fails)
                        {
                            cause[axis].Add(row[axis]);
                        }
                    }

                    if (passes + fails == 0)
                    {
                        untried.Add(axis);
                    }
                }

                foreach (int axis in untried)
                {
                    var wider = new Dictionary<int, HashSet<int>>(cause);
                    wider.Remove(axis);
                    var sample = owner.Sample(wider);
                    if (!TryRequest(sample, out request))
                    {
                        yield break;
                    }

                    if (request.Count > 0)
                    {
                        yield return request;
                    }

                    if (Count(sample) is (0, > 0))
                    {
                        cause = wider;
                    }
                }

                for (int check = 0; check < MaxChecks; check++)
                {
                    var sample = SampleEachValue(cause);
                    if (!TryRequest(sample, out request))
                    {
                        yield break;
                    }

                    if (request.Count > 0)
                    {
                        yield return request;
                    }

                    if (!DropDisproved(cause, start, sample))
                    {
                        break;
                    }
                }

                if (!IsDisproved(cause))
                {
                    _unsettled.Remove(owner.Key(start));
                    _causes.RemoveAll(older => IsPartOf(older.Values, cause));
                    _causes.Add((cause, start));
                }
            }
        }

        internal void AddTo(List<MatrixCause> causes)
        {
            foreach (var (values, row) in _causes)
            {
                int failures = 0;
                foreach (var result in owner._seen.Values)
                {
                    failures += IsThisKind(result) && IsIn(RowOf(result), values) ? 1 : 0;
                }

                causes.Add(new MatrixCause(outcome, code, values, owner._seen[owner.Key(row)], failures));
            }

            var open = Open(withUnsettled: true);
            if (Plainest(open) is { } plainest)
            {
                causes.Add(new MatrixCause(outcome, code, null, owner._seen[owner.Key(plainest)], open.Count));
            }
        }

        private static bool IsPartOf(Dictionary<int, HashSet<int>> part, Dictionary<int, HashSet<int>> whole)
        {
            foreach (var (axis, values) in whole)
            {
                if (!part.TryGetValue(axis, out var narrower) || !narrower.IsSubsetOf(values))
                {
                    return false;
                }
            }

            return true;
        }

        // The row with the fewest special values; the smallest value indices decide between equals
        private static int[]? Plainest(List<int[]> rows)
        {
            int[]? plainest = null;
            foreach (int[] row in rows)
            {
                if (plainest is null || Compare(row, plainest) < 0)
                {
                    plainest = row;
                }
            }

            return plainest;

            static int Compare(int[] left, int[] right)
            {
                int difference = right.AsSpan().Count(0) - left.AsSpan().Count(0);
                return difference != 0 ? difference : left.AsSpan().SequenceCompareTo(right);
            }
        }

        private List<int[]> Open(bool withUnsettled)
        {
            var rows = new List<int[]>();
            foreach (var (key, result) in owner._seen)
            {
                int[] row = RowOf(result);
                if (IsThisKind(result) &&
                    (withUnsettled || !_unsettled.Contains(key)) &&
                    !_causes.Exists(cause => IsIn(row, cause.Values)))
                {
                    rows.Add(row);
                }
            }

            return rows;
        }

        private bool IsThisKind(MatrixResult result) =>
            result.Outcome == outcome && string.Equals(result.Code, code, StringComparison.Ordinal);

        private Verdict Judge(int[] row) =>
            !owner._seen.TryGetValue(owner.Key(row), out var result) ? Verdict.Unknown
            : result.Outcome == MatrixOutcome.Match ? Verdict.Passes
            : IsThisKind(result) ? Verdict.Fails
            : Verdict.Unknown;

        private (int Passes, int Fails) Count(List<int[]> rows)
        {
            (int passes, int fails) = (0, 0);
            foreach (int[] row in rows)
            {
                var verdict = Judge(row);
                passes += verdict == Verdict.Passes ? 1 : 0;
                fails += verdict == Verdict.Fails ? 1 : 0;
            }

            return (passes, fails);
        }

        private List<int[]> Variants(int[] start, int axis)
        {
            var variants = new List<int[]>();
            for (int value = 0; value < owner._sizes[axis]; value++)
            {
                int[] row = (int[])start.Clone();
                row[axis] = value;
                if (value != start[axis] && owner.IsFeasible(row))
                {
                    variants.Add(row);
                }
            }

            return variants;
        }

        // The rows without a result yet; false when they are more than this kind may still run
        private bool TryRequest(List<int[]> rows, out List<int[]> request)
        {
            var open = new Dictionary<long, int[]>();
            foreach (int[] row in rows)
            {
                long key = owner.Key(row);
                if (!owner._seen.ContainsKey(key))
                {
                    open.TryAdd(key, row);
                }
            }

            request = [.. open.Values];
            _cells += request.Count;
            return _cells <= CellsPerKind;
        }

        private List<int[]> SampleEachValue(Dictionary<int, HashSet<int>> cause)
        {
            var sample = new List<int[]>();
            foreach (var (axis, values) in cause)
            {
                if (values.Count > 1)
                {
                    foreach (int value in values)
                    {
                        sample.AddRange(owner.Sample(new Dictionary<int, HashSet<int>>(cause) { [axis] = [value] }));
                    }
                }
            }

            return sample.Count > 0 ? sample : owner.Sample(cause);
        }

        // A value stays when cells with it failed and none passed. The values of the first kernel stay in any case:
        // when a cell with them passes, the whole cause is wrong
        private bool DropDisproved(Dictionary<int, HashSet<int>> cause, int[] start, List<int[]> sample)
        {
            var dropped = new List<(int Axis, int Value)>();
            foreach (var (axis, values) in cause)
            {
                foreach (int value in values)
                {
                    if (value != start[axis] && Count(sample.FindAll(row => row[axis] == value)) is not (0, > 0))
                    {
                        dropped.Add((axis, value));
                    }
                }
            }

            foreach (var (axis, value) in dropped)
            {
                cause[axis].Remove(value);
            }

            return dropped.Count > 0;
        }

        private bool IsDisproved(Dictionary<int, HashSet<int>> cause)
        {
            foreach (var result in owner._seen.Values)
            {
                if (result.Outcome == MatrixOutcome.Match && IsIn(RowOf(result), cause))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

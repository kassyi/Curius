using System.Globalization;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Writes the report of a matrix run: the counts, then the failures grouped by the values they share.</summary>
internal static class MatrixReport
{
    /// <summary>Returns the report of <paramref name="tally"/>.</summary>
    /// <param name="tally">The counts.</param>
    /// <param name="coverage">The combinations that were compared, or <see langword="null"/> for a part of a table.</param>
    /// <param name="causes">The settled causes, or <see langword="null"/> when they were not looked for.</param>
    /// <param name="batchesAtBuildLimit">The batches whose kernels did not run because the builds ran out.</param>
    internal static string Render(
        MatrixTally tally,
        MatrixCoverage? coverage = null,
        IReadOnlyList<MatrixCause>? causes = null,
        int batchesAtBuildLimit = 0)
    {
        using var writer = new SourceWriter();
        var repeated = Repeated(tally.Results);

        writer.Append(Text($"cells {tally.GeneratedCells} = match {tally.Count(MatrixOutcome.Match)}"));
        writer.Append(Text($" + mismatch {tally.Count(MatrixOutcome.Mismatch)}"));
        writer.Append(Text($" + expected diagnostic {tally.Count(MatrixOutcome.ExpectedDiagnostic)}"));
        writer.Append(Text($" + unexpected diagnostic {tally.Count(MatrixOutcome.UnexpectedDiagnostic)}"));
        writer.Append(Text($" + managed build failure {tally.Count(MatrixOutcome.ManagedBuildFailure)}"));
        writer.AppendLine(Text($" + native build failure {tally.Count(MatrixOutcome.NativeBuildFailure)}"));
        writer.AppendLineIf(
            tally.Count(MatrixOutcome.ManagedBuildFailure) > 0,
            "the native path of a kernel with a managed build failure is not checked");
        writer.AppendLineIf(
            tally.UnaccountedCells != 0,
            Text($"ERROR: {tally.UnaccountedCells} cells have no result, so the sum does not hold"));
        writer.AppendLineIf(tally.LostKernels != 0, Text($"ERROR: {tally.LostKernels} kernels have no result"));
        writer.AppendLineIf(tally.ComparedCells == 0, "ERROR: no cell was compared");
        writer.AppendLine(Text(
            $"compared {tally.ComparedCells} cells; {repeated.Count} Auto kernels ran like the Stack kernel of their cell and are grouped once"));
        writer.AppendLineIf(
            batchesAtBuildLimit > 0,
            Text($"ERROR: {batchesAtBuildLimit} batches still failed to build after the last rebuild"));
        if (coverage is not null)
        {
            AppendCoverage(writer, coverage);
        }

        foreach (var stale in tally.Stale)
        {
            writer.AppendLine($"ERROR: an entry of matrix-expected.yml no longer fails: {stale.Reference}");
        }

        writer.AppendLine(Text($"failing kernels that matrix-expected.yml does not list: {tally.NewFailures}"));
        if (causes is not null)
        {
            AppendCauses(writer, tally, causes);
        }

        AppendGroups(writer, tally, repeated);
        return writer.ToString();
    }

    private static void AppendCoverage(SourceWriter writer, MatrixCoverage coverage)
    {
        writer.AppendLine(Text(
            $"combinations compared: state machine {coverage.Compared.StateMachine}, stack {coverage.Compared.Stack}, ") +
            Text($"of {coverage.Combinations} each; {coverage.AddedCells} cells added in {coverage.Rounds} rounds"));
        foreach (var (reason, count) in coverage.Gaps)
        {
            writer.AppendLine(Text($"  {count} not compared, {reason}"));
        }
    }

    private static void AppendCauses(SourceWriter writer, MatrixTally tally, IReadOnlyList<MatrixCause> causes)
    {
        foreach (var cause in causes)
        {
            writer.AppendLine();
            string values = cause.Values is null ? "the cause is not settled" : MatrixAxes.Describe(cause.Values);
            writer.AppendLine(Text($"cause of {cause.Outcome} {cause.Code}: {values}; {cause.Failures} failing kernels"));
            writer.AppendLine($"  listed as: {tally.Find(cause.Plainest)?.Reference ?? "not listed"}");
            AppendKernel(writer, cause.Plainest);
        }
    }

    private static void AppendKernel(SourceWriter writer, MatrixResult result)
    {
        writer.AppendLine($"  {result.Detail}");
        foreach (string line in FuzzSyntaxHelpers.SplitNonEmpty(MatrixCellEmitter.RenderKernel(result.Kernel), "\r\n"))
        {
            writer.AppendLine("  " + line);
        }
    }

    // The Auto kernels that ran on a stack, read the mask as the Stack kernel of the same cell does, and gave the same
    // result. Any other Auto kernel says something of its own.
    private static HashSet<MatrixResult> Repeated(IReadOnlyList<MatrixResult> results)
    {
        var stack = new Dictionary<int, MatrixResult>();
        foreach (var result in results)
        {
            if (result.Kernel.IsStack)
            {
                stack[result.Kernel.Cell] = result;
            }
        }

        var repeated = new HashSet<MatrixResult>();
        foreach (var result in results)
        {
            if (!result.Kernel.IsStack && result.RanOnStack &&
                MatrixAxes.Value(result.Kernel.Values, MatrixAxisId.Mask) == MatrixAxes.Yes &&
                stack.TryGetValue(result.Kernel.Cell, out var twin) &&
                result with { Kernel = twin.Kernel } == twin)
            {
                repeated.Add(result);
            }
        }

        return repeated;
    }

    private static void AppendGroups(SourceWriter writer, MatrixTally tally, HashSet<MatrixResult> repeated)
    {
        var kinds = new SortedSet<(MatrixOutcome Outcome, string Code)>();
        foreach (var result in tally.Results)
        {
            if (result.Outcome != MatrixOutcome.Match)
            {
                kinds.Add((result.Outcome, result.Code));
            }
        }

        foreach (var (outcome, code) in kinds)
        {
            // Only matches count as passing: a kernel that failed in another way says nothing about this one
            var members = new List<MatrixResult>();
            var rows = new List<int[]>();
            var failed = new List<bool>();
            foreach (var result in tally.Results)
            {
                bool fails = result.Outcome == outcome && string.Equals(result.Code, code, StringComparison.Ordinal);
                if ((fails || result.Outcome == MatrixOutcome.Match) && !repeated.Contains(result))
                {
                    members.Add(result);
                    rows.Add([.. result.Kernel.Values, result.Kernel.IsStack ? 1 : 0]);
                    failed.Add(fails);
                }
            }

            foreach (var group in MatrixCluster.Find(rows, failed))
            {
                AppendGroup(writer, tally, outcome, code, group, members);
            }
        }
    }

    private static void AppendGroup(
        SourceWriter writer,
        MatrixTally tally,
        MatrixOutcome outcome,
        string code,
        MatrixGroup group,
        List<MatrixResult> members)
    {
        writer.AppendLine();
        writer.AppendLine(Text($"{outcome} {code}, {group.Rows.Count} kernels: {MatrixAxes.Describe(group.Values)}"));
        var references = new SortedSet<string>(StringComparer.Ordinal);
        var plainest = members[group.Rows[0]];
        int unlisted = 0;
        foreach (int row in group.Rows)
        {
            var result = members[row];
            if (tally.Find(result) is { } expectation)
            {
                references.Add(expectation.Reference);
            }
            else
            {
                unlisted++;
            }

            plainest = Distance(result) < Distance(plainest) ? result : plainest;
        }

        writer.AppendLine(Text($"  listed as: {string.Join("; ", references)}; not listed: {unlisted}"));
        AppendKernel(writer, plainest);
    }

    // The number of axes on which the kernel does not have the plainest value
    private static int Distance(MatrixResult result)
    {
        int distance = 0;
        foreach (int value in result.Kernel.Values)
        {
            distance += value == 0 ? 0 : 1;
        }

        return distance;
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

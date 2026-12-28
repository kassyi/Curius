using System.Globalization;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Writes the report of a matrix run: the counts, then the failures grouped by the values they share.</summary>
internal static class MatrixReport
{
    /// <summary>Returns the report of <paramref name="tally"/>.</summary>
    internal static string Render(MatrixTally tally)
    {
        using var writer = new SourceWriter();
        int repeated = 0;
        foreach (var result in tally.Results)
        {
            repeated += IsRepeated(result) ? 1 : 0;
        }

        writer.AppendLine(Text(
            $"cells {tally.GeneratedCells} = match {tally.Count(MatrixOutcome.Match)} + mismatch {tally.Count(MatrixOutcome.Mismatch)} + expected diagnostic {tally.Count(MatrixOutcome.ExpectedDiagnostic)} + unexpected diagnostic {tally.Count(MatrixOutcome.UnexpectedDiagnostic)} + native build failure {tally.Count(MatrixOutcome.NativeBuildFailure)}"));
        writer.AppendLineIf(
            tally.UnaccountedCells != 0,
            Text($"ERROR: {tally.UnaccountedCells} cells have no result, so the sum does not hold"));
        writer.AppendLineIf(tally.ComparedCells == 0, "ERROR: no cell was compared");
        writer.AppendLine(Text(
            $"compared {tally.ComparedCells} cells; {repeated} Auto kernels ran on a stack like their Stack twin and count once"));
        foreach (var stale in tally.Stale)
        {
            writer.AppendLine($"ERROR: an entry of matrix-expected.yml no longer fails: {stale.Reference}");
        }

        writer.AppendLine(Text($"failing kernels that matrix-expected.yml does not list: {tally.NewFailures}"));
        AppendGroups(writer, tally);
        return writer.ToString();
    }

    // Whether the kernel repeats the comparison of the Stack kernel of its cell
    private static bool IsRepeated(MatrixResult result) => !result.Kernel.IsStack && result.RanOnStack;

    private static void AppendGroups(SourceWriter writer, MatrixTally tally)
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
                if ((fails || result.Outcome == MatrixOutcome.Match) && !IsRepeated(result))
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
        writer.Append(Text($"{outcome} {code}, {group.Rows.Count} kernels:"));
        foreach (var (axis, value) in group.Values)
        {
            writer.Append(axis == MatrixAxes.All.Count
                ? $" model={(value == 1 ? "Stack" : "Auto")}"
                : $" {MatrixAxes.All[axis].Name}={MatrixAxes.All[axis].Values[value]}");
        }

        writer.AppendLine();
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
        writer.AppendLine($"  {plainest.Detail}");
        foreach (string line in FuzzSyntaxHelpers.SplitNonEmpty(MatrixCellEmitter.RenderKernel(plainest.Kernel), "\r\n"))
        {
            writer.AppendLine("  " + line);
        }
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

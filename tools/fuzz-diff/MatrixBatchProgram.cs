namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>The hand-written part of the program of a matrix batch.</summary>
internal static class MatrixBatchProgram
{
    /// <summary>
    /// The inputs and <c>Main</c>. It compares one case after the other from the index <c>args[0]</c> on and prints one
    /// JSON line per case at once, so that a crash loses only the case that crashed. <c>stack</c> tells whether the
    /// case ran on a stack.
    /// </summary>
    internal const string Members =
        """
        private static DiffBuffers Inputs(DiffRandom rng, LaunchShape shape)
        {
        int rows = shape.Rows;
        var (inA, inB) = DiffValues.Int32Pairs(rng, rows);
        return new DiffBuffers()
        .In("inA", inA)
        .In("inB", inB)
        .Out<int>("log", rows, ["log"], OutputPolicy.Exact)
        .Out<ulong>("checksum", rows, ["value"], OutputPolicy.Exact);
        }

        public static int Main(string[] args)
        {
        for (int i = int.Parse(args[0], CultureInfo.InvariantCulture); i < s_all.Length; i++)
        {
        Console.WriteLine(JsonSerializer.Serialize(Compare(s_all[i], i)));
        }

        return 0;
        }

        private static object Compare(DifferentialCase testCase, int index)
        {
        long before = StackLaunches();
        try
        {
        var report = DifferentialRunner.EvaluateBatch([testCase], null, DiffPaths.Available, [], checkStale: false)[0];
        bool stack = StackLaunches() > before;
        var first = report.Mismatches.FirstOrDefault();
        var paths = report.Mismatches.SelectMany(static m => m.Paths).Where(static p => p.Differs).Select(static p => p.Path)
        .Concat(report.Failures.Select(static f => f.Path)).Distinct().Order().Select(static p => DiffPaths.Format(p));
        var columns = report.Mismatches.Select(static m => m.ColumnName)
        .Concat(report.Failures.Select(static _ => "exception")).Distinct().Order(StringComparer.Ordinal);
        return new
        {
        index,
        status = report.HasFailures ? "mismatch" : "match",
        code = string.Join('+', paths) + ' ' + string.Join('+', columns),
        compared = report.Paths.Count,
        stack,
        column = first?.ColumnName,
        expected = first?.Expected,
        actual = first?.Paths.First(static p => p.Differs).Value ?? report.Failures.FirstOrDefault()?.Exception.Message,
        };
        }
        catch (Exception ex)
        {
        return new { index, status = "oracle_error", actual = ex.Message };
        }
        }

        private static long StackLaunches() =>
        DiffRecordWriter.ReadLaunchCount(DiffPath.Managed) + DiffRecordWriter.ReadLaunchCount(DiffPath.Native);
        """;
}

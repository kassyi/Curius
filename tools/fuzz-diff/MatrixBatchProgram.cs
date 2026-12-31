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
        .Out<ulong>("last", rows * 4, ["last"], OutputPolicy.Exact)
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
        // With this variable the harness runs one CUDA case and compares nothing
        if (Environment.GetEnvironmentVariable(CudaTrapSubprocessRunner.TargetEnvVar) is not null)
        {
        return new { index, status = "not_compared", actual = CudaTrapSubprocessRunner.TargetEnvVar + " is set" };
        }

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
        compared = report.ExecutedShapes.Count == 0 ? 0 : report.Paths.Count(p => report.Failures.All(f => f.Path != p.Path)),
        stack,
        column = first?.ColumnName,
        expected = first?.Expected,
        actual = first?.Paths.FirstOrDefault(static p => p.Differs)?.Value ?? report.Failures.FirstOrDefault()?.Exception.Message,
        differences = report.Mismatches.Count + report.Failures.Count,
        digest = Digest(report),
        };
        }
        catch (Exception ex)
        {
        return new { index, status = "oracle_error", actual = ex.Message };
        }
        }

        // Two kernels with the same digest differ from C# in the same cells, on the same paths and by the same values
        private static string Digest(DifferentialReport report)
        {
        var lines = report.Mismatches
        .Select(static m => $"{m.Seed} {m.Buffer} {m.Index} {m.Expected} {string.Join(' ', m.Paths.Select(static p => $"{p.Path}={p.Value}"))}")
        .Concat(report.Failures.Select(static f => $"{f.Seed} {f.Path} {f.Exception.GetType().Name}"));
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0, 6));
        }

        private static long StackLaunches() =>
        DiffRecordWriter.ReadLaunchCount(DiffPath.Managed) + DiffRecordWriter.ReadLaunchCount(DiffPath.Native);
        """;
}

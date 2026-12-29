using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Builds and runs the kernels of a matrix in batches on the managed and native CPU paths.</summary>
/// <param name="repoRoot">The working tree whose compiler is tested.</param>
/// <param name="workDir">The directory of the batch project.</param>
internal sealed class MatrixRunner(string repoRoot, string workDir)
{
    /// <summary>The kernels of one build.</summary>
    internal const int KernelsPerBatch = 400;

    // The first build and three more
    private const int MaxBuildsPerBatch = 4;

    private readonly Stopwatch _buildTime = new();
    private readonly Stopwatch _runTime = new();
    private readonly List<MatrixResult> _results = [];
    private bool _restored;
    private int _buildsLeft;

    /// <summary>The time of the builds.</summary>
    internal TimeSpan BuildTime => _buildTime.Elapsed;

    /// <summary>The time of the comparisons.</summary>
    internal TimeSpan RunTime => _runTime.Elapsed;

    /// <summary>Compares every kernel and returns one result for each.</summary>
    internal IReadOnlyList<MatrixResult> Run(IReadOnlyList<MatrixKernel> kernels)
    {
        _buildTime.Start();
        FuzzRunner.BuildPrerequisites(repoRoot);
        _buildTime.Stop();
        var accepted = new List<MatrixKernel>(kernels.Count);
        foreach (var kernel in kernels)
        {
            if (MatrixCellEmitter.RenderTwin(kernel, out string? refusal) is null)
            {
                _results.Add(new MatrixResult(kernel, MatrixOutcome.NotCompared, "no-oracle", refusal ?? string.Empty));
            }
            else
            {
                accepted.Add(kernel);
            }
        }

        for (int start = 0; start < accepted.Count; start += KernelsPerBatch)
        {
            _buildsLeft = MaxBuildsPerBatch;
            RunBatch(accepted.GetRange(start, Math.Min(KernelsPerBatch, accepted.Count - start)));
            Console.Out.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[fuzz-matrix] {_results.Count}/{kernels.Count} kernels done, " +
                $"build {BuildTime.TotalSeconds:F1} s, run {RunTime.TotalSeconds:F1} s"));
        }

        return _results;
    }

    // Builds the kernels, takes out the ones that do not build, and compares the rest
    private void RunBatch(List<MatrixKernel> kernels)
    {
        while (kernels.Count > 0)
        {
            if (_buildsLeft <= 0)
            {
                foreach (var kernel in kernels)
                {
                    _results.Add(new MatrixResult(
                        kernel,
                        MatrixOutcome.NotCompared,
                        "build-limit",
                        "the batch still failed to build after the last rebuild"));
                }

                return;
            }

            _buildsLeft--;
            var project = FuzzBatchWorkspaceWriter
                .WriteBatch(MatrixCellEmitter.BuildBatch(kernels), Path.Combine(workDir, "Generated"), repoRoot).Cpu;
            string output = Build(project, out bool succeeded);
            if (succeeded)
            {
                Compare(project, kernels);
                return;
            }

            var errors = MatrixBuildErrors.Locate(output, GeneratedFiles(project), kernels, out string? sharedError);
            if (sharedError is not null)
            {
                throw new FuzzRunAbortException($"The code that all kernels share does not build: {sharedError}");
            }

            if (errors.Count == 0)
            {
                Bisect(kernels, output);
                return;
            }

            foreach (var (kernel, error) in errors)
            {
                // A diagnostic starts as an unexpected one; MatrixTally looks it up in matrix-expected.yml
                bool isDiagnostic = !error.IsNative && error.Code.StartsWith("CURI", StringComparison.Ordinal);
                if (!error.IsNative && !isDiagnostic)
                {
                    throw new FuzzRunAbortException(
                        $"{kernel.Name} is not valid C# ({error.Code}: {error.Message}); fix the axis tables. " +
                        MatrixAxes.Describe(kernel.Values));
                }

                _results.Add(new MatrixResult(
                    kernel,
                    isDiagnostic ? MatrixOutcome.UnexpectedDiagnostic : MatrixOutcome.NativeBuildFailure,
                    error.Code,
                    error.Message));
            }

            kernels = kernels.FindAll(kernel => !errors.ContainsKey(kernel));
        }
    }

    private void Bisect(List<MatrixKernel> kernels, string output)
    {
        string log = Path.Combine(workDir, "unlocated-build.log");
        File.WriteAllText(log, output);
        if (kernels.Count == 1)
        {
            _results.Add(new MatrixResult(kernels[0], MatrixOutcome.NativeBuildFailure, "unlocated", $"see {log}"));
            return;
        }

        Console.Out.WriteLine($"[fuzz-matrix] The build failed without a kernel to blame ({log}); halving the batch.");
        int half = kernels.Count / 2;
        RunBatch(kernels.GetRange(0, half));
        RunBatch(kernels.GetRange(half, kernels.Count - half));
    }

    // The batch project uses the compiler and the runtime that BuildPrerequisites has just built
    private string Build(FuzzBatchProject project, out bool succeeded)
    {
        var arguments = FuzzBatchExecutor.BuildArguments(project.ProjectPath, _restored, "--no-dependencies");
        _buildTime.Start();
        var build = FuzzRunProcess.Run("dotnet", arguments, repoRoot, FuzzBatchExecutor.BuildTimeoutMs);
        _buildTime.Stop();
        if (build.TimedOut)
        {
            throw new FuzzRunAbortException($"The build of {project.ProjectPath} did not end in time.");
        }

        succeeded = build.Status == 0;
        _restored |= File.Exists(project.AssetsFile);
        return build.Stdout + build.Stderr;
    }

    private void Compare(FuzzBatchProject project, List<MatrixKernel> kernels)
    {
        int next = 0;
        while (next < kernels.Count)
        {
            _runTime.Start();
            var run = FuzzRunProcess.Run(
                "dotnet",
                ["exec", project.OutputDll, next.ToString(CultureInfo.InvariantCulture)],
                repoRoot,
                FuzzBatchExecutor.RunTimeoutMs);
            _runTime.Stop();
            next = AddRun(kernels, next, run, _results);
        }
    }

    /// <summary>
    /// Adds the results of one process that compared <paramref name="kernels"/> from <paramref name="next"/> on, and
    /// returns the index where the next process goes on. A process that fails after its last result fails the last
    /// kernel, because a kernel can break the process without a wrong value.
    /// </summary>
    internal static int AddRun(
        IReadOnlyList<MatrixKernel> kernels,
        int next,
        FuzzProcessResult run,
        List<MatrixResult> results)
    {
        next = AddResults(kernels, next, run.Stdout, results);
        string stderr = run.Stderr.AsSpan().Trim().ToString();
        string detail = string.Create(CultureInfo.InvariantCulture, $"exit code {run.Status}: {stderr}");
        bool failed = run.Status != 0 || run.TimedOut;
        string code = run.TimedOut ? "hang" : "crash";
        if (next < kernels.Count)
        {
            // The process ended inside this kernel; the next process goes on with the one after it
            results.Add(failed
                ? new MatrixResult(kernels[next], MatrixOutcome.Mismatch, code, detail)
                : new MatrixResult(kernels[next], MatrixOutcome.NotCompared, "no-output", detail));
            return next + 1;
        }

        if (failed)
        {
            var last = results[^1];
            results[^1] = new MatrixResult(
                last.Kernel,
                MatrixOutcome.Mismatch,
                $"{code} after the last result",
                $"{detail} (its result was {last.Outcome} {last.Code})",
                last.RanOnStack);
        }

        return next;
    }

    /// <summary>
    /// Adds the results that the batch program printed to <paramref name="results"/>, from the kernel
    /// <paramref name="next"/> on, and returns the index of the first kernel without one. A line belongs to the kernel
    /// it names, never to the next one in order; a kernel whose line is missing in between was not compared.
    /// </summary>
    internal static int AddResults(
        IReadOnlyList<MatrixKernel> kernels,
        int next,
        string stdout,
        List<MatrixResult> results)
    {
        foreach (var line in FuzzRunProcess.ParseJsonLines(stdout))
        {
            if (line["index"] is not JsonValue value ||
                !value.TryGetValue(out int index) ||
                index < next ||
                index >= kernels.Count)
            {
                continue;
            }

            for (; next < index; next++)
            {
                results.Add(new MatrixResult(kernels[next], MatrixOutcome.NotCompared, "no-output"));
            }

            results.Add(ReadResult(kernels[next++], line));
        }

        return next;
    }

    private static MatrixResult ReadResult(MatrixKernel kernel, JsonObject line)
    {
        bool onStack = line["stack"]?.GetValue<bool>() ?? false;
        string actual = FuzzRunProcess.GetString(line, "actual") ?? string.Empty;
        switch (FuzzRunProcess.GetString(line, "status"))
        {
            // Both CPU paths must have run, or a match says nothing
            case "match" when line["compared"]?.GetValue<int>() == 2:
                return new MatrixResult(kernel, MatrixOutcome.Match, RanOnStack: onStack);
            case "mismatch":
                string code = FuzzRunProcess.GetString(line, "code") ?? string.Empty;
                string detail = $"{FuzzRunProcess.GetString(line, "column")}: " +
                    $"expected {FuzzRunProcess.GetString(line, "expected")}, got {actual}";
                return new MatrixResult(kernel, MatrixOutcome.Mismatch, code, detail, onStack);
            default:
                return new MatrixResult(kernel, MatrixOutcome.NotCompared, "no-comparison", actual);
        }
    }

    private List<(string Path, string[] Lines, bool IsNative)> GeneratedFiles(FuzzBatchProject project)
    {
        string kernels = Path.Combine(workDir, "Generated", "FuzzBatchKernels.cu.cs");
        var files = new List<(string Path, string[] Lines, bool IsNative)> { (kernels, File.ReadAllLines(kernels), false) };
        string intermediate = Path.GetDirectoryName(project.AssetsFile) ?? workDir;
        if (Directory.Exists(intermediate))
        {
            foreach (string file in Directory.EnumerateFiles(intermediate, "*.g.cpp", SearchOption.AllDirectories))
            {
                files.Add((file, File.ReadAllLines(file), true));
            }
        }

        return files;
    }
}

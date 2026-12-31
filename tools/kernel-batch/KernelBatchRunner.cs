using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>The written sources of a batch.</summary>
/// <param name="Project">The project to build and run.</param>
/// <param name="KernelsPath">The one C# file that holds every kernel of the batch.</param>
public readonly record struct KernelBatchSources(KernelBatchProject Project, string KernelsPath);

/// <summary>
/// Builds and runs many kernels in one project. It takes out the kernels that do not build, and goes on with the next
/// kernel after a crash or a hang. A derived class writes the project and says what a result is.
/// </summary>
/// <remarks>
/// The program of the project takes the index of the first kernel to run as its only argument. For each kernel it
/// prints one JSON line with the property <c>index</c>.
/// </remarks>
/// <typeparam name="TKernel">A kernel.</typeparam>
/// <typeparam name="TResult">The result of one kernel.</typeparam>
/// <param name="repoRoot">The working tree whose compiler is tested.</param>
/// <param name="workDir">The directory of the batch project.</param>
/// <param name="logPrefix">The start of each progress line, such as <c>[fuzz-matrix]</c>.</param>
/// <param name="buildPrerequisites">
/// Whether the first run builds the projects that the batch project references; a caller that has just built them turns it off.
/// </param>
public abstract class KernelBatchRunner<TKernel, TResult>(
    string repoRoot,
    string workDir,
    string logPrefix,
    bool buildPrerequisites = true)
    where TKernel : class, IBatchKernel
{
    /// <summary>The kernels of one build.</summary>
    private const int KernelsPerBatch = 400;

    // The first build and three more
    private const int MaxBuildsPerBatch = 4;

    private readonly Stopwatch _buildTime = new();
    private readonly Stopwatch _runTime = new();
    private List<TResult> _results = [];
    private bool _hasPrerequisites = !buildPrerequisites;
    private bool _restored;
    private int _buildsLeft;

    /// <summary>The time of the builds.</summary>
    public TimeSpan BuildTime => _buildTime.Elapsed;

    /// <summary>The time of the runs.</summary>
    public TimeSpan RunTime => _runTime.Elapsed;

    /// <summary>The file for the output of a failed build that names no kernel.</summary>
    protected virtual string UnlocatedLog => Path.Combine(workDir, "unlocated-build.log");

    /// <summary>The batches with kernels that did not run because the batch still failed to build after the last
    /// rebuild.</summary>
    public int BatchesAtBuildLimit { get; private set; }

    /// <summary>
    /// Builds and runs every kernel and returns one result for each. The first call also builds the compiler and the
    /// runtime, so they must not change between two calls.
    /// </summary>
    public IReadOnlyList<TResult> Run(IReadOnlyList<TKernel> kernels)
    {
        _results = new List<TResult>(kernels.Count);
        if (!_hasPrerequisites)
        {
            _buildTime.Start();
            KernelBatchBuild.BuildPrerequisites(repoRoot);
            _buildTime.Stop();
            _hasPrerequisites = true;
        }

        var accepted = new List<TKernel>(kernels.Count);
        foreach (var kernel in kernels)
        {
            if (TryRefuse(kernel, out var refused))
            {
                _results.Add(refused);
            }
            else
            {
                accepted.Add(kernel);
            }
        }

        for (int start = 0; start < accepted.Count; start += KernelsPerBatch)
        {
            _buildsLeft = MaxBuildsPerBatch;
            BatchesAtBuildLimit +=
                RunBatch(accepted.GetRange(start, Math.Min(KernelsPerBatch, accepted.Count - start))) ? 0 : 1;
            Console.Out.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{logPrefix} {_results.Count}/{kernels.Count} kernels done, " +
                $"build {BuildTime.TotalSeconds:F1} s, run {RunTime.TotalSeconds:F1} s"));
        }

        return _results;
    }

    /// <summary>
    /// Adds the results of one process that ran <paramref name="kernels"/> from <paramref name="next"/> on, and
    /// returns the index where the next process goes on. A process that fails after its last result fails the last
    /// kernel, because a kernel can break the process without a wrong value.
    /// </summary>
    public int AddRun(IReadOnlyList<TKernel> kernels, int next, KernelProcessResult run, List<TResult> results)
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
                ? ProcessFailed(kernels[next], code, detail)
                : NotRun(kernels[next], "no-output", detail));
            return next + 1;
        }

        if (failed)
        {
            results[^1] = ProcessFailedAfter(results[^1], $"{code} after the last result", detail);
        }

        return next;
    }

    /// <summary>
    /// Adds the results that the batch program printed to <paramref name="results"/>, from the kernel
    /// <paramref name="next"/> on, and returns the index of the first kernel without one. A line belongs to the kernel
    /// it names, never to the next one in order; a kernel whose line is missing in between did not run.
    /// </summary>
    public int AddResults(IReadOnlyList<TKernel> kernels, int next, string stdout, List<TResult> results)
    {
        foreach (var line in KernelBatchProcess.ParseJsonLines(stdout))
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
                results.Add(NotRun(kernels[next], "no-output", string.Empty));
            }

            results.Add(ReadResult(kernels[next++], line));
        }

        return next;
    }

    /// <summary>
    /// Whether <paramref name="kernel"/> is left out before any build; <paramref name="result"/> is then its result.
    /// </summary>
    protected abstract bool TryRefuse(TKernel kernel, out TResult result);

    /// <summary>Writes the project of <paramref name="kernels"/> into the directory of the batch project.</summary>
    protected abstract KernelBatchSources WriteBatch(IReadOnlyList<TKernel> kernels);

    /// <summary>Reads the line that the batch program printed for <paramref name="kernel"/>.</summary>
    protected abstract TResult ReadResult(TKernel kernel, JsonObject line);

    /// <summary>
    /// Returns the result of a kernel that does not build. When the kernel was built alone and the error is in no file
    /// of the batch, its code is <c>unlocated</c>.
    /// </summary>
    protected abstract TResult BuildFailed(TKernel kernel, KernelBuildError error);

    /// <summary>Returns the result of a kernel that did not run: <c>build-limit</c> or <c>no-output</c>.</summary>
    protected abstract TResult NotRun(TKernel kernel, string code, string detail);

    /// <summary>Returns the result of a kernel in which the process ended: <c>crash</c> or <c>hang</c>.</summary>
    protected abstract TResult ProcessFailed(TKernel kernel, string code, string detail);

    /// <summary>Returns the result of the last kernel when the process failed after it had printed <paramref name="result"/>.</summary>
    protected abstract TResult ProcessFailedAfter(TResult result, string code, string detail);

    // Builds the kernels, takes out the ones that do not build, and runs the rest; false when the builds ran out
    private bool RunBatch(List<TKernel> kernels)
    {
        while (kernels.Count > 0)
        {
            if (_buildsLeft <= 0)
            {
                foreach (var kernel in kernels)
                {
                    _results.Add(NotRun(
                        kernel, "build-limit", "the batch still failed to build after the last rebuild"));
                }

                return false;
            }

            _buildsLeft--;
            var sources = WriteBatch(kernels);
            string output = Build(sources.Project, out bool succeeded);
            if (succeeded)
            {
                RunProcesses(sources.Project, kernels);
                return true;
            }

            var files = GeneratedFiles(sources);
            var errors = KernelBuildErrors.Locate(output, files, kernels, out string? sharedError);
            if (sharedError is not null)
            {
                throw new KernelBatchAbortException($"The code that all kernels share does not build: {sharedError}");
            }

            if (errors.Count == 0)
            {
                return Bisect(kernels, output, KernelBuildErrors.First(output, files));
            }

            foreach (var (kernel, error) in errors)
            {
                _results.Add(BuildFailed(kernel, error));
            }

            kernels = kernels.FindAll(kernel => !errors.ContainsKey(kernel));
        }

        return true;
    }

    private bool Bisect(List<TKernel> kernels, string output, KernelBuildError? error)
    {
        File.WriteAllText(UnlocatedLog, output);
        string log = KernelBatchWorkspace.PathIn(repoRoot, UnlocatedLog);
        if (kernels.Count == 1)
        {
            _results.Add(BuildFailed(
                kernels[0],
                error ?? new KernelBuildError(IsNative: true, "unlocated", $"see {log}")));
            return true;
        }

        Console.Out.WriteLine($"{logPrefix} The build failed without a kernel to blame ({log}); halving the batch.");
        int half = kernels.Count / 2;
        bool isFirstDone = RunBatch(kernels.GetRange(0, half));
        return RunBatch(kernels.GetRange(half, kernels.Count - half)) && isFirstDone;
    }

    // The batch project uses the compiler and the runtime that BuildPrerequisites has just built
    private string Build(KernelBatchProject project, out bool succeeded)
    {
        var arguments = KernelBatchBuild.BuildArguments(project.ProjectPath, _restored, "--no-dependencies");
        _buildTime.Start();
        var build = KernelBatchProcess.Run("dotnet", arguments, repoRoot, KernelBatchBuild.BuildTimeoutMs);
        _buildTime.Stop();
        if (build.TimedOut)
        {
            throw new KernelBatchAbortException($"The build of {project.ProjectPath} did not end in time.");
        }

        succeeded = build.Status == 0;
        _restored |= File.Exists(project.AssetsFile);
        return build.Stdout + build.Stderr;
    }

    private void RunProcesses(KernelBatchProject project, List<TKernel> kernels)
    {
        int next = 0;
        while (next < kernels.Count)
        {
            _runTime.Start();
            var run = KernelBatchProcess.Run(
                "dotnet",
                ["exec", project.OutputDll, next.ToString(CultureInfo.InvariantCulture)],
                repoRoot,
                KernelBatchBuild.RunTimeoutMs);
            _runTime.Stop();
            next = AddRun(kernels, next, run, _results);
        }
    }

    private List<(string Path, string[] Lines, bool IsNative)> GeneratedFiles(KernelBatchSources sources)
    {
        var files = new List<(string Path, string[] Lines, bool IsNative)>
        {
            (sources.KernelsPath, File.ReadAllLines(sources.KernelsPath), false),
        };
        string intermediate = Path.GetDirectoryName(sources.Project.AssetsFile) ?? workDir;
        if (Directory.Exists(intermediate))
        {
            foreach (string file in Directory.EnumerateFiles(intermediate, "*.g.cpp", SearchOption.AllDirectories))
            {
                files.Add((file, File.ReadAllLines(file), true));
            }

            // They are on the disk only when the project sets EmitCompilerGeneratedFiles
            string pattern = "*" + KernelBuildErrors.GeneratedSuffix;
            foreach (string file in Directory.EnumerateFiles(intermediate, pattern, SearchOption.AllDirectories))
            {
                files.Add((file, File.ReadAllLines(file), false));
            }
        }

        return files;
    }
}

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

    // The C++ compiler runs only for a kernel. One of this kind builds wherever the tools work at all. Its class stands
    // next to the types of a probe, so the name is one that no probe is likely to use
    private const string CheckKernel =
        """

        internal static partial class KernelBatchRunnerTrivialBuildCheck
        {
            [global::Kassyi.Curius.Core.GpuKernel]
            public static void StoreKernel(int[] output) => output[0] = 1;
        }
        """;

    // Errors that show only after others are fixed cost one build each. Halves of the batch need less time per build
    private const int BuildsBeforeHalving = 4;

    private readonly Stopwatch _buildTime = new();
    private readonly Stopwatch _runTime = new();
    private List<TResult> _results = [];
    private bool _hasPrerequisites = !buildPrerequisites;
    private bool _restored;
    private bool _buildsWithoutKernels;
    private int _builds;

    /// <summary>The time of the builds.</summary>
    public TimeSpan BuildTime => _buildTime.Elapsed;

    /// <summary>The time of the runs.</summary>
    public TimeSpan RunTime => _runTime.Elapsed;

    private string LogDirectory => Path.Combine(workDir, "build-logs");

    /// <summary>
    /// Builds and runs every kernel and returns one result for each. The first call also builds the compiler and the
    /// runtime, so they must not change between two calls.
    /// </summary>
    public IReadOnlyList<TResult> Run(IReadOnlyList<TKernel> kernels)
    {
        _results = new List<TResult>(kernels.Count);
        if (_builds == 0)
        {
            PrepareLogs();
        }

        if (!_hasPrerequisites)
        {
            _buildTime.Start();
            BuildPrerequisites();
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
            RunBatch(accepted.GetRange(start, Math.Min(KernelsPerBatch, accepted.Count - start)));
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
    /// kernel, because a kernel can break the process without a wrong value. The time limit is for the whole process,
    /// so only the kernel it started with has had all of that time: a later one gets a process of its own first.
    /// </summary>
    public int AddRun(IReadOnlyList<TKernel> kernels, int next, KernelProcessResult run, List<TResult> results)
    {
        int first = next;
        next = AddResults(kernels, next, run.Stdout, results);
        if (run.TimedOut && next > first && next < kernels.Count)
        {
            return next;
        }

        if (run.TimedOut && next > first + 1)
        {
            results.RemoveAt(results.Count - 1);
            return next - 1;
        }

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

    /// <summary>Writes the project of <paramref name="kernels"/> into the directory of the batch project. The list is
    /// empty when the runner checks whether the build works at all; the runner then adds a kernel of its own to the
    /// C# file.</summary>
    protected abstract KernelBatchSources WriteBatch(IReadOnlyList<TKernel> kernels);

    /// <summary>Reads the line that the batch program printed for <paramref name="kernel"/>.</summary>
    protected abstract TResult ReadResult(TKernel kernel, JsonObject line);

    /// <summary>
    /// Returns the result of a kernel that does not build. When the kernel was built alone and the error is in no file
    /// of the batch, its code is <c>unlocated</c>.
    /// </summary>
    protected abstract TResult BuildFailed(TKernel kernel, KernelBuildError error);

    /// <summary>Returns the result of a kernel that did not run: <c>no-output</c>.</summary>
    protected abstract TResult NotRun(TKernel kernel, string code, string detail);

    /// <summary>Returns the result of a kernel in which the process ended: <c>crash</c> or <c>hang</c>.</summary>
    protected abstract TResult ProcessFailed(TKernel kernel, string code, string detail);

    /// <summary>Returns the result of the last kernel when the process failed after it had printed <paramref name="result"/>.</summary>
    protected abstract TResult ProcessFailedAfter(TResult result, string code, string detail);

    /// <summary>Builds the projects that every batch references.</summary>
    protected virtual void BuildPrerequisites() => KernelBatchBuild.BuildPrerequisites(repoRoot, LogDirectory);

    /// <summary>Prepares the place of the build logs and deletes the logs of an earlier run.</summary>
    protected virtual void PrepareLogs()
    {
        Directory.CreateDirectory(LogDirectory);
        foreach (string log in Directory.EnumerateFiles(LogDirectory, "build-*.log"))
        {
            File.Delete(log);
        }
    }

    /// <summary>
    /// Keeps the log of a build and returns its place for a message. The logs of the builds before it stay, so that
    /// their errors can still be read.
    /// </summary>
    /// <param name="build">The number of the build, from 1 on.</param>
    /// <param name="text">The kernels of the build and its output.</param>
    protected virtual string WriteLog(int build, string text)
    {
        string path = Path.Combine(LogDirectory, string.Create(CultureInfo.InvariantCulture, $"build-{build:D4}.log"));
        File.WriteAllText(path, text);
        return KernelBatchWorkspace.PathIn(repoRoot, path);
    }

    /// <summary>Builds <paramref name="project"/>; without a restore when <paramref name="restored"/>.</summary>
    protected virtual KernelProcessResult BuildProject(KernelBatchProject project, bool restored) =>
        KernelBatchProcess.Run(
            "dotnet",
            KernelBatchBuild.BuildArguments(project.ProjectPath, restored, "--no-dependencies"),
            repoRoot,
            KernelBatchBuild.BuildTimeoutMs);

    /// <summary>Runs the program of <paramref name="project"/> from the kernel <paramref name="first"/> on.</summary>
    protected virtual KernelProcessResult RunProject(KernelBatchProject project, int first) =>
        KernelBatchProcess.Run(
            "dotnet",
            ["exec", project.OutputDll, first.ToString(CultureInfo.InvariantCulture)],
            repoRoot,
            KernelBatchBuild.RunTimeoutMs);

    // Builds the kernels, takes out the ones that do not build, and runs the rest. Every failed build drops a kernel
    // or halves the batch, so each kernel ends up with a result of its own
    private void RunBatch(List<TKernel> kernels)
    {
        for (int builds = 0; kernels.Count > 0; builds++)
        {
            if (builds >= BuildsBeforeHalving && kernels.Count > 1)
            {
                Console.Out.WriteLine($"{logPrefix} The batch still fails after {builds} builds; halving it.");
                RunHalves(kernels);
                return;
            }

            var sources = WriteBatch(kernels);
            string output = Build(sources.Project, kernels, out bool succeeded, out string log);
            if (succeeded)
            {
                // Each kernel would run on the managed path alone, which compares nothing
                if (!sources.Project.HasNativeKernels())
                {
                    throw new KernelBatchAbortException(
                        $"The build skipped the native kernels, most likely for want of a C++ compiler; see {log}");
                }

                RunProcesses(sources.Project, kernels);
                return;
            }

            var files = GeneratedFiles(sources);
            var errors = KernelBuildErrors.Locate(output, files, kernels, out string? sharedError);
            if (sharedError is not null)
            {
                throw new KernelBatchAbortException($"The code that all kernels share does not build: {sharedError}");
            }

            if (errors.Count == 0 && kernels.Count > 1)
            {
                Console.Out.WriteLine(
                    $"{logPrefix} The build failed without a kernel to blame ({log}); halving the batch.");
                RunHalves(kernels);
                return;
            }

            if (errors.Count == 0)
            {
                var error = KernelBuildErrors.First(output, files);
                if (error is null || !_buildsWithoutKernels)
                {
                    CheckBuildWithoutKernels();
                }

                errors.Add(
                    kernels[0],
                    error ?? new KernelBuildError(IsNative: true, KernelBuildError.Unlocated, $"see {log}"));
            }

            foreach (var (kernel, error) in errors)
            {
                _results.Add(BuildFailed(kernel, error));
            }

            kernels = kernels.FindAll(kernel => !errors.ContainsKey(kernel));
        }
    }

    private void RunHalves(List<TKernel> kernels)
    {
        int half = kernels.Count / 2;
        RunBatch(kernels.GetRange(0, half));
        RunBatch(kernels.GetRange(half, kernels.Count - half));
    }

    // A missing compiler or a full disk fails every build. Without this check each kernel would be built alone and
    // blamed
    private void CheckBuildWithoutKernels()
    {
        var sources = WriteBatch([]);
        File.AppendAllText(sources.KernelsPath, CheckKernel);
        Build(sources.Project, [], out _buildsWithoutKernels, out string log);
        if (!_buildsWithoutKernels)
        {
            throw new KernelBatchAbortException($"A batch with only a trivial kernel does not build either; see {log}");
        }
    }

    // The batch project uses the compiler and the runtime that BuildPrerequisites has just built
    private string Build(KernelBatchProject project, List<TKernel> kernels, out bool succeeded, out string log)
    {
        _buildTime.Start();
        var build = BuildProject(project, _restored);
        _buildTime.Stop();
        string output = build.Stdout + build.Stderr;
        string content = kernels.Count == 0
            ? "only the trivial kernel of the check"
            : $"{kernels.Count} kernels, {kernels[0].Name} to {kernels[^1].Name}";
        log = WriteLog(++_builds, content + Environment.NewLine + output);
        if (build.TimedOut)
        {
            throw new KernelBatchAbortException($"The build of {project.ProjectPath} did not end in time; see {log}");
        }

        succeeded = build.Status == 0;
        _restored |= File.Exists(project.AssetsFile);
        return output;
    }

    private void RunProcesses(KernelBatchProject project, List<TKernel> kernels)
    {
        int next = 0;
        while (next < kernels.Count)
        {
            _runTime.Start();
            var run = RunProject(project, next);
            _runTime.Stop();
            next = AddRun(kernels, next, run, _results);
            if (run.TimedOut && next < kernels.Count)
            {
                // A kernel can also hang because of one before it, and then it passes in a process of its own
                Console.Out.WriteLine(
                    $"{logPrefix} A process reached the time limit; going on with {kernels[next].Name} in a new one.");
            }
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

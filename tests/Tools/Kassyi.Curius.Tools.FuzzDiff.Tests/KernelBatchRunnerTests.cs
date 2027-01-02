#nullable enable

using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace Kassyi.Curius.Tools.FuzzDiff.Tests;

/// <summary>Tests of the rebuilds of <see cref="KernelBatchRunner{TKernel, TResult}"/>, with a build that only
/// pretends to compile.</summary>
public sealed class KernelBatchRunnerTests : IDisposable
{
    private readonly string _workDir = Directory.CreateTempSubdirectory("kernel-batch-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Run_FailuresThatShowOneBuildAtATime_LoseNoOtherKernel()
    {
        // Kernels 3, 7, 11, ... are broken, and a build shows only the first kind of error that is left
        var kernels = Kernels(40, static i => i % 4 == 3 ? 1 + (i / 4) : 0);
        var runner = new FakeRunner(_workDir);

        var results = runner.Run(kernels);

        // mutant: the kernels that are left after the last rebuild of a batch are given up
        Assert.Equal(
            kernels.Select(static k => (k.Index, k.Wave == 0 ? "ran" : "CURI0001")),
            results.OrderBy(static r => r.Index));
        // mutant: the batch is never halved, so that every kind of error costs a build of all that is left
        Assert.Equal([40, 39, 38, 37, 18], runner.BatchSizes.Take(5));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Run_ErrorWithoutAPlace_BlamesTheKernelThatFailsAlone()
    {
        var kernels = Kernels(20, static i => i is 5 or 13 ? FakeRunner.Unlocated : 0);

        var results = new FakeRunner(_workDir).Run(kernels);

        // mutant: the second half gets only the builds that the first one has left
        Assert.Equal(
            kernels.Select(static k => (k.Index, k.Wave == 0 ? "ran" : "unlocated")),
            results.OrderBy(static r => r.Index));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Run_BuildThatFailsWithoutKernels_StopsInsteadOfBlamingThem(bool isInSharedCode)
    {
        var runner = new FakeRunner(_workDir) { FailsAlways = true };
        if (isInSharedCode)
        {
            // The error has a place, but in C++ that belongs to no kernel
            string assets = KernelBatchProject.Create(_workDir, "Fake").AssetsFile;
            string directory = Path.GetDirectoryName(assets) ?? _workDir;
            string path = Path.Combine(directory, "Fake.g.cpp");
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "shared");
            runner.Error = $"{path}(1): error C2065: shared";
        }

        // mutant: every kernel is built alone and blamed for a missing compiler or a full disk
        var error = Assert.Throws<KernelBatchAbortException>(() => runner.Run(Kernels(256, static _ => 0)));
        // 256 kernels, 8 halves down to one of them, and the batch without kernels
        Assert.Equal(10, runner.Builds);
        // mutant: the message holds the full path, which is a different one on a worker
        Assert.EndsWith("see build-logs/build-0010.log", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Run_BuildThatSkipsTheNativeKernels_StopsBeforeItRunsThem()
    {
        var runner = new FakeRunner(_workDir) { SkipsNativeKernels = true };

        // mutant: a build that succeeds runs its kernels although only the managed path can
        var error = Assert.Throws<KernelBatchAbortException>(() => runner.Run(Kernels(2, static _ => 0)));
        Assert.Equal((1, 0), (runner.Builds, runner.Runs));
        Assert.EndsWith("see build-logs/build-0001.log", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Run_NoNativeCompiler_StopsInsteadOfBlamingAKernel()
    {
        var runner = new FakeRunner(_workDir) { HasNativeCompiler = false };

        // mutant: the batch that checks the build holds no kernel, so that nothing asks for the native compiler
        Assert.Throws<KernelBatchAbortException>(() => runner.Run(Kernels(2, static _ => 0)));
        Assert.Equal([2, 1, 0], runner.BatchSizes);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void BuildPrerequisites_ProjectThatDoesNotBuild_NamesItsLog()
    {
        // The directory holds no project, so the first build fails at once
        var error = Assert.Throws<KernelBatchAbortException>(
            () => KernelBatchBuild.BuildPrerequisites(_workDir, _workDir));

        string log = Assert.Single(Directory.GetFiles(_workDir, "build-prerequisite-*.log"));
        Assert.EndsWith($"; see {Path.GetFileName(log)}", error.Message, StringComparison.Ordinal);
        Assert.Contains("MSB1009", File.ReadAllText(log), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Run_SeveralBuilds_KeepsTheLogOfEachAndNoneOfAnEarlierRun(bool buildPrerequisites)
    {
        string logs = Path.Combine(_workDir, "build-logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "build-0009.log"), "an earlier run");
        var runner = new FakeRunner(_workDir, buildPrerequisites);

        runner.Run(Kernels(4, static i => i));

        Assert.Equal(buildPrerequisites ? 1 : 0, runner.PrerequisiteBuilds);
        // mutant: every build writes the same file, or the logs of an earlier run stay beside the new ones, or the
        // directory is prepared only when the prerequisites are built
        Assert.Equal(4, runner.Builds);
        string[] files = [.. Directory.GetFiles(logs).Order(StringComparer.Ordinal)];
        Assert.Equal(
            ["build-0001.log", "build-0002.log", "build-0003.log", "build-0004.log"],
            files.Select(static f => Path.GetFileName(f)));
        Assert.Contains("4 kernels", File.ReadAllText(files[0]), StringComparison.Ordinal);
        Assert.Contains("CURI0001: wave 1", File.ReadAllText(files[0]), StringComparison.Ordinal);
        Assert.Contains("CURI0001: wave 2", File.ReadAllText(files[1]), StringComparison.Ordinal);
    }

    private static FakeKernel[] Kernels(int count, Func<int, int> wave) =>
        [.. Enumerable.Range(0, count).Select(i => new FakeKernel(i, wave(i)))];

    /// <summary>A kernel that builds when <paramref name="Wave"/> is 0. The error of any other shows only when no
    /// kernel of a lower wave is in the batch, as a compiler that stops early hides the errors behind the first
    /// ones.</summary>
    private sealed record FakeKernel(int Index, int Wave) : IBatchKernel
    {
        public string Id { get; } = string.Create(CultureInfo.InvariantCulture, $"Fake{Index:D5}K");

        public string Name => Id;
    }

    private sealed class FakeRunner(string workDir, bool buildPrerequisites = true)
        : KernelBatchRunner<FakeKernel, (int Index, string Code)>(workDir, workDir, "[fake]", buildPrerequisites)
    {
        /// <summary>The wave of a kernel whose error names no file.</summary>
        internal const int Unlocated = -1;

        private readonly KernelBatchProject _project = KernelBatchProject.Create(workDir, "Fake");
        private readonly string _kernelsPath = Path.Combine(workDir, "Kernels.cs");
        private IReadOnlyList<FakeKernel> _batch = [];

        internal List<int> BatchSizes { get; } = [];

        internal int Builds => BatchSizes.Count;

        internal int PrerequisiteBuilds { get; private set; }

        internal bool FailsAlways { get; init; }

        internal bool HasNativeCompiler { get; init; } = true;

        /// <summary>Whether the build succeeds without the library of the native kernels.</summary>
        internal bool SkipsNativeKernels { get; init; }

        internal int Runs { get; private set; }

        internal string Error { get; set; } = "error: no file";

        protected override bool TryRefuse(FakeKernel kernel, out (int Index, string Code) result)
        {
            result = default;
            return false;
        }

        protected override KernelBatchSources WriteBatch(IReadOnlyList<FakeKernel> kernels)
        {
            _batch = kernels;
            File.WriteAllLines(
                _kernelsPath, kernels.SelectMany(static k => new[] { "// " + k.Id, "body", "// " + k.Id }));
            return new KernelBatchSources(_project, _kernelsPath);
        }

        protected override void BuildPrerequisites() => PrerequisiteBuilds++;

        protected override KernelProcessResult BuildProject(KernelBatchProject project, bool restored)
        {
            BatchSizes.Add(_batch.Count);
            bool hasKernels = _batch.Count > 0 ||
                File.ReadAllText(_kernelsPath).Contains("GpuKernel]", StringComparison.Ordinal);
            if (FailsAlways || (hasKernels && !HasNativeCompiler) || _batch.Any(static k => k.Wave == Unlocated))
            {
                return new KernelProcessResult(1, false, Error, string.Empty);
            }

            var broken = _batch.Where(static k => k.Wave != 0).ToArray();
            if (broken.Length == 0)
            {
                string directory = Path.GetDirectoryName(project.OutputDll) ?? workDir;
                Directory.CreateDirectory(directory);
                File.WriteAllText(
                    Path.Combine(directory, SkipsNativeKernels ? "Fake.dll" : "Kassyi.Curius.Kernels_Fake_x64.dll"), "");
                return new KernelProcessResult(0, false, "ok", string.Empty);
            }

            int wave = broken.Min(static k => k.Wave);
            var lines = _batch.Index().Where(k => k.Item.Wave == wave).Select(k => string.Create(
                CultureInfo.InvariantCulture, $"{_kernelsPath}({(k.Index * 3) + 2},1): error CURI0001: wave {wave}"));
            return new KernelProcessResult(1, false, string.Join('\n', lines), string.Empty);
        }

        protected override KernelProcessResult RunProject(KernelBatchProject project, int first)
        {
            Runs++;
            return new(0, false, string.Join('\n', Enumerable.Range(first, _batch.Count - first).Select(static i =>
                string.Create(CultureInfo.InvariantCulture, $$"""{"index":{{i}}}"""))), string.Empty);
        }

        protected override (int Index, string Code) ReadResult(FakeKernel kernel, JsonObject line) =>
            (kernel.Index, "ran");

        protected override (int Index, string Code) BuildFailed(FakeKernel kernel, KernelBuildError error) =>
            (kernel.Index, error.Code);

        protected override (int Index, string Code) NotRun(FakeKernel kernel, string code, string detail) =>
            (kernel.Index, code);

        protected override (int Index, string Code) ProcessFailed(FakeKernel kernel, string code, string detail) =>
            (kernel.Index, code);

        protected override (int Index, string Code) ProcessFailedAfter(
            (int Index, string Code) result, string code, string detail) => (result.Index, code);
    }
}

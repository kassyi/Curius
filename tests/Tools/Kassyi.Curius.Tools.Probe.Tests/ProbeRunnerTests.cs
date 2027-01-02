#nullable enable

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests how the output of a process becomes one row for each kernel, without a build.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeRunnerTests
{
    private const string FirstManaged = """@managed {"name":"First","managed":"ok"}""";
    private const string SecondManaged = """@managed {"name":"Second","managed":"WRONG [0]=1 expected 2"}""";
    private const string FirstLine = """{"index":0,"name":"First","managed":"ok","native":"ok","expected":"1","reason":null}""";

    private static readonly ProbeKernel[] s_kernels = [new("Zp0000Z", "First", "First"), new("Zp0001Z", "Second", "Second")];

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(FirstManaged, false, "crash", "not run")]
    [InlineData(FirstManaged, true, "hang", "not run")]
    [InlineData(FirstManaged + "\n" + SecondManaged, false, "WRONG [0]=1 expected 2", "crash")]
    [InlineData(FirstManaged + "\n" + SecondManaged, true, "WRONG [0]=1 expected 2", "hang")]
    public void AddRun_ProcessEndsInTheSecondKernel_NamesThePathThatEndedIt(
        string stderr, bool isHang, string managed, string native)
    {
        var rows = new List<ProbeRow>();
        var runner = CreateRunner();

        int next = runner.AddRun(s_kernels, 0, new KernelProcessResult(isHang ? 0 : 3, isHang, FirstLine, stderr), rows);
        if (isHang)
        {
            // The time limit is for the whole process, so the second kernel first gets a process of its own
            Assert.Equal(1, next);
            next = runner.AddRun(s_kernels, next, new KernelProcessResult(0, true, string.Empty, stderr), rows);
        }

        Assert.Equal(2, next);
        Assert.Equal(("ok", "ok", true), (rows[0].Managed, rows[0].Native, rows[0].IsComplete));
        Assert.Equal((managed, native, false), (rows[1].Managed, rows[1].Native, rows[1].IsComplete));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AddRun_CrashAfterTheLastResult_LeavesTheLastRowIncomplete()
    {
        var rows = new List<ProbeRow>();

        CreateRunner().AddRun([s_kernels[0]], 0, new KernelProcessResult(3, false, FirstLine, FirstManaged), rows);

        var row = Assert.Single(rows);
        Assert.Equal("crash after the last result (its result was ok)", row.Native);
        Assert.False(row.IsComplete);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("\"? 1\"", "\"? 1\"", "? 1", "? 1", true)]
    [InlineData("\"? 1\"", "\"? 2\"", "? 1", "DIFFERS ? 2", true)]
    [InlineData("\"ok\"", "null", "ok", "not run", false)]
    public void AddResults_ResultsOfBothPaths_ComparesThemWithoutAnExpectedValue(
        string managedJson, string nativeJson, string managed, string native, bool isComplete)
    {
        var rows = new List<ProbeRow>();

        CreateRunner().AddResults(
            [s_kernels[0]],
            0,
            $$"""{"index":0,"name":"First","managed":{{managedJson}},"native":{{nativeJson}},"expected":null,"reason":"why"}""",
            rows);

        var row = Assert.Single(rows);
        Assert.Equal((managed, native, isComplete), (row.Managed, row.Native, row.IsComplete));
        Assert.Equal("why", row.Oracle);
        // mutant: a run without a native result names the compiler of an earlier build
        Assert.Equal(nativeJson != "null", row.HasNativeRun);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddResults_MarkerInTheResult_ShowsTheNameOfTheCase()
    {
        var rows = new List<ProbeRow>();

        CreateRunner().AddResults(
            [s_kernels[0]],
            0,
            """{"index":0,"name":"First","managed":"WRONG LaunchFirstZp0000Z:1","native":"ok","expected":"LaunchFirstZp0000Z:2","reason":null}""",
            rows);

        var row = Assert.Single(rows);
        Assert.Equal(("WRONG LaunchFirst:1", "LaunchFirst:2"), (row.Managed, row.Expected));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PathIn_FileOfTheRepositoryAndAnother_ShortensOnlyTheFirst()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");
        string log = Path.Combine(root, "TestResults", "probe", "a.log");
        string sibling = Path.Combine(Path.GetTempPath(), "repo2", "a.log");

        Assert.Equal("TestResults/probe/a.log", KernelBatchWorkspace.PathIn(root, log));
        Assert.Equal(sibling, KernelBatchWorkspace.PathIn(root, sibling));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_SeveralBuilds_KeepsTheirLogsInOneFileWithoutThoseOfAnEarlierRun()
    {
        using var directory = new TemporaryDirectory();
        string log = Path.Combine(directory.FullPath, "results", "A.sm.log");
        string projects = Directory.CreateDirectory(Path.Combine(directory.FullPath, "projects")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(log) ?? projects);
        File.WriteAllText(log, "an earlier run");
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));

        // The build of the kernel fails without a place, and then the one with only the trivial kernel succeeds
        var rows = new FirstBuildFailsRunner(
            directory.FullPath, projects, probeCase, new ProbeLog(directory.FullPath, log)).Run([probeCase.Kernels[0]]);

        Assert.Equal("see results/A.sm.log (build 1)", Assert.Single(rows).Detail);
        string text = File.ReadAllText(log);
        Assert.StartsWith("=== build 1: 1 kernels", text, StringComparison.Ordinal);
        Assert.Contains("output of 1", text, StringComparison.Ordinal);
        Assert.Contains("=== build 2: only the trivial kernel", text, StringComparison.Ordinal);
        Assert.Contains("output of 2", text, StringComparison.Ordinal);
        // mutant: a log goes to the directory of the projects, which a worker does not send back
        Assert.False(Directory.Exists(Path.Combine(projects, "build-logs")));
    }

    private static ProbeRunner CreateRunner()
    {
        using var directory = new TemporaryDirectory(); // AddRun and AddResults neither build nor log
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));
        string root = Path.GetTempPath();
        return new ProbeRunner(
            root,
            root,
            probeCase,
            new ProbeProject(root, root, probeCase.Name, "auto"),
            new ProbeDiagnostics([], []),
            new ProbeOracle([], [], [], string.Empty),
            new ProbeLog(root, Path.Combine(directory.FullPath, "A.log")));
    }

    private sealed class FirstBuildFailsRunner(string root, string projects, ProbeCase probeCase, ProbeLog log)
        : ProbeRunner(
            root,
            projects,
            probeCase,
            new ProbeProject(root, projects, probeCase.Name, "sm"),
            new ProbeDiagnostics([], []),
            new ProbeOracle([], [], [], string.Empty),
            log)
    {
        private int _builds;

        protected override KernelProcessResult BuildProject(KernelBatchProject project, bool restored)
        {
            _builds++;
            return _builds == 1
                ? new KernelProcessResult(1, false, "output of 1", string.Empty)
                : new KernelProcessResult(0, false, "output of 2", string.Empty);
        }
    }
}

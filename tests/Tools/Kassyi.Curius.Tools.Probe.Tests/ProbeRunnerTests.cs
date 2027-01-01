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
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PathIn_FileOfTheRepositoryAndAnother_ShortensOnlyTheFirst()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");
        string sibling = Path.Combine(Path.GetTempPath(), "repo2", "a.log");

        Assert.Equal("TestResults/probe/a.log", KernelBatchWorkspace.PathIn(root, Path.Combine(root, "TestResults", "probe", "a.log")));
        Assert.Equal(sibling, KernelBatchWorkspace.PathIn(root, sibling));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_LogDirectoryOfTheResults_KeepsTheLogsOutOfTheProjects()
    {
        using var directory = new TemporaryDirectory();
        string logs = Path.Combine(directory.FullPath, "A.sm.build-logs");

        // mutant: the logs stay in the directory of the projects, which a worker does not send back
        CreateRunner(logs).Run([]);

        Assert.True(Directory.Exists(logs));
    }

    private static ProbeRunner CreateRunner(string? logDirectory = null)
    {
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));
        string root = Path.GetTempPath();
        return new ProbeRunner(
            root,
            root,
            probeCase,
            new ProbeProject(root, root, probeCase.Name, "auto"),
            new ProbeDiagnostics([], []),
            new ProbeOracle([], [], [], string.Empty),
            logDirectory ?? Path.Combine(root, "build-logs"));
    }
}

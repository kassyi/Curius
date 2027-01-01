#nullable enable

using System.Text.Json;

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests which kernel an error of the compiler's error log belongs to.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeDiagnosticsTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Read_ErrorsInAKernelAndInAHelper_SeparatesThem()
    {
        using var directory = new TemporaryDirectory();
        string path = TestCaseFiles.PathOf("Mixed.cs");
        var probeCase = ProbeCase.Read(path);
        string log = Path.Combine(directory.FullPath, "log.sarif");
        File.WriteAllText(log, Log(
            Result("CURI0001", "error", path, LineOf(path, "int next =")),
            Result("CURI0001", "error", path, LineOf(path, "int next =")),
            Result("CS0001", "error", path, LineOf(path, "r[t] = next")),
            Result("CURI0002", "warning", path, LineOf(path, "void Last(")),
            Result("CURI0003", "error", path, LineOf(path, "int Twice("))));

        var diagnostics = ProbeDiagnostics.Read(log, path, probeCase, probeCase.Kernels);

        var (kernel, codes) = Assert.Single(diagnostics.Codes);
        Assert.Equal("Next", kernel.Name);
        Assert.Equal("CURI0001+CS0001", codes);
        Assert.Contains("CURI0003", Assert.Single(diagnostics.Shared), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Read_ErrorWithoutAPlace_IsShared()
    {
        using var directory = new TemporaryDirectory();
        string path = TestCaseFiles.PathOf("Mixed.cs");
        var probeCase = ProbeCase.Read(path);
        string log = Path.Combine(directory.FullPath, "log.sarif");
        File.WriteAllText(log, Log(new { ruleId = "CS5001", level = "error", message = new { text = "no Main" } }));

        var diagnostics = ProbeDiagnostics.Read(log, path, probeCase, probeCase.Kernels);

        Assert.Empty(diagnostics.Codes);
        Assert.Contains("CS5001", Assert.Single(diagnostics.Shared), StringComparison.Ordinal);
    }

    // SARIF counts the lines from 1
    private static int LineOf(string path, string text) =>
        Array.FindIndex(File.ReadAllLines(path), l => l.Contains(text, StringComparison.Ordinal)) + 1;

    private static string Log(params object[] results) =>
        JsonSerializer.Serialize(new { runs = new[] { new { results } } });

    private static object Result(string ruleId, string level, string path, int startLine) => new
    {
        ruleId,
        level,
        message = new { text = "text" },
        locations = new[]
        {
            new
            {
                physicalLocation = new
                {
                    artifactLocation = new { uri = new Uri(path).AbsoluteUri },
                    region = new { startLine },
                },
            },
        },
    };
}

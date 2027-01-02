#nullable enable

using System.Linq;

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests the command line.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeOptionsTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Parse_OnlyAFile_RunsTheDefaultConfigurationWithoutDiagnostics()
    {
        var options = ProbeOptions.Parse(["A.cs"], "repo");

        Assert.Equal([Path.GetFullPath("A.cs")], options.Files);
        Assert.Equal(["auto"], options.Configs);
        Assert.Empty(options.Only);
        Assert.False(options.HasDiagnostics);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Parse_EveryOption_ReadsTheLists()
    {
        var options = ProbeOptions.Parse(["--config", "sm,stack", "A.cs", "--only", "X,Y", "--diag", "--out", "o"], "repo");

        Assert.Equal(["sm", "stack"], options.Configs);
        Assert.Equal(["X", "Y"], options.Only);
        Assert.True(options.HasDiagnostics);
        Assert.Equal(Path.GetFullPath("o"), options.OutDir);
        Assert.Equal(options.OutDir, options.ResultsDir);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Parse_Results_KeepsThemApartFromTheProjects()
    {
        var options = ProbeOptions.Parse(["A.cs", "--results", "r"], "repo");

        Assert.Equal(Path.GetFullPath("r"), options.ResultsDir);
        Assert.Equal(Path.Combine("repo", "tmp", "tool-owned", "probe"), options.OutDir);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DeleteOldResults_FilesOfOtherRuns_DeletesOnlyTheOnesOfThisRun()
    {
        using var directory = new TemporaryDirectory();
        string[] old = ["A.sm.json", "A.sm.log", "A.oracle.log"];
        string[] kept = ["A.auto.json", "A.auto.log", "A.sm.txt", "B.oracle.log", "B.sm.json", "B.sm.log", "run.json"];
        foreach (string name in (string[])[.. old, .. kept])
        {
            File.WriteAllText(Path.Combine(directory.FullPath, name), string.Empty);
        }

        // The case file does not exist: its results are deleted before it is read
        ProbeOptions.Parse(["x/A.cs", "--config", "sm", "--results", directory.FullPath], "repo").DeleteOldResults();

        var left = Directory.GetFiles(directory.FullPath).Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(kept, left);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DeleteOldResults_ResultThatCannotBeDeleted_ThrowsTheErrorOfTheTool()
    {
        using var directory = new TemporaryDirectory();
        // A directory in its place fails on each system; an open file does so only on Windows
        Directory.CreateDirectory(Path.Combine(directory.FullPath, "A.sm.json"));
        var options = ProbeOptions.Parse(["A.cs", "--config", "sm", "--results", directory.FullPath], "repo");

        var error = Assert.Throws<KernelBatchAbortException>(options.DeleteOldResults);

        Assert.Contains("A.sm.json", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Usage:")]
    [InlineData("Unknown configuration 'smm'", "A.cs", "--config", "smm")]
    [InlineData("Unknown option '--dig'", "A.cs", "--dig")]
    [InlineData("--only needs a value", "A.cs", "--only")]
    [InlineData("Two case files are named a.cs", "x/A.cs", "y/a.cs")]
    public void Parse_WrongArguments_Throws(string message, params string[] args)
    {
        var error = Assert.Throws<KernelBatchAbortException>(() => ProbeOptions.Parse(args, "repo"));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckNames_NameThatNoCaseRegisters_Throws()
    {
        List<ProbeCase> cases = [ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"))];

        var error = Assert.Throws<KernelBatchAbortException>(
            () => ProbeOptions.Parse(["Mixed.cs", "--only", "Next,Nxet"], "repo").CheckNames(cases));

        Assert.Contains("'Nxet'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void KernelsOf_OnlyNamesAKernelOfAnotherCase_ReturnsNone()
    {
        var mixed = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));
        var other = ProbeCase.Read(TestCaseFiles.PathOf("NamedLikeMembers.cs"));
        var options = ProbeOptions.Parse(["Mixed.cs", "NamedLikeMembers.cs", "--only", "Max"], "repo");

        options.CheckNames([mixed, other]);

        Assert.Empty(options.KernelsOf(mixed));
        Assert.Equal("Max", Assert.Single(options.KernelsOf(other)).Name);
    }
}

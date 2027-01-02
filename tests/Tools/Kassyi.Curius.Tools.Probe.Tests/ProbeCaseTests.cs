#nullable enable

using System.Linq;

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests that a case file is read and that its rendering keeps every line in place.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeCaseTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Read_CaseFile_ListsTheKernelsInTheOrderOfTheirRegistrations()
    {
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));

        Assert.Equal(["Next", "Last", "Mask", "Unknown", "Dies", "Unsigned", "Idle", "NoText", "Named", "ByHand"], probeCase.Kernels.Select(static k => k.Name));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("TwoKernels.cs", "launch one kernel")]
    [InlineData("NotRegistered.cs", "Second has no Probe.Add or Probe.Check")]
    [InlineData("SharedVariable.cs", "SharedVariable.cs(1): only Probe.Add")]
    [InlineData("NoSuchFile.cs", "There is no case file")]
    public void Read_WrongCase_Throws(string file, string message)
    {
        var error = Assert.Throws<KernelBatchAbortException>(() => ProbeCase.Read(TestCaseFiles.PathOf(file)));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Render_OneKernelLeft_KeepsTheLineOfEveryRemainingText(bool withLaunchers)
    {
        string path = TestCaseFiles.PathOf("Mixed.cs");
        var probeCase = ProbeCase.Read(path);
        var kernel = probeCase.Kernels[^1];

        string[] rendered = Lines(probeCase.Render([kernel], withLaunchers));

        string[] source = File.ReadAllLines(path);
        int method = Array.FindIndex(source, static l => l.Contains("void ByHand(", StringComparison.Ordinal));
        int helper = Array.FindIndex(source, static l => l.Contains("int Twice(", StringComparison.Ordinal));
        Assert.Equal(source.Length, rendered.Length);
        Assert.Contains($"void ByHand{kernel.Id}(", rendered[method], StringComparison.Ordinal);
        Assert.Equal(withLaunchers, rendered[method].Contains($"LaunchByHand{kernel.Id}(", StringComparison.Ordinal));
        Assert.Equal(source[helper], rendered[helper]);
        Assert.DoesNotContain(rendered, static l => l.Contains("LaunchNext", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Render_KernelNamedLikeOtherMembers_RenamesOnlyTheKernelAndItsLaunch()
    {
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("NamedLikeMembers.cs"));

        string rendered = probeCase.Render(probeCase.Kernels);

        Assert.Contains("Probe.Add(\"Add\"", rendered, StringComparison.Ordinal);
        Assert.Contains("LaunchAddZp0000Z(", rendered, StringComparison.Ordinal);
        Assert.Contains("void AddZp0000Z(", rendered, StringComparison.Ordinal);
        Assert.Contains("void MaxZp0001Z(", rendered, StringComparison.Ordinal);
        Assert.Contains("Math.Max(", rendered, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void KernelAt_LineOfAHelper_BelongsToNoKernel()
    {
        string path = TestCaseFiles.PathOf("Mixed.cs");
        var probeCase = ProbeCase.Read(path);
        string[] source = File.ReadAllLines(path);

        var ofHelper = probeCase.KernelAt(Array.FindIndex(source, static l => l.Contains("int Twice(", StringComparison.Ordinal)));
        var ofBody = probeCase.KernelAt(Array.FindIndex(source, static l => l.Contains("int next =", StringComparison.Ordinal)));
        var ofStatement = probeCase.KernelAt(Array.FindIndex(source, static l => l.Contains("Probe.Compare(", StringComparison.Ordinal)));

        Assert.Null(ofHelper);
        Assert.Equal("Next", ofBody?.Name);
        Assert.Equal("ByHand", ofStatement?.Name);
    }

    private static string[] Lines(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return [.. lines];
    }
}

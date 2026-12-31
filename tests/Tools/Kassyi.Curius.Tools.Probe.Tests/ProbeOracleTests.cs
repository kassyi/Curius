#nullable enable

using System.Text.Json;

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests the build and run of a whole case as plain C#.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public sealed class ProbeOracleTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_CaseWithEveryOutcome_GivesAValueOrAReason()
    {
        using var directory = new TemporaryDirectory();
        var probeCase = ProbeCase.Read(TestCaseFiles.PathOf("Mixed.cs"));

        var oracle = ProbeOracle.Run(directory.FullPath, probeCase, probeCase.Kernels);

        Assert.Equal("1,2,3,0", oracle.TextOf("Next"));
        Assert.Equal("ok", oracle.TextOf("ByHand"));
        Assert.Equal("(the result depends on the order of the threads)", oracle.TextOf("Last"));
        Assert.Equal("(Warp.ActiveMask has no value in C#)", oracle.TextOf("Mask"));
        Assert.Equal("(does not compile as plain C#: CS0117)", oracle.TextOf("Unknown"));

        // null stops the runtime from giving a value of its own; a kernel that did not compile here is left to it
        var results = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(oracle.ExpectedPath));
        Assert.NotNull(results);
        Assert.Null(Assert.Contains("Last", (IReadOnlyDictionary<string, string?>)results));
        Assert.DoesNotContain("Unknown", (IReadOnlyDictionary<string, string?>)results);
    }
}

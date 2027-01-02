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

        string log = Path.Combine(directory.FullPath, "Mixed.oracle.log");

        var oracle = ProbeOracle.Run(
            directory.FullPath, new ProbeLog(directory.FullPath, log), probeCase, probeCase.Kernels);

        Assert.Equal("1,2,3,0", oracle.TextOf("Next"));
        Assert.Equal("ok", oracle.TextOf("ByHand"));
        Assert.Equal("(the result depends on the order of the threads)", oracle.TextOf("Last"));
        Assert.Equal("(Warp.ActiveMask has no value in C#)", oracle.TextOf("Mask"));
        Assert.Equal("(does not compile as plain C#: CS0117)", oracle.TextOf("Unknown"));
        Assert.Equal("(does not compile as plain C#: CS0315)", oracle.TextOf("NoText"));
        Assert.Equal("(no kernel was launched)", oracle.TextOf("Idle"));
        Assert.Equal(["Idle"], oracle.NotLaunched);

        // The process ends inside Dies; the kernels after it still run
        Assert.StartsWith("(the C# run ended with ", oracle.TextOf("Dies"), StringComparison.Ordinal);
        Assert.Equal("1,1,1,1", oracle.TextOf("Unsigned"));

        // The marker stays: the program compares the value with results that hold it too
        string named = $"LaunchNamed{probeCase.Kernels.Find(static k => k.Name == "Named")?.Id}:1,1,1,1";
        Assert.Equal(named, oracle.TextOf("Named"));
        Assert.Equal("ok", global::Probe.Judge(isCheck: false, oracle.TextOf("Named"), named));

        Assert.Contains("CS0117", File.ReadAllText(log), StringComparison.Ordinal);
        var results = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(oracle.ExpectedPath));
        Assert.Equal(oracle.Expected, results);
    }
}

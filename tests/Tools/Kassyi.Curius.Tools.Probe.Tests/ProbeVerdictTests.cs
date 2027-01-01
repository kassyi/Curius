#nullable enable

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests the verdict on the result of one path.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class ProbeVerdictTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("1,2", "1,2", "ok")]
    [InlineData("1,2", "1,3", "WRONG [1]=3 expected 2")]
    [InlineData("1,2", "1,2,3", "WRONG 1,2,3 expected 1,2")]
    [InlineData("THROW A: one", "THROW A: two", "ok")]
    [InlineData("THROW A: one", "THROW B: one", "WRONG THROW B: one expected THROW A: one")]
    [InlineData("0", "THROW A: one", "WRONG THROW A: one expected 0")]
    [InlineData(null, "1,2", "? 1,2")]
    public void Judge_ResultOfAPath_ComparesItWithTheExpectedOne(string? expected, string actual, string verdict) =>
        Assert.Equal(verdict, global::Probe.Judge(isCheck: false, expected, actual));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Judge_CheckedEntry_KeepsItsOwnVerdict() =>
        Assert.Equal("WRONG 1/4", global::Probe.Judge(isCheck: true, expected: null, "WRONG 1/4"));
}

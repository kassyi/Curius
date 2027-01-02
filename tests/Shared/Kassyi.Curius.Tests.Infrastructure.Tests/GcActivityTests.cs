#nullable enable
namespace Kassyi.Curius.Tests.Infrastructure.Tests;

/// <summary>
/// Pins the line about the garbage collector that every test host adds to the memory report.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class GcActivityTests
{
    private const long BytesPerMegabyte = 1024 * 1024;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToReportLine_SettingsAndCollections_GivesTheMegabytesPerCollection()
    {
        var activity = new GcActivity(40 * BytesPerMegabyte, 16, "16777216", "9", IsServer: false, Processors: 4);

        Assert.Equal(
            "GC: 2.5 MB allocated per collection\t16 collections\tGen0MaxBudget 16777216\tConserveMemory 9\t"
            + "workstation\t4 processors",
            activity.ToReportLine());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToReportLine_NoCollectionAndNoSettings_SaysSo()
    {
        var activity = new GcActivity(BytesPerMegabyte, 0, null, null, IsServer: true, Processors: 1);

        Assert.Equal(
            "GC: no collection\t0 collections\tGen0MaxBudget unset\tConserveMemory unset\tserver\t1 processors",
            activity.ToReportLine());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadCurrent_AfterACollection_CountsIt()
    {
        var before = GcActivity.ReadCurrent();
        GC.Collect(0);
        var after = GcActivity.ReadCurrent();

        Assert.True(after.Collections > before.Collections);
        Assert.True(after.AllocatedBytes >= before.AllocatedBytes);
        Assert.Equal(Environment.ProcessorCount, after.Processors);
    }
}

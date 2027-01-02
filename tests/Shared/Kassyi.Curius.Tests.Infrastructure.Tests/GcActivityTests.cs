#nullable enable
using System.Runtime;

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
        var activity = new GcActivity(40 * BytesPerMegabyte, 16, 16777216, 9, IsServer: false, Processors: 4);

        Assert.Equal(
            "GC of Some.Tests: 2.5 MB allocated per collection\t16 collections\tGen0MaxBudget 16777216\t"
            + "ConserveMemory 9\tworkstation\t4 processors",
            activity.ToReportLine("Some.Tests"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToReportLine_NoCollectionAndNoSettings_SaysSo()
    {
        var activity = new GcActivity(BytesPerMegabyte, 0, null, null, IsServer: true, Processors: 1);

        Assert.Equal(
            "GC of Some.Tests: no collection\t0 collections\tGen0MaxBudget unknown\tConserveMemory unknown\tserver\t"
            + "1 processors",
            activity.ToReportLine("Some.Tests"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadCurrent_AfterAnAllocationAndACollection_CountsBoth()
    {
        var before = GcActivity.ReadCurrent();
        // Twice what the check asks for: the counter is approximate and can miss some kilobytes
        var block = new byte[2 * BytesPerMegabyte];
        GC.Collect(0);
        var after = GcActivity.ReadCurrent();
        GC.KeepAlive(block);

        Assert.True(after.Collections > before.Collections);
        Assert.True(after.AllocatedBytes - before.AllocatedBytes >= BytesPerMegabyte);
        Assert.Equal(GCSettings.IsServerGC, after.IsServer);
        Assert.Equal(Environment.ProcessorCount, after.Processors);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadCurrent_SettingsOfThisProject_GivesTheValuesInEffect()
    {
        // The project file of these tests sets both
        var activity = GcActivity.ReadCurrent();

        Assert.Equal(4194304, activity.Gen0MaxBudget);
        Assert.Equal(3, activity.ConserveMemory);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendTo_TwoRuns_AddsALineEachToTheGcFileOnly()
    {
        var directory = Directory.CreateTempSubdirectory("gc-activity-");
        try
        {
            var activity = new GcActivity(BytesPerMegabyte, 1, 1, 0, IsServer: false, Processors: 2);
            activity.AppendTo(directory.FullName, "Some.Tests");
            activity.AppendTo(directory.FullName, "Some.Tests");

            var file = Assert.Single(directory.GetFiles());
            Assert.Equal("Some.Tests.gc.tsv", file.Name);
            var line = activity.ToReportLine("Some.Tests");
            Assert.Equal([line, line], File.ReadAllLines(file.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}

#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Cpu.Core;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// A <c>foreach (ref ...)</c> over an inline array is reported where the loop variable is read or written, and a loop
/// that never uses its variable is not reported (<see cref="RefForeachRaceKernels"/>).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public class RefForeachRaceTests
{
    private const int Threads = 32;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void OwnElementKernel_EachThreadTheCellsOfItsOwnElement_RunsWithoutARace()
    {
        var a = new RaceCellBlock[Threads];

        ManagedKernelRun.Run(() => RefForeachRaceKernels.LaunchOwnElementKernel(a, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads), a.Select(static x => x.Cells[2]));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void WriteKernel_EveryThreadWritesTheCellsThroughTheVariable_ReportsBothWritesAtTheVariable() =>
        AssertRace(() => RefForeachRaceKernels.LaunchWriteKernel(new RaceCellBlock[1], blockDimX: Threads),
            "write", "(44,13) in WriteKernel", "write", "(44,13) in WriteKernel");

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ReadKernel_CellReadThroughTheVariableWhileAThreadWritesIt_ReportsTheReadAtTheVariable() =>
        AssertRace(() => RefForeachRaceKernels.LaunchReadKernel(new RaceCellBlock[1], new int[Threads], blockDimX: Threads),
            "write", "(55,13) in ReadKernel", "read", "(61,30) in ReadKernel");

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void WriteAfterCountKernel_WritesAfterALoopThatReadsNoCell_ReportsTheWritesAndNotTheLoop() =>
        AssertRace(() => RefForeachRaceKernels.LaunchWriteAfterCountKernel(new RaceCellBlock[1], new int[Threads],
            blockDimX: Threads), "write", "(105,9) in WriteAfterCountKernel", "write", "(105,9) in WriteAfterCountKernel");

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ValueLoopReadKernel_CellReadByValueWhileAThreadWritesIt_ReportsTheReadAtTheCollection() =>
        AssertRace(() => RefForeachRaceKernels.LaunchValueLoopReadKernel(new RaceCellBlock[1], new int[Threads],
            blockDimX: Threads), "write", "(115,13) in ValueLoopReadKernel", "read", "(119,34) in ValueLoopReadKernel");

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CountKernel_LoopThatReadsNoCell_RunsWithoutARace()
    {
        var output = new int[Threads];

        ManagedKernelRun.Run(() =>
            RefForeachRaceKernels.LaunchCountKernel(new RaceCellBlock[1], output, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => t == 0 ? 0 : 3), output);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CountInFunctionKernel_LoopOfADeviceFunctionThatReadsNoCell_RunsWithoutARace()
    {
        var output = new int[Threads];

        ManagedKernelRun.Run(() =>
            RefForeachRaceKernels.LaunchCountInFunctionKernel(new RaceCellBlock[1], output, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => t == 0 ? 0 : 3), output);
    }

    // The two accesses of the report, in the order of their threads: "  <kind> at <file>(<line>,<column>) in <member>"
    private static void AssertRace(Action launch, string firstKind, string firstPlace, string secondKind,
        string secondPlace)
    {
        var race = Assert.IsType<GpuDataRaceException>(Record.Exception(() => ManagedKernelRun.Run(launch)));
        var lines = race.Message.ReplaceLineEndings("\n").Split('\n');
        Assert.True(lines.Length > 2, race.Message);
        Assert.StartsWith($"  {firstKind} at RefForeachRaceKernels.cu.cs{firstPlace} by thread", lines[1], StringComparison.Ordinal);
        Assert.StartsWith($"  {secondKind} at RefForeachRaceKernels.cu.cs{secondPlace} by thread", lines[2], StringComparison.Ordinal);
    }
}

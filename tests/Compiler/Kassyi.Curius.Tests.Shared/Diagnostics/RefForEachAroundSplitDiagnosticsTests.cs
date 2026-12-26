using System.Collections.Generic;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A <c>foreach (ref ...)</c> whose loop holds a split point is CURI0039 at its variable (#1657): a block barrier, a
/// warp shuffle, <c>Gpu.SyncWarp</c>, <c>Gpu.SyncGrid</c> or a call that may suspend, also through a second function;
/// a split point outside the loop, or in a local function of the loop, is not the loop's.
/// </summary>
[Category(TestCategory.Compiler)]
public class RefForEachAroundSplitDiagnosticsTests
{
    private const string TestCase = "Diagnostics/RefForEachAroundSplit.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefForEach_LoopWithASplitPoint_ReportsCuri0039AtTheVariable(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // Shuffle, SyncWarp, SyncGrid, ref readonly, a barrier in a nested loop, a suspending call through a second
        // function, the second of two loops, the outer of two nested loops, and a loop over an inline array. Not
        // reported: the loop whose only barrier is in a local function (CURI0037 reports that barrier). The plain foreach has no ref variable, but the
        // state machine cannot hold the span that it walks: the generator reports it at the source of the loop, where
        // the CPU dialect splits
        // mutant: StateMachineOnlyFormFinder.IsSourceOfAReportedLoop always false -> each ref loop is reported twice
        // mutant: StateMachineOnlyFormFinder.IsSourceOfAReportedLoop always true for a loop -> the plain one is lost
        List<(DiagnosticOrigin, int, int, int, int)> expected =
        [
            (Analyzer, 29, 26, 29, 27),
            (Analyzer, 39, 26, 39, 27),
            (Analyzer, 50, 26, 50, 27),
            (Analyzer, 61, 35, 61, 36),
            (Analyzer, 72, 26, 72, 27),
            (Analyzer, 87, 26, 87, 27),
            (Analyzer, 104, 26, 104, 32),
            (Analyzer, 116, 26, 116, 31)
        ];
        if (dialect == "Cpu")
        {
            expected.Add((DiagnosticOrigin.Generator, 133, 27, 133, 53));
        }

        expected.Add((Analyzer, 161, 26, 161, 27));

        Assert.Equal(expected, diagnostics.Ranges(CuriusDiagnostics.CrossBarrierRefStructProhibited.Id));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefForEach_HeldWithoutCuri0039_IsReportedByTheGeneratorAsCuri0003()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        // The variables that CURI0039 reports are not reported twice. The one whose only barrier is in a local function
        // of its loop is held by the lowering but is not the loop's split point, so a miss of the rule shows as CURI0003
        Assert.Equal(
            [(DiagnosticOrigin.Generator, 145, 26, 145, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, GpuCodeConstraints.RefLocalHeldByCpuStateMachine)
        );
    }
}

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A parameter that a state of the CPU state machine changes and a state after a split reads. The generator finds it on
/// the lowered state machine and reports CURI0039 at the parameter, for the splits that the analyzer's flow graph does
/// not show: a call that suspends after an operand of its statement was evaluated, and the reconvergence point that
/// <c>Warp.ActiveMask()</c> adds.
/// </summary>
[Category(TestCategory.Compiler)]
public class ParameterAcrossStatesDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ParameterAcrossStates.cu.cs";

    private static string Curi0039 => CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;

    // The eight functions marked "Reported" in the test case and none of the others, then the three spans that the
    // kernel makes in an argument of a suspending call, which the state machine cannot hold either
    // mutant: LoweredStateFlow.AddSplit without the edge to the next state -> ReadBehindABranch is lost
    // mutant: LoweredStateFlow.VisitBinaryExpression without VisitCondition -> BoundAgainInAnArm is lost
    // mutant: ParameterStateFlow.AddReplacement without the write -> BoundAgain and ReplacedWhole are reported
    // mutant: ParameterStateFlow.VisitIdentifierName always adding a change -> OnlyRead is reported
    // mutant: ParameterPartChanges.Find with IsTrackedParameter -> ElementWrittenBeforeBound is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Parameter_ChangedBeforeASplitAndReadAfterIt_ReportsCuri0039FromTheGeneratorAtTheParameter()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 29, 47, 29, 48),
                (DiagnosticOrigin.Generator, 37, 51, 37, 52),
                (DiagnosticOrigin.Generator, 42, 48, 42, 49),
                (DiagnosticOrigin.Generator, 50, 49, 50, 50),
                (DiagnosticOrigin.Generator, 58, 48, 58, 49),
                (DiagnosticOrigin.Generator, 72, 53, 72, 54),
                (DiagnosticOrigin.Generator, 85, 51, 85, 52),
                (DiagnosticOrigin.Generator, 94, 51, 94, 52),
                (DiagnosticOrigin.Generator, 172, 31, 172, 45),
                (DiagnosticOrigin.Generator, 180, 25, 180, 39),
                (DiagnosticOrigin.Generator, 181, 30, 181, 44)
            ],
            diagnostics.Ranges(Curi0039));
    }

    // The seven functions marked "Reported" in the test case and none of the others
    // mutant: LoweredStateFlow.VisitSwitchLabels without the edge to the end -> NoDefaultSection is lost
    // mutant: LoweredStateFlow.VisitBinaryExpression treating || in a value as a plain operator -> RightOfOrInAValue is lost
    // mutant: ParameterStateFlow.VisitIdentifierName taking every read as a change -> ReadBeforeReplacedAfter is reported
    // mutant: ParameterStateFlow.VisitArgumentList adding the out argument before the call -> ReadBesideOut is lost
    // mutant: LoweredStateFlow.VisitReturnStatement going on after it -> ChangeThatReturns is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Parameter_ReplacedOnSomeOfThePathsToARead_ReportsCuri0039FromTheGeneratorAtTheParameter()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/ParameterReplacedOnSomePaths.cu.cs", "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 20, 48, 20, 49),
                (DiagnosticOrigin.Generator, 35, 51, 35, 52),
                (DiagnosticOrigin.Generator, 53, 43, 53, 44),
                (DiagnosticOrigin.Generator, 67, 52, 67, 53),
                (DiagnosticOrigin.Generator, 87, 44, 87, 45),
                (DiagnosticOrigin.Generator, 100, 48, 100, 49),
                (DiagnosticOrigin.Generator, 149, 52, 149, 53)
            ],
            diagnostics.Ranges(Curi0039));
    }

    // The functions marked "Reported" in the test case and none of the others
    // mutant: ParameterStateFlow.MayChange with ParameterChanges alone -> the functions of the elements are lost
    // mutant: ParameterParts.Find without the loop over the members -> OtherField and others are reported
    // mutant: StructParts.HasSeparateFields without the layout -> OverlappingField is lost
    // mutant: ParameterStateFlow.VisitIdentifierName reading only the first key -> OuterField is lost
    // mutant: ReceiverParts.Walk.Enqueue without the push -> ChangedByMethod is lost
    // mutant: ParameterPart.IsLostIn without _isKept -> ValueBesideAReplacedField is reported
    // mutant: ParameterAcrossStates.Find without IsKeptWithEveryChange -> ValueOfAnOverlappingStruct is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ParameterField_ChangedBeforeASplitAndReadAfterIt_ReportsCuri0039OnlyForTheSameField()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/ParameterFieldAcrossStates.cu.cs", "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 88, 40, 88, 41),
                (DiagnosticOrigin.Generator, 92, 46, 92, 47),
                (DiagnosticOrigin.Generator, 96, 41, 96, 42),
                (DiagnosticOrigin.Generator, 100, 43, 100, 44),
                (DiagnosticOrigin.Generator, 104, 46, 104, 47),
                (DiagnosticOrigin.Generator, 108, 51, 108, 52),
                (DiagnosticOrigin.Generator, 112, 47, 112, 48),
                (DiagnosticOrigin.Generator, 116, 53, 116, 54),
                (DiagnosticOrigin.Generator, 196, 51, 196, 52),
                (DiagnosticOrigin.Generator, 200, 54, 200, 55),
                (DiagnosticOrigin.Generator, 204, 54, 204, 55),
                (DiagnosticOrigin.Generator, 208, 58, 208, 59)
            ],
            diagnostics.Ranges(Curi0039));
    }

    // The three functions marked "Reported" in the test case and not the fourth
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Parameter_ChangedBeforeASplitInACheckedBlock_ReportsCuri0039FromTheGeneratorAtTheParameter()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/ParameterAcrossCheckedStates.cu.cs", "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 24, 43, 24, 44),
                (DiagnosticOrigin.Generator, 35, 48, 35, 49),
                (DiagnosticOrigin.Generator, 47, 51, 47, 52)
            ],
            diagnostics.Ranges(Curi0039));
    }

    // The functions marked "Reported" in the test case and not the other
    // mutant: VariableUses.ClassifyRebinding answering Stored for an assignment inside an expression -> RebindingPassedByRef is lost
    // mutant: ReferenceWrites.Follow without the case of a rebinding -> RebindingOnlyRead is reported
    // mutant: that case answering Read -> RebindingWrittenLater is lost
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ParameterElement_ChangedThroughARebindingBeforeASplit_ReportsCuri0039OnlyWhereItIsWritten()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/ParameterRebindingAcrossStates.cu.cs", "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 49, 56, 49, 57),
                (DiagnosticOrigin.Generator, 58, 57, 58, 58)
            ],
            diagnostics.Ranges(Curi0039));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task Parameter_ChangedBeforeASplitAndReadAfterIt_IsNotReportedOnTheCudaDialect()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cuda");

        Assert.Empty(diagnostics.Ranges(Curi0039));
    }
}

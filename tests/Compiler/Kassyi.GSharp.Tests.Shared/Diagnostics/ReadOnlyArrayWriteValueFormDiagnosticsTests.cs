#nullable enable
using System.Collections.Immutable;
using Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;
using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// GSH0118 through values that are not an array of their own: <c>null</c> and <c>default</c> (no array), a
/// <c>with</c> expression (its named fields, and the others from its receiver), a variable that a pattern or a foreach
/// loop declares, and a long chain of conditionals between variables, which the analysis reads once per source.
/// </summary>
[Category(TestCategory.Compiler)]
public class ReadOnlyArrayWriteValueFormDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ReadOnlyArrayWriteValueForms.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullThenReadOnly_EachNullForm_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // null, default, default(uint[]), null! and (uint[])null each hold no array, then r
        Assert.Equal(
            [(Analyzer, 4, 9, 4, 13),
            (Analyzer, 7, 9, 7, 13),
            (Analyzer, 10, 9, 10, 13),
            (Analyzer, 13, 9, 13, 13),
            (Analyzer, 16, 9, 16, 13)],
            InKernel(diagnostics, "NullFormsThenReadOnlyKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConditionalWithNullBranch_ReadOnlyOtherwise_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // c ? r : null holds r or null
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 13)],
            InKernel(diagnostics, "ConditionalWithNullKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConditionalWithNullFirst_ReadOnlyOtherwise_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // c ? null : r holds null or r
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 13)],
            InKernel(diagnostics, "ConditionalNullFirstKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ReadOnlyParameterGivenNull_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // r = null; r[0] = 1u; r holds the array that was passed, or null
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 13)],
            InKernel(diagnostics, "ReadOnlyParameterGivenNullKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task NullOnlyCycle_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // variables that hold only null and each other hold no array
        Assert.Empty(InKernel(diagnostics, "NullOnlyCycleKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task NullThenWritable_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(InKernel(diagnostics, "NullThenWritableKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task PatternVariable_GivenReadOnlyToo_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // o is { } a binds a to a writable array; a = r is one of its values
        Assert.Empty(InKernel(diagnostics, "PatternVariableGivenReadOnlyKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task ForeachVariable_GivenReadOnlyToo_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // the elements of the loop are not read, so b holds another array
        Assert.Empty(InKernel(diagnostics, "ForeachVariableGivenReadOnlyKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TupleTargets_ElementsOfReadOnlyArray_AreReportedAtTheElements(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // (r[0], o[0]) = (1u, 2u); (o[1], (r[1], o[2])) = ...
        Assert.Equal(
            [(Analyzer, 2, 10, 2, 14),
            (Analyzer, 3, 17, 3, 21)],
            InKernel(diagnostics, "TupleTargetsKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task WithExpression_ReadOnlyFieldGivenWritable_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // h with { Fixed = o } holds o in Fixed
        Assert.Empty(InKernel(diagnostics, "WithFieldGivenWritableKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task WithExpression_CopyOfFieldGivenWritable_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(InKernel(diagnostics, "WithCopyOfFieldKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task WithExpressionMember_ReadOnlyFieldGivenWritable_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // (h with { Fixed = o }).Fixed[0] = 1u; the member of the with expression itself
        Assert.Empty(InKernel(diagnostics, "WithMemberGivenWritableKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpressionMember_UnnamedReadOnlyField_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // (h with { Free = o }).Fixed is the Fixed of h
        Assert.Equal(
            [(Analyzer, 2, 9, 2, 39)],
            InKernel(diagnostics, "WithMemberUnnamedKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_FieldGivenReadOnly_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // h with { Free = r }: Free holds r
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 18)],
            InKernel(diagnostics, "WithFieldGivenReadOnlyKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_UnnamedReadOnlyField_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // the Fixed of w is the Fixed of h, a parameter
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 19)],
            InKernel(diagnostics, "WithUnnamedFieldKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_UnreadReceiver_UnnamedFieldFallsBackToDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // Make() with { Free = o }: the unnamed fields hold what Make returned, which is not read, so the declaration says
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 19)],
            InKernel(diagnostics, "WithUnreadReceiverKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_NamedFieldReplacesReceiverField_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // h.Free holds o, and with { Free = r } replaces it by r
        Assert.Equal(
            [(Analyzer, 5, 9, 5, 18)],
            InKernel(diagnostics, "WithNamedFieldReplacesReceiverFieldKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_DefaultReceiver_NamedFieldIsTheOnlyValue_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // default(ValueFormHolder) with { Free = r }: the other fields hold null
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 18)],
            InKernel(diagnostics, "WithDefaultReceiverKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ConditionalChain_TwelveLinks_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // a_k = o[0] == k ? a_(k-1) : a_(k-1)
        Assert.Equal(
            [(Analyzer, 15, 9, 15, 15)],
            InKernel(diagnostics, "ConditionalChain12Kernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ConditionalChain_EighteenLinks_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 21, 9, 21, 15)],
            InKernel(diagnostics, "ConditionalChain18Kernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ConditionalChain_SixtyFourLinks_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 67, 9, 67, 15)],
            InKernel(diagnostics, "ConditionalChain64Kernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ConditionalChain_TwoHundredLinks_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // A walk that follows both branches of every link takes 2^200 steps; the solver reads each source once
        Assert.Equal(
            [(Analyzer, 203, 9, 203, 16)],
            InKernel(diagnostics, "ConditionalChain200Kernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task WithExpression_NestedWithOverwritesTheField_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // (h with { Free = r }) with { Free = null }: the outer with replaces the Free that the inner one gave
        Assert.Empty(InKernel(diagnostics, "WithNestedFieldOverwrittenKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task EveryWrite_TestCase_IsReportedOnceAndNothingElse(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(20, diagnostics.Ranges(GSharpDiagnostics.ReadOnlyArrayWritten.Id).Count);
    }

    private static IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)>
        InKernel(ImmutableArray<ReportedDiagnostic> diagnostics, string method, string reason) =>
        ReadOnlyArrayWriteDiagnosticsTests.InKernel(diagnostics, method, reason, TestCase);
}

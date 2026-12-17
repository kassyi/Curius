#nullable enable
using System.Collections.Immutable;
using Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;
using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// GSH0118 through a <c>ref</c> local. A <c>ref</c> local that is bound once and never bound again stands for the
/// variable it is bound to, and one that is bound to an element of a read-only array is written where the element is
/// (reported at the element it is bound to). What is not reported is as much a part of the rule: a local that is only
/// read, one that may name a writable element, one that is bound again or to a conditional of variables.
/// </summary>
[Category(TestCategory.Compiler)]
public class ReadOnlyArrayWriteRefLocalDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ReadOnlyArrayWriteRefLocals.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_StructFieldAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref var i = ref w.Inner; i.Data[0] = 1u; with w.Inner.Data = r
        Assert.Equal(
            [(Analyzer, 5, 9, 5, 18)],
            InKernel(diagnostics, "StructFieldAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_LocalArrayAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // var a = r; ref var d = ref a; d[0] = 1u;
        Assert.Equal(
            [(Analyzer, 4, 9, 4, 13)],
            InKernel(diagnostics, "LocalArrayAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_ParameterAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint[] d = ref r; d[0] = 1u;
        Assert.Equal(
            [(Analyzer, 3, 9, 3, 13)],
            InKernel(diagnostics, "ParameterAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_ChainedAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // a ref local bound to a ref local bound to a struct field
        Assert.Equal(
            [(Analyzer, 6, 9, 6, 19)],
            InKernel(diagnostics, "ChainedAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_StoresReadOnly_WriteThroughTargetIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // uint[] a = null; ref var d = ref a; d = r; a[0] = 1u; the value stored through the alias is a value of a
        Assert.Equal(
            [(Analyzer, 5, 9, 5, 13)],
            InKernel(diagnostics, "StoresReadOnlyKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefLocal_StoresReadOnlyIntoWritable_WriteIsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // var a = o; ref var d = ref a; d = r; a[0] = 1u; a is also given o
        Assert.Empty(InKernel(diagnostics, "StoresReadOnlyIntoWritableKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_StructCopyOfAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // var c = d; copies the struct that d stands for
        Assert.Equal(
            [(Analyzer, 6, 9, 6, 18)],
            InKernel(diagnostics, "StructCopyOfAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_DeconstructionThroughAlias_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // (d.Data, x) = (r, o) gives w.Inner.Data the array r and x the array o; x[0] is not reported
        Assert.Equal(
            [(Analyzer, 6, 9, 6, 24)],
            InKernel(diagnostics, "DeconstructionThroughAliasKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefLocal_ConditionalTarget_IsNotFollowed(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // A ref local bound to a conditional does not stand for either variable: both are given another array
        Assert.Empty(InKernel(diagnostics, "ConditionalTargetKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task RefLocal_RefReassigned_IsNotFollowed(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref var d = ref a; d = ref b; d[0] = 1u; the analysis does not follow a ref local that is bound again
        Assert.Empty(InKernel(diagnostics, "ReboundKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReadOnlyLocal_ConditionalTargets_KeepTheirValues_WriteIsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref readonly cannot rebind or write the variables, so a and b still hold only r
        Assert.Equal(
            [(Analyzer, 5, 9, 5, 13)],
            InKernel(diagnostics, "ReadOnlyConditionalTargetsKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_ElementOfReadOnlyArrayWritten_IsReportedOnceAtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint x = ref r[0]; x = 1u; x++; x += 2u; Increment(ref x);
        Assert.Equal(
            [(Analyzer, 2, 26, 2, 30)],
            InKernel(diagnostics, "ElementWrittenKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReassignment_AllBindingsReadOnly_IsReportedAtEachElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // x = ref r[1]; x = 2u; both elements
        Assert.Equal(
            [(Analyzer, 2, 26, 2, 30),
            (Analyzer, 3, 17, 3, 21)],
            InKernel(diagnostics, "ElementReboundKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefConditional_BothBranchesReadOnly_IsReportedAtEachElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref (c ? ref r[1] : ref q[1]), r and q are [GpuReadOnly]
        Assert.Equal(
            [(Analyzer, 2, 44, 2, 48),
            (Analyzer, 2, 55, 2, 59)],
            InKernel(diagnostics, "ElementConditionalKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_SpanElementOfReadOnlyArrayWritten_IsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint x = ref r.AsSpan()[0]; x = 3u;
        Assert.Equal(
            [(Analyzer, 2, 26, 2, 39)],
            InKernel(diagnostics, "SpanElementKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefLocal_ElementAliasedByAnotherRef_IsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint y = ref x; y = 1u; y is a name of r[0] too
        Assert.Equal(
            [(Analyzer, 2, 26, 2, 30)],
            InKernel(diagnostics, "ElementAliasedByAnotherRefKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefLocal_ElementOfReadOnlyArrayOnlyRead_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint x = ref r[0]; o[0] = x;
        Assert.Empty(InKernel(diagnostics, "ElementOnlyReadKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefReassignment_OneBindingWritable_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref uint x = ref o[0]; x = ref r[1]; x = 2u; x may be o[0]
        Assert.Empty(InKernel(diagnostics, "ElementReboundWritableKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefConditional_OneBranchWritable_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref (c ? ref r[1] : ref o[1]); x = 2u
        Assert.Empty(InKernel(diagnostics, "ElementConditionalWritableKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefReadOnlyLocal_ElementOfReadOnlyArray_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ref readonly locals are never written
        Assert.Empty(InKernel(diagnostics, "RefReadOnlyLocalsKernel", ReadOnlyArrayWriteAnalysis.ElementReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task RefArgument_ToRefReadOnlyParameter_IsNotReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // ReadOnly(ref r[0]) with a ref readonly parameter does not write
        Assert.Empty(InKernel(diagnostics, "RefReadOnlyParameterKernel", ReadOnlyArrayWriteAnalysis.ByReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefArgument_ToRefParameter_IsReported(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // Increment(ref r[0]) with a ref parameter
        Assert.Equal(
            [(Analyzer, 2, 23, 2, 27)],
            InKernel(diagnostics, "RefParameterKernel", ReadOnlyArrayWriteAnalysis.ByReference));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task RefReturn_OfParameterElement_IsNotFollowed(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // First(r) = 4u; writes through a ref return, which is a limit
        Assert.Empty(InKernel(diagnostics, "RefReturnKernel", ReadOnlyArrayWriteAnalysis.ElementWrite));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task EveryWrite_TestCase_IsReportedOnceAndNothingElse(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(16, diagnostics.Ranges(GSharpDiagnostics.ReadOnlyArrayWritten.Id).Count);
    }

    private static IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)>
        InKernel(ImmutableArray<ReportedDiagnostic> diagnostics, string method, string reason) =>
        ReadOnlyArrayWriteDiagnosticsTests.InKernel(diagnostics, method, reason, TestCase);
}

using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The assignment forms that the device cannot write are reported once, at the construct, as CURI0003 (never as a C++
/// build error): a deconstruction of a value that is not a tuple literal or whose value is used, and a compound or
/// <c>??=</c> assignment of a computed property with a lifted operator (#908). The conditional deconstruction of a
/// generic element type (#1102) is in a generic device function, which is not compiled as it is written (CURI0123).
/// </summary>
[Category(TestCategory.Compiler)]
public class AssignmentFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/AssignmentFormsUnsupported.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Deconstruction_NonTupleValue_ReportsCuri0003AtValue(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 37, 18, 37, 23)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "deconstruction of a value that is not a tuple"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Deconstruction_ValueIsUsed_ReportsCuri0003AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 46, 20, 46, 35)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "deconstruction assignment whose value is used"));
    }

    // A discarded element is still converted, so a user-defined cast is reported there too, also for an element of a
    // nested tuple, of a Nullable tuple element, and for the cast operand of a tuple comparison, also when that cast is
    // the operand of another one (#2804 review)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Deconstruction_TupleCastWithUserDefinedElementConversion_ReportsCuri0003AlsoForADiscard(
        string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 80, 18, 80, 36), (Analyzer, 81, 18, 81, 36), (Analyzer, 92, 21, 92, 45),
                (Analyzer, 93, 21, 93, 45), (Analyzer, 94, 19, 94, 58), (Analyzer, 103, 25, 103, 50),
                (Analyzer, 104, 19, 104, 58), (Analyzer, 113, 19, 113, 63)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "converts an element with a user-defined operator"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ComputedProperty_LiftedOperator_ReportsCuri0003AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 54, 9, 54, 21)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "with a user-defined or lifted operator"));
        Assert.Equal(
            [(Analyzer, 55, 9, 55, 22)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "??= of a computed property"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConditionalDeconstruction_GenericFunction_ReportsCuri0123AtItsName(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 60, 24, 60, 30)],
            diagnostics.Ranges(CuriusDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'SwapIf'"));
        Assert.Empty(
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "conditional whose element type is generic"));
    }
}

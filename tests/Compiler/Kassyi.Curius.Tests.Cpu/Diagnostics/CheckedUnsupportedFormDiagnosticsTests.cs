using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Integer arithmetic on a <c>Nullable&lt;T&gt;</c> and pointer arithmetic in a checked context have no overflow check
/// yet (#2265), so the analyzer reports them as CURI0003 and the generator states them in the native source, instead of
/// writing the wrapping operator. The same forms in an unchecked context are accepted.
/// </summary>
[Category(TestCategory.Compiler)]
public class CheckedUnsupportedFormDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CheckedUnsupportedForms.cu.cs";
    private const string Nullable = "integer arithmetic on a nullable value in a checked context";
    private const string Pointer = "pointer arithmetic in a checked context";
    private const int UserConversionLine = 105;

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullableArithmetic_InACheckedContext_ReportsCuri0003AtTheOperation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // checked(a + b), a++, a += 2, -a and c <<= 1 of a byte? (the shift narrows its result)
        Assert.Equal(
            [
                (Analyzer, 16, 27, 16, 32),
                (Analyzer, 36, 13, 36, 16),
                (Analyzer, 37, 13, 37, 19),
                (Analyzer, 38, 23, 38, 25),
                (Analyzer, 68, 13, 68, 20)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, Nullable));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task PointerArithmetic_InACheckedContext_ReportsCuri0003AtTheOperation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 79, 26, 79, 31), (Analyzer, 82, 13, 82, 16)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, Pointer));
    }

    // The unchecked forms, the nullable forms that cannot overflow (bitwise, a shift of an int, a comparison, a float,
    // bool?) and the pointer arithmetic outside a checked context are not reported: nothing in the lines of those
    // kernels
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task NullableAndPointerArithmetic_OutsideACheckedContextOrWithoutOverflow_ReportsNothing(
        string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        var reported = diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "in a checked context");
        Assert.DoesNotContain(reported, static range => range.StartLine is >= 21 and <= 62 and not (36 or 37 or 38));
        Assert.DoesNotContain(reported, static range => range.StartLine >= 87 && range.StartLine != UserConversionLine);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void CheckedNullableAdd_Generator_StatesTheFailureInTheNativeSource(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(RoslynTestUtility.ReadTestCase(TestCase), dialect);

        // The place is that of checked(a + b): the other nullable forms of the file state the same text
        Assert.Contains(
            output.SyntaxTrees,
            static tree => tree.ToString().Contains(
                "(16,27): CURI0003: The syntax '" + GpuCodeConstraints.CheckedNullableArithmetic +
                "' is not supported in Curius GPU kernels",
                StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullableUserConversion_WithANarrowingConversion_InACheckedContext_ReportsCuri0003AtTheCast(
        string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, UserConversionLine, 48, UserConversionLine, 78)],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id, GpuCodeConstraints.CheckedNullableUserConversion));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void CheckedNullableUserConversion_Generator_StatesTheFailureInTheNativeSource(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(RoslynTestUtility.ReadTestCase(TestCase), dialect);

        Assert.Contains(
            output.SyntaxTrees,
            static tree => tree.ToString().Contains(
                "CURI0003: The syntax '" + GpuCodeConstraints.CheckedNullableUserConversion +
                "' is not supported in Curius GPU kernels",
                StringComparison.Ordinal));
    }

    // The sum is an operand that the comparison evaluates into a temporary before the call that follows it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void CheckedPointerAdd_OperandOfASequencedComparison_Generator_StatesTheFailure(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(
            RoslynTestUtility.ReadTestCase("Diagnostics/CheckedPointerOperand.cu.cs"), dialect);

        Assert.Contains(
            output.SyntaxTrees,
            static tree => tree.ToString().Contains(
                "(17,24): CURI0003: The syntax '" + GpuCodeConstraints.CheckedPointerArithmetic + "'",
                StringComparison.Ordinal));
    }

    // foreach (byte element in elements) over an int?[], and the same with an element of a tuple; byte? is accepted
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ForEach_NullableElementToNonNullableVariable_InACheckedContext_ReportsCuri0003AtTheType(
        string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/CheckedForEachNullable.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 16, 22, 16, 26), (Analyzer, 30, 22, 30, 33)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, GpuCodeConstraints.CheckedNullableForEach));
    }
}

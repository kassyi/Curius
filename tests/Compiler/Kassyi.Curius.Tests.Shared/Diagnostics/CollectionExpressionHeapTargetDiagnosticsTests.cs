using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A collection expression whose target is a class or an interface writes no <c>new</c>, but C# creates a class value,
/// which device code cannot represent: CURI0001 at the whole collection expression (#2503). A struct with <c>Add</c>
/// is stopped with CURI0003 until its <c>Add</c> calls are written (#1984).
/// </summary>
[Category(TestCategory.Compiler)]
public class CollectionExpressionHeapTargetDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CollectionExpressionHeapTargets.cs";

    // Line 73 to 79: the declarations of List, HashSet and the five interfaces; line 80: an assignment; line 81: the
    // argument of Count; the return value of line 86 is not reached, see ReturnType_InterfaceOfADeviceFunction_IsReportedAtLine86
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task HeapTarget_ClassesAndInterfaces_ReportCuri0001AtTheCollectionExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 73, 30, 73, 36),
                (Analyzer, 74, 32, 74, 35),
                (Analyzer, 75, 47, 75, 53),
                (Analyzer, 76, 59, 76, 62),
                (Analyzer, 77, 32, 77, 35),
                (Analyzer, 78, 43, 78, 46),
                (Analyzer, 79, 41, 79, 44),
                (Analyzer, 80, 20, 80, 26),
                (Analyzer, 81, 26, 81, 32),
                (Analyzer, 95, 30, 95, 32),
                (Analyzer, 96, 47, 96, 49),
                (Analyzer, 105, 31, 105, 37),
                (Analyzer, 115, 30, 115, 42),
                (Analyzer, 124, 34, 124, 40)
            ],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
    }

    // No 'new' is written, so the message names the target type of the collection expression instead of 'new'
    // (lines 73 and 75: List<int> and IReadOnlyList<int>), at the same range
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task HeapTarget_ClassesAndInterfaces_MessageNamesTheTargetType(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);
        var messages = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.ObjectCreationNotSupported.Id && d.StartLine is 73 or 75)
            .OrderBy(static d => d.StartLine)
            .Select(static d => d.Message)
            .Distinct()
            .ToList();

        Assert.Equal(2, messages.Count);
        Assert.Contains("'System.Collections.Generic.List<int>'", messages[0], StringComparison.Ordinal);
        Assert.Contains("'System.Collections.Generic.IReadOnlyList<int>'", messages[1], StringComparison.Ordinal);
        Assert.All(messages, static m => Assert.DoesNotContain("'new'", m, StringComparison.Ordinal));
        Assert.All(messages, static m => Assert.Contains("is not supported in GPU kernels.", m, StringComparison.Ordinal));
    }

    // The other uses of CURI0001 keep the text about 'new' (object creation at line 65 of the type-test case)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ObjectCreation_NewObject_KeepsTheNewMessage(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/TypeTestForms.cu.cs", dialect);

        Assert.Contains(
            diagnostics,
            static d => d.Id == CuriusDiagnostics.ObjectCreationNotSupported.Id && d.StartLine == 65 &&
                d.Message.StartsWith("Object creation ('new') is not supported in GPU kernels.", StringComparison.Ordinal));
    }

    // A device function that returns an interface is not emitted, so the body of line 86 (=> [t]) is never visited;
    // the function itself must still be reported, not left silent
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReturnType_InterfaceOfADeviceFunction_IsReportedAtLine86(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains(diagnostics, static d => d.StartLine == 86);
    }

    // The parameter of an interface type has its own CURI0112 at the declaration of Count; the argument is reported
    // at the call, which may be in another file or assembly
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task HeapTarget_ArgumentOfInterfaceParameter_ReportsCuri0001AtTheArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 81, 26, 81, 32), diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
        Assert.NotEmpty(diagnostics.Ranges(CuriusDiagnostics.KernelParameterHasNoDeviceRepresentation.Id));
    }

    // List<int> l = [] and IReadOnlyList<int> r = [] (lines 95 and 96) are reference values as well
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task HeapTarget_EmptyCollection_ReportsCuri0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 95, 30, 95, 32), (Analyzer, 96, 47, 96, 49)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine is 95 or 96)
                .ToList());
    }

    // List<int>? l = [o[0]] under #nullable enable (line 105)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task HeapTarget_NullableAnnotatedClass_ReportsCuri0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 105, 31, 105, 37), diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
    }

    // List<int> l = [with(4), t] (line 115): the unknown with element is not reported on top of the class target
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task HeapTarget_WithElement_ReportsOnlyCuri0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 115, 30, 115, 42)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine == 115)
                .ToList());
        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id),
            static r => r.StartLine == 115);
    }

    // IEnumerable<int> e = [t, 2] (line 124): CURI0001 names the cause; CURI0071 would ask the user to enumerate in place,
    // which the code already does
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task HeapTarget_EnumerableLocal_ReportsNoCuri0071(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.IteratorValueMustBeEnumeratedInPlace.Id, "'e'"));
    }

    // An array, a Span, a ReadOnlySpan and a [CollectionBuilder] struct (lines 136 to 139) are not class values
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task StorageAndBuilderTargets_ReportNoCuri0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id),
            static r => r.StartLine is >= 134 and <= 141);
    }

    // ImmutableArray<int> x = [t] (line 148) is a struct built by ImmutableArray.Create, which has no device form: CURI0109
    // and no CURI0001 or CURI0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ImmutableArrayTarget_ReportsOnlyCuri0109(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains(
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id),
            static r => r.StartLine == 148);
        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id),
            static r => r.StartLine == 148);
        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id),
            static r => r.StartLine == 148);
    }

    // The generator states each failure as #error at the place where the analyzer reports it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task HeapTarget_GeneratorStatesTheFailure_AnalyzerReportsItAtTheSamePlace(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);

        var failures = KernelDiagnostics.FindStatedFailures(run);

        Assert.NotEmpty(failures);
        Assert.All(failures, static failure => Assert.True(failure.IsReported, failure.Failure));
    }

    // Lines 158 to 161: AddBag single = [t], PairBag pair = [t, 5], CtorBag c = [] and AddBag empty = []. Until the Add
    // calls are written, each one is stopped: the braced list never called Add
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StructWithAdd_CollectionExpression_ReportsCuri0003NotSupportedYet(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 158, 29, 158, 32),
                (Analyzer, 159, 28, 159, 34),
                (Analyzer, 160, 39, 160, 41),
                (Analyzer, 161, 28, 161, 30)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "struct with Add (not supported yet)"));
    }
}

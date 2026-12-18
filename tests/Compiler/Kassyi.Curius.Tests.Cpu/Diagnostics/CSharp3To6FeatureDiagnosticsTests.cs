using System.Collections.Immutable;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// C# 3 to 6 forms that device code reports instead of building: each is reported at the construct by the analyzer in
/// both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp3To6Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp3To6FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp3To6Forms.cs";

    private static async Task<ImmutableArray<ReportedDiagnostic>> RunAsync(string dialect)
    {
        // The forms are legal C#: only the device rules reject them
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        return await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AnonymousType_NewWithMembers_ReportsCuri0003AtTheExpression(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 33, 21, 33, 45)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'AnonymousObjectCreationExpression'"));
    }

    // new[] { new[] {..}, new[] {..} }: each inner array is a heap object, the outer one is the initializer of a local
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ImplicitArray_ArrayOfArrays_ReportsCuri0001AtEachInnerArray(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 41, 29, 41, 43), (Analyzer, 41, 45, 41, 62)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine == 41)
                .ToList());
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ForeachOverNewArray_ArrayExpressionAsTheSource_ReportsCuri0001AtTheArray(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 50, 31, 50, 49)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine == 50)
                .ToList());
    }

    // An object initializer on a class and a collection initializer on List<int> both allocate: CURI0001 at the new
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Initializer_ClassObjectAndListCollection_ReportsCuri0001AtTheNew(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 58, 21, 58, 51), (Analyzer, 66, 21, 66, 43)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine is 58 or 66)
                .ToList());
    }

    // The Add of the struct is an instance [GpuDeviceFunction]: C# calls it for each element, and so does Curius (the values
    // are checked by CollectionExpressionAddDifferentialTests), so no element is reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task CollectionInitializer_InstanceAddOfAStruct_ReportsNothingAtTheElements(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id),
            static range => range.StartLine == 74);
        Assert.DoesNotContain(
            diagnostics.Ranges(CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id),
            static range => range.StartLine == 74);
    }

    // x?.GetHashCode() on an int?: the call has no device implementation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullConditionalCall_GetHashCodeOnANullableInt_ReportsCuri0109AtTheCall(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 83, 23, 83, 37)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'int.GetHashCode()'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullConditionalCall_InvokeOnADelegateLocal_ReportsCuri0003AtTheAccess(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 92, 20, 92, 32)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'?. on a receiver"));
    }

    // $"v{t}" creates a string: CURI0002 and CURI0003 at the expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InterpolatedString_WithAHole_ReportsCuri0002AndCuri0003AtTheExpression(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 99, 20, 99, 27)],
            diagnostics.Ranges(CuriusDiagnostics.StringNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 99, 20, 99, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'InterpolatedStringExpression'"));
    }

    // catch (E) when (c): the try statement is reported at the keyword (CURI0038) and as a whole (CURI0003)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExceptionFilter_TryWithFilteredCatch_ReportsCuri0038AtTheKeywordAndCuri0003AtTheStatement(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 107, 13, 107, 16)],
            diagnostics.Ranges(CuriusDiagnostics.ExceptionHandlingInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 107, 13, 115, 14)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'TryStatement'"));
    }

    // An async Task kernel: the return type (CURI0004), the async header and the await (CURI0046), Task.CompletedTask (CURI0065)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncKernel_TaskReturnAndAwait_ReportsCuri0004Curi0046AndCuri0065(string dialect)
    {
        var diagnostics = await RunAsync(dialect);

        Assert.Equal(
            [(Analyzer, 121, 34, 121, 45)],
            diagnostics.Ranges(CuriusDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'AsyncKernel'"));
        Assert.Equal(
            [(Analyzer, 121, 34, 121, 45), (Analyzer, 124, 13, 124, 37)],
            diagnostics.Ranges(CuriusDiagnostics.AsyncYieldInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 124, 19, 124, 37)],
            diagnostics.Ranges(CuriusDiagnostics.StaticMemberAccessNotSupported.Id, "'Task.CompletedTask'"));
    }
}

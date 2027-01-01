using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The <c>Add</c> that C# calls for an element of a collection expression, or of a collection initializer, takes part
/// in the analyses like a written call of it (#1984): what it writes through its argument counts for the uniformity
/// of memory, and it may not write a <c>[GpuReadOnly]</c> array.
/// </summary>
[Category(TestCategory.Compiler)]
public class CollectionExpressionAddAnalysisDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CollectionExpressionAddAnalyses.cu.cs";

    // Lines 45 and 72: the barrier whose condition reads what the Add wrote; line 58: an Add that writes no memory;
    // line 120: the Add stores the thread index in the collection, which the condition reads; lines 167 and 180: the
    // declared constructor stores it, for [] and for [1]; lines 224 and 237: the item conversion gives it, for an element
    // and for a spread
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierUniformity_AddWritesAnArray_ReportsCuri0083AtTheBarrier(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 45, 13, 45, 30), (Analyzer, 72, 13, 72, 30), (Analyzer, 120, 13, 120, 30),
                (Analyzer, 167, 13, 167, 30), (Analyzer, 180, 13, 180, 30), (Analyzer, 224, 13, 224, 30),
                (Analyzer, 237, 13, 237, 30)
            ],
            diagnostics.Ranges(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id));
    }

    // Lines 277 and 288: the condition that only some threads take, around a collection expression whose item
    // conversion waits at a block barrier, for a spread (line 279) and for an element (line 290). The state machine
    // cannot run the conversion (CURI0062), so native stacks are available
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierInItemConversion_UnderThreadCondition_ReportsCuri0084ForSpreadAndElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect,
            KernelDiagnostics.NativeStacksAvailable);

        Assert.Equal(
            [("CURI0084", 277, 13, 277, 31), ("CURI0084", 288, 13, 288, 31)],
            diagnostics
                .Where(static d => d.StartLine >= 243)
                .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
                .ToList());
    }

    // Line 83: an element of a collection expression; line 91: an element of a collection initializer; line 99: an Add
    // that does not write
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReadOnlyArray_PassedToAWritingAdd_ReportsCuri0118AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 83, 30, 83, 31), (Analyzer, 91, 39, 91, 40)],
            diagnostics.Ranges(CuriusDiagnostics.ReadOnlyArrayWritten.Id));
    }

    // Line 108: ImmutableArray<T>.Add is a BCL method with no device form, called for the element of the initializer
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnmappedBclAdd_InitializerElement_ReportsCuri0109AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 108, 74, 108, 82)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "Add"));
    }
}

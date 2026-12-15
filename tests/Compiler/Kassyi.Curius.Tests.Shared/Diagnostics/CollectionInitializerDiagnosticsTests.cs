using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A collection initializer in GPU code whose <c>Add</c> Curius cannot call reports what a written call of the same method
/// reports (CURI0107), at the element, instead of dropping the element (#1899); an unmarked instance method of a struct
/// misses <c>[GpuDeviceFunction]</c> (#451). An index initializer of a struct indexer keeps CURI0003: the indexer setter is a member Curius
/// emits, but an element access of a struct indexer has no C++ form yet (#1033).
/// </summary>
[Category(TestCategory.Compiler)]
public class CollectionInitializerDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CollectionInitializerUnsupported.cs";

    // Line 59: two elements of an instance Add; line 60: an element of two arguments; line 61: an extension Add without
    // [GpuDeviceFunction]; line 62: the collection initializer of a member
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedAdd_InitializerElement_ReportsCuri0107AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 59, 44, 59, 45),
                (Analyzer, 59, 47, 59, 48),
                (Analyzer, 60, 43, 60, 51),
                (Analyzer, 61, 46, 61, 47),
                (Analyzer, 62, 47, 62, 48)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id));
    }

    [Theory]
    [InlineData(59, "'InstanceBag.Add'", "add [GpuDeviceFunction]")]
    [InlineData(61, "'UnmarkedBagExtensions.Add'", "add [GpuDeviceFunction]")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedAdd_DiagnosticMessage_NamesTheMethodCSharpCalls(
        int line,
        string member,
        string advice)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        var message = diagnostics
            .First(d => d.Id == CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id && d.StartLine == line)
            .Message;
        Assert.Contains(member, message);
        Assert.Contains(advice, message);
    }

    // An index initializer of a struct indexer (lines 62 and 63) or of an array member (line 64) is still a syntax the
    // transpiler does not write, and an Add that reaches a barrier (line 65) has no call form outside a written call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IndexInitializerOrBarrierAdd_InitializerElement_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 62, 62, 62, 65),
                (Analyzer, 63, 41, 63, 44),
                (Analyzer, 64, 57, 64, 60),
                (Analyzer, 65, 44, 65, 46)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }

    // An element that lowering replaces with a temporary (a suspending call, a warp shuffle, a ?: around one) still
    // finds its Add through the initializer; only the instance Add of line 40 is reported, and the generator states it
    // at the element where the analyzer reports it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingElement_LoweredElement_ReportsOnlyTheInstanceAdd(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase("Diagnostics/CollectionInitializerSuspendingElement.cs");
        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);

        Assert.Equal(
            [(Analyzer, 40, 46, 40, 57)],
            diagnostics.Ranges(CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.InternalCompilerError.Id));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id));
        Assert.Equal(
            [($"(40,46): {CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id}", true)],
            KernelDiagnostics.FindStatedFailures(run));
    }

    // A generic Add has no instantiation for an element (a written call of one does not build either): CURI0003 at each
    // element of line 24, which names the generic method
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericAdd_InitializerElement_ReportsCuri0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/CollectionInitializerGenericAdd.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 24, 44, 24, 53), (Analyzer, 24, 55, 24, 58)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "whose Add is a generic method"));
    }
}

#nullable enable
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The static shared memory of a kernel, the declarations of the kernel and of the device functions it reaches with what
/// Curius adds, above the 48 KB of a block (CURI0129, #695).
/// </summary>
[Category(TestCategory.Compiler)]
public class StaticSharedMemoryDiagnosticsTests
{
    private const string Case = "Diagnostics/StaticSharedMemoryTotalSadPath.cs";
    private const string Folder = "Diagnostics/CrossAssembly/";

    // The reports of the case, at the name of each kernel: 4 bytes of the launch epoch are in every total, and the grid
    // barrier adds 4 more
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task StaticShared_KernelsAbove48K_ReportAtTheKernelName(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Case);

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        Assert.Equal(
            [
                KernelName(source, "TwoDeclarationsAbove48K"),
                KernelName(source, "DeclarationInCalledFunction"),
                KernelName(source, "TwoLevelsOfFunctions"),
                KernelName(source, "OversizedStillReports"),
                KernelName(source, "ExactlyFortyEightK"),
                KernelName(source, "TwoInstantiationsOfAGenericFunction"),
                KernelName(source, "GridBarrierReservationOverflows")
            ],
            diagnostics.Ranges(CuriusDiagnostics.StaticSharedMemoryAboveLimit.Id));
    }

    // The CUDA compiler may remove a declaration that the count includes, so the report must not stop the build
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void StaticShared_Severity_IsWarning()
    {
        Assert.Equal(DiagnosticSeverity.Warning, CuriusDiagnostics.StaticSharedMemoryAboveLimit.DefaultSeverity);
        Assert.True(CuriusDiagnostics.StaticSharedMemoryAboveLimit.IsEnabledByDefault);
    }

    // The sizes in the message: 2 x 32 KB declared in the kernel and the 4 bytes of the epoch
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticShared_TwoDeclarations_MessageNamesTheParts()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Case, "Cpu");

        var message = diagnostics
            .Single(static d => d.Id == CuriusDiagnostics.StaticSharedMemoryAboveLimit.Id &&
                                d.Message.Contains("'StaticSharedCases.TwoDeclarationsAbove48K'", StringComparison.Ordinal))
            .Message;
        Assert.Contains("declares 65540 bytes", message, StringComparison.Ordinal);
        Assert.Contains("(65536 declared in the kernel, 0 in the device functions it calls, 4 used by Curius)", message,
            StringComparison.Ordinal);
    }

    // 49148 bytes and the epoch fit exactly; a function called twice, a declaration in a loop, a count that is not a
    // constant, an empty declaration and a type that is not known are not counted over
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task StaticShared_KernelsAtOrBelowTheLimit_ReportNothing(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Case);

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        var reported = diagnostics.Ranges(CuriusDiagnostics.StaticSharedMemoryAboveLimit.Id)
            .Select(static range => range.StartLine)
            .ToHashSet();
        foreach (var kernel in new[]
                 {
                     "JustFitsWithEpoch", "SameFunctionCalledTwice", "DeclarationInLoop", "DynamicCount",
                     "SmallFunctionCalled", "GridBarrierReservationFits", "GenericKernelWithUnresolvedElement",
                     "ZeroCount"
                 })
        {
            Assert.DoesNotContain(KernelName(source, kernel).Item2, reported);
        }
    }

    // A library function above 48 KB with the kernel's own declarations; a callee that two library functions share counts
    // once, also when the kernel calls it itself
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task StaticShared_ImportedFunctions_CountRecordedSitesOnce(string dialect)
    {
        var library = DeviceLibraryBuilder.Build("XasmLib", null,
            RoslynTestUtility.ReadTestCase(Folder + "StaticSharedLibrary.cs"));
        var consumerSource = RoslynTestUtility.ReadTestCase(Folder + "StaticSharedConsumer.cs");

        var run = await KernelDiagnostics.RunCompilationAsync(
            DeviceLibraryBuilder.CreateConsumer(consumerSource, library), dialect);

        var ranges = run.Analyzer
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .ToImmutableArray()
            .Ranges(CuriusDiagnostics.StaticSharedMemoryAboveLimit.Id);
        // Only the kernel with the 40 KB function and its own 16 KB is above the limit: 16384 + 40960 + 4
        Assert.Equal([KernelName(consumerSource, "ImportedAbove48K")], ranges);
    }

    // Shared memory created in a field initializer has no site key; the total of the kernel is then incomplete, and the
    // analyzer must not throw (AD0001) or report CURI0129 for it
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task StaticShared_CreationInFieldInitializer_AnalyzerDoesNotThrow(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/StaticSharedMemoryFieldInitializer.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == "AD0001");
        Assert.DoesNotContain(run.Analyzer, static d => d.Id == CuriusDiagnostics.StaticSharedMemoryAboveLimit.Id);
    }

    // The range of the name of a kernel
    private static (DiagnosticOrigin, int, int, int, int) KernelName(string source, string kernel)
    {
        var index = source.IndexOf(" " + kernel + "(", StringComparison.Ordinal);
        if (index < 0)
        {
            index = source.IndexOf(" " + kernel + "<", StringComparison.Ordinal);
        }

        Assert.True(index >= 0, kernel);
        index++;
        var (line, column) = LineAndColumn(source, index);
        return (Analyzer, line, column, line, column + kernel.Length);
    }

    private static (int Line, int Column) LineAndColumn(string source, int index)
    {
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < index; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, index - lineStart + 1);
    }
}

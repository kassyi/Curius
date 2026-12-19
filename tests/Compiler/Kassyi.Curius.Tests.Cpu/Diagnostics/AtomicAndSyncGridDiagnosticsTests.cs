using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Compiler and analyzer tests for grid synchronization in non-cooperative kernels, atomic barrier uniformity,
/// and 64-bit atomic code generation.
/// </summary>
[Category(TestCategory.Compiler)]
public class AtomicAndSyncGridDiagnosticsTests
{
    private const string NonCooperativeSyncGridCase = "Diagnostics/NonCooperativeSyncGridSadPath.cs";
    private const string AtomicBarrierUniformityCase = "Diagnostics/AtomicBarrierUniformitySadPath.cs";
    private const string Atomic64AndSharedEmissionCase = "Diagnostics/Atomic64AndSharedEmission.cs";

    // Direct and indirect Gpu.SyncGrid() in a non-cooperative kernel both require [GpuKernel(Cooperative = true)]
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task SyncGrid_NonCooperativeKernel_ReportsCuri0030(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(NonCooperativeSyncGridCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 14, 9, 14, 23),
                (Analyzer, 21, 9, 21, 29)
            ],
            diagnostics.Ranges(CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id));
    }

    private const string SyncGridThroughDeviceFunctionsCase = "Diagnostics/SyncGridThroughDeviceFunctionsSadPath.cs";

    // A kernel that is not cooperative reaches Gpu.SyncGrid through the device functions it calls: each call that reaches
    // one is reported, where the call is (#694). The expected text is the span of the diagnostic.
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task SyncGrid_ThroughDeviceFunctions_ReportsAtTheCall(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(SyncGridThroughDeviceFunctionsCase);

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        Assert.Equal(
            [
                Site(source, "ThroughOneFunction", "Barrier()"),
                Site(source, "ThroughTwoFunctions", "Two()"),
                Site(source, "ThroughStructMethod", "stepper.Step()"),
                Site(source, "ThroughDispose", "using var guard = new GridGuard();"),
                Site(source, "TwoCallsOfOneFunction", "Barrier()"),
                Site(source, "TwoCallsOfOneFunction", "Barrier()", occurrence: 2),
                // The outer call only: the call inside it is reported with it
                Site(source, "NestedCalls", "Identity(Identity(1))"),
                Site(source, "MutualRecursion", "Ping(3)"),
                // A local function is read where it is written: the call in its body is reported, once
                Site(source, "InLocalFunction", "Barrier()")
            ],
            diagnostics.Ranges(CuriusDiagnostics.SyncGridRequiresCooperativeKernel.Id));
    }

    // The range of the text, the n-th time it appears after the kernel's name, as the diagnostic reports it
    private static (DiagnosticOrigin, int, int, int, int) Site(string source, string kernel, string text,
        int occurrence = 1)
    {
        var index = source.IndexOf(" " + kernel + "(", StringComparison.Ordinal);
        Assert.True(index >= 0, kernel);
        for (var i = 0; i < occurrence; i++)
        {
            index = source.IndexOf(text, index + (i == 0 ? 0 : 1), StringComparison.Ordinal);
            Assert.True(index >= 0, text);
        }

        var (line, column) = LineAndColumn(source, index);
        var (endLine, endColumn) = LineAndColumn(source, index + text.Length);
        return (Analyzer, line, column, endLine, endColumn);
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

    // Both Gpu.AtomicAdd and Interlocked.Add return thread-variant values; barriers under conditions on those
    // values must report CURI0083.
    [Theory(Skip = "Pending #1072 (Interlocked return variance and CURI0083)")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task BarrierUniformity_AtomicVsInterlocked_ReportsCuri0083(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(AtomicBarrierUniformityCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 13, 13, 13, 29),
                (Analyzer, 27, 13, 27, 29)
            ],
            diagnostics.Ranges(CuriusDiagnostics.LaunchDependentDivergentBarrier.Id));
    }

    // Interlocked.Add(ref long, long) and Interlocked.Exchange(ref long, long) should cast the unsigned atomic result
    // back to a signed integer type in generated C++.
    [Theory(Skip = "Pending #1057 (signed cast on 64-bit Interlocked return)")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("StandardCpp")]
    [InlineData("Cuda")]
    public void InterlockedAdd64Cast_GeneratorRun_EmitsSignedResult(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Atomic64AndSharedEmissionCase);
        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        string generated = string.Join(
            "\n",
            driver.GetRunResult().Results.SelectMany(static r => r.GeneratedSources).Select(static s => s.SourceText.ToString()));

        Assert.Contains("(long long)__curius_atomicAdd", generated, StringComparison.Ordinal);
        Assert.Contains("(long long)atomicExch", generated, StringComparison.Ordinal);
    }

    // Verify static __shared__ declaration in CUDA C++ has no invalid C++ '= {}' initializer.
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void SharedMemoryDeclaration_CudaGeneratorRun_HasNoInvalidInitializer()
    {
        var source = RoslynTestUtility.ReadTestCase(Atomic64AndSharedEmissionCase);
        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source, "Cuda");
        string generated = string.Join(
            "\n",
            driver.GetRunResult().Results.SelectMany(static r => r.GeneratedSources).Select(static s => s.SourceText.ToString()));

        Assert.Contains("__shared__ int __curius_id_2_sBuf[8];", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("__shared__ int __curius_id_2_sBuf[8] =", generated, StringComparison.Ordinal);
    }
}

using System.Threading.Tasks;
using Xunit;
using Kassyi.Curius.Tests.Shared.Helpers;
using Kassyi.Curius.Compiler.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class ObjectLifecycleSadPathTests : TranspilerTestBase
{
    private static readonly DisposableOwnershipAnalyzer s_ownershipAnalyzer = new();
    private static readonly AllocationAnalyzer s_allocationAnalyzer = new();
    private static readonly SideEffectAnalyzer s_sideEffectAnalyzer = new();
    private const string TestCasePath = "Analyzers/ObjectLifecycleSadPath.cs";

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_MissingIDisposableOnClass_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.MissingIDisposable);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_UndisposedFieldInDispose_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.UndisposedGpuScope);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_PropertyGetterSideEffects_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_sideEffectAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.PropertyGetterSideEffect);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_ImplicitCastOperators_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_sideEffectAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.CastOperatorSideEffect);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_UnguardedMultiAllocation_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_allocationAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.UnguardedMultiAllocation);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_StaticLifecycle_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_allocationAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.StaticDisposableAllocation);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_StandardInjectionBorrowing_ReportsHazardDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.DisposingBorrowedResource);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectLifecycle_DefaultInterfaceMethods_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.DisposableInDim);
    }
}


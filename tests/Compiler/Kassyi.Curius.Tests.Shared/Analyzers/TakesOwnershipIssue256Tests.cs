using System.Threading.Tasks;
using Xunit;
using Kassyi.Curius.Tests.Shared.Helpers;
using Kassyi.Curius.Compiler.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class TakesOwnershipIssue256Tests : TranspilerTestBase
{
    private static readonly DisposableOwnershipAnalyzer s_ownershipAnalyzer = new();
    private const string TestCasePath = "Analyzers/TakesOwnershipIssue256.cs";

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TakesOwnership_MissingIDisposableOnPrimaryStruct_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.MissingIDisposable);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TakesOwnership_MissingIDisposableOnStandardClass_ReportsDiagnostic()
    {
        await GeneratorTestRunner.TestAnalyzer(TestCasePath, s_ownershipAnalyzer)
            .ReportsErrorsAsync(CuriusDiagnostics.MissingIDisposable);
    }
}

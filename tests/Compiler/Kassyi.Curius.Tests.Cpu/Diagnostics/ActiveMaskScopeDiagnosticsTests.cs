using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The scope of <c>Warp.ActiveMask(ActiveMaskScope)</c> is dropped by the CUDA build, so an argument that is not a constant
/// is reported as CURI0012 at the argument, on every dialect. The constant spellings (a member, a const, a named argument)
/// and the call without a scope are not reported.
/// </summary>
[Category(TestCategory.Compiler)]
public class ActiveMaskScopeDiagnosticsTests
{
    private const string NotConstantMessage =
        "The argument 'scope' of macro 'Warp.ActiveMask' must be a compile-time constant";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ActiveMaskScope_NonConstantArgument_ReportsCuri0012AtArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Analyzers/ActiveMaskScopeSadPath.cs", dialect);
        string id = CuriusDiagnostics.MacroArgumentMustBeConstant.Id;

        Assert.Equal(
            [
                new ReportedDiagnostic(Analyzer, id, 15, 35, 15, 40, NotConstantMessage),
                new ReportedDiagnostic(Analyzer, id, 16, 35, 16, 61, NotConstantMessage),
                new ReportedDiagnostic(Analyzer, id, 17, 35, 17, 48, NotConstantMessage)
            ],
            diagnostics.Where(d => d.Id == id).ToArray());
    }
}

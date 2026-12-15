using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// An extension method call of a <c>[GpuDeviceFunction]</c> (<c>x.M(a)</c>) whose receiver and arguments interfere is
/// sequenced in C# order by <c>EvaluationOrder.BeginExtensionCall</c> (#640), so <c>InterferingReceiverKernel</c> is
/// not reported. A reduced extension call of a device function that suspends at a barrier is still reported (CURI0003).
/// </summary>
[Category(TestCategory.Compiler)]
public class ExtensionCallDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ExtensionCallDiagnostics.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExtensionCall_SuspendingCallee_ReportsUnsupportedSyntax(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 25, 35, 25, 69)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id,
                InvocationExpressionTranspilerRule.SuspendingExtensionCall));
        Assert.DoesNotContain(diagnostics, static d => d.Origin == DiagnosticOrigin.Generator);
    }
}

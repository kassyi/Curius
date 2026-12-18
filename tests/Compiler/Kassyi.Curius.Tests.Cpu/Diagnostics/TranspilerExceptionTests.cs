namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// When the transpiler throws, the generator reports the internal error (CURI0048) and the analyzer gives up only that
/// method's transpiler failures instead of failing itself (AD0001).
/// </summary>
[Category(TestCategory.Compiler)]
public class TranspilerExceptionTests
{
    // The transpiler throws on a call of a function named like the marker of a lowered suspending call that wraps no call
    // (see InternalErrorLocationTests). The source is not a file of TestCases/, which the IR corpus tests would list.
    private const string ThrowingSource = """
        using Kassyi.Curius.Core;

        public static partial class TranspilerExceptionKernels
        {
            public static int __curius_resume(int value) => value;

            [GpuKernel]
            public static void ThrowingKernel(int[] data)
            {
                data[0] = __curius_resume(2);
            }
        }
        """;

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TranspilerException_ErrorClassification_IsInternalErrorOfGeneratorOnly(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(ThrowingSource, dialect);

        Assert.DoesNotContain(diagnostics, static d => d.Id == "AD0001");
        Assert.Contains(diagnostics, static d =>
            d is { Origin: DiagnosticOrigin.Generator, HasLocation: true } && d.Id == CuriusDiagnostics.InternalCompilerError.Id);
    }
}

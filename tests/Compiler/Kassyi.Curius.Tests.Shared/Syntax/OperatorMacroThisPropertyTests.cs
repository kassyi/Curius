using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroThisPropertyKernels"/> on the native target (CPU or CUDA), whose values the managed path must
/// reproduce (<c>OperatorMacroThisPropertyManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class OperatorMacroThisPropertyTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_AutoPropertyOfThis_WritesItsStorage()
    {
        var result = new int[OperatorMacroThisPropertyCases.ThisProperty.Length];

        OperatorMacroThisPropertyKernels.LaunchThisPropertyKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroThisPropertyCases.ThisProperty, result);
    }
}

/// <summary>The expected values of <see cref="OperatorMacroThisPropertyKernels"/>.</summary>
internal static class OperatorMacroThisPropertyCases
{
    // 3 + 3, (3 + 3) + 3, (3 + 3) + 3; 3 + 3 = 6, then left is the result itself: 6 + 6 * 100 (306 if left were a copy)
    public static readonly int[] ThisProperty = [6, 9, 9, 606];
}

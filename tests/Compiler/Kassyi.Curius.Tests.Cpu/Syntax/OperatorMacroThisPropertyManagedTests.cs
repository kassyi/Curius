using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroThisPropertyKernels"/> on the managed path. The values are those of
/// <see cref="OperatorMacroThisPropertyTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class OperatorMacroThisPropertyManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_ManagedAutoPropertyOfThis_WritesItsStorage()
    {
        var result = new int[OperatorMacroThisPropertyCases.ThisProperty.Length];

        ManagedKernelRun.Run(() => OperatorMacroThisPropertyKernels.LaunchThisPropertyKernel(result, blockDimX: 1));

        Assert.Equal(OperatorMacroThisPropertyCases.ThisProperty, result);
    }
}

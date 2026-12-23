using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="TupleElementNameKernels"/> on the managed path. The values are those of
/// <see cref="TupleElementNameTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class TupleElementNameManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void TupleElement_ManagedNamedAfterField_IsReadByThatName()
    {
        var result = new int[TupleElementNameCases.InferredName.Length];

        ManagedKernelRun.Run(() => TupleElementNameKernels.LaunchInferredNameKernel(result, blockDimX: 1));

        Assert.Equal(TupleElementNameCases.InferredName, result);
    }
}

using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="TupleElementNameKernels"/> on the native target (CPU or CUDA), whose values the managed path must
/// reproduce (<c>TupleElementNameManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class TupleElementNameTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TupleElement_NamedAfterField_IsReadByThatName()
    {
        var result = new int[TupleElementNameCases.InferredName.Length];

        TupleElementNameKernels.LaunchInferredNameKernel(result, blockDimX: 1);

        Assert.Equal(TupleElementNameCases.InferredName, result);
    }
}

/// <summary>The expected values of <see cref="TupleElementNameKernels"/>.</summary>
internal static class TupleElementNameCases
{
    // (3 * 100 + 4 * 10 + 7) * 2, (4 * 10 + 3) * 2, (3 * 1000 + 4 * 100 + 3 * 10 + 1) * 2
    public static readonly int[] InferredName = [694, 86, 6862];
}

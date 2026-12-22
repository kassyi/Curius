using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

public class FiniteGrowthTests
{
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void FiniteGrowthKernel_ConstantTypeArgument_ComputesLikeCSharp()
    {
        var expected = Enumerable.Range(0, 5).Select(static i => new Fin<int>(i).N).ToArray();
        var data = new int[5];

        FiniteGrowthKernels.LaunchFiniteGrowthKernel(data, blockDimX: 5);

        Assert.Equal(expected, data);
        Assert.Equal([0, 1, 2, 3, 4], data);
    }

    // C# gives head the value of the first element at every read: 1, then 11 after the write through the array
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void SecondConstructionKernel_ArrayBesideAnIn_ReadsTheWrittenValue()
    {
        // mutant: GrowingGenericStructs.IsLargerConstruction does not ask IsEndless (the value of head is cached)
        int[] single = [1, 0, 0];
        int[] second = [1, 0, 0];
        int[] twoFields = [1, 0, 0];

        FiniteGrowthKernels.LaunchSingleConstructionKernel(in single[0], new GrowthSelf<int[]> { Leaf = single }, blockDimX: 1);
        FiniteGrowthKernels.LaunchSecondConstructionKernel(
            in second[0],
            default,
            new GrowthSelf<int>[1],
            new GrowthSelf<int[]> { Leaf = second },
            blockDimX: 1);
        FiniteGrowthKernels.LaunchTwoFieldsKernel(
            in twoFields[0],
            new GrowthPair { Second = new GrowthSelf<int[]> { Leaf = twoFields } },
            blockDimX: 1);

        Assert.Equal([11, 1, 11], single);
        Assert.Equal([11, 1, 11], second);
        Assert.Equal([11, 1, 11], twoFields);
    }
}

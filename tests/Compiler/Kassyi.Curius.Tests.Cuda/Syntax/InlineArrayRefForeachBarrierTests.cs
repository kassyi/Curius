using Kassyi.Curius.Tests.Shared.LanguageFeatures;

namespace Kassyi.Curius.Tests.Cuda.Syntax;

/// <summary>
/// A <c>foreach (ref ...)</c> over an inline array of an array element whose body holds a barrier writes and reads the
/// elements where they lie.
/// </summary>
/// <remarks>
/// [WHY] In this project: the shared kernels of this form are compiled only where a build of Tests.Cuda sets both CPU
/// paths to stacks.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class InlineArrayRefForeachBarrierTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefForeach_BarrierInTheBody_WritesTheElementsInPlace()
    {
        var blocks = NewBlocks();
        var output = new int[4];

        InlineArrayRefForeachBarrierKernels.LaunchWriteAroundABarrierKernel(blocks, output, blockDimX: 4);

        Assert.Equal([10203, 121314, 232425, 343536], output);
        AssertEachThreadWroteItsBlock(blocks);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefReadonlyForeach_BarrierInTheBody_ReadsWhatTheNeighborWrote()
    {
        var blocks = NewBlocks();
        var output = new int[4];

        InlineArrayRefForeachBarrierKernels.LaunchReadAfterABarrierKernel(blocks, output, blockDimX: 4);

        Assert.Equal([121314, 232425, 343536, 10203], output);
        AssertEachThreadWroteItsBlock(blocks);
    }

    private static void AssertEachThreadWroteItsBlock(ForeachBlock[] blocks) =>
        Assert.Equal(["1,2,3", "12,13,14", "23,24,25", "34,35,36"],
            blocks.Select(static b => $"{b.Cells[0]},{b.Cells[1]},{b.Cells[2]}"));

    private static ForeachBlock[] NewBlocks()
    {
        var blocks = new ForeachBlock[4];
        for (var k = 0; k < blocks.Length; k++)
        {
            for (var i = 0; i < 3; i++)
            {
                blocks[k].Cells[i] = k * 10 + i;
            }
        }

        return blocks;
    }
}

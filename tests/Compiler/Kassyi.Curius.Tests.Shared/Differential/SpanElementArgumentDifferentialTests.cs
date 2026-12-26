#nullable enable
using System;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.SpanElementArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An element of a span parameter passed to an <c>in</c> parameter across a barrier (#990), on the CPU paths and CUDA.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SpanElementArgumentDifferentialTests
{
    private const int Rows = 32;

    // mutant: SpilledArguments.ClassifyByReference answers Value for an element without the keyword -> the old value
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SpanElement_WithoutTheKeyword_IsPassedByReference() =>
        DifferentialRunner.Run(Case(nameof(K.WithoutKeywordKernel), static (cells, result, shape) =>
            K.LaunchWithoutKeywordKernel(cells, result, gridDimX: shape.GridX, blockDimX: shape.BlockX)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SpanElement_WithTheKeyword_IsPassedByReference() =>
        DifferentialRunner.Run(Case(nameof(K.WithKeywordKernel), static (cells, result, shape) =>
            K.LaunchWithKeywordKernel(cells, result, gridDimX: shape.GridX, blockDimX: shape.BlockX)));

    private static DifferentialCase Case(string kernel, Action<int[], int[], LaunchShape> launch) =>
        new($"{nameof(SpanElementArgumentDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0],
            Inputs = static (rng, shape) => new DiffBuffers()
                .In("cells", new int[shape.Rows])
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("cells"), buffers.Get<int>("result"), shape),
            Reference = static (buffers, _) =>
            {
                Array.Fill(buffers.Get<int>("cells"), 5);
                Array.Fill(buffers.Get<int>("result"), 5);
            },
        };
}

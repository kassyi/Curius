#nullable enable
using System;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.StableReferenceArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Reference arguments that a call selects around a barrier and that need no place in the frame of the state machine,
/// on the CPU paths and CUDA (#991).
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class StableReferenceArgumentDifferentialTests
{
    private const int Rows = 32;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_CallBeforeASplit_SelectsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.CallBeforeASplitKernel),
            static (b, shape) => K.LaunchCallBeforeASplitKernel(b.Get<int>("scratch"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i) + (Next((i + Rows - 1) % Rows) * 100)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_SpanOfAnArrayBeforeASplit_SelectsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.SpanOfAnArrayBeforeASplitKernel),
            static (b, shape) => K.LaunchSpanOfAnArrayBeforeASplitKernel(b.Get<int>("scratch"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i) * 101));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_FieldOfACallBeforeASplit_SelectsTheField() =>
        DifferentialRunner.Run(Case(nameof(K.FieldOfACallBeforeASplitKernel),
            static (b, shape) => K.LaunchFieldOfACallBeforeASplitKernel(b.Get<int>("scratch"),
                b.Get<StableReferencePair>("pairs"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => 40 + i + Next(i)));

    // mutant: the in argument is copied before the split -> 0 instead of 7 for the first digits
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_InCallBeforeAWrite_ReadsTheWrittenValue() =>
        DifferentialRunner.Run(Case(nameof(K.InCallBeforeAWriteKernel),
            static (b, shape) => K.LaunchInCallBeforeAWriteKernel(b.Get<int>("scratch"), b.Get<int>("cells"),
                b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => 700 + Next(i)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_OfACallThatWaits_KeepsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.ArgumentOfAWaitingCallKernel),
            static (b, shape) => K.LaunchArgumentOfAWaitingCallKernel(b.Get<int>("cells"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => 55_000 + (2 * i)));

    // What Exchange returns to thread i
    private static int Next(int i) => ((i + 1) % Rows) + 1;

    // Only the result is compared: the other buffers are what the kernels read and write on the way
    private static DifferentialCase Case(string kernel, Action<DiffBuffers, LaunchShape> launch,
        Func<int, int> expected) =>
        new($"{nameof(StableReferenceArgumentDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0],
            Inputs = static (rng, shape) =>
            {
                var pairs = new StableReferencePair[shape.Rows];
                for (int i = 0; i < pairs.Length; i++)
                {
                    pairs[i].Second = 40 + i;
                }

                return new DiffBuffers()
                    .In("scratch", new int[shape.Rows], OutputPolicy.Ignore)
                    .In("cells", new int[shape.Rows], OutputPolicy.Ignore)
                    .In("pairs", pairs, OutputPolicy.Ignore)
                    .Out<int>("result", shape.Rows, OutputPolicy.Exact);
            },
            Launch = launch,
            Reference = (buffers, _) =>
            {
                var result = buffers.Get<int>("result");
                for (int i = 0; i < result.Length; i++)
                {
                    result[i] = expected(i);
                }
            },
        };
}

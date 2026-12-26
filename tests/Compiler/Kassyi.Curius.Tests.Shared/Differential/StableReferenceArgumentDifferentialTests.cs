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

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_FunctionWithStatements_SelectsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.BodyOfStatementsKernel),
            static (b, shape) => K.LaunchBodyOfStatementsKernel(b.Get<int>("scratch"), b.Get<int>("cells"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => (Next(i) * 101) + 20_000));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_MemberOfAStruct_SelectsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.MemberOfAStructKernel),
            static (b, shape) => K.LaunchMemberOfAStructKernel(b.Get<int>("scratch"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => (Next(i) * 101) + 20_000));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgument_ConditionalBetweenCalls_SelectsTheElement() =>
        DifferentialRunner.Run(Case(nameof(K.ConditionalBetweenCallsKernel),
            static (b, shape) => K.LaunchConditionalBetweenCallsKernel(b.Get<int>("scratch"), b.Get<int>("result"),
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i) + 20_000));

    // Each form reads the index from an array that the call that waits clears
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [Scenario(TestScenario.Boundary)]
    public void ReferenceArgument_IndexReadFromMemory_SelectsTheElementReadBeforeTheCall(int form) =>
        DifferentialRunner.Run(Case(nameof(K.IndexFromMemoryKernel),
            (b, shape) => K.LaunchIndexFromMemoryKernel(b.Get<int>("scratch"), b.Get<int>("cells"), b.Get<int>("result"),
                form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.Boundary)]
    public void ReferenceArgument_IndexWrittenByALaterArgument_SelectsTheFirstElement(int form) =>
        DifferentialRunner.Run(Case(nameof(K.IndexWrittenLaterKernel),
            (b, shape) => K.LaunchIndexWrittenLaterKernel(b.Get<int>("scratch"), b.Get<int>("result"), form,
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReferenceArgument_ValueArgumentBesideIt_IsReadBeforeTheCall() =>
        DifferentialRunner.Run(Case(nameof(K.ArgumentBesideAReferenceKernel),
            static (b, shape) => K.LaunchArgumentBesideAReferenceKernel(b.Get<int>("scratch"), b.Get<int>("cells"),
                b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => (i * 10_000) + Next(i)));

    // mutant: the check of the location before the split is reported as a read -> GpuDataRaceException on the managed path
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Scenario(TestScenario.Boundary)]
    public void ReferenceArgument_ElementWrittenByAnotherThread_IsNoDataRace(int form) =>
        DifferentialRunner.Run(Case(nameof(K.LocationWrittenByAnotherThreadKernel),
            (b, shape) => K.LaunchLocationWrittenByAnotherThreadKernel(b.Get<int>("scratch"), b.Get<int>("result"), form,
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => 100 + Next(i)));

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

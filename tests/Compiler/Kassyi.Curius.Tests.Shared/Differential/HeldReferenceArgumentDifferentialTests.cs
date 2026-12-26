#nullable enable
using System;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.HeldReferenceArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Reference arguments that the state machine selects before a split and keeps the address of, on the CPU paths and
/// CUDA (#991).
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HeldReferenceArgumentDifferentialTests
{
    private const int Rows = 32;

    // mutant: the selection runs after the split -> the value lands in the element of the next thread
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_IndexMovedByTheSplit_NamesTheElementSelectedBefore(int form) =>
        DifferentialRunner.Run(Case(nameof(K.BeforeASplitKernel),
            (b, shape) => K.LaunchBeforeASplitKernel(b.Get<int>("scratch"), b.Get<int>("index"), b.Get<int>("result"),
                form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    // mutant: an array passed in a span to a function that waits is not remembered -> 1 and 3 throw
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_InAnArrayOfTheKernel_NamesTheElementSelectedBefore(int form) =>
        DifferentialRunner.Run(Case(nameof(K.OfACreatedArrayKernel),
            (b, shape) => K.LaunchOfACreatedArrayKernel(b.Get<int>("scratch"), b.Get<int>("index"),
                b.Get<int>("result"), form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    // mutants: an array of the function is no such memory -> CURI0062; no created array is
    // remembered -> 2 throws
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_InAnArrayOfTheFunction_NamesTheElementSelectedBefore(int form) =>
        DifferentialRunner.Run(Case(nameof(K.OfItsOwnArrayKernel),
            (b, shape) => K.LaunchOfItsOwnArrayKernel(b.Get<int>("scratch"), b.Get<int>("index"),
                b.Get<int>("result"), form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    // mutants: a local is no owner, or a renamed one loses its span -> 0 and 1 throw; a parameter is no
    // owner -> 2 throws
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_InANamedArray_NamesTheElementSelectedBefore(int form) =>
        DifferentialRunner.Run(Case(nameof(K.OfANamedArrayKernel),
            (b, shape) => K.LaunchOfANamedArrayKernel(b.Get<int>("scratch"), b.Get<int>("index"),
                b.Get<int>("result"), form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    // mutant: a selection that holds a split is not kept -> the value lands in the element of the next thread
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_SplitInTheSelection_NamesTheElementSelectedAfterIt(int form) =>
        DifferentialRunner.Run(Case(nameof(K.AfterASplitOfTheSelectionKernel),
            (b, shape) => K.LaunchAfterASplitOfTheSelectionKernel(b.Get<int>("scratch"), b.Get<int>("cells"),
                b.Get<int>("index"), b.Get<StableReferencePair>("pairs"), b.Get<int>("result"), form,
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    // mutant: the constructor runs after the split -> the view has seen the index of the next thread
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_OfARefStruct_KeepsWhatWasSelectedBefore(int form) =>
        DifferentialRunner.Run(Case(nameof(K.RefStructKernel),
            (b, shape) => K.LaunchRefStructKernel(b.Get<int>("scratch"), b.Get<int>("index"), b.Get<int>("result"),
                form, gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_OfACallThatWaits_StaysOnEveryResume() =>
        DifferentialRunner.Run(Case(nameof(K.OfAWaitingCallKernel),
            static (b, shape) => K.LaunchOfAWaitingCallKernel(b.Get<int>("index"), b.Get<StableReferencePair>("pairs"),
                b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => 40 + i + 10_101));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void HeldReference_ReadOnlyOfACallThatWaits_StaysOnEveryResume() =>
        DifferentialRunner.Run(Case(nameof(K.ReadOnlyOfAWaitingCallKernel),
            static (b, shape) => K.LaunchReadOnlyOfAWaitingCallKernel(b.Get<int>("cells"), b.Get<int>("index"),
                b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => (i + 1) * 101));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void HeldReference_InSharedMemory_ReadsTheElementSelectedBefore() =>
        DifferentialRunner.Run(Case(nameof(K.SharedMemoryKernel),
            static (b, shape) => K.LaunchSharedMemoryKernel(b.Get<int>("scratch"), b.Get<int>("index"),
                b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => ((i + 1) * 100) + Next(i)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void HeldReference_TwoOfOneCallInALoop_EachNameTheirElement() =>
        DifferentialRunner.Run(Case(nameof(K.TwoReferencesInALoopKernel),
            static (b, shape) => K.LaunchTwoReferencesInALoopKernel(b.Get<int>("scratch"), b.Get<int>("index"),
                b.Get<int>("cells"), b.Get<int>("result"), gridDimX: shape.GridX, blockDimX: shape.BlockX),
            static i => Next(i) * 303));

    // What Exchange returns to thread i
    private static int Next(int i) => ((i + 1) % Rows) + 1;

    // Only the result is compared: the other buffers are what the kernels read and write on the way
    private static DifferentialCase Case(string kernel, Action<DiffBuffers, LaunchShape> launch,
        Func<int, int> expected) =>
        new($"{nameof(HeldReferenceArgumentDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0],
            Inputs = static (_, shape) =>
            {
                var pairs = new StableReferencePair[shape.Rows];
                for (int i = 0; i < pairs.Length; i++)
                {
                    pairs[i].Second = 40 + i;
                }

                return new DiffBuffers()
                    .In("scratch", new int[shape.Rows], OutputPolicy.Ignore)
                    .In("index", new int[shape.Rows], OutputPolicy.Ignore)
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

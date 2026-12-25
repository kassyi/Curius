#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitOperandOrderInitializerDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The order of a constructor or an operand of <c>with</c>, the values of the initializer and a split among them
/// (#991), on the state machine of the CPU paths and on CUDA. C# runs the constructor, or copies the operand, before the
/// first value. Every thread runs the same calls, so the expected log and result are those of one thread in C#.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitOperandOrderInitializerDifferentialTests
{
    private const int Rows = 32;

    // mutant: planning a creation as its operands alone -> the log of Constructor is 21
    // mutant: leaving out IrWith in IrOperandLists -> the log of With is 21
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["Constructor"] = Case(nameof(K.ConstructorKernel),
            static (l, r, c) => K.LaunchConstructorKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["RefStructWithTheMask"] = Case(nameof(K.RefStructWithTheMaskKernel),
            static (l, r, c) => K.LaunchRefStructWithTheMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["RefStructConstructor"] = Case(nameof(K.RefStructConstructorKernel),
            static (l, r, c) => K.LaunchRefStructConstructorKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["TargetTypedConstructor"] = Case(nameof(K.TargetTypedConstructorKernel),
            static (l, r, c) => K.LaunchTargetTypedConstructorKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["TargetTypedConstructorArgument"] = Case(nameof(K.TargetTypedConstructorArgumentKernel),
            static (l, r, c) => K.LaunchTargetTypedConstructorArgumentKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["ConstructorArguments"] = Case(nameof(K.ConstructorArgumentsKernel),
            static (l, r, c) => K.LaunchConstructorArgumentsKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 8),
        ["ConstructorArgumentWaits"] = Case(nameof(K.ConstructorArgumentWaitsKernel),
            static (l, r, c) => K.LaunchConstructorArgumentWaitsKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 212, 14),
        ["ConstructorEarlierValue"] = Case(nameof(K.ConstructorEarlierValueKernel),
            static (l, r, c) => K.LaunchConstructorEarlierValueKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 8),
        ["ConstructorLaterValue"] = Case(nameof(K.ConstructorLaterValueKernel),
            static (l, r, c) => K.LaunchConstructorLaterValueKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 121, 8),
        ["ConstructorTwoWaits"] = Case(nameof(K.ConstructorTwoWaitsKernel),
            static (l, r, c) => K.LaunchConstructorTwoWaitsKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 122, 14),
        ["ConstructorConditionalWait"] = Case(nameof(K.ConstructorConditionalWaitKernel),
            static (l, r, c) => K.LaunchConstructorConditionalWaitKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["ConstructorAfterTarget"] = Case(nameof(K.ConstructorAfterTargetKernel),
            static (l, r, c) => K.LaunchConstructorAfterTargetKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 11),
        ["ConstructorInLoopCondition"] = Case(nameof(K.ConstructorInLoopConditionKernel),
            static (l, r, c) => K.LaunchConstructorInLoopConditionKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 1212, 2),
        ["NestedConstructor"] = Case(nameof(K.NestedConstructorKernel),
            static (l, r, c) => K.LaunchNestedConstructorKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 15),
        ["With"] = Case(nameof(K.WithKernel),
            static (l, r, c) => K.LaunchWithKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12, 11),
        ["WithEarlierValue"] = Case(nameof(K.WithEarlierValueKernel),
            static (l, r, c) => K.LaunchWithEarlierValueKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 8),
        ["WithChain"] = Case(nameof(K.WithChainKernel),
            static (l, r, c) => K.LaunchWithChainKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 122, 14),
        ["WithLocalChangedByTheValue"] = Case(nameof(K.WithLocalChangedByTheValueKernel),
            static (l, r, c) => K.LaunchWithLocalChangedByTheValueKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 2, 8),
        ["WithInLoopCondition"] = Case(nameof(K.WithInLoopConditionKernel),
            static (l, r, c) => K.LaunchWithInLoopConditionKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 1212, 2),
        ["ConditionalReferenceArgument"] = Case(nameof(K.ConditionalReferenceArgumentKernel),
            static (l, r, c) => K.LaunchConditionalReferenceArgumentKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 2, 7),
        ["CooperativeConstructor"] = Case(nameof(K.CooperativeConstructorKernel),
            static (l, r, c) => K.LaunchCooperativeConstructorKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 8),
        ["CooperativeWith"] = Case(nameof(K.CooperativeWithKernel),
            static (l, r, c) => K.LaunchCooperativeWithKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 112, 8),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_SplitInAnInitializer_RunsAfterTheConstructedValue(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], int[], LaunchShape> launch, int log,
        int result) =>
        new($"{nameof(SplitOperandOrderInitializerDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("log"), buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                Array.Fill(buffers.Get<int>("log"), log, 0, shape.Rows);
                Array.Fill(buffers.Get<int>("result"), result, 0, shape.Rows);
            },
        };
}

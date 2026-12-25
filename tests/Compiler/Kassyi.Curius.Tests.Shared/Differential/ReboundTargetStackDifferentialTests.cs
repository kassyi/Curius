#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.ReboundTargetStackDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A store through a <c>ref</c> variable that a later target or the value binds to another variable, with a split in
/// the value, on the CPU paths on stacks and on CUDA. The digits of the result are the values of the variables. In all
/// kernels but the <c>PerLane</c> ones every thread shuffles from lane 0, which passes the same value, so the C# of one
/// thread alone defines the result.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ReboundTargetStackDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["LaterTarget"] = Case(nameof(K.LaterTargetKernel),
            static (r, c) => K.LaunchLaterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 520),
        ["ThreeTargets"] = Case(nameof(K.ThreeTargetsKernel),
            static (r, c) => K.LaunchThreeTargetsKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 523),
        ["SecondTarget"] = Case(nameof(K.SecondTargetKernel),
            static (r, c) => K.LaunchSecondTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 521),
        ["NestedTarget"] = Case(nameof(K.NestedTargetKernel),
            static (r, c) => K.LaunchNestedTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 523),
        ["Value"] = Case(nameof(K.ValueKernel),
            static (r, c) => K.LaunchValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 503),
        ["SetterTarget"] = Case(nameof(K.SetterTargetKernel),
            static (r, c) => K.LaunchSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 520),
        ["LaterSetterTarget"] = Case(nameof(K.LaterSetterTargetKernel),
            static (r, c) => K.LaunchLaterSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 520),
        ["InlineArrayTarget"] = Case(nameof(K.InlineArrayTargetKernel),
            static (r, c) => K.LaunchInlineArrayTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 520),
        ["VariableTarget"] = Case(nameof(K.VariableTargetKernel),
            static (r, c) => K.LaunchVariableTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 25),
        ["VariableAfterFieldTarget"] = Case(nameof(K.VariableAfterFieldTargetKernel),
            static (r, c) => K.LaunchVariableAfterFieldTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 502),
        ["WholeSimpleTarget"] = Case(nameof(K.WholeSimpleTargetKernel),
            static (r, c) => K.LaunchWholeSimpleTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["SimpleSetterTarget"] = Case(nameof(K.SimpleSetterTargetKernel),
            static (r, c) => K.LaunchSimpleSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["CompoundSetterTarget"] = Case(nameof(K.CompoundSetterTargetKernel),
            static (r, c) => K.LaunchCompoundSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 600),
        ["ConditionalSetterTarget"] = Case(nameof(K.ConditionalSetterTargetKernel),
            static (r, c) => K.LaunchConditionalSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["ConditionalSetterAfterAnOperand"] = Case(nameof(K.ConditionalSetterAfterAnOperandKernel),
            static (r, c) => K.LaunchConditionalSetterAfterAnOperandKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 505),
        ["TupleAssignmentAfterAnOperand"] = Case(nameof(K.TupleAssignmentAfterAnOperandKernel),
            static (r, c) => K.LaunchTupleAssignmentAfterAnOperandKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 3536),
        ["ConditionalCompoundSetterTarget"] = Case(nameof(K.ConditionalCompoundSetterTargetKernel),
            static (r, c) => K.LaunchConditionalCompoundSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 600),
        ["ConditionSetterTarget"] = Case(nameof(K.ConditionSetterTargetKernel),
            static (r, c) => K.LaunchConditionSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["LogicalAndSetterTarget"] = Case(nameof(K.LogicalAndSetterTargetKernel),
            static (r, c) => K.LaunchLogicalAndSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["LogicalOrSetterTarget"] = Case(nameof(K.LogicalOrSetterTargetKernel),
            static (r, c) => K.LaunchLogicalOrSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["IndexTarget"] = Case(nameof(K.IndexTargetKernel),
            static (r, c) => K.LaunchIndexTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["IndexIncrementTarget"] = Case(nameof(K.IndexIncrementTargetKernel),
            static (r, c) => K.LaunchIndexIncrementTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 100),
        ["IndexCompoundTarget"] = Case(nameof(K.IndexCompoundTargetKernel),
            static (r, c) => K.LaunchIndexCompoundTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 400),
        ["IndexConditionalTarget"] = Case(nameof(K.IndexConditionalTargetKernel),
            static (r, c) => K.LaunchIndexConditionalTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["IndexRead"] = Case(nameof(K.IndexReadKernel),
            static (r, c) => K.LaunchIndexReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 404),
        ["IndexReadOnlyRead"] = Case(nameof(K.IndexReadOnlyReadKernel),
            static (r, c) => K.LaunchIndexReadOnlyReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 404),
        ["IndexerTarget"] = Case(nameof(K.IndexerTargetKernel),
            static (r, c) => K.LaunchIndexerTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 1500),
        ["SetterOfRebindingTarget"] = Case(nameof(K.SetterOfRebindingTargetKernel),
            static (r, c) => K.LaunchSetterOfRebindingTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 180),
        ["SetterOfRebindingConditionalTarget"] = Case(nameof(K.SetterOfRebindingConditionalTargetKernel),
            static (r, c) => K.LaunchSetterOfRebindingConditionalTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 180),
        ["ConditionalValue"] = Case(nameof(K.ConditionalValueKernel),
            static (r, c) => K.LaunchConditionalValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 502),
        ["ConditionalSecondTarget"] = Case(nameof(K.ConditionalSecondTargetKernel),
            static (r, c) => K.LaunchConditionalSecondTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 205),
        ["ConditionValue"] = Case(nameof(K.ConditionValueKernel),
            static (r, c) => K.LaunchConditionValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 502),
        ["ConditionalNestedTarget"] = Case(nameof(K.ConditionalNestedTargetKernel),
            static (r, c) => K.LaunchConditionalNestedTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 523),
        ["ConditionalIndexInTarget"] = Case(nameof(K.ConditionalIndexInTargetKernel),
            static (r, c) => K.LaunchConditionalIndexInTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 503),
        ["SpanSetter"] = Case(nameof(K.SpanSetterKernel),
            static (r, c) => K.LaunchSpanSetterKernel(r, new ReboundTargetPlain[r.Length * 2], gridDimX: c.GridX, blockDimX: c.BlockX),
            6001),
        ["ConditionalSpanSetter"] = Case(nameof(K.ConditionalSpanSetterKernel),
            static (r, c) => K.LaunchConditionalSpanSetterKernel(r, new ReboundTargetPlain[r.Length * 2], gridDimX: c.GridX, blockDimX: c.BlockX),
            6001),
        ["SpanIndexer"] = Case(nameof(K.SpanIndexerKernel),
            static (r, c) => K.LaunchSpanIndexerKernel(r, new ReboundTargetPlain[r.Length * 2], gridDimX: c.GridX, blockDimX: c.BlockX),
            6001),
        ["SpanSetterTarget"] = Case(nameof(K.SpanSetterTargetKernel),
            static (r, c) => K.LaunchSpanSetterTargetKernel(r, new ReboundTargetPlain[r.Length * 2], gridDimX: c.GridX, blockDimX: c.BlockX),
            6021),
        ["ConditionalSpanSetterTarget"] = Case(nameof(K.ConditionalSpanSetterTargetKernel),
            static (r, c) => K.LaunchConditionalSpanSetterTargetKernel(r, new ReboundTargetPlain[r.Length * 2], gridDimX: c.GridX, blockDimX: c.BlockX),
            6021),
        ["SimpleTarget"] = Case(nameof(K.SimpleTargetKernel),
            static (r, c) => K.LaunchSimpleTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 500),
        ["PerLaneValue"] = Case(nameof(K.PerLaneValueKernel),
            static (r, c) => K.LaunchPerLaneValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (Rows - t) * 1000 + 3),
        ["PerLaneValueWithoutMask"] = Case(nameof(K.PerLaneValueWithoutMaskKernel),
            static (r, c) => K.LaunchPerLaneValueWithoutMaskKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (Rows - t) * 1000 + 3),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_RefVariableReboundAfterTheTarget_StoresToTheVariableNamedFirst(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, int expected) =>
        Case(kernel, launch, _ => expected);

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, Func<int, int> expected)
    {
        return new DifferentialCase($"{nameof(ReboundTargetStackDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                var result = buffers.Get<int>("result");
                for (int t = 0; t < shape.Rows; t++)
                {
                    result[t] = expected(t);
                }
            },
        };
    }
}
#endif

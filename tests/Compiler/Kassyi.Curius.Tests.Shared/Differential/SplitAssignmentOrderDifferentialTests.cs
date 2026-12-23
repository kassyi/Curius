#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitAssignmentOrderDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The operands that C# evaluates before a split point of a deconstruction, a tuple literal, <c>??=</c> and an
/// assignment of a user-defined <c>&amp;&amp;</c>, on the CPU paths and CUDA. The reference is the C# of one thread
/// with a shuffle that reads the calling lane replaced by the value it shuffles, which is the same number for every
/// thread.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.Boundary)]
public class SplitAssignmentOrderDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        // The targets, before a split on one branch of the value
        ["ConditionalValueWritesArray"] = ValueResult(
            nameof(K.ConditionalValueWritesArrayKernel), 51,
            static (v, r, s) => K.LaunchConditionalValueWritesArrayKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionalValueWritesArrayWithMask"] = ValueResult(
            nameof(K.ConditionalValueWritesArrayWithMaskKernel), 51,
            static (v, r, s) => K.LaunchConditionalValueWritesArrayWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionalValueWritesIndex"] = ValueResult(
            nameof(K.ConditionalValueWritesIndexKernel), 501,
            static (v, r, s) => K.LaunchConditionalValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionalValueWritesIndexWithMask"] = ValueResult(
            nameof(K.ConditionalValueWritesIndexWithMaskKernel), 501,
            static (v, r, s) => K.LaunchConditionalValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitValueWritesIndex"] = ValueResult(
            nameof(K.ShortCircuitValueWritesIndexKernel), 501,
            static (v, r, s) => K.LaunchShortCircuitValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitValueWritesIndexWithMask"] = ValueResult(
            nameof(K.ShortCircuitValueWritesIndexWithMaskKernel), 501,
            static (v, r, s) => K.LaunchShortCircuitValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // A target selected by a ref conditional, before a split in a later target
        ["RefConditionalBeforeALaterTargetSplit"] = ValueResult(
            nameof(K.RefConditionalBeforeALaterTargetSplitKernel), 75,
            static (v, r, s) => K.LaunchRefConditionalBeforeALaterTargetSplitKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeALaterTargetSplitWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeALaterTargetSplitWithMaskKernel), 75,
            static (v, r, s) => K.LaunchRefConditionalBeforeALaterTargetSplitWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallBeforeALaterBarrierTarget"] = ValueResult(
            nameof(K.RefCallBeforeALaterBarrierTargetKernel), 85,
            static (v, r, s) => K.LaunchRefCallBeforeALaterBarrierTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallBeforeALaterBarrierTargetWithMask"] = ValueResult(
            nameof(K.RefCallBeforeALaterBarrierTargetWithMaskKernel), 85,
            static (v, r, s) => K.LaunchRefCallBeforeALaterBarrierTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NullForgivingRefCallBeforeALaterSplitTarget"] = ValueResult(
            nameof(K.NullForgivingRefCallBeforeALaterSplitTargetKernel), 75,
            static (v, r, s) => K.LaunchNullForgivingRefCallBeforeALaterSplitTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NullForgivingRefCallBeforeALaterSplitTargetWithMask"] = ValueResult(
            nameof(K.NullForgivingRefCallBeforeALaterSplitTargetWithMaskKernel), 75,
            static (v, r, s) => K.LaunchNullForgivingRefCallBeforeALaterSplitTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["IndexWritesIndexAfterRefCallTarget"] = ValueResult(
            nameof(K.IndexWritesIndexAfterRefCallTargetKernel), 75,
            static (v, r, s) => K.LaunchIndexWritesIndexAfterRefCallTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["IndexWritesIndexAfterRefCallTargetWithMask"] = ValueResult(
            nameof(K.IndexWritesIndexAfterRefCallTargetWithMaskKernel), 75,
            static (v, r, s) => K.LaunchIndexWritesIndexAfterRefCallTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // The elements of the value, before a split in a later one
        ["NullForgivingTuple"] = ValueResult(
            nameof(K.NullForgivingTupleKernel), 13,
            static (v, r, s) => K.LaunchNullForgivingTupleKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NullForgivingTupleWithMask"] = ValueResult(
            nameof(K.NullForgivingTupleWithMaskKernel), 13,
            static (v, r, s) => K.LaunchNullForgivingTupleWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EarlierElement"] = ValueResult(
            nameof(K.EarlierElementKernel), 133,
            static (v, r, s) => K.LaunchEarlierElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EarlierElementWithMask"] = ValueResult(
            nameof(K.EarlierElementWithMaskKernel), 133,
            static (v, r, s) => K.LaunchEarlierElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EarlierElementInMemory"] = ValueResult(
            nameof(K.EarlierElementInMemoryKernel), 57,
            static (v, r, s) => K.LaunchEarlierElementInMemoryKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EarlierElementInMemoryWithMask"] = ValueResult(
            nameof(K.EarlierElementInMemoryWithMaskKernel), 57,
            static (v, r, s) => K.LaunchEarlierElementInMemoryWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeAConditional"] = ValueResult(
            nameof(K.ElementBeforeAConditionalKernel), 133,
            static (v, r, s) => K.LaunchElementBeforeAConditionalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeAConditionalWithMask"] = ValueResult(
            nameof(K.ElementBeforeAConditionalWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementBeforeAConditionalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfANestedTuple"] = ValueResult(
            nameof(K.ElementOfANestedTupleKernel), 133,
            static (v, r, s) => K.LaunchElementOfANestedTupleKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfANestedTupleWithMask"] = ValueResult(
            nameof(K.ElementOfANestedTupleWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementOfANestedTupleWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeANestedTuple"] = ValueResult(
            nameof(K.ElementBeforeANestedTupleKernel), 113,
            static (v, r, s) => K.LaunchElementBeforeANestedTupleKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeANestedTupleWithMask"] = ValueResult(
            nameof(K.ElementBeforeANestedTupleWithMaskKernel), 113,
            static (v, r, s) => K.LaunchElementBeforeANestedTupleWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAConditional"] = ValueResult(
            nameof(K.ElementsOfAConditionalKernel), 133,
            static (v, r, s) => K.LaunchElementsOfAConditionalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAConditionalWithMask"] = ValueResult(
            nameof(K.ElementsOfAConditionalWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementsOfAConditionalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsUnderACast"] = ValueResult(
            nameof(K.ElementsUnderACastKernel), 133,
            static (v, r, s) => K.LaunchElementsUnderACastKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsUnderACastWithMask"] = ValueResult(
            nameof(K.ElementsUnderACastWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementsUnderACastWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfADeclaration"] = ValueResult(
            nameof(K.ElementsOfADeclarationKernel), 133,
            static (v, r, s) => K.LaunchElementsOfADeclarationKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfADeclarationWithMask"] = ValueResult(
            nameof(K.ElementsOfADeclarationWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementsOfADeclarationWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfATupleLocal"] = ValueResult(
            nameof(K.ElementsOfATupleLocalKernel), 133,
            static (v, r, s) => K.LaunchElementsOfATupleLocalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfATupleLocalWithMask"] = ValueResult(
            nameof(K.ElementsOfATupleLocalWithMaskKernel), 133,
            static (v, r, s) => K.LaunchElementsOfATupleLocalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAReturnedTuple"] = ValueResult(
            nameof(K.ElementsOfAReturnedTupleKernel), 13,
            static (v, r, s) => K.LaunchElementsOfAReturnedTupleKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAReturnedTupleWithMask"] = ValueResult(
            nameof(K.ElementsOfAReturnedTupleWithMaskKernel), 13,
            static (v, r, s) => K.LaunchElementsOfAReturnedTupleWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnArgument"] = ValueResult(
            nameof(K.ElementsOfAnArgumentKernel), 13,
            static (v, r, s) => K.LaunchElementsOfAnArgumentKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnArgumentWithMask"] = ValueResult(
            nameof(K.ElementsOfAnArgumentWithMaskKernel), 13,
            static (v, r, s) => K.LaunchElementsOfAnArgumentWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfAnArgumentBeforeAConditional"] = ValueResult(
            nameof(K.ElementOfAnArgumentBeforeAConditionalKernel), 13,
            static (v, r, s) => K.LaunchElementOfAnArgumentBeforeAConditionalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfAnArgumentBeforeAConditionalWithMask"] = ValueResult(
            nameof(K.ElementOfAnArgumentBeforeAConditionalWithMaskKernel), 13,
            static (v, r, s) => K.LaunchElementOfAnArgumentBeforeAConditionalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAComparedTuple"] = ValueResult(
            nameof(K.ElementsOfAComparedTupleKernel), 1,
            static (v, r, s) => K.LaunchElementsOfAComparedTupleKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAComparedTupleWithMask"] = ValueResult(
            nameof(K.ElementsOfAComparedTupleWithMaskKernel), 1,
            static (v, r, s) => K.LaunchElementsOfAComparedTupleWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsAfterAnOperand"] = ValueResult(
            nameof(K.ElementsAfterAnOperandKernel), 113,
            static (v, r, s) => K.LaunchElementsAfterAnOperandKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsAfterAnOperandWithMask"] = ValueResult(
            nameof(K.ElementsAfterAnOperandWithMaskKernel), 113,
            static (v, r, s) => K.LaunchElementsAfterAnOperandWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["AssignmentAfterAnOperand"] = ValueResult(
            nameof(K.AssignmentAfterAnOperandKernel), 304,
            static (v, r, s) => K.LaunchAssignmentAfterAnOperandKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["AssignmentAfterAnOperandWithMask"] = ValueResult(
            nameof(K.AssignmentAfterAnOperandWithMaskKernel), 304,
            static (v, r, s) => K.LaunchAssignmentAfterAnOperandWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["AssignmentOnABranchNotTaken"] = ValueResult(
            nameof(K.AssignmentOnABranchNotTakenKernel), 30,
            static (v, r, s) => K.LaunchAssignmentOnABranchNotTakenKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["AssignmentOnABranchNotTakenWithMask"] = ValueResult(
            nameof(K.AssignmentOnABranchNotTakenWithMaskKernel), 30,
            static (v, r, s) => K.LaunchAssignmentOnABranchNotTakenWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // Where the statement stands
        ["LoopInitializer"] = ValueResult(
            nameof(K.LoopInitializerKernel), 521,
            static (v, r, s) => K.LaunchLoopInitializerKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LoopInitializerWithMask"] = ValueResult(
            nameof(K.LoopInitializerWithMaskKernel), 521,
            static (v, r, s) => K.LaunchLoopInitializerWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LoopIncrementor"] = ValueResult(
            nameof(K.LoopIncrementorKernel), 355,
            static (v, r, s) => K.LaunchLoopIncrementorKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LoopIncrementorWithMask"] = ValueResult(
            nameof(K.LoopIncrementorWithMaskKernel), 355,
            static (v, r, s) => K.LaunchLoopIncrementorWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SwitchSection"] = ValueResult(
            nameof(K.SwitchSectionKernel), 133,
            static (v, r, s) => K.LaunchSwitchSectionKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SwitchSectionWithMask"] = ValueResult(
            nameof(K.SwitchSectionWithMaskKernel), 133,
            static (v, r, s) => K.LaunchSwitchSectionWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EmbeddedStatement"] = ValueResult(
            nameof(K.EmbeddedStatementKernel), 501,
            static (v, r, s) => K.LaunchEmbeddedStatementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EmbeddedStatementWithMask"] = ValueResult(
            nameof(K.EmbeddedStatementWithMaskKernel), 501,
            static (v, r, s) => K.LaunchEmbeddedStatementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // ??=
        ["CoalesceOfNull"] = ValueResult(
            nameof(K.CoalesceOfNullKernel), 61,
            static (v, r, s) => K.LaunchCoalesceOfNullKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceOfNullWithMask"] = ValueResult(
            nameof(K.CoalesceOfNullWithMaskKernel), 61,
            static (v, r, s) => K.LaunchCoalesceOfNullWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceOfAValue"] = ValueResult(
            nameof(K.CoalesceOfAValueKernel), 30,
            static (v, r, s) => K.LaunchCoalesceOfAValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceOfAValueWithMask"] = ValueResult(
            nameof(K.CoalesceOfAValueWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceOfAValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceOfAValueWithASuspendingCall"] = ValueResult(
            nameof(K.CoalesceOfAValueWithASuspendingCallKernel), 30,
            static (v, r, s) => K.LaunchCoalesceOfAValueWithASuspendingCallKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceOfAValueWithASuspendingCallWithMask"] = ValueResult(
            nameof(K.CoalesceOfAValueWithASuspendingCallWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceOfAValueWithASuspendingCallWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceWritesIndex"] = CellResult(
            nameof(K.CoalesceWritesIndexKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceWritesIndexWithMask"] = CellResult(
            nameof(K.CoalesceWritesIndexWithMaskKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceConditionalValueWritesIndex"] = CellResult(
            nameof(K.CoalesceConditionalValueWritesIndexKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceConditionalValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceConditionalValueWritesIndexWithMask"] = CellResult(
            nameof(K.CoalesceConditionalValueWritesIndexWithMaskKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceConditionalValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceTargetSplits"] = CellResult(
            nameof(K.CoalesceTargetSplitsKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceTargetSplitsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceTargetSplitsWithMask"] = CellResult(
            nameof(K.CoalesceTargetSplitsWithMaskKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceTargetSplitsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceValueWritesTarget"] = ValueResult(
            nameof(K.CoalesceValueWritesTargetKernel), 7,
            static (v, r, s) => K.LaunchCoalesceValueWritesTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceValueWritesTargetWithMask"] = ValueResult(
            nameof(K.CoalesceValueWritesTargetWithMaskKernel), 7,
            static (v, r, s) => K.LaunchCoalesceValueWritesTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceLoopIncrementor"] = ValueResult(
            nameof(K.CoalesceLoopIncrementorKernel), 61,
            static (v, r, s) => K.LaunchCoalesceLoopIncrementorKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceLoopIncrementorWithMask"] = ValueResult(
            nameof(K.CoalesceLoopIncrementorWithMaskKernel), 61,
            static (v, r, s) => K.LaunchCoalesceLoopIncrementorWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSwitchSection"] = ValueResult(
            nameof(K.CoalesceSwitchSectionKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSwitchSectionKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSwitchSectionWithMask"] = ValueResult(
            nameof(K.CoalesceSwitchSectionWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSwitchSectionWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceEmbeddedStatement"] = ValueResult(
            nameof(K.CoalesceEmbeddedStatementKernel), 30,
            static (v, r, s) => K.LaunchCoalesceEmbeddedStatementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceEmbeddedStatementWithMask"] = ValueResult(
            nameof(K.CoalesceEmbeddedStatementWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceEmbeddedStatementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // Targets after one that stays in place, and elements of spans
        ["RefConditionalBeforeAnIndexTheValueWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexTheValueWritesKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexTheValueWritesWithMaskKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexItWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexItWritesKernel), 1210,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexItWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexItWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexItWritesWithMaskKernel), 1210,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexItWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalOfLocalsBeforeAnIndexTheValueWrites"] = ValueResult(
            nameof(K.RefConditionalOfLocalsBeforeAnIndexTheValueWritesKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalOfLocalsBeforeAnIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalOfLocalsBeforeAnIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalOfLocalsBeforeAnIndexTheValueWritesWithMaskKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalOfLocalsBeforeAnIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexALaterTargetWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexALaterTargetWritesKernel), 1203,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexALaterTargetWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexALaterTargetWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexALaterTargetWritesWithMaskKernel), 1203,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexALaterTargetWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalReadsWhatALaterIndexWrites"] = ValueResult(
            nameof(K.RefConditionalReadsWhatALaterIndexWritesKernel), 1051,
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalReadsWhatALaterIndexWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalReadsWhatALaterIndexWritesWithMaskKernel), 1051,
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalReadsWhatALaterIndexWritesBeforeTheValue"] = ValueResult(
            nameof(K.RefConditionalReadsWhatALaterIndexWritesBeforeTheValueKernel), 1037,
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesBeforeTheValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMask"] = ValueResult(
            nameof(K.RefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMaskKernel), 1037,
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexTheValueWrites"] = ValueResult(
            nameof(K.SpanIndexTheValueWritesKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.SpanIndexTheValueWritesWithMaskKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexTheValueReads"] = ValueResult(
            nameof(K.SpanIndexTheValueReadsKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexTheValueReadsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexTheValueReadsWithMask"] = ValueResult(
            nameof(K.SpanIndexTheValueReadsWithMaskKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexTheValueReadsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexInAFunctionTheValueWrites"] = ValueResult(
            nameof(K.SpanIndexInAFunctionTheValueWritesKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexInAFunctionTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexInAFunctionTheValueWritesWithMask"] = ValueResult(
            nameof(K.SpanIndexInAFunctionTheValueWritesWithMaskKernel), 501,
            static (v, r, s) => K.LaunchSpanIndexInAFunctionTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeASpanIndexTheValueWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeASpanIndexTheValueWritesKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeASpanIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeASpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeASpanIndexTheValueWritesWithMaskKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeASpanIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanElementsAfterARefCallTarget"] = ValueResult(
            nameof(K.SpanElementsAfterARefCallTargetKernel), 735,
            static (v, r, s) => K.LaunchSpanElementsAfterARefCallTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanElementsAfterARefCallTargetWithMask"] = ValueResult(
            nameof(K.SpanElementsAfterARefCallTargetWithMaskKernel), 735,
            static (v, r, s) => K.LaunchSpanElementsAfterARefCallTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanSetterIndexTheValueWrites"] = CellResult(
            nameof(K.SpanSetterIndexTheValueWritesKernel), 9999,
            static (v, r, s) => K.LaunchSpanSetterIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanSetterIndexTheValueWritesWithMask"] = CellResult(
            nameof(K.SpanSetterIndexTheValueWritesWithMaskKernel), 9999,
            static (v, r, s) => K.LaunchSpanSetterIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanIndexTheValueWrites"] = NullableResult(
            nameof(K.CoalesceSpanIndexTheValueWritesKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceSpanIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanIndexTheValueWritesWithMask"] = NullableResult(
            nameof(K.CoalesceSpanIndexTheValueWritesWithMaskKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceSpanIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanElementOfAValue"] = NullableResult(
            nameof(K.CoalesceSpanElementOfAValueKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSpanElementOfAValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanElementOfAValueWithMask"] = NullableResult(
            nameof(K.CoalesceSpanElementOfAValueWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSpanElementOfAValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanFieldIndexTheValueWrites"] = CellResult(
            nameof(K.CoalesceSpanFieldIndexTheValueWritesKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceSpanFieldIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanFieldIndexTheValueWritesWithMask"] = CellResult(
            nameof(K.CoalesceSpanFieldIndexTheValueWritesWithMaskKernel), 4999,
            static (v, r, s) => K.LaunchCoalesceSpanFieldIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefSpanElementAcrossAnArrayWrite"] = ValueResult(
            nameof(K.RefSpanElementAcrossAnArrayWriteKernel), 501,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanElementAcrossAnArrayWriteKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanElementAcrossAnArrayWriteWithMask"] = ValueResult(
            nameof(K.RefSpanElementAcrossAnArrayWriteWithMaskKernel), 501,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanElementAcrossAnArrayWriteWithMaskKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanIndexTheValueWrites"] = ValueResult(
            nameof(K.RefSpanIndexTheValueWritesKernel), 531,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanIndexTheValueWritesKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefSpanIndexTheValueWritesWithMaskKernel), 531,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanIndexTheValueWritesWithMaskKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["SpanRewrittenByItsIndex"] = ValueResult(
            nameof(K.SpanRewrittenByItsIndexKernel), 51,
            static (v, r, s) => K.LaunchSpanRewrittenByItsIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanRewrittenByItsIndexWithMask"] = ValueResult(
            nameof(K.SpanRewrittenByItsIndexWithMaskKernel), 51,
            static (v, r, s) => K.LaunchSpanRewrittenByItsIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanRewrittenByTheSplitOfItsIndex"] = ValueResult(
            nameof(K.SpanRewrittenByTheSplitOfItsIndexKernel), 51,
            static (v, r, s) => K.LaunchSpanRewrittenByTheSplitOfItsIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanRewrittenByTheSplitOfItsIndexWithMask"] = ValueResult(
            nameof(K.SpanRewrittenByTheSplitOfItsIndexWithMaskKernel), 51,
            static (v, r, s) => K.LaunchSpanRewrittenByTheSplitOfItsIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanBeforeAnIndexTheValueWrites"] = ValueResult(
            nameof(K.SpanBeforeAnIndexTheValueWritesKernel), 215,
            static (v, r, s) => K.LaunchSpanBeforeAnIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanBeforeAnIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.SpanBeforeAnIndexTheValueWritesWithMaskKernel), 215,
            static (v, r, s) => K.LaunchSpanBeforeAnIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexALaterTargetWrites"] = ValueResult(
            nameof(K.SpanIndexALaterTargetWritesKernel), 102,
            static (v, r, s) => K.LaunchSpanIndexALaterTargetWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexALaterTargetWritesWithMask"] = ValueResult(
            nameof(K.SpanIndexALaterTargetWritesWithMaskKernel), 102,
            static (v, r, s) => K.LaunchSpanIndexALaterTargetWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexWritesBeforeItsValue"] = ValueResult(
            nameof(K.SpanIndexWritesBeforeItsValueKernel), 11,
            static (v, r, s) => K.LaunchSpanIndexWritesBeforeItsValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexWritesBeforeItsValueWithMask"] = ValueResult(
            nameof(K.SpanIndexWritesBeforeItsValueWithMaskKernel), 11,
            static (v, r, s) => K.LaunchSpanIndexWritesBeforeItsValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanElementOfAValueWithASuspendingCall"] = NullableResult(
            nameof(K.CoalesceSpanElementOfAValueWithASuspendingCallKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSpanElementOfAValueWithASuspendingCallKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CoalesceSpanElementOfAValueWithASuspendingCallWithMask"] = NullableResult(
            nameof(K.CoalesceSpanElementOfAValueWithASuspendingCallWithMaskKernel), 30,
            static (v, r, s) => K.LaunchCoalesceSpanElementOfAValueWithASuspendingCallWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // A user-defined && or ||
        ["UserDefinedAndWritesIndex"] = TruthResult(
            nameof(K.UserDefinedAndWritesIndexKernel), 1200,
            static (v, r, s) => K.LaunchUserDefinedAndWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["UserDefinedAndWritesIndexWithMask"] = TruthResult(
            nameof(K.UserDefinedAndWritesIndexWithMaskKernel), 1200,
            static (v, r, s) => K.LaunchUserDefinedAndWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void Kernel_OperandsBeforeASplitOfAnAssignment_AreEvaluatedBeforeIt(string kernel) =>
        DifferentialRunner.Run(s_cases[kernel]);

    // A kernel that gets a zeroed buffer of two elements per thread and writes one number per thread
    private static DifferentialCase ValueResult(string kernel, int expected,
        Action<int[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    private static DifferentialCase CellResult(string kernel, int expected,
        Action<SplitAssignmentCell[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    private static DifferentialCase NullableResult(string kernel, int expected,
        Action<int?[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    private static DifferentialCase TruthResult(string kernel, int expected,
        Action<SplitAssignmentTruth[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    private static DifferentialCase Result<T>(string kernel, int expected, Action<T[], int[], LaunchShape> launch) =>
        new($"{nameof(SplitAssignmentOrderDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(new T[2 * Rows], buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) => Array.Fill(buffers.Get<int>("result"), expected, 0, shape.Rows),
        };
}

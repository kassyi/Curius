#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitAssignmentOrderDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The operands that C# evaluates before a split point of a deconstruction, a tuple literal and an assignment of a
/// user-defined <c>&amp;&amp;</c>, on the CPU paths and CUDA. The reference is the C# of one thread
/// with a shuffle that reads the calling lane replaced by the value it shuffles, which is the same number for every
/// thread. The cases of a tuple that nested targets take apart (<c>NestedTargetsOfATuple</c>) expect the value of the
/// C# standard, section 12.23.3; the .NET 10 compiler gives another one (#3134, The CPU paths disagree on a tuple local
/// that a later element of the same deconstruction reassigns).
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
            nameof(K.ConditionalValueWritesIndexKernel), 5011,
            static (v, r, s) => K.LaunchConditionalValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionalValueWritesIndexWithMask"] = ValueResult(
            nameof(K.ConditionalValueWritesIndexWithMaskKernel), 5011,
            static (v, r, s) => K.LaunchConditionalValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitValueWritesIndex"] = ValueResult(
            nameof(K.ShortCircuitValueWritesIndexKernel), 5011,
            static (v, r, s) => K.LaunchShortCircuitValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitValueWritesIndexWithMask"] = ValueResult(
            nameof(K.ShortCircuitValueWritesIndexWithMaskKernel), 5011,
            static (v, r, s) => K.LaunchShortCircuitValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitOrValueWritesIndex"] = ValueResult(
            nameof(K.ShortCircuitOrValueWritesIndexKernel), 5011,
            static (v, r, s) => K.LaunchShortCircuitOrValueWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ShortCircuitOrValueWritesIndexWithMask"] = ValueResult(
            nameof(K.ShortCircuitOrValueWritesIndexWithMaskKernel), 5011,
            static (v, r, s) => K.LaunchShortCircuitOrValueWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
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
            static (v, r, s) => K.LaunchNullForgivingRefCallBeforeALaterSplitTargetWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["IndexWritesIndexAfterRefCallTarget"] = ValueResult(
            nameof(K.IndexWritesIndexAfterRefCallTargetKernel), 75,
            static (v, r, s) => K.LaunchIndexWritesIndexAfterRefCallTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["IndexWritesIndexAfterRefCallTargetWithMask"] = ValueResult(
            nameof(K.IndexWritesIndexAfterRefCallTargetWithMaskKernel), 75,
            static (v, r, s) => K.LaunchIndexWritesIndexAfterRefCallTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // An operand before a tuple literal writes what an element before a split reads
        ["OperandWritesBeforeElements"] = ValueResult(
            nameof(K.OperandWritesBeforeElementsKernel), 2025,
            static (v, r, s) => K.LaunchOperandWritesBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandWritesBeforeElementsWithMask"] = ValueResult(
            nameof(K.OperandWritesBeforeElementsWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchOperandWritesBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandStoresBeforeElements"] = ValueResult(
            nameof(K.OperandStoresBeforeElementsKernel), 9095,
            static (v, r, s) => K.LaunchOperandStoresBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandStoresBeforeElementsWithMask"] = ValueResult(
            nameof(K.OperandStoresBeforeElementsWithMaskKernel), 9095,
            static (v, r, s) => K.LaunchOperandStoresBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefOperandWritesBeforeElements"] = ValueResult(
            nameof(K.RefOperandWritesBeforeElementsKernel), 2025,
            static (v, r, s) => K.LaunchRefOperandWritesBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefOperandWritesBeforeElementsWithMask"] = ValueResult(
            nameof(K.RefOperandWritesBeforeElementsWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchRefOperandWritesBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandStoresBeforeSuspendingElement"] = ValueResult(
            nameof(K.OperandStoresBeforeSuspendingElementKernel), 9095,
            static (v, r, s) => K.LaunchOperandStoresBeforeSuspendingElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandStoresBeforeSuspendingElementWithMask"] = ValueResult(
            nameof(K.OperandStoresBeforeSuspendingElementWithMaskKernel), 9095,
            static (v, r, s) => K.LaunchOperandStoresBeforeSuspendingElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CompoundTargetWritesBeforeElements"] = ValueResult(
            nameof(K.CompoundTargetWritesBeforeElementsKernel), 25,
            static (v, r, s) => K.LaunchCompoundTargetWritesBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CompoundTargetWritesBeforeElementsWithMask"] = ValueResult(
            nameof(K.CompoundTargetWritesBeforeElementsWithMaskKernel), 25,
            static (v, r, s) => K.LaunchCompoundTargetWritesBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CompoundTargetReadsBeforeElements"] = ValueResult(
            nameof(K.CompoundTargetReadsBeforeElementsKernel), 99,
            static (v, r, s) => K.LaunchCompoundTargetReadsBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CompoundTargetReadsBeforeElementsWithMask"] = ValueResult(
            nameof(K.CompoundTargetReadsBeforeElementsWithMaskKernel), 99,
            static (v, r, s) => K.LaunchCompoundTargetReadsBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaratorWritesBeforeElements"] = ValueResult(
            nameof(K.DeclaratorWritesBeforeElementsKernel), 2025,
            static (v, r, s) => K.LaunchDeclaratorWritesBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaratorWritesBeforeElementsWithMask"] = ValueResult(
            nameof(K.DeclaratorWritesBeforeElementsWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchDeclaratorWritesBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InitializerWritesBeforeElements"] = ValueResult(
            nameof(K.InitializerWritesBeforeElementsKernel), 2025,
            static (v, r, s) => K.LaunchInitializerWritesBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InitializerWritesBeforeElementsWithMask"] = ValueResult(
            nameof(K.InitializerWritesBeforeElementsWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchInitializerWritesBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandWritesBeforeAssignedElements"] = ValueResult(
            nameof(K.OperandWritesBeforeAssignedElementsKernel), 2025,
            static (v, r, s) => K.LaunchOperandWritesBeforeAssignedElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandWritesBeforeAssignedElementsWithMask"] = ValueResult(
            nameof(K.OperandWritesBeforeAssignedElementsWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchOperandWritesBeforeAssignedElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionStoresBeforeElements"] = ValueResult(
            nameof(K.ConditionStoresBeforeElementsKernel), 1,
            static (v, r, s) => K.LaunchConditionStoresBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ConditionStoresBeforeElementsWithMask"] = ValueResult(
            nameof(K.ConditionStoresBeforeElementsWithMaskKernel), 1,
            static (v, r, s) => K.LaunchConditionStoresBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeconstructedOperandStoresBeforeElements"] = ValueResult(
            nameof(K.DeconstructedOperandStoresBeforeElementsKernel), 9095,
            static (v, r, s) => K.LaunchDeconstructedOperandStoresBeforeElementsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeconstructedOperandStoresBeforeElementsWithMask"] = ValueResult(
            nameof(K.DeconstructedOperandStoresBeforeElementsWithMaskKernel), 9095,
            static (v, r, s) => K.LaunchDeconstructedOperandStoresBeforeElementsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfTwoOperands"] = ValueResult(
            nameof(K.ElementsOfTwoOperandsKernel), 13034,
            static (v, r, s) => K.LaunchElementsOfTwoOperandsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfTwoOperandsWithMask"] = ValueResult(
            nameof(K.ElementsOfTwoOperandsWithMaskKernel), 13034,
            static (v, r, s) => K.LaunchElementsOfTwoOperandsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnUnusedCoalescedValue"] = ValueResult(
            nameof(K.ElementsOfAnUnusedCoalescedValueKernel), 40,
            static (v, r, s) => K.LaunchElementsOfAnUnusedCoalescedValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnUnusedCoalescedValueWithMask"] = ValueResult(
            nameof(K.ElementsOfAnUnusedCoalescedValueWithMaskKernel), 40,
            static (v, r, s) => K.LaunchElementsOfAnUnusedCoalescedValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnUnusedSwitchArm"] = ValueResult(
            nameof(K.ElementsOfAnUnusedSwitchArmKernel), 70,
            static (v, r, s) => K.LaunchElementsOfAnUnusedSwitchArmKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnUnusedSwitchArmWithMask"] = ValueResult(
            nameof(K.ElementsOfAnUnusedSwitchArmWithMaskKernel), 70,
            static (v, r, s) => K.LaunchElementsOfAnUnusedSwitchArmWithMaskKernel(v, r, gridDimX: s.GridX,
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
        ["NestedTargetsOfATupleLocal"] = ValueResult(
            nameof(K.NestedTargetsOfATupleLocalKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleLocalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleLocalWithMask"] = ValueResult(
            nameof(K.NestedTargetsOfATupleLocalWithMaskKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleLocalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleField"] = ValueResult(
            nameof(K.NestedTargetsOfATupleFieldKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleFieldKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleFieldWithMask"] = ValueResult(
            nameof(K.NestedTargetsOfATupleFieldWithMaskKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleFieldWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleArrayElement"] = TupleResult(
            nameof(K.NestedTargetsOfATupleArrayElementKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleArrayElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleArrayElementWithMask"] = TupleResult(
            nameof(K.NestedTargetsOfATupleArrayElementWithMaskKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleArrayElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaredNestedTargetsOfATupleArrayElement"] = TupleResult(
            nameof(K.DeclaredNestedTargetsOfATupleArrayElementKernel), 456,
            static (v, r, s) => K.LaunchDeclaredNestedTargetsOfATupleArrayElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaredNestedTargetsOfATupleArrayElementWithMask"] = TupleResult(
            nameof(K.DeclaredNestedTargetsOfATupleArrayElementWithMaskKernel), 456,
            static (v, r, s) => K.LaunchDeclaredNestedTargetsOfATupleArrayElementWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
        ["NestedTargetsOfATupleSpanElementWithMask"] = ValueResult(
            nameof(K.NestedTargetsOfATupleSpanElementWithMaskKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleSpanElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["NestedTargetsOfATupleRefLocalWithMask"] = ValueResult(
            nameof(K.NestedTargetsOfATupleRefLocalWithMaskKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleRefLocalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
#endif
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
            nameof(K.ElementsOfAnArgumentKernel), 313,
            static (v, r, s) => K.LaunchElementsOfAnArgumentKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementsOfAnArgumentWithMask"] = ValueResult(
            nameof(K.ElementsOfAnArgumentWithMaskKernel), 313,
            static (v, r, s) => K.LaunchElementsOfAnArgumentWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfAnArgumentBeforeAConditional"] = ValueResult(
            nameof(K.ElementOfAnArgumentBeforeAConditionalKernel), 313,
            static (v, r, s) => K.LaunchElementOfAnArgumentBeforeAConditionalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementOfAnArgumentBeforeAConditionalWithMask"] = ValueResult(
            nameof(K.ElementOfAnArgumentBeforeAConditionalWithMaskKernel), 313,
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
            nameof(K.LoopInitializerKernel), 5211,
            static (v, r, s) => K.LaunchLoopInitializerKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LoopInitializerWithMask"] = ValueResult(
            nameof(K.LoopInitializerWithMaskKernel), 5211,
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
            nameof(K.EmbeddedStatementKernel), 5011,
            static (v, r, s) => K.LaunchEmbeddedStatementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["EmbeddedStatementWithMask"] = ValueResult(
            nameof(K.EmbeddedStatementWithMaskKernel), 5011,
            static (v, r, s) => K.LaunchEmbeddedStatementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // Targets after one that stays in place, and elements of spans
        ["RefConditionalBeforeAnIndexTheValueWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexTheValueWritesKernel), 12051,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexTheValueWritesWithMaskKernel), 12051,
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
            static (v, r, s) => K.LaunchRefConditionalOfLocalsBeforeAnIndexTheValueWritesWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexALaterTargetWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexALaterTargetWritesKernel), 12031,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexALaterTargetWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeAnIndexALaterTargetWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeAnIndexALaterTargetWritesWithMaskKernel), 12031,
            static (v, r, s) => K.LaunchRefConditionalBeforeAnIndexALaterTargetWritesWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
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
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesBeforeTheValueKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["RefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMask"] = ValueResult(
            nameof(K.RefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMaskKernel), 1037,
            static (v, r, s) => K.LaunchRefConditionalReadsWhatALaterIndexWritesBeforeTheValueWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["SpanIndexTheValueWrites"] = ValueResult(
            nameof(K.SpanIndexTheValueWritesKernel), 5011,
            static (v, r, s) => K.LaunchSpanIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.SpanIndexTheValueWritesWithMaskKernel), 5011,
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
            nameof(K.SpanIndexInAFunctionTheValueWritesKernel), 5011,
            static (v, r, s) => K.LaunchSpanIndexInAFunctionTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanIndexInAFunctionTheValueWritesWithMask"] = ValueResult(
            nameof(K.SpanIndexInAFunctionTheValueWritesWithMaskKernel), 5011,
            static (v, r, s) => K.LaunchSpanIndexInAFunctionTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeASpanIndexTheValueWrites"] = ValueResult(
            nameof(K.RefConditionalBeforeASpanIndexTheValueWritesKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeASpanIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefConditionalBeforeASpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefConditionalBeforeASpanIndexTheValueWritesWithMaskKernel), 1205,
            static (v, r, s) => K.LaunchRefConditionalBeforeASpanIndexTheValueWritesWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["SpanElementsAfterARefCallTarget"] = ValueResult(
            nameof(K.SpanElementsAfterARefCallTargetKernel), 735,
            static (v, r, s) => K.LaunchSpanElementsAfterARefCallTargetKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanElementsAfterARefCallTargetWithMask"] = ValueResult(
            nameof(K.SpanElementsAfterARefCallTargetWithMaskKernel), 735,
            static (v, r, s) => K.LaunchSpanElementsAfterARefCallTargetWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanSetterIndexTheValueWrites"] = CellResult(
            nameof(K.SpanSetterIndexTheValueWritesKernel), 19999,
            static (v, r, s) => K.LaunchSpanSetterIndexTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanSetterIndexTheValueWritesWithMask"] = CellResult(
            nameof(K.SpanSetterIndexTheValueWritesWithMaskKernel), 19999,
            static (v, r, s) => K.LaunchSpanSetterIndexTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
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
                K.LaunchRefSpanElementAcrossAnArrayWriteWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanIndexTheValueWrites"] = ValueResult(
            nameof(K.RefSpanIndexTheValueWritesKernel), 5311,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanIndexTheValueWritesKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanIndexTheValueWritesWithMask"] = ValueResult(
            nameof(K.RefSpanIndexTheValueWritesWithMaskKernel), 5311,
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
        ["RefSpanRewrittenByItsIndex"] = OneThreadSpanResult(
            nameof(K.RefSpanRewrittenByItsIndexKernel), 510,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanRewrittenByItsIndexKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanRewrittenByItsIndexWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanRewrittenByItsIndexWithMaskKernel), 510,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanRewrittenByItsIndexWithMaskKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanRewrittenByTheSplitOfItsIndex"] = OneThreadSpanResult(
            nameof(K.RefSpanRewrittenByTheSplitOfItsIndexKernel), 510,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanRewrittenByTheSplitOfItsIndexKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanRewrittenByTheSplitOfItsIndexWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanRewrittenByTheSplitOfItsIndexWithMaskKernel), 510,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanRewrittenByTheSplitOfItsIndexWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["SpanTheValueAssigns"] = SpanResult(
            nameof(K.SpanTheValueAssignsKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValueAssignsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValueAssignsWithMask"] = SpanResult(
            nameof(K.SpanTheValueAssignsWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValueAssignsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByRef"] = SpanResult(
            nameof(K.SpanTheValuePassesByRefKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByRefKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByRefWithMask"] = SpanResult(
            nameof(K.SpanTheValuePassesByRefWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByRefWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValueAssignsAfterItsSplit"] = SpanResult(
            nameof(K.SpanTheValueAssignsAfterItsSplitKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValueAssignsAfterItsSplitKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValueAssignsAfterItsSplitWithMask"] = SpanResult(
            nameof(K.SpanTheValueAssignsAfterItsSplitWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValueAssignsAfterItsSplitWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetAssigns"] = SpanResult(
            nameof(K.SpanALaterTargetAssignsKernel), 15,
            static (v, r, s) => K.LaunchSpanALaterTargetAssignsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetAssignsWithMask"] = SpanResult(
            nameof(K.SpanALaterTargetAssignsWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanALaterTargetAssignsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByRefAfterItsSplit"] = SpanResult(
            nameof(K.SpanTheValuePassesByRefAfterItsSplitKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByRefAfterItsSplitKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByRefAfterItsSplitWithMask"] = SpanResult(
            nameof(K.SpanTheValuePassesByRefAfterItsSplitWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByRefAfterItsSplitWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByOutAfterItsSplit"] = SpanResult(
            nameof(K.SpanTheValuePassesByOutAfterItsSplitKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByOutAfterItsSplitKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanTheValuePassesByOutAfterItsSplitWithMask"] = SpanResult(
            nameof(K.SpanTheValuePassesByOutAfterItsSplitWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanTheValuePassesByOutAfterItsSplitWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterElementAssigns"] = SpanResult(
            nameof(K.SpanALaterElementAssignsKernel), 15,
            static (v, r, s) => K.LaunchSpanALaterElementAssignsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterElementAssignsWithMask"] = SpanResult(
            nameof(K.SpanALaterElementAssignsWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanALaterElementAssignsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanAnEarlierElementAssigns"] = SpanResult(
            nameof(K.SpanAnEarlierElementAssignsKernel), 15,
            static (v, r, s) => K.LaunchSpanAnEarlierElementAssignsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanAnEarlierElementAssignsWithMask"] = SpanResult(
            nameof(K.SpanAnEarlierElementAssignsWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanAnEarlierElementAssignsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetPassesByRef"] = SpanResult(
            nameof(K.SpanALaterTargetPassesByRefKernel), 215,
            static (v, r, s) => K.LaunchSpanALaterTargetPassesByRefKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetPassesByRefWithMask"] = SpanResult(
            nameof(K.SpanALaterTargetPassesByRefWithMaskKernel), 215,
            static (v, r, s) => K.LaunchSpanALaterTargetPassesByRefWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetPassesByOut"] = SpanResult(
            nameof(K.SpanALaterTargetPassesByOutKernel), 215,
            static (v, r, s) => K.LaunchSpanALaterTargetPassesByOutKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanALaterTargetPassesByOutWithMask"] = SpanResult(
            nameof(K.SpanALaterTargetPassesByOutWithMaskKernel), 215,
            static (v, r, s) => K.LaunchSpanALaterTargetPassesByOutWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanASimpleValuePassesByRef"] = SpanResult(
            nameof(K.SpanASimpleValuePassesByRefKernel), 15,
            static (v, r, s) => K.LaunchSpanASimpleValuePassesByRefKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanASimpleValuePassesByRefWithMask"] = SpanResult(
            nameof(K.SpanASimpleValuePassesByRefWithMaskKernel), 15,
            static (v, r, s) => K.LaunchSpanASimpleValuePassesByRefWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanUsedAfterTheValueReplacesIt"] = SpanResult(
            nameof(K.SpanUsedAfterTheValueReplacesItKernel), 715,
            static (v, r, s) => K.LaunchSpanUsedAfterTheValueReplacesItKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanUsedAfterTheValueReplacesItWithMask"] = SpanResult(
            nameof(K.SpanUsedAfterTheValueReplacesItWithMaskKernel), 715,
            static (v, r, s) => K.LaunchSpanUsedAfterTheValueReplacesItWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefSpanTheValuePassesByRefAfterItsSplit"] = OneThreadSpanResult(
            nameof(K.RefSpanTheValuePassesByRefAfterItsSplitKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanTheValuePassesByRefAfterItsSplitKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanTheValuePassesByRefAfterItsSplitWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanTheValuePassesByRefAfterItsSplitWithMaskKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanTheValuePassesByRefAfterItsSplitWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanTheValuePassesByOutAfterItsSplit"] = OneThreadSpanResult(
            nameof(K.RefSpanTheValuePassesByOutAfterItsSplitKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanTheValuePassesByOutAfterItsSplitKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanTheValuePassesByOutAfterItsSplitWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanTheValuePassesByOutAfterItsSplitWithMaskKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanTheValuePassesByOutAfterItsSplitWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanALaterElementAssigns"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterElementAssignsKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterElementAssignsKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanALaterElementAssignsWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterElementAssignsWithMaskKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterElementAssignsWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanAnEarlierElementAssigns"] = OneThreadSpanResult(
            nameof(K.RefSpanAnEarlierElementAssignsKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanAnEarlierElementAssignsKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanAnEarlierElementAssignsWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanAnEarlierElementAssignsWithMaskKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanAnEarlierElementAssignsWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanALaterTargetPassesByRef"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterTargetPassesByRefKernel), 215,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterTargetPassesByRefKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanALaterTargetPassesByRefWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterTargetPassesByRefWithMaskKernel), 215,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterTargetPassesByRefWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanALaterTargetPassesByOut"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterTargetPassesByOutKernel), 215,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterTargetPassesByOutKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanALaterTargetPassesByOutWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanALaterTargetPassesByOutWithMaskKernel), 215,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanALaterTargetPassesByOutWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanASimpleValuePassesByRef"] = OneThreadSpanResult(
            nameof(K.RefSpanASimpleValuePassesByRefKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanASimpleValuePassesByRefKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanASimpleValuePassesByRefWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanASimpleValuePassesByRefWithMaskKernel), 15,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanASimpleValuePassesByRefWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
        ["RefSpanUsedAfterTheValueReplacesIt"] = OneThreadSpanResult(
            nameof(K.RefSpanUsedAfterTheValueReplacesItKernel), 715,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanUsedAfterTheValueReplacesItKernel(ref values, r, gridDimX: s.GridX, blockDimX: s.BlockX);
            }),
        ["RefSpanUsedAfterTheValueReplacesItWithMask"] = OneThreadSpanResult(
            nameof(K.RefSpanUsedAfterTheValueReplacesItWithMaskKernel), 715,
            static (v, r, s) =>
            {
                Span<int> values = v;
                K.LaunchRefSpanUsedAfterTheValueReplacesItWithMaskKernel(ref values, r, gridDimX: s.GridX,
                    blockDimX: s.BlockX);
            }),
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

        // A target that a call or a property of the user selects, before a split in a later target
        ["ArgumentOfRefCallTheSplitWrites"] = ValueResult(
            nameof(K.ArgumentOfRefCallTheSplitWritesKernel), 121,
            static (v, r, s) => K.LaunchArgumentOfRefCallTheSplitWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ArgumentOfRefCallTheSplitWritesWithMask"] = ValueResult(
            nameof(K.ArgumentOfRefCallTheSplitWritesWithMaskKernel), 121,
            static (v, r, s) => K.LaunchArgumentOfRefCallTheSplitWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ArgumentOfRefMethodTheSplitWrites"] = ValueResult(
            nameof(K.ArgumentOfRefMethodTheSplitWritesKernel), 121,
            static (v, r, s) => K.LaunchArgumentOfRefMethodTheSplitWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ArgumentOfRefMethodTheSplitWritesWithMask"] = ValueResult(
            nameof(K.ArgumentOfRefMethodTheSplitWritesWithMaskKernel), 121,
            static (v, r, s) => K.LaunchArgumentOfRefMethodTheSplitWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallReadsMemory"] = ValueResult(
            nameof(K.RefCallReadsMemoryKernel), 12,
            static (v, r, s) => K.LaunchRefCallReadsMemoryKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallReadsMemoryWithMask"] = ValueResult(
            nameof(K.RefCallReadsMemoryWithMaskKernel), 12,
            static (v, r, s) => K.LaunchRefCallReadsMemoryWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallReadsMemoryBesideAnotherWrite"] = ValueResult(
            nameof(K.RefCallReadsMemoryBesideAnotherWriteKernel), 12,
            static (v, r, s) => K.LaunchRefCallReadsMemoryBesideAnotherWriteKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallReadsMemoryBesideAnotherWriteWithMask"] = ValueResult(
            nameof(K.RefCallReadsMemoryBesideAnotherWriteWithMaskKernel), 12,
            static (v, r, s) => K.LaunchRefCallReadsMemoryBesideAnotherWriteWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallWritesMemory"] = ValueResult(
            nameof(K.RefCallWritesMemoryKernel), 112,
            static (v, r, s) => K.LaunchRefCallWritesMemoryKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallWritesMemoryWithMask"] = ValueResult(
            nameof(K.RefCallWritesMemoryWithMaskKernel), 112,
            static (v, r, s) => K.LaunchRefCallWritesMemoryWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallWritesWhatALaterTargetReads"] = ValueResult(
            nameof(K.RefCallWritesWhatALaterTargetReadsKernel), 132,
            static (v, r, s) => K.LaunchRefCallWritesWhatALaterTargetReadsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallWritesWhatALaterTargetReadsWithMask"] = ValueResult(
            nameof(K.RefCallWritesWhatALaterTargetReadsWithMaskKernel), 132,
            static (v, r, s) => K.LaunchRefCallWritesWhatALaterTargetReadsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefMethodOfAStruct"] = ValueResult(
            nameof(K.RefMethodOfAStructKernel), 12,
            static (v, r, s) => K.LaunchRefMethodOfAStructKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefMethodOfAStructWithMask"] = ValueResult(
            nameof(K.RefMethodOfAStructWithMaskKernel), 12,
            static (v, r, s) => K.LaunchRefMethodOfAStructWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefPropertyOfAStruct"] = ValueResult(
            nameof(K.RefPropertyOfAStructKernel), 12,
            static (v, r, s) => K.LaunchRefPropertyOfAStructKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefPropertyOfAStructWithMask"] = ValueResult(
            nameof(K.RefPropertyOfAStructWithMaskKernel), 12,
            static (v, r, s) => K.LaunchRefPropertyOfAStructWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefPropertyThatAdvances"] = ValueResult(
            nameof(K.RefPropertyThatAdvancesKernel), 121,
            static (v, r, s) => K.LaunchRefPropertyThatAdvancesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefPropertyThatAdvancesWithMask"] = ValueResult(
            nameof(K.RefPropertyThatAdvancesWithMaskKernel), 121,
            static (v, r, s) => K.LaunchRefPropertyThatAdvancesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWrites"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesWithMask"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesWithMaskKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesOnABranch"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesOnABranchKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesOnABranchKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesOnABranchWithMask"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesOnABranchWithMaskKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesOnABranchWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesUnderACast"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesUnderACastKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesUnderACastKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesUnderACastWithMask"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesUnderACastWithMaskKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesUnderACastWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesByRefCall"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesByRefCallKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesByRefCallKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["MemoryArgumentANeighbourWritesByRefCallWithMask"] = ValueResult(
            nameof(K.MemoryArgumentANeighbourWritesByRefCallWithMaskKernel), 17,
            static (v, r, s) => K.LaunchMemoryArgumentANeighbourWritesByRefCallWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // What a later target or the index writes before the value reads it
        ["LaterTargetWritesTheSpanTheValueReads"] = SpanResult(
            nameof(K.LaterTargetWritesTheSpanTheValueReadsKernel), 114,
            static (v, r, s) => K.LaunchLaterTargetWritesTheSpanTheValueReadsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LaterTargetWritesTheSpanTheValueReadsWithMask"] = SpanResult(
            nameof(K.LaterTargetWritesTheSpanTheValueReadsWithMaskKernel), 114,
            static (v, r, s) => K.LaunchLaterTargetWritesTheSpanTheValueReadsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LaterTargetWritesTheLocalTheValueReads"] = ValueResult(
            nameof(K.LaterTargetWritesTheLocalTheValueReadsKernel), 72,
            static (v, r, s) => K.LaunchLaterTargetWritesTheLocalTheValueReadsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LaterTargetWritesTheLocalTheValueReadsWithMask"] = ValueResult(
            nameof(K.LaterTargetWritesTheLocalTheValueReadsWithMaskKernel), 72,
            static (v, r, s) => K.LaunchLaterTargetWritesTheLocalTheValueReadsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LaterTargetWritesTheElementTheValueReads"] = ValueResult(
            nameof(K.LaterTargetWritesTheElementTheValueReadsKernel), 72,
            static (v, r, s) => K.LaunchLaterTargetWritesTheElementTheValueReadsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LaterTargetWritesTheElementTheValueReadsWithMask"] = ValueResult(
            nameof(K.LaterTargetWritesTheElementTheValueReadsWithMaskKernel), 72,
            static (v, r, s) => K.LaunchLaterTargetWritesTheElementTheValueReadsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanRewrittenByAnIndexThatReadsIt"] = SpanResult(
            nameof(K.SpanRewrittenByAnIndexThatReadsItKernel), 513,
            static (v, r, s) => K.LaunchSpanRewrittenByAnIndexThatReadsItKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SpanRewrittenByAnIndexThatReadsItWithMask"] = SpanResult(
            nameof(K.SpanRewrittenByAnIndexThatReadsItWithMaskKernel), 513,
            static (v, r, s) => K.LaunchSpanRewrittenByAnIndexThatReadsItWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // An argument that C# evaluates, and that throws, before the split of the next target
        ["RefCallArgumentThrowsBeforeTheSplit"] = Thrown<DivideByZeroException>(
            nameof(K.RefCallArgumentThrowsBeforeTheSplitKernel),
            static (v, r, s) => K.LaunchRefCallArgumentThrowsBeforeTheSplitKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["RefCallArgumentThrowsBeforeTheSplitWithMask"] = Thrown<DivideByZeroException>(
            nameof(K.RefCallArgumentThrowsBeforeTheSplitWithMaskKernel),
            static (v, r, s) => K.LaunchRefCallArgumentThrowsBeforeTheSplitWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // What stays in the statement keeps its overflow context, its type and its place
        ["ElementAfterACallThatWritesItsLocal"] = ValueResult(
            nameof(K.ElementAfterACallThatWritesItsLocalKernel), 2025,
            static (v, r, s) => K.LaunchElementAfterACallThatWritesItsLocalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementAfterACallThatWritesItsLocalWithMask"] = ValueResult(
            nameof(K.ElementAfterACallThatWritesItsLocalWithMaskKernel), 2025,
            static (v, r, s) => K.LaunchElementAfterACallThatWritesItsLocalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandsOfTwoLiteralsBeforeALaterWrite"] = ValueResult(
            nameof(K.OperandsOfTwoLiteralsBeforeALaterWriteKernel), 15014,
            static (v, r, s) => K.LaunchOperandsOfTwoLiteralsBeforeALaterWriteKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OperandsOfTwoLiteralsBeforeALaterWriteWithMask"] = ValueResult(
            nameof(K.OperandsOfTwoLiteralsBeforeALaterWriteWithMaskKernel), 15014,
            static (v, r, s) => K.LaunchOperandsOfTwoLiteralsBeforeALaterWriteWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeASplitOfALaterOperand"] = ValueResult(
            nameof(K.ElementBeforeASplitOfALaterOperandKernel), 15003,
            static (v, r, s) => K.LaunchElementBeforeASplitOfALaterOperandKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["ElementBeforeASplitOfALaterOperandWithMask"] = ValueResult(
            nameof(K.ElementBeforeASplitOfALaterOperandWithMaskKernel), 15003,
            static (v, r, s) => K.LaunchElementBeforeASplitOfALaterOperandWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["TargetTypedElementBeforeAReadOfItsLocal"] = ValueResult(
            nameof(K.TargetTypedElementBeforeAReadOfItsLocalKernel), 15,
            static (v, r, s) => K.LaunchTargetTypedElementBeforeAReadOfItsLocalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["TargetTypedElementBeforeAReadOfItsLocalWithMask"] = ValueResult(
            nameof(K.TargetTypedElementBeforeAReadOfItsLocalWithMaskKernel), 15,
            static (v, r, s) => K.LaunchTargetTypedElementBeforeAReadOfItsLocalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OutVariableOfAnElementReadLater"] = ValueResult(
            nameof(K.OutVariableOfAnElementReadLaterKernel), 17,
            static (v, r, s) => K.LaunchOutVariableOfAnElementReadLaterKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OutVariableOfAnElementReadLaterWithMask"] = ValueResult(
            nameof(K.OutVariableOfAnElementReadLaterWithMaskKernel), 17,
            static (v, r, s) => K.LaunchOutVariableOfAnElementReadLaterWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaredTargetsBeforeACallThatSuspends"] = ValueResult(
            nameof(K.DeclaredTargetsBeforeACallThatSuspendsKernel), 1212,
            static (v, r, s) => K.LaunchDeclaredTargetsBeforeACallThatSuspendsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["DeclaredTargetsBeforeACallThatSuspendsWithMask"] = ValueResult(
            nameof(K.DeclaredTargetsBeforeACallThatSuspendsWithMaskKernel), 1212,
            static (v, r, s) => K.LaunchDeclaredTargetsBeforeACallThatSuspendsWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OneDeclaredTargetBeforeACallThatSuspends"] = ValueResult(
            nameof(K.OneDeclaredTargetBeforeACallThatSuspendsKernel), 1212,
            static (v, r, s) => K.LaunchOneDeclaredTargetBeforeACallThatSuspendsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["OneDeclaredTargetBeforeACallThatSuspendsWithMask"] = ValueResult(
            nameof(K.OneDeclaredTargetBeforeACallThatSuspendsWithMaskKernel), 1212,
            static (v, r, s) => K.LaunchOneDeclaredTargetBeforeACallThatSuspendsWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["InitializerAfterAConstructorThatWritesItsElement"] = ValueResult(
            nameof(K.InitializerAfterAConstructorThatWritesItsElementKernel), 55,
            static (v, r, s) => K.LaunchInitializerAfterAConstructorThatWritesItsElementKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["InitializerAfterAConstructorThatWritesItsElementWithMask"] = ValueResult(
            nameof(K.InitializerAfterAConstructorThatWritesItsElementWithMaskKernel), 55,
            static (v, r, s) => K.LaunchInitializerAfterAConstructorThatWritesItsElementWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleLeftOfAnAnd"] = ValueResult(
            nameof(K.TupleLeftOfAnAndKernel), 1,
            static (v, r, s) => K.LaunchTupleLeftOfAnAndKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleLeftOfAnAndWithMask"] = ValueResult(
            nameof(K.TupleLeftOfAnAndWithMaskKernel), 1,
            static (v, r, s) => K.LaunchTupleLeftOfAnAndWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleLeftOfACoalesce"] = ValueResult(
            nameof(K.TupleLeftOfACoalesceKernel), 13,
            static (v, r, s) => K.LaunchTupleLeftOfACoalesceKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleLeftOfACoalesceWithMask"] = ValueResult(
            nameof(K.TupleLeftOfACoalesceWithMaskKernel), 13,
            static (v, r, s) => K.LaunchTupleLeftOfACoalesceWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleThatASwitchSelectsOn"] = ValueResult(
            nameof(K.TupleThatASwitchSelectsOnKernel), 1,
            static (v, r, s) => K.LaunchTupleThatASwitchSelectsOnKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleThatASwitchSelectsOnWithMask"] = ValueResult(
            nameof(K.TupleThatASwitchSelectsOnWithMaskKernel), 1,
            static (v, r, s) => K.LaunchTupleThatASwitchSelectsOnWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleInAnArrayInitializer"] = ValueResult(
            nameof(K.TupleInAnArrayInitializerKernel), 133,
            static (v, r, s) => K.LaunchTupleInAnArrayInitializerKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["TupleInAnArrayInitializerWithMask"] = ValueResult(
            nameof(K.TupleInAnArrayInitializerWithMaskKernel), 133,
            static (v, r, s) => K.LaunchTupleInAnArrayInitializerWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["ArrayTargetBeforeAnElementThatTheSplitReads"] = ValueResult(
            nameof(K.ArrayTargetBeforeAnElementThatTheSplitReadsKernel), 7007,
            static (v, r, s) => K.LaunchArrayTargetBeforeAnElementThatTheSplitReadsKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["ArrayTargetBeforeAnElementThatTheSplitReadsWithMask"] = ValueResult(
            nameof(K.ArrayTargetBeforeAnElementThatTheSplitReadsWithMaskKernel), 7007,
            static (v, r, s) => K.LaunchArrayTargetBeforeAnElementThatTheSplitReadsWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetBeforeAnElementThatWrites"] = OutOfRangeResult<int>(
            nameof(K.OutOfRangeTargetBeforeAnElementThatWritesKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeTargetBeforeAnElementThatWritesKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetBeforeAnElementThatWritesWithMask"] = OutOfRangeResult<int>(
            nameof(K.OutOfRangeTargetBeforeAnElementThatWritesWithMaskKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeTargetBeforeAnElementThatWritesWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetBeforeAnElementThatThrows"] = OutOfRangeResult<int>(
            nameof(K.OutOfRangeTargetBeforeAnElementThatThrowsKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeTargetBeforeAnElementThatThrowsKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetBeforeAnElementThatThrowsWithMask"] = OutOfRangeResult<int>(
            nameof(K.OutOfRangeTargetBeforeAnElementThatThrowsWithMaskKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeTargetBeforeAnElementThatThrowsWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeFieldTargetBeforeAnElementThatWrites"] = OutOfRangeResult<SplitAssignmentCell>(
            nameof(K.OutOfRangeFieldTargetBeforeAnElementThatWritesKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeFieldTargetBeforeAnElementThatWritesKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeFieldTargetBeforeAnElementThatWritesWithMask"] = OutOfRangeResult<SplitAssignmentCell>(
            nameof(K.OutOfRangeFieldTargetBeforeAnElementThatWritesWithMaskKernel), 0,
            static (v, r, s) => K.LaunchOutOfRangeFieldTargetBeforeAnElementThatWritesWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetOfATupleAssignment"] = OutOfRangeResult<(int, int)>(
            nameof(K.OutOfRangeTargetOfATupleAssignmentKernel), 7,
            static (v, r, s) => K.LaunchOutOfRangeTargetOfATupleAssignmentKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["OutOfRangeTargetOfATupleAssignmentWithMask"] = OutOfRangeResult<(int, int)>(
            nameof(K.OutOfRangeTargetOfATupleAssignmentWithMaskKernel), 7,
            static (v, r, s) => K.LaunchOutOfRangeTargetOfATupleAssignmentWithMaskKernel(v, r,
                gridDimX: s.GridX, blockDimX: s.BlockX)),
        ["LiteralConvertedAsAWhole"] = ValueResult(
            nameof(K.LiteralConvertedAsAWholeKernel), 445,
            static (v, r, s) => K.LaunchLiteralConvertedAsAWholeKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["LiteralConvertedAsAWholeWithMask"] = ValueResult(
            nameof(K.LiteralConvertedAsAWholeWithMaskKernel), 445,
            static (v, r, s) => K.LaunchLiteralConvertedAsAWholeWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CheckedLiteralOverflows"] = Thrown<OverflowException>(
            nameof(K.CheckedLiteralOverflowsKernel),
            static (v, r, s) => K.LaunchCheckedLiteralOverflowsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CheckedLiteralOverflowsWithMask"] = Thrown<OverflowException>(
            nameof(K.CheckedLiteralOverflowsWithMaskKernel),
            static (v, r, s) => K.LaunchCheckedLiteralOverflowsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CheckedOperandWithALiteralOverflows"] = Thrown<OverflowException>(
            nameof(K.CheckedOperandWithALiteralOverflowsKernel),
            static (v, r, s) => K.LaunchCheckedOperandWithALiteralOverflowsKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CheckedOperandWithALiteralOverflowsWithMask"] = Thrown<OverflowException>(
            nameof(K.CheckedOperandWithALiteralOverflowsWithMaskKernel),
            static (v, r, s) => K.LaunchCheckedOperandWithALiteralOverflowsWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        // Only where every kernel runs on CPU stacks (#3150, see the kernels)
#if CURIUS_BOTH_STACKS
        ["UncheckedLiteralInACheckedBlock"] = ValueResult(
            nameof(K.UncheckedLiteralInACheckedBlockKernel), 1,
            static (v, r, s) => K.LaunchUncheckedLiteralInACheckedBlockKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["UncheckedLiteralInACheckedBlockWithMask"] = ValueResult(
            nameof(K.UncheckedLiteralInACheckedBlockWithMaskKernel), 1,
            static (v, r, s) => K.LaunchUncheckedLiteralInACheckedBlockWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["UncheckedElementInACheckedBlock"] = ValueResult(
            nameof(K.UncheckedElementInACheckedBlockKernel), 1,
            static (v, r, s) => K.LaunchUncheckedElementInACheckedBlockKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["UncheckedElementInACheckedBlockWithMask"] = ValueResult(
            nameof(K.UncheckedElementInACheckedBlockWithMaskKernel), 1,
            static (v, r, s) => K.LaunchUncheckedElementInACheckedBlockWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CastElementInACheckedBlock"] = ValueResult(
            nameof(K.CastElementInACheckedBlockKernel), 25,
            static (v, r, s) => K.LaunchCastElementInACheckedBlockKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["CastElementInACheckedBlockWithMask"] = ValueResult(
            nameof(K.CastElementInACheckedBlockWithMaskKernel), 25,
            static (v, r, s) => K.LaunchCastElementInACheckedBlockWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
#endif

        // An inline array element as a target, a split before a conditional element, and a tuple in the value of a ??=
        ["SplitElementBeforeAConditional"] = ValueResult(
            nameof(K.SplitElementBeforeAConditionalKernel), 57,
            static (v, r, s) => K.LaunchSplitElementBeforeAConditionalKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["SplitElementBeforeAConditionalWithMask"] = ValueResult(
            nameof(K.SplitElementBeforeAConditionalWithMaskKernel), 57,
            static (v, r, s) => K.LaunchSplitElementBeforeAConditionalWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InlineArrayTargetTheValueWrites"] = ValueResult(
            nameof(K.InlineArrayTargetTheValueWritesKernel), 7051,
            static (v, r, s) => K.LaunchInlineArrayTargetTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InlineArrayTargetTheValueWritesWithMask"] = ValueResult(
            nameof(K.InlineArrayTargetTheValueWritesWithMaskKernel), 7051,
            static (v, r, s) => K.LaunchInlineArrayTargetTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InlineArrayOfRefCallTheValueWrites"] = ValueResult(
            nameof(K.InlineArrayOfRefCallTheValueWritesKernel), 7051,
            static (v, r, s) => K.LaunchInlineArrayOfRefCallTheValueWritesKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["InlineArrayOfRefCallTheValueWritesWithMask"] = ValueResult(
            nameof(K.InlineArrayOfRefCallTheValueWritesWithMaskKernel), 7051,
            static (v, r, s) => K.LaunchInlineArrayOfRefCallTheValueWritesWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["TupleInACoalescedValue"] = CellResult(
            nameof(K.TupleInACoalescedValueKernel), 4252,
            static (v, r, s) => K.LaunchTupleInACoalescedValueKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["TupleInACoalescedValueWithMask"] = CellResult(
            nameof(K.TupleInACoalescedValueWithMaskKernel), 4252,
            static (v, r, s) => K.LaunchTupleInACoalescedValueWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),

        // A user-defined && or ||
        ["UserDefinedAndWritesIndex"] = TruthResult(
            nameof(K.UserDefinedAndWritesIndexKernel), 12001,
            static (v, r, s) => K.LaunchUserDefinedAndWritesIndexKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ["UserDefinedAndWritesIndexWithMask"] = TruthResult(
            nameof(K.UserDefinedAndWritesIndexWithMaskKernel), 12001,
            static (v, r, s) => K.LaunchUserDefinedAndWritesIndexWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
    };

    // Tuples that still give the value of the .NET 10 compiler, 676, on the managed path of a stack kernel without the
    // mask (#3134, The CPU paths disagree on a tuple local that a later element of the same deconstruction reassigns).
    // A build without stacks has no such kernels; the names stay for KnownDivergencesTests, and the test does not run
    internal static readonly DifferentialCase[] s_tuplesOnStacks =
    [
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
        ValueResult(
            nameof(K.NestedTargetsOfATupleFieldOnStacksKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleFieldOnStacksKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        TupleResult(
            nameof(K.NestedTargetsOfATupleArrayElementOnStacksKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleArrayElementOnStacksKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ValueResult(
            nameof(K.NestedTargetsOfATupleSpanElementOnStacksKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleSpanElementOnStacksKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        ValueResult(
            nameof(K.NestedTargetsOfATupleRefLocalOnStacksKernel), 456,
            static (v, r, s) => K.LaunchNestedTargetsOfATupleRefLocalOnStacksKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
#else
        ValueResult("NestedTargetsOfATupleFieldOnStacksKernel", 456, NotBuiltWithoutStacks),
        ValueResult("NestedTargetsOfATupleArrayElementOnStacksKernel", 456, NotBuiltWithoutStacks),
        ValueResult("NestedTargetsOfATupleSpanElementOnStacksKernel", 456, NotBuiltWithoutStacks),
        ValueResult("NestedTargetsOfATupleRefLocalOnStacksKernel", 456, NotBuiltWithoutStacks),
#endif
    ];

    // Two operands throw, and C# reports the one that it evaluates first. KnownDivergences.yaml lists the native path
    // under #2783: MSVC, g++ and clang-cl evaluate the arguments of the call right to left
    internal static readonly DifferentialCase[] s_twoOperandsThrow =
    [
        Thrown<DivideByZeroException>(
            nameof(K.EarlierDivisionThrowsBeforeAnElementKernel),
            static (v, r, s) => K.LaunchEarlierDivisionThrowsBeforeAnElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        Thrown<DivideByZeroException>(
            nameof(K.EarlierDivisionThrowsBeforeAnElementWithMaskKernel),
            static (v, r, s) => K.LaunchEarlierDivisionThrowsBeforeAnElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        Thrown<OverflowException>(
            nameof(K.EarlierOverflowThrowsBeforeAnElementKernel),
            static (v, r, s) => K.LaunchEarlierOverflowThrowsBeforeAnElementKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
        Thrown<OverflowException>(
            nameof(K.EarlierOverflowThrowsBeforeAnElementWithMaskKernel),
            static (v, r, s) => K.LaunchEarlierOverflowThrowsBeforeAnElementWithMaskKernel(v, r, gridDimX: s.GridX,
                blockDimX: s.BlockX)),
    ];

    // The same value on the managed path of every model, as no split takes the deconstruction apart (#3134)
    internal static readonly DifferentialCase s_tupleWithoutASplit = ValueResult(
        nameof(K.NestedTargetsOfATupleLocalWithoutASplitKernel), 456,
        static (v, r, s) => K.LaunchNestedTargetsOfATupleLocalWithoutASplitKernel(v, r, gridDimX: s.GridX,
            blockDimX: s.BlockX));

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void Kernel_OperandsBeforeASplitOfAnAssignment_AreEvaluatedBeforeIt(string kernel) =>
        DifferentialRunner.Run(s_cases[kernel]);

    // KnownDivergences.yaml lists the managed path of these kernels under #3134; the entry must go once it gives 456
    [SkippableFact]
    public void NestedTargets_LaterElementAssignsATupleWithoutASplit_ReadTheTupleFirst() =>
        DifferentialRunner.Run(s_tupleWithoutASplit);

    public static TheoryData<int> TwoOperandsThrow => new(Enumerable.Range(0, s_twoOperandsThrow.Length));

    [SkippableTheory]
    [MemberData(nameof(TwoOperandsThrow))]
    public void Kernel_TwoOperandsBeforeASplitThrow_ThrowsTheOneEvaluatedFirst(int index) =>
        DifferentialRunner.Run(s_twoOperandsThrow[index]);

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    public static TheoryData<int> TuplesOnStacks => new(Enumerable.Range(0, s_tuplesOnStacks.Length));

    [SkippableTheory]
    [MemberData(nameof(TuplesOnStacks))]
    public void NestedTargets_LaterElementAssignsATupleOnStacks_ReadTheTupleFirst(int index) =>
        DifferentialRunner.Run(s_tuplesOnStacks[index]);
#else
    private static void NotBuiltWithoutStacks(int[] values, int[] result, LaunchShape shape) =>
        throw new InvalidOperationException("The kernel is built only where kernels run on CPU stacks.");
#endif

    // A kernel that gets a zeroed buffer of two elements per thread and writes one number per thread
    private static DifferentialCase ValueResult(string kernel, int expected,
        Action<int[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    // Adds what the kernel left in the first span, which a kernel that replaces its span cannot read back
    private static DifferentialCase SpanResult(string kernel, int expected, Action<int[], int[], LaunchShape> launch) =>
        ValueResult(kernel, expected, (v, r, s) =>
        {
            launch(v, r, s);
            for (var i = 0; i < r.Length; i++)
            {
                r[i] = r[i] * 10 + v[i];
            }
        });

    // A kernel whose threads share the variable that it writes
    private static DifferentialCase OneThreadSpanResult(string kernel, int expected,
        Action<int[], int[], LaunchShape> launch) =>
        SpanResult(kernel, expected, launch) with { Shape = LaunchShape.ForRows(1, blockX: 1) };

    // A kernel that throws on the CPU paths, where the exception reaches the caller
    private static DifferentialCase Thrown<TException>(string kernel, Action<int[], int[], LaunchShape> launch)
        where TException : Exception =>
        ValueResult(kernel, 0, launch) with
        {
            Reference = null,
            ExpectedException = static (_, _) => ExceptionPolicy.Expect<TException>(),
        };

    // A kernel that selects a target past its first array, with what the result holds after the exception: on the
    // managed path only, as the native and CUDA code would write past the array
    private static DifferentialCase OutOfRangeResult<T>(string kernel, int expected,
        Action<T[], int[], LaunchShape> launch) =>
        Result<T>(kernel, expected, (v, r, s) => Assert.Throws<IndexOutOfRangeException>(() => launch(v, r, s))) with
        {
            SkippedPaths = new Dictionary<DiffPath, string>
            {
                [DiffPath.Native] = "#718 (an array element out of range is written past the array on native)",
                [DiffPath.Cuda] = "#718 (an array element out of range is written past the array on release CUDA)",
            },
        };

    private static DifferentialCase CellResult(string kernel, int expected,
        Action<SplitAssignmentCell[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

    private static DifferentialCase TupleResult(string kernel, int expected,
        Action<(int, int)[], int[], LaunchShape> launch) => Result(kernel, expected, launch);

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

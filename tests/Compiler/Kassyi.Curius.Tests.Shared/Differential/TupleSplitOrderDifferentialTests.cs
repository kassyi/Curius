#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.TupleSplitOrderDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The elements of a tuple literal around or before a call that splits, and the operands left of a split written in
/// parentheses, on the CPU paths and CUDA. The reference is the C# of each thread with every split replaced by what it
/// returns.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class TupleSplitOrderDifferentialTests
{
    private const int Rows = 32;

    // The C# of one thread; start holds the values of data before the launch
    private delegate void ThreadModel(int[] data, int[] other, int[] start, int t);

    // The cases by the name of the test, each a kernel and the C# of one thread of it
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["Declaration"] = Case(nameof(K.DeclarationKernel),
            static (a, b) => K.LaunchDeclarationKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Declaration),
        ["DeclarationWithMask"] = Case(nameof(K.DeclarationWithMaskKernel),
            static (a, b) => K.LaunchDeclarationWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Declaration),
        ["DeclarationOnStateMachine"] = Case(nameof(K.DeclarationOnStateMachineKernel),
            static (a, b) => K.LaunchDeclarationOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Declaration),
        ["TwoDeclarators"] = Case(nameof(K.TwoDeclaratorsKernel),
            static (a, b) => K.LaunchTwoDeclaratorsKernel(a, b, gridDimX: 1, blockDimX: Rows),
            TwoDeclarators),
        ["TwoDeclaratorsWithMask"] = Case(nameof(K.TwoDeclaratorsWithMaskKernel),
            static (a, b) => K.LaunchTwoDeclaratorsWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            TwoDeclarators),
        ["TwoDeclaratorsOnStateMachine"] = Case(nameof(K.TwoDeclaratorsOnStateMachineKernel),
            static (a, b) => K.LaunchTwoDeclaratorsOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            TwoDeclarators),
        ["RightOperand"] = Case(nameof(K.RightOperandKernel),
            static (a, b) => K.LaunchRightOperandKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperand),
        ["RightOperandWithMask"] = Case(nameof(K.RightOperandWithMaskKernel),
            static (a, b) => K.LaunchRightOperandWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperand),
        ["RightOperandOnStateMachine"] = Case(nameof(K.RightOperandOnStateMachineKernel),
            static (a, b) => K.LaunchRightOperandOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperand),
        ["RightOperandConditional"] = Case(nameof(K.RightOperandConditionalKernel),
            static (a, b) => K.LaunchRightOperandConditionalKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperandConditional),
        ["RightOperandConditionalWithMask"] = Case(nameof(K.RightOperandConditionalWithMaskKernel),
            static (a, b) => K.LaunchRightOperandConditionalWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperandConditional),
        ["RightOperandConditionalOnStateMachine"] = Case(nameof(K.RightOperandConditionalOnStateMachineKernel),
            static (a, b) => K.LaunchRightOperandConditionalOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            RightOperandConditional),
        ["CompoundValue"] = Case(nameof(K.CompoundValueKernel),
            static (a, b) => K.LaunchCompoundValueKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CompoundValue),
        ["CompoundValueWithMask"] = Case(nameof(K.CompoundValueWithMaskKernel),
            static (a, b) => K.LaunchCompoundValueWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CompoundValue),
        ["CompoundValueOnStateMachine"] = Case(nameof(K.CompoundValueOnStateMachineKernel),
            static (a, b) => K.LaunchCompoundValueOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CompoundValue),
        ["Argument"] = Case(nameof(K.ArgumentKernel),
            static (a, b) => K.LaunchArgumentKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Argument),
        ["ArgumentWithMask"] = Case(nameof(K.ArgumentWithMaskKernel),
            static (a, b) => K.LaunchArgumentWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Argument),
        ["ArgumentOnStateMachine"] = Case(nameof(K.ArgumentOnStateMachineKernel),
            static (a, b) => K.LaunchArgumentOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Argument),
        ["BeforeASplit"] = Case(nameof(K.BeforeASplitKernel),
            static (a, b) => K.LaunchBeforeASplitKernel(a, b, gridDimX: 1, blockDimX: Rows),
            BeforeASplit),
        ["BeforeASplitWithMask"] = Case(nameof(K.BeforeASplitWithMaskKernel),
            static (a, b) => K.LaunchBeforeASplitWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            BeforeASplit),
        ["BeforeASplitOnStateMachine"] = Case(nameof(K.BeforeASplitOnStateMachineKernel),
            static (a, b) => K.LaunchBeforeASplitOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            BeforeASplit),
        ["AssignsBeforeASplit"] = Case(nameof(K.AssignsBeforeASplitKernel),
            static (a, b) => K.LaunchAssignsBeforeASplitKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AssignsBeforeASplit),
        ["AssignsBeforeASplitWithMask"] = Case(nameof(K.AssignsBeforeASplitWithMaskKernel),
            static (a, b) => K.LaunchAssignsBeforeASplitWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AssignsBeforeASplit),
        ["AssignsBeforeASplitOnStateMachine"] = Case(nameof(K.AssignsBeforeASplitOnStateMachineKernel),
            static (a, b) => K.LaunchAssignsBeforeASplitOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AssignsBeforeASplit),
        ["SplitsBeforeASplit"] = Case(nameof(K.SplitsBeforeASplitKernel),
            static (a, b) => K.LaunchSplitsBeforeASplitKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SplitsBeforeASplit),
        ["SplitsBeforeASplitWithMask"] = Case(nameof(K.SplitsBeforeASplitWithMaskKernel),
            static (a, b) => K.LaunchSplitsBeforeASplitWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SplitsBeforeASplit),
        ["SplitsBeforeASplitOnStateMachine"] = Case(nameof(K.SplitsBeforeASplitOnStateMachineKernel),
            static (a, b) => K.LaunchSplitsBeforeASplitOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SplitsBeforeASplit),
        ["Branch"] = Case(nameof(K.BranchKernel),
            static (a, b) => K.LaunchBranchKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Branch),
        ["BranchWithMask"] = Case(nameof(K.BranchWithMaskKernel),
            static (a, b) => K.LaunchBranchWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Branch),
        ["BranchOnStateMachine"] = Case(nameof(K.BranchOnStateMachineKernel),
            static (a, b) => K.LaunchBranchOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Branch),
        ["Nested"] = Case(nameof(K.NestedKernel),
            static (a, b) => K.LaunchNestedKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Nested),
        ["NestedWithMask"] = Case(nameof(K.NestedWithMaskKernel),
            static (a, b) => K.LaunchNestedWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Nested),
        ["NestedOnStateMachine"] = Case(nameof(K.NestedOnStateMachineKernel),
            static (a, b) => K.LaunchNestedOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Nested),
        ["NestedSplit"] = Case(nameof(K.NestedSplitKernel),
            static (a, b) => K.LaunchNestedSplitKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NestedSplit),
        ["NestedSplitWithMask"] = Case(nameof(K.NestedSplitWithMaskKernel),
            static (a, b) => K.LaunchNestedSplitWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NestedSplit),
        ["NestedSplitOnStateMachine"] = Case(nameof(K.NestedSplitOnStateMachineKernel),
            static (a, b) => K.LaunchNestedSplitOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NestedSplit),
        ["NineElements"] = Case(nameof(K.NineElementsKernel),
            static (a, b) => K.LaunchNineElementsKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NineElements),
        ["NineElementsWithMask"] = Case(nameof(K.NineElementsWithMaskKernel),
            static (a, b) => K.LaunchNineElementsWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NineElements),
        ["NineElementsOnStateMachine"] = Case(nameof(K.NineElementsOnStateMachineKernel),
            static (a, b) => K.LaunchNineElementsOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            NineElements),
        ["SameVariableTwice"] = Case(nameof(K.SameVariableTwiceKernel),
            static (a, b) => K.LaunchSameVariableTwiceKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SameVariableTwice),
        ["SameVariableTwiceWithMask"] = Case(nameof(K.SameVariableTwiceWithMaskKernel),
            static (a, b) => K.LaunchSameVariableTwiceWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SameVariableTwice),
        ["SameVariableTwiceOnStateMachine"] = Case(nameof(K.SameVariableTwiceOnStateMachineKernel),
            static (a, b) => K.LaunchSameVariableTwiceOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            SameVariableTwice),
        ["Widened"] = Case(nameof(K.WidenedKernel),
            static (a, b) => K.LaunchWidenedKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Widened),
        ["WidenedWithMask"] = Case(nameof(K.WidenedWithMaskKernel),
            static (a, b) => K.LaunchWidenedWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Widened),
        ["WidenedOnStateMachine"] = Case(nameof(K.WidenedOnStateMachineKernel),
            static (a, b) => K.LaunchWidenedOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Widened),
        ["AndAlso"] = Case(nameof(K.AndAlsoKernel),
            static (a, b) => K.LaunchAndAlsoKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AndAlso),
        ["AndAlsoWithMask"] = Case(nameof(K.AndAlsoWithMaskKernel),
            static (a, b) => K.LaunchAndAlsoWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AndAlso),
        ["AndAlsoOnStateMachine"] = Case(nameof(K.AndAlsoOnStateMachineKernel),
            static (a, b) => K.LaunchAndAlsoOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            AndAlso),
        ["Field"] = Case(nameof(K.FieldKernel),
            static (a, b) => K.LaunchFieldKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Field),
        ["FieldWithMask"] = Case(nameof(K.FieldWithMaskKernel),
            static (a, b) => K.LaunchFieldWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Field),
        ["FieldOnStateMachine"] = Case(nameof(K.FieldOnStateMachineKernel),
            static (a, b) => K.LaunchFieldOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Field),
        ["Returned"] = Case(nameof(K.ReturnedKernel),
            static (a, b) => K.LaunchReturnedKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Returned),
        ["ReturnedWithMask"] = Case(nameof(K.ReturnedWithMaskKernel),
            static (a, b) => K.LaunchReturnedWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Returned),
        ["ReturnedOnStateMachine"] = Case(nameof(K.ReturnedOnStateMachineKernel),
            static (a, b) => K.LaunchReturnedOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            Returned),
        ["ElementOfAnotherThread"] = Case(nameof(K.ElementOfAnotherThreadKernel),
            static (a, b) => K.LaunchElementOfAnotherThreadKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ElementOfAnotherThread),
        ["ElementOfAnotherThreadWithMask"] = Case(nameof(K.ElementOfAnotherThreadWithMaskKernel),
            static (a, b) => K.LaunchElementOfAnotherThreadWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ElementOfAnotherThread),
        ["ElementOfAnotherThreadOnStateMachine"] = Case(nameof(K.ElementOfAnotherThreadOnStateMachineKernel),
            static (a, b) => K.LaunchElementOfAnotherThreadOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ElementOfAnotherThread),
        ["CastToNarrower"] = Case(nameof(K.CastToNarrowerKernel),
            static (a, b) => K.LaunchCastToNarrowerKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNarrower),
        ["CastToNarrowerWithMask"] = Case(nameof(K.CastToNarrowerWithMaskKernel),
            static (a, b) => K.LaunchCastToNarrowerWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNarrower),
        ["CastToNarrowerOnStateMachine"] = Case(nameof(K.CastToNarrowerOnStateMachineKernel),
            static (a, b) => K.LaunchCastToNarrowerOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNarrower),
        ["CastFromFloat"] = Case(nameof(K.CastFromFloatKernel),
            static (a, b) => K.LaunchCastFromFloatKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastFromFloat),
        ["CastFromFloatWithMask"] = Case(nameof(K.CastFromFloatWithMaskKernel),
            static (a, b) => K.LaunchCastFromFloatWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastFromFloat),
        ["CastFromFloatOnStateMachine"] = Case(nameof(K.CastFromFloatOnStateMachineKernel),
            static (a, b) => K.LaunchCastFromFloatOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastFromFloat),
        ["CheckedCastToWider"] = Case(nameof(K.CheckedCastToWiderKernel),
            static (a, b) => K.LaunchCheckedCastToWiderKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedCastToWider),
        ["CheckedCastToWiderWithMask"] = Case(nameof(K.CheckedCastToWiderWithMaskKernel),
            static (a, b) => K.LaunchCheckedCastToWiderWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedCastToWider),
        ["CheckedCastToWiderOnStateMachine"] = Case(nameof(K.CheckedCastToWiderOnStateMachineKernel),
            static (a, b) => K.LaunchCheckedCastToWiderOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedCastToWider),
        ["CastToNullable"] = Case(nameof(K.CastToNullableKernel),
            static (a, b) => K.LaunchCastToNullableKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNullable),
        ["CastToNullableWithMask"] = Case(nameof(K.CastToNullableWithMaskKernel),
            static (a, b) => K.LaunchCastToNullableWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNullable),
        ["CastToNullableOnStateMachine"] = Case(nameof(K.CastToNullableOnStateMachineKernel),
            static (a, b) => K.LaunchCastToNullableOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastToNullable),
        ["CastBetweenNullables"] = Case(nameof(K.CastBetweenNullablesKernel),
            static (a, b) => K.LaunchCastBetweenNullablesKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastBetweenNullables),
        ["CastBetweenNullablesWithMask"] = Case(nameof(K.CastBetweenNullablesWithMaskKernel),
            static (a, b) => K.LaunchCastBetweenNullablesWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastBetweenNullables),
        ["CastBetweenNullablesOnStateMachine"] = Case(nameof(K.CastBetweenNullablesOnStateMachineKernel),
            static (a, b) => K.LaunchCastBetweenNullablesOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastBetweenNullables),
        ["CastNestedLiteral"] = Case(nameof(K.CastNestedLiteralKernel),
            static (a, b) => K.LaunchCastNestedLiteralKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastNestedLiteral),
        ["CastNestedLiteralWithMask"] = Case(nameof(K.CastNestedLiteralWithMaskKernel),
            static (a, b) => K.LaunchCastNestedLiteralWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastNestedLiteral),
        ["CastNestedLiteralOnStateMachine"] = Case(nameof(K.CastNestedLiteralOnStateMachineKernel),
            static (a, b) => K.LaunchCastNestedLiteralOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CastNestedLiteral),
        ["ParenthesizedElement"] = Case(nameof(K.ParenthesizedElementKernel),
            static (a, b) => K.LaunchParenthesizedElementKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedElement),
        ["ParenthesizedElementWithMask"] = Case(nameof(K.ParenthesizedElementWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedElementWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedElement),
        ["ParenthesizedElementOnStateMachine"] = Case(nameof(K.ParenthesizedElementOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedElementOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedElement),
        ["ParenthesizedArgument"] = Case(nameof(K.ParenthesizedArgumentKernel),
            static (a, b) => K.LaunchParenthesizedArgumentKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedArgument),
        ["ParenthesizedArgumentWithMask"] = Case(nameof(K.ParenthesizedArgumentWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedArgumentWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedArgument),
        ["ParenthesizedArgumentOnStateMachine"] = Case(nameof(K.ParenthesizedArgumentOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedArgumentOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedArgument),
        ["ParenthesizedTwice"] = Case(nameof(K.ParenthesizedTwiceKernel),
            static (a, b) => K.LaunchParenthesizedTwiceKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedTwice),
        ["ParenthesizedTwiceWithMask"] = Case(nameof(K.ParenthesizedTwiceWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedTwiceWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedTwice),
        ["ParenthesizedTwiceOnStateMachine"] = Case(nameof(K.ParenthesizedTwiceOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedTwiceOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedTwice),
        ["ParenthesizedOperand"] = Case(nameof(K.ParenthesizedOperandKernel),
            static (a, b) => K.LaunchParenthesizedOperandKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOperand),
        ["ParenthesizedOperandWithMask"] = Case(nameof(K.ParenthesizedOperandWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedOperandWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOperand),
        ["ParenthesizedOperandOnStateMachine"] = Case(nameof(K.ParenthesizedOperandOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedOperandOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOperand),
        ["ParenthesizedCast"] = Case(nameof(K.ParenthesizedCastKernel),
            static (a, b) => K.LaunchParenthesizedCastKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedCast),
        ["ParenthesizedCastWithMask"] = Case(nameof(K.ParenthesizedCastWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedCastWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedCast),
        ["ParenthesizedCastOnStateMachine"] = Case(nameof(K.ParenthesizedCastOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedCastOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedCast),
        ["ParenthesizedChecked"] = Case(nameof(K.ParenthesizedCheckedKernel),
            static (a, b) => K.LaunchParenthesizedCheckedKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedChecked),
        ["ParenthesizedCheckedWithMask"] = Case(nameof(K.ParenthesizedCheckedWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedCheckedWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedChecked),
        ["ParenthesizedCheckedOnStateMachine"] = Case(nameof(K.ParenthesizedCheckedOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedCheckedOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedChecked),
        ["CheckedBesideArithmetic"] = Case(nameof(K.CheckedBesideArithmeticKernel),
            static (a, b) => K.LaunchCheckedBesideArithmeticKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedBesideArithmetic),
        ["CheckedBesideArithmeticWithMask"] = Case(nameof(K.CheckedBesideArithmeticWithMaskKernel),
            static (a, b) => K.LaunchCheckedBesideArithmeticWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedBesideArithmetic),
        ["CheckedBesideArithmeticOnStateMachine"] = Case(nameof(K.CheckedBesideArithmeticOnStateMachineKernel),
            static (a, b) => K.LaunchCheckedBesideArithmeticOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            CheckedBesideArithmetic),
        ["ParenthesizedOut"] = Case(nameof(K.ParenthesizedOutKernel),
            static (a, b) => K.LaunchParenthesizedOutKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOut),
        ["ParenthesizedOutWithMask"] = Case(nameof(K.ParenthesizedOutWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedOutWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOut),
        ["ParenthesizedOutOnStateMachine"] = Case(nameof(K.ParenthesizedOutOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedOutOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedOut),
        ["ParenthesizedBranch"] = Case(nameof(K.ParenthesizedBranchKernel),
            static (a, b) => K.LaunchParenthesizedBranchKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedBranch),
        ["ParenthesizedBranchWithMask"] = Case(nameof(K.ParenthesizedBranchWithMaskKernel),
            static (a, b) => K.LaunchParenthesizedBranchWithMaskKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedBranch),
        ["ParenthesizedBranchOnStateMachine"] = Case(nameof(K.ParenthesizedBranchOnStateMachineKernel),
            static (a, b) => K.LaunchParenthesizedBranchOnStateMachineKernel(a, b, gridDimX: 1, blockDimX: Rows),
            ParenthesizedBranch),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    // mutant: IrExpressionBuilder builds no IrTuple (the literal is opaque)
    // mutant: IrOperandLists lists the elements of an IrTuple from right to left
    // mutant: IrLoweredSyntaxPrinter copies the parentheses to the temporary of a call that splits
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_OperandsAroundASplit_AreEvaluatedFromLeftToRight(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], int[]> launch, ThreadModel thread) =>
        new($"{nameof(TupleSplitOrderDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0, 1],
            Inputs = static (rng, shape) => new DiffBuffers()
                .In("data", Small(rng, shape.Rows, 1))
                .In("other", Small(rng, shape.Rows, 2)),
            Launch = (buffers, _) => launch(buffers.Get<int>("data"), buffers.Get<int>("other")),
            Reference = (buffers, shape) =>
            {
                var data = buffers.Get<int>("data");
                int[] start = [.. data];
                for (var t = 0; t < shape.Rows; t++)
                {
                    thread(data, buffers.Get<int>("other"), start, t);
                }
            },
        };

    // A shuffle that reads the lane of the thread itself
    private static int Own(int value) => value;

    private static int WriteAndWait(int[] data, int t)
    {
        data[t] = 999;
        return 12;
    }

    private static int Raise(ref int value) => value += 9;

    private static int RaiseOut(ref int value, out int twice)
    {
        value += 9;
        twice = value * 2;
        return value;
    }

    private static (int, int) ReturnPair(int[] data, int t) => (data[t], WriteAndWait(data, t));

    // Small values, so that no sum of the short kernels overflows
    private static int[] Small(DiffRandom rng, int length, int salt) =>
        Enumerable.Range(0, length).Select(i => (rng.Seed * 31 + i * 7 + salt) % 1000).ToArray();

    private static void Declaration(int[] data, int[] other, int[] start, int t)
    {
        (int, int) u = (data[t], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    private static void TwoDeclarators(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        (int, int) w = (p, 2), u = (p, Own(p = 3));
        data[t] = u.Item1 * 100 + u.Item2 * 10 + w.Item1;
    }

    private static void RightOperand(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = data[t] + K.Join((p, WriteAndWait(data, t)));
        data[t] = r;
    }

    private static void RightOperandConditional(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = p + K.Join((p, t >= 0 ? Own(p = 3) : 0));
        data[t] = r;
    }

    private static void CompoundValue(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int i = t;
        other[i] += K.Join((p, Own(i = 0) + 7));
        data[t] = i;
    }

    private static void Argument(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, K.Join((p, Own(p = 3))));
        data[t] = r;
    }

    private static void BeforeASplit(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.WeighNullable((p, null), Own(p = 3));
        data[t] = r;
    }

    private static void AssignsBeforeASplit(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.WeighPair((p, p = 5), Own(p = 3)) * 10 + p;
        data[t] = r;
    }

    private static void SplitsBeforeASplit(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.WeighPair((p, Own(p = 4)), Own(p = 3));
        data[t] = r;
    }

    private static void Branch(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = t >= 0 ? (p, Own(p = 3)) : (0, 0);
        data[t] = u.Item1 * 10 + u.Item2;
    }

    private static void Nested(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int q = 2;
        var u = ((p, q), Own(p = 3));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    private static void NestedSplit(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = ((p, Own(p = 3)), p);
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    private static void NineElements(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int q = 2;
        var u = (p, 1, 2, 3, 4, 5, 6, q, Own(p = 3));
        data[t] = u.Item1 * 100 + u.Item8 * 10 + u.Item9;
    }

    private static void SameVariableTwice(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = (p, Own(p = 3), p);
        data[t] = u.Item1 * 100 + u.Item2 * 10 + u.Item3;
    }

    private static void Widened(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        (long, long) u = (p, Own(p = 3));
        data[t] = (int)(u.Item1 * 10 + u.Item2);
    }

    private static void AndAlso(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = (p, p == 1 && Own(p = 3) == 3);
        data[t] = u.Item1 * 10 + (u.Item2 ? 1 : 0) + p;
    }

    private static void Field(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = (p, Own(p = 3)).Item1 * 10 + p;
        data[t] = r;
    }

    private static void Returned(int[] data, int[] other, int[] start, int t)
    {
        var u = ReturnPair(data, t);
        data[t] = u.Item1 * 3 + u.Item2;
    }

    private static void ElementOfAnotherThread(int[] data, int[] other, int[] start, int t)
    {
        var u = (start[t ^ 1], WriteAndWait(data, t));
        data[t] = u.Item1 * 3 + u.Item2;
    }

    private static void CastToNarrower(int[] data, int[] other, int[] start, int t)
    {
        int big = 300 + t;
        var u = ((byte, byte))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    private static void CastFromFloat(int[] data, int[] other, int[] start, int t)
    {
        float f = 2.75f + t;
        var u = ((int, int))(f, (f = 5) + WriteAndWait(data, t));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    private static void CheckedCastToWider(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = checked(((long, long))(p, (p = 5) + WriteAndWait(data, t)));
        data[t] = (int)(u.Item1 * 100 + u.Item2);
    }

    private static void CastToNullable(int[] data, int[] other, int[] start, int t)
    {
        int big = 300 + t;
        var u = ((byte?, int))(big, (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    private static void CastBetweenNullables(int[] data, int[] other, int[] start, int t)
    {
        int? some = 300 + t;
        var u = ((byte?, int))(some, (some = 5).GetValueOrDefault() + WriteAndWait(data, t));
        data[t] = u.Item1.GetValueOrDefault() * 100 + u.Item2;
    }

    private static void CastNestedLiteral(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int big = 300 + t;
        var u = (((byte, byte), int))((big, p), (big = 5) + WriteAndWait(data, t));
        data[t] = u.Item1.Item1 * 100 + u.Item1.Item2 * 10 + u.Item2;
    }

    private static void ParenthesizedElement(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        var u = ((p), (Raise(ref p)));
        data[t] = u.Item1 * 100 + u.Item2;
    }

    private static void ParenthesizedArgument(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, (Raise(ref p)));
        data[t] = r;
    }

    private static void ParenthesizedTwice(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, ((Raise(ref p))));
        data[t] = r;
    }

    private static void ParenthesizedOperand(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = p * 100 + (Raise(ref p));
        data[t] = r;
    }

    private static void ParenthesizedCast(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, (int)(long)(Raise(ref p)));
        data[t] = r;
    }

    private static void ParenthesizedChecked(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, checked((Raise(ref p))));
        data[t] = r;
    }

    private static void CheckedBesideArithmetic(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p * 2, checked(K.Weigh(p, Raise(ref p))));
        data[t] = r;
    }

    private static void ParenthesizedOut(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, (RaiseOut(ref p, out int w))) * 100 + w;
        data[t] = r;
    }

    private static void ParenthesizedBranch(int[] data, int[] other, int[] start, int t)
    {
        int p = 1;
        int r = K.Weigh(p, t >= 0 ? (Raise(ref p)) : 0);
        data[t] = r;
    }
}

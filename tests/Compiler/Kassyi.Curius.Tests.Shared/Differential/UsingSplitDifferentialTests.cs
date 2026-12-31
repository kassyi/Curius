#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A <c>using</c> whose initializer holds a split point evaluates its initializers and disposes its resources in the
/// order of C#, on every path.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class UsingSplitDifferentialTests
{
    private const int Lanes = 32;

    private delegate void Kernel(long[] log, int[] ones);

    private delegate void Lane(int t, long[] log, int[] ones);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_StatementLaterInitializerWaits_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchStatementLaterInitializerWaitsKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.StatementLaterInitializerWaits);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationLaterInitializerWaits_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationLaterInitializerWaitsKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationLaterInitializerWaits);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationInCheckedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationInCheckedBlockKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationInCheckedBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationInUncheckedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationInUncheckedBlockKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationInUncheckedBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationAfterBarrierInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationAfterBarrierInBlockKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationAfterBarrierInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationInLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationInLoopKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationInLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationInBranch_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationInBranchKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationInBranch);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationInSwitchSection_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationInSwitchSectionKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationInSwitchSection);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ThreeVariables_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchThreeVariablesKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ThreeVariables);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_JumpsOutOfScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchJumpsOutOfScopeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.JumpsOutOfScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ReturnInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchReturnInScopeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ReturnInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ArgumentBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchArgumentBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ArgumentBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ExpressionWaits_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchExpressionWaitsKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ExpressionWaits);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ExpressionShuffles_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchExpressionShufflesKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ExpressionShuffles);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ExpressionInLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchExpressionInLoopKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ExpressionInLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ExpressionDeclaresVariable_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchExpressionDeclaresVariableKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ExpressionDeclaresVariable);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutVariables_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutVariablesKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutVariables);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DiscardedOutArguments_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDiscardedOutArgumentsKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DiscardedOutArguments);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutArgumentNamedUnderscore_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutArgumentNamedUnderscoreKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutArgumentNamedUnderscore);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeviceFunctionScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeviceFunctionScopeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeviceFunctionScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LabeledDeclarationBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchLabeledDeclarationBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.LabeledDeclarationBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ExplicitDispose_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchExplicitDisposeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ExplicitDispose);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ActiveMaskBefore_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchActiveMaskBeforeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ActiveMaskBefore);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForEachBody_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchForEachBodyKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ForEachBody);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForEachBodyJumpsToState_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchForEachBodyJumpsToStateKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ForEachBodyJumpsToState);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForEachBodyJumpsToCase_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchForEachBodyJumpsToCaseKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ForEachBodyJumpsToCase);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutVariableOfEarlierInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutVariableOfEarlierInitializerKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutVariableOfEarlierInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclarationWithSwitchExpression_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchDeclarationWithSwitchExpressionKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.DeclarationWithSwitchExpression);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_EffectBeforeWaitInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchEffectBeforeWaitInBlockKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.EffectBeforeWaitInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_EffectBeforeWaitInCheckedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchEffectBeforeWaitInCheckedBlockKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.EffectBeforeWaitInCheckedBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_EffectBeforeWaitInLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchEffectBeforeWaitInLoopKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.EffectBeforeWaitInLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_CheckedOperandWaits_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchCheckedOperandWaitsKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.CheckedOperandWaits);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ConversionBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchConversionBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ConversionBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_PatternBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchPatternBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.PatternBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_EffectBeforeWaitUnderLabel_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchEffectBeforeWaitUnderLabelKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.EffectBeforeWaitUnderLabel);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutVariableAcrossWaitUnderLabel_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutVariableAcrossWaitUnderLabelKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutVariableAcrossWaitUnderLabel);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutVariableAcrossWaitInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutVariableAcrossWaitInBlockKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutVariableAcrossWaitInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OutVariableAcrossWaitInSection_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOutVariableAcrossWaitInSectionKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OutVariableAcrossWaitInSection);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_StatementInNullableSwitch_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchStatementInNullableSwitchKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.StatementInNullableSwitch);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SameNameOfTwoTypes_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchSameNameOfTwoTypesKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.SameNameOfTwoTypes);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForEachBodyJumpsToCaseWithoutWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchForEachBodyJumpsToCaseWithoutWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ForEachBodyJumpsToCaseWithoutWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_StatementAfterScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchStatementAfterScopeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.StatementAfterScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_StatementInCallee_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchStatementInCalleeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.StatementInCallee);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ScopeInCallee_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchScopeInCalleeKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ScopeInCallee);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_AssignmentBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchAssignmentBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.AssignmentBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SetterBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchSetterBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.SetterBeforeWait);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ConstructorBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchConstructorBeforeWaitKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ConstructorBeforeWait);

    // mutant: UsingSplitOrder.IsProven without RunsMemberBeforeSplit -> the wait runs before the setter
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SetterInLaterInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchSetterInLaterInitializerKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.SetterInLaterInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ConstructorInLaterInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchConstructorInLaterInitializerKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ConstructorInLaterInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OperandsWithoutEffectOnStateMachine_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOperandsWithoutEffectOnStateMachineKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OperandsWithoutEffectOnStateMachine);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FilledBeforeWaitOnStateMachine_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchFilledBeforeWaitOnStateMachineKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.FilledBeforeWaitOnStateMachine);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FilledBeforeShuffleOnStateMachine_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchFilledBeforeShuffleOnStateMachineKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.FilledBeforeShuffleOnStateMachine);

    // mutant: the check of ReadsPatternVariableAtSplit in IrSplitLoweringPass.Lower removed -> CS0103
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_PatternInFirstWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchPatternInFirstWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.PatternInFirstWait);

    // mutant: the effects of the left operand not added to the wait in UsingSplitOrder.IsOrdered -> k is read after ++k
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LeftOperandMovedWithWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchLeftOperandMovedWithWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.LeftOperandMovedWithWait);

    // mutant: the effects of the condition not added to the wait in UsingSplitOrder.IsOrdered -> k is read after k++
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ConditionMovedWithWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchConditionMovedWithWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ConditionMovedWithWait);

    // mutant: UsingSplitOrder.HoldsPlainReads true for every expression -> the conversion runs after the wait
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ConversionInFirstWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchConversionInFirstWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ConversionInFirstWait);

    // mutant: UsingSplitOrder.ReadsPatternVariableBeforeSplit false -> CS0103
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_PatternReadBeforeWait_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchPatternReadBeforeWaitKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.PatternReadBeforeWait);

    // mutant: UsingSplitOrder.IsVariable true for every name -> CURI0062
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_PatternNamedLikeMemberOnStateMachine_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchPatternNamedLikeMemberOnStateMachineKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.PatternNamedLikeMemberOnStateMachine);

    // mutant: UsingSplitOrder.FindUnkept empty -> the kernel runs on the state machine, which loses the write
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_RefReturnBesideCheckedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchRefReturnBesideCheckedBlockKernel(
                    log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.RefReturnBesideCheckedBlock);

    // mutant: StateMachineKeeping.PrefersStacks false -> the wait runs first and leaves its mark in the log
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Using_OverflowBeforeWait_ThrowsBeforeTheWait()
    {
        var expected = new long[1];
        Assert.Throws<OverflowException>(() =>
            UsingSplitDifferentialOracle.OverflowBeforeWait(0, expected, int.MaxValue));

        var paths = DiffPaths.Available
            .Where(static path => (path.Path & (DiffPath.Managed | DiffPath.Native)) != 0)
            .ToList();
        Skip.If(paths.Count == 0, "No CPU path in this build.");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var log = new long[1];
            Assert.Throws<OverflowException>(() => path.Run(() =>
                UsingSplitDifferentialKernels.LaunchOverflowBeforeWaitKernel(log, int.MaxValue, blockDimX: 1)));
            Assert.Equal(expected, log);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForInitializerUnderLabel_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchForInitializerUnderLabelKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.ForInitializerUnderLabel);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OperandsKeptOnStateMachine_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, ones) =>
                UsingSplitDifferentialKernels.LaunchOperandsKeptOnStateMachineKernel(log, ones, blockDimX: Lanes),
            UsingSplitDifferentialOracle.OperandsKeptOnStateMachine);

    // One lane: another lane that fails first would stop this one. CUDA does not dispose what a failing callee leaves
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Using_FailureAroundTheSplit_DisposesWhatWasOpened(int failing, bool fails)
    {
        var expected = new long[1];
        var oracleFailure = Record.Exception(() => UsingSplitDifferentialOracle.Failure(0, expected, failing));
        Assert.Equal(fails, oracleFailure is InvalidOperationException);

        var paths = DiffPaths.Available
            .Where(static path => (path.Path & (DiffPath.Managed | DiffPath.Native)) != 0)
            .ToList();
        Skip.If(paths.Count == 0, "No CPU path in this build.");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var log = new long[1];
            var failure = Record.Exception(() => path.Run(() =>
                UsingSplitDifferentialKernels.LaunchFailureKernel(log, failing, blockDimX: 1)));

            Assert.Equal(oracleFailure?.GetType(), failure?.GetType());
            Assert.Equal(expected, log);
        }
    }

    private static void AssertRunsLikeCSharp(Kernel kernel, Lane oracle)
    {
        int[] ones = [1, 1];
        var expected = new long[Lanes];
        for (var t = 0; t < Lanes; t++)
        {
            oracle(t, expected, ones);
        }

        var failures = new List<string>();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var log = new long[Lanes];
            path.Run(() => kernel(log, ones));
            for (var t = 0; t < Lanes; t++)
            {
                if (log[t] != expected[t])
                {
                    failures.Add($"{path.Name}: lane {t} wrote {log[t]}, C# writes {expected[t]}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}

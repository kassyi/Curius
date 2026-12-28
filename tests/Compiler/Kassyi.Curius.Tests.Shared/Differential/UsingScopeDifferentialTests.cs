#nullable enable
using System;
using System.Collections.Generic;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A <c>using</c> scope ends where C# ends it, also when a split point follows its block or a jump leaves it: each
/// resource is disposed once, in the order of C#, and on the CPU paths the lanes that a jump separated meet again
/// afterwards.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class UsingScopeDifferentialTests
{
    private const int Lanes = 32;

    private delegate void Kernel(long[] log, int[] meet, int[] ones);

    private delegate void Lane(int t, long[] log, int[] ones);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SuspendingInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSuspendingInitializerKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SuspendingInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LoopThenBarrier_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLoopThenBarrierKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LoopThenBarrier);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LoopWithIncrementor_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLoopWithIncrementorKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LoopWithIncrementor);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_NestedLoops_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchNestedLoopsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.NestedLoops);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_WhileLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchWhileLoopKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.WhileLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DoLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchDoLoopKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.DoLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForEachLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchForEachLoopKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ForEachLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_IfElseBranches_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchIfElseBranchesKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.IfElseBranches);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SwitchSection_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSwitchSectionKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SwitchSection);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SwitchSectionNestedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSwitchSectionNestedBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SwitchSectionNestedBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SwitchSectionLabeledBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSwitchSectionLabeledBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SwitchSectionLabeledBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_TwoDeclarations_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchTwoDeclarationsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.TwoDeclarations);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_TwoDeclarators_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchTwoDeclaratorsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.TwoDeclarators);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_DeclaratorReadsEarlierOne_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchDeclaratorReadsEarlierOneKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.DeclaratorReadsEarlierOne);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionReadsEarlierDeclarator_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionReadsEarlierDeclaratorKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionReadsEarlierDeclarator);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionReadsEarlierDeclaratorWithoutBarrierInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionReadsEarlierDeclaratorWithoutBarrierInBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionReadsEarlierDeclaratorWithoutBarrierInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LaterDeclaratorSplits_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLaterDeclaratorSplitsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LaterDeclaratorSplits);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_UnreachedCallToDiscard_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchUnreachedCallToDiscardKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.UnreachedCallToDiscard);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionInInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionInInitializerKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionInInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_RecursiveFunctionsOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchRecursiveFunctionsOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.RecursiveFunctionsOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_CheckedBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchCheckedBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.CheckedBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BranchInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBranchInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BranchInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LabeledDeclaration_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLabeledDeclarationKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LabeledDeclaration);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LocalFunctionsAfterDeclaration_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLocalFunctionsAfterDeclarationKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LocalFunctionsAfterDeclaration);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalsOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalsOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalsOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_StackArrayOfUnreachedCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchStackArrayOfUnreachedCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.StackArrayOfUnreachedCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_UnreachedCallInOwnInitializer_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchUnreachedCallInOwnInitializerKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.UnreachedCallInOwnInitializer);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_UnreachedCallInLaterDeclarator_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchUnreachedCallInLaterDeclaratorKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.UnreachedCallInLaterDeclarator);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_UnreachedCallsOfLabeledFunction_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchUnreachedCallsOfLabeledFunctionKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.UnreachedCallsOfLabeledFunction);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_UnreachedCallWithoutBarrierInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchUnreachedCallWithoutBarrierInBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.UnreachedCallWithoutBarrierInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalsWithoutBarrierInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalsWithoutBarrierInBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalsWithoutBarrierInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedConditionalOutVarOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedConditionalOutVarOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedConditionalOutVarOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalsAcrossTwoDeclarations_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalsAcrossTwoDeclarationsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalsAcrossTwoDeclarations);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalOfIndirectCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalOfIndirectCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalOfIndirectCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LocalOfIndirectCallOnly_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLocalOfIndirectCallOnlyKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LocalOfIndirectCallOnly);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalOfIndirectCallInLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalOfIndirectCallInLoopKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalOfIndirectCallInLoop);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedPatternVariable_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedPatternVariableKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedPatternVariable);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedPatternVariableWithoutSplitAfter_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedPatternVariableWithoutSplitAfterKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedPatternVariableWithoutSplitAfter);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedNullablePatternVariable_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedNullablePatternVariableKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedNullablePatternVariable);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedNotPatternVariable_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedNotPatternVariableKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedNotPatternVariable);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedDeconstructionVariable_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedDeconstructionVariableKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedDeconstructionVariable);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionNamedLikeLocalOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionNamedLikeLocalOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionNamedLikeLocalOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionNamedLikeLocalWithoutBarrierInBlock_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionNamedLikeLocalWithoutBarrierInBlockKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionNamedLikeLocalWithoutBarrierInBlock);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionNamedLikeNestedFunctionOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionNamedLikeNestedFunctionOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionNamedLikeNestedFunctionOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionNamedLikeParameterOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionNamedLikeParameterOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionNamedLikeParameterOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionNamedLikeTypeUsedEarlier_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionNamedLikeTypeUsedEarlierKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionNamedLikeTypeUsedEarlier);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedMixedDeconstruction_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedMixedDeconstructionKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedMixedDeconstruction);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLabeledLocal_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLabeledLocalKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLabeledLocal);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_SharedLocalBetweenDeclarators_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchSharedLocalBetweenDeclaratorsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.SharedLocalBetweenDeclarators);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_LabeledConstantOfEarlierCall_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchLabeledConstantOfEarlierCallKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.LabeledConstantOfEarlierCall);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FunctionBeforeDeclarationCalledAfter_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchFunctionBeforeDeclarationCalledAfterKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.FunctionBeforeDeclarationCalledAfter);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_RefStructResource_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchRefStructResourceKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.RefStructResource);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ContinueBeforeDeclaration_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchContinueBeforeDeclarationKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ContinueBeforeDeclaration);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ContinueInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchContinueInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ContinueInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ContinueInTwoScopes_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchContinueInTwoScopesKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ContinueInTwoScopes);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ContinueInFixed_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchContinueInFixedKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ContinueInFixed);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ContinueInSwitchInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchContinueInSwitchInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ContinueInSwitchInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BreakInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBreakInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BreakInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ReturnInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchReturnInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ReturnInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForwardGotoInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchForwardGotoInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ForwardGotoInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BackwardGotoInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBackwardGotoInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BackwardGotoInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForwardGotoWithinScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchForwardGotoWithinScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ForwardGotoWithinScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ScopeThatAlwaysJumps_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchScopeThatAlwaysJumpsKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ScopeThatAlwaysJumps);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BreakOutOfSwitchInScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBreakOutOfSwitchInScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BreakOutOfSwitchInScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BackwardGotoInTwoScopes_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBackwardGotoInTwoScopesKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BackwardGotoInTwoScopes);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BreakAtScopeEnd_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchBreakAtScopeEndKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.BreakAtScopeEnd);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForwardGotoWithinLastScope_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchForwardGotoWithinLastScopeKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ForwardGotoWithinLastScope);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ForwardGotoWithinScopeOutOfGotoLoop_RunsLikeCSharp() =>
        AssertRunsLikeCSharp(
            static (log, meet, ones) =>
                UsingScopeDifferentialKernels.LaunchForwardGotoWithinScopeOutOfGotoLoopKernel(
                    log, meet, ones, blockDimX: Lanes),
            UsingScopeDifferentialOracle.ForwardGotoWithinScopeOutOfGotoLoop);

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
            var log = GC.AllocateArray<long>(Lanes, pinned: true);
            var meet = new int[Lanes];
            path.Run(() => kernel(log, meet, ones));
            for (var t = 0; t < Lanes; t++)
            {
                if (log[t] != expected[t])
                {
                    failures.Add($"{path.Name}: lane {t} wrote {log[t]}, C# writes {expected[t]}");
                }

                // The GPU may leave any other lane out of Warp.ActiveMask(), but never the lane that reads it
                var allowed = path.Path == DiffPath.Cuda ? UsingScopeDifferentialKernels.OwnLaneMissing - 1 : 0;
                if (meet[t] > allowed)
                {
                    failures.Add($"{path.Name}: lane {t} read masks without a lane that they must hold ({meet[t]})");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}

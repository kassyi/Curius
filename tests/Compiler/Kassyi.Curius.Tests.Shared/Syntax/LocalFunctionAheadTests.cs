using System;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>Local functions written ahead of the locals they capture, on the native dialects.</summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class LocalFunctionAheadTests : TranspilerTestBase
{
    private static readonly Action<Action> s_runNative = launch => launch();

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackArrayCapturedAhead_Native_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchStackArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackArrayInLoop_Native_ZeroesTheArrayOnEveryIteration() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchStackArrayInLoopKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [4, 5, 6, 7]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ArrayInitializer_Native_AssignsTheElementsAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchArrayInitializerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [1, 3, 5, 7]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ArrayInitializerInLoop_Native_AssignsTheElementsOnEveryIteration() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchArrayInitializerInLoopKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [1145, 1146, 1147, 1148]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpression_Native_AssignsTheElementsAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchCollectionExpressionKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [6, 7, 8, 9]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TupleArray_Native_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchTupleArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackAllocPointer_Native_DeclaresTheStorageBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchStackAllocPointerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackAllocInitializerPointer_Native_AssignsThePointerAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchStackAllocInitializerPointerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [5, 7, 9, 11]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutVariable_Native_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IfOutVariable_Native_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchIfOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 12, 14, 16]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Deconstruction_Native_DeclaresTheVariablesBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchDeconstructionKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [95, 106, 117, 128]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PatternVariable_Native_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchPatternVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [3, 5, 7, 9]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LabeledArrayAfterDeadGoto_Native_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchLabeledArrayAfterDeadGotoKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchSectionArray_Native_DeclaresTheArrayAtTheStartOfTheSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchSwitchSectionArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 1, 12, 1]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NarrowScopes_Native_KeepsTheLoopAndArmVariablesInTheirScopes() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchNarrowScopesKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [41, 28, 30, 32]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchIfOutVariable_Native_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchSwitchIfOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchIfPatternVariable_Native_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchSwitchIfPatternVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [2, 4, 4, 4]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchLabeledOutVariable_Native_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchSwitchLabeledOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchInnerSwitch_Native_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchSwitchInnerSwitchKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LabeledOutVariable_Native_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchLabeledOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 12, 14, 16]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpBack_Native_KeepsTheFunctionWhereItIs() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpBackKernel(data, blockDimX: 1),
            [0, 0, 0, 7],
            [7, 8, 9, 7]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverArray_Native_ZeroesTheArrayWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverArrayKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [11, 201, 13, 401]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverArrayInitializer_Native_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverArrayInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverSpanInitializer_Native_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverSpanInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverReadOnlySpanInitializer_Native_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverReadOnlySpanInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverPointer_Native_ZeroesTheStorageWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverPointerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [11, 201, 13, 401]
        );

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverPointerInitializer_Native_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverPointerInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverFunction_Native_WritesTheFunctionBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverFunctionKernel(data, blockDimX: 1),
            first,
            [6, 7, 5, 7],
            [3, 7, 5, 7]
        );

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverDeclaredFunction_Native_KeepsTheDeclaredFunctionBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverDeclaredFunctionKernel(data, blockDimX: 1),
            first,
            [1, 7, 5, 7],
            [3, 7, 5, 7]
        );

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverFunctionChain_Native_WritesTheFunctionsBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runNative,
            static data => LocalFunctionAheadKernels.LaunchJumpOverFunctionChainKernel(data, blockDimX: 1),
            first,
            [12, 17, 5, 7],
            [3, 17, 5, 7]
        );
}

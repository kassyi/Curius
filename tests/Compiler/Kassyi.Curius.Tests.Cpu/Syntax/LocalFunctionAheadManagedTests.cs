using System;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>The managed C# fallback of <see cref="LocalFunctionAheadTests"/>.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class LocalFunctionAheadManagedTests : TranspilerTestBase
{
    private static readonly Action<Action> s_runManaged = RunManaged;

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackArrayCapturedAhead_Managed_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchStackArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackArrayInLoop_Managed_ZeroesTheArrayOnEveryIteration() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchStackArrayInLoopKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [4, 5, 6, 7]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ArrayInitializer_Managed_AssignsTheElementsAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchArrayInitializerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [1, 3, 5, 7]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ArrayInitializerInLoop_Managed_AssignsTheElementsOnEveryIteration() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchArrayInitializerInLoopKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [1145, 1146, 1147, 1148]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpression_Managed_AssignsTheElementsAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchCollectionExpressionKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [6, 7, 8, 9]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TupleArray_Managed_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchTupleArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackAllocPointer_Managed_DeclaresTheStorageBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchStackAllocPointerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackAllocInitializerPointer_Managed_AssignsThePointerAtTheDeclaration() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchStackAllocInitializerPointerKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [5, 7, 9, 11]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OutVariable_Managed_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IfOutVariable_Managed_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchIfOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 12, 14, 16]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Deconstruction_Managed_DeclaresTheVariablesBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchDeconstructionKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [95, 106, 117, 128]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PatternVariable_Managed_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchPatternVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [3, 5, 7, 9]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LabeledArrayAfterDeadGoto_Managed_DeclaresTheArrayBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchLabeledArrayAfterDeadGotoKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 11, 12, 13]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchSectionArray_Managed_DeclaresTheArrayAtTheStartOfTheSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchSwitchSectionArrayKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 1, 12, 1]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NarrowScopes_Managed_KeepsTheLoopAndArmVariablesInTheirScopes() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchNarrowScopesKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [41, 28, 30, 32]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchIfOutVariable_Managed_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchSwitchIfOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchIfPatternVariable_Managed_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchSwitchIfPatternVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [2, 4, 4, 4]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchLabeledOutVariable_Managed_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchSwitchLabeledOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchInnerSwitch_Managed_SharesTheVariableWithTheOtherSection() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchSwitchInnerSwitchKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [9, 4, 4, 4]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LabeledOutVariable_Managed_DeclaresTheVariableBeforeTheFunction() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchLabeledOutVariableKernel(data, blockDimX: 4),
            [1, 2, 3, 4],
            [10, 12, 14, 16]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpBack_Managed_KeepsTheFunctionWhereItIs() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpBackKernel(data, blockDimX: 1),
            [0, 0, 0, 7],
            [7, 8, 9, 7]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverArray_Managed_ZeroesTheArrayWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverArrayKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [11, 201, 13, 401]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverArrayInitializer_Managed_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverArrayInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverSpanInitializer_Managed_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverSpanInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverReadOnlySpanInitializer_Managed_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverReadOnlySpanInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverPointer_Managed_ZeroesTheStorageWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverPointerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [11, 201, 13, 401]
        );

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JumpOverPointerInitializer_Managed_AssignsTheElementsWhereItIsDeclared() =>
        LocalFunctionAheadScenarios.Run(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverPointerInitializerKernel(data, blockDimX: 4),
            [1, 200, 3, 400],
            [4, 201, 6, 401]
        );

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverFunction_Managed_WritesTheFunctionBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverFunctionKernel(data, blockDimX: 1),
            first,
            [6, 7, 5, 7],
            [3, 7, 5, 7]
        );

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverDeclaredFunction_Managed_KeepsTheDeclaredFunctionBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverDeclaredFunctionKernel(data, blockDimX: 1),
            first,
            [1, 7, 5, 7],
            [3, 7, 5, 7]
        );

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void JumpOverFunctionChain_Managed_WritesTheFunctionsBeforeTheJump(int first) =>
        LocalFunctionAheadScenarios.Jump(
            s_runManaged,
            static data => LocalFunctionAheadKernels.LaunchJumpOverFunctionChainKernel(data, blockDimX: 1),
            first,
            [12, 17, 5, 7],
            [3, 17, 5, 7]
        );

    private static void RunManaged(Action launch)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            launch();
        }
    }
}

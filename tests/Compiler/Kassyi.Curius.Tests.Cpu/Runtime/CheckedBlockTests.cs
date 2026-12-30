#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// The overflow context of the operators in a <c>checked</c> or <c>unchecked</c> block that the state machine splits
/// (<see cref="CheckedBlockKernels"/>), native and managed.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class CheckedBlockTests
{
    private delegate void Launch(int[] data, int[] source, int x);

    private static readonly Dictionary<string, Launch> s_kernels = new()
    {
        ["Value"] = static (data, source, x) => CheckedBlockKernels.LaunchValueKernel(data, source, x, blockDimX: 2),
        ["Index"] = static (data, source, x) => CheckedBlockKernels.LaunchIndexKernel(data, source, x, blockDimX: 2),
        ["Compound"] = static (data, source, x) => CheckedBlockKernels.LaunchCompoundKernel(data, source, x, blockDimX: 2),
        ["Increment"] = static (data, source, x) => CheckedBlockKernels.LaunchIncrementKernel(data, source, x, blockDimX: 2),
        ["Initializer"] = static (data, source, x) => CheckedBlockKernels.LaunchInitializerKernel(data, source, x, blockDimX: 2),
        ["Argument"] = static (data, source, x) => CheckedBlockKernels.LaunchArgumentKernel(data, source, x, blockDimX: 2),
        ["Conversion"] = static (data, source, x) => CheckedBlockKernels.LaunchConversionKernel(data, source, x, blockDimX: 2),
        ["Condition"] = static (data, source, x) => CheckedBlockKernels.LaunchConditionKernel(data, source, x, blockDimX: 2),
        ["LoopCondition"] = static (data, source, x) => CheckedBlockKernels.LaunchLoopConditionKernel(data, source, x, blockDimX: 2),
        ["Incrementor"] = static (data, source, x) => CheckedBlockKernels.LaunchIncrementorKernel(data, source, x, blockDimX: 2),
        ["ElementOfSplitLoop"] = static (data, source, x) => CheckedBlockKernels.LaunchElementOfSplitLoopKernel(data, source, x, blockDimX: 2),
        ["ElementOfLoop"] = static (data, source, x) => CheckedBlockKernels.LaunchElementOfLoopKernel(data, source, x, blockDimX: 2),
        ["LocalFunction"] = static (data, source, x) => CheckedBlockKernels.LaunchLocalFunctionKernel(data, source, x, blockDimX: 2),
        ["UncheckedInside"] = static (data, source, x) => CheckedBlockKernels.LaunchUncheckedInsideKernel(data, source, x, blockDimX: 2),
        ["UsingAfterBarrier"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingAfterBarrierKernel(data, source, x, blockDimX: 2),
        ["UsingInPlainBlock"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingInPlainBlockKernel(data, source, x, blockDimX: 2),
        ["UsingAfterGridBarrier"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingAfterGridBarrierKernel(data, source, x, blockDimX: 2),
        ["UsingAfterActiveMask"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingAfterActiveMaskKernel(data, source, x, blockDimX: 2),
        ["UsingAfterSuspendingCall"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingAfterSuspendingCallKernel(data, source, x, blockDimX: 2),
        ["UsingInUnsafe"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingInUnsafeKernel(data, source, x, blockDimX: 2),
        ["UsingInIf"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingInIfKernel(data, source, x, blockDimX: 2),
        ["UsingInElse"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingInElseKernel(data, source, x, blockDimX: 2),
        ["UsingInLoop"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingInLoopKernel(data, source, x, blockDimX: 2),
        ["LabeledUsing"] = static (data, source, x) => CheckedBlockKernels.LaunchLabeledUsingKernel(data, source, x, blockDimX: 2),
        ["UsingWithReconvergence"] = static (data, source, x) => CheckedBlockKernels.LaunchUsingWithReconvergenceKernel(data, source, x, blockDimX: 2),
        ["MeetInUsingScope"] = static (data, source, x) => CheckedBlockKernels.LaunchMeetInUsingScopeKernel(data, source, x, blockDimX: 2),
        ["SeveralResources"] = static (data, source, x) => CheckedBlockKernels.LaunchSeveralResourcesKernel(data, source, x, blockDimX: 2),
        ["SeveralResourcesAfterBarrier"] = static (data, source, x) => CheckedBlockKernels.LaunchSeveralResourcesAfterBarrierKernel(data, source, x, blockDimX: 2),
        ["DeclarationBeforeElse"] = static (data, source, x) => CheckedBlockKernels.LaunchDeclarationBeforeElseKernel(data, source, x, blockDimX: 2),
        ["DeclarationInSectionAndLabel"] = static (data, source, x) => CheckedBlockKernels.LaunchDeclarationInSectionAndLabelKernel(data, source, x, blockDimX: 2),
        ["SeveralResourcesAtTheEnd"] = static (data, source, x) => CheckedBlockKernels.LaunchSeveralResourcesAtTheEndKernel(data, source, x, blockDimX: 2),
        ["BarrierInLabeledScope"] = static (data, source, x) => CheckedBlockKernels.LaunchBarrierInLabeledScopeKernel(data, source, x, blockDimX: 2),
        ["SwitchOperand"] = static (data, source, x) => CheckedBlockKernels.LaunchSwitchOperandKernel(data, source, x, blockDimX: 2),
        ["UncheckedSwitchOperand"] = static (data, source, x) => CheckedBlockKernels.LaunchUncheckedSwitchOperandKernel(data, source, x, blockDimX: 2),
        ["LocalNamedUnderscore"] = static (data, source, x) => CheckedBlockKernels.LaunchLocalNamedUnderscoreKernel(data, source, x, blockDimX: 2),
        ["ParameterAcrossBlock"] = static (data, source, x) => CheckedBlockKernels.LaunchParameterAcrossBlockKernel(data, source, x, blockDimX: 2),
        ["Exchange"] = static (data, source, x) => CheckedBlockKernels.LaunchExchangeKernel(data, source, x, blockDimX: 2),
        ["Shuffle"] = static (data, source, x) => CheckedBlockKernels.LaunchShuffleKernel(data, source, x, blockDimX: 2),
        ["UncheckedShuffle"] = static (data, source, x) => CheckedBlockKernels.LaunchUncheckedShuffleKernel(data, source, x, blockDimX: 2),
        ["AfterBlock"] = static (data, source, x) => CheckedBlockKernels.LaunchAfterBlockKernel(data, source, x, blockDimX: 2),
        ["UncheckedConstant"] = static (data, source, x) => CheckedBlockKernels.LaunchUncheckedConstantKernel(data, source, x, blockDimX: 2),
        ["UncheckedCompound"] = static (data, source, x) => CheckedBlockKernels.LaunchUncheckedCompoundKernel(data, source, x, blockDimX: 2),
    };

    // The kernels whose operator overflows in a checked context
    public static TheoryData<string, bool> CheckedForms
    {
        get
        {
            var forms = new TheoryData<string, bool>();
            foreach (var form in new[]
                     {
                         "Value", "Index", "Compound", "Increment",
                         "Initializer", "Argument", "Conversion", "Condition",
                         "LoopCondition", "Incrementor", "ElementOfSplitLoop", "ElementOfLoop",
                         "LocalFunction", "Shuffle", "SwitchOperand",
                     })
            {
                forms.Add(form, false);
                forms.Add(form, true);
            }

            return forms;
        }
    }

    [Theory]
    [MemberData(nameof(CheckedForms))]
    [Scenario(TestScenario.SadPath)]
    public void CheckedBlock_OperatorOverflowsAfterBarrier_Throws(string form, bool managed)
    {
        var failure = Record.Exception(() => Run(form, managed, int.MaxValue));

        while (failure is not null and not OverflowException && failure.InnerException is { } inner)
        {
            failure = inner;
        }

        Assert.IsType<OverflowException>(failure);
    }

    [Theory]
    [MemberData(nameof(CheckedForms))]
    [Scenario(TestScenario.HappyPath)]
    public void CheckedBlock_NoOverflow_RunsToTheEnd(string form, bool managed) =>
        Assert.Equal(form switch
        {
            "Value" or "Shuffle" or "Argument" or "LocalFunction" or "Increment" => [4, 4],
            "Index" => [0, 1],
            "Initializer" or "Compound" => [6, 6],
            "Conversion" or "ElementOfSplitLoop" or "ElementOfLoop" => [3, 3],
            "Incrementor" => [0, 0],
            _ => new[] { 7, 7 }
        }, Run(form, managed, 3));

    [Theory]
    [InlineData("UncheckedInside", false)]
    [InlineData("UncheckedInside", true)]
    [InlineData("UncheckedShuffle", false)]
    [InlineData("UncheckedShuffle", true)]
    [InlineData("AfterBlock", false)]
    [InlineData("AfterBlock", true)]
    [InlineData("UncheckedConstant", false)]
    [InlineData("UncheckedConstant", true)]
    [InlineData("UncheckedCompound", false)]
    [InlineData("UncheckedCompound", true)]
    [InlineData("UncheckedSwitchOperand", false)]
    [InlineData("UncheckedSwitchOperand", true)]
    [Scenario(TestScenario.Boundary)]
    public void UncheckedOperator_AroundCheckedBlock_WrapsAround(string form, bool managed) =>
        Assert.Equal([int.MinValue, int.MinValue], Run(form, managed, int.MaxValue));

    [Theory]
    [InlineData(1e20f, false, int.MaxValue)]
    [InlineData(1e20f, true, int.MaxValue)]
    [InlineData(float.NaN, false, 0)]
    [InlineData(float.NaN, true, 0)]
    [InlineData(-2.5f, false, -2)]
    [InlineData(-2.5f, true, -2)]
    [Scenario(TestScenario.Boundary)]
    public void SplitForEach_FloatElementAsInt_ConvertsAsDotNet(float element, bool managed, int expected)
    {
        var data = new int[2];
        float[] source = [element];
        void Launch() => CheckedBlockKernels.LaunchSaturatingElementKernel(data, source, blockDimX: 2);

        if (managed)
        {
            ManagedKernelRun.Run(Launch);
        }
        else
        {
            Launch();
        }

        Assert.Equal([expected, expected], data);
    }

    [Theory]
    [InlineData("UsingAfterBarrier", false)]
    [InlineData("UsingAfterBarrier", true)]
    [InlineData("UsingInPlainBlock", false)]
    [InlineData("UsingInPlainBlock", true)]
    [InlineData("UsingAfterGridBarrier", false)]
    [InlineData("UsingAfterGridBarrier", true)]
    [InlineData("UsingAfterActiveMask", false)]
    [InlineData("UsingAfterActiveMask", true)]
    [InlineData("UsingAfterSuspendingCall", false)]
    [InlineData("UsingAfterSuspendingCall", true)]
    [InlineData("UsingInUnsafe", false)]
    [InlineData("UsingInUnsafe", true)]
    [InlineData("UsingInIf", false)]
    [InlineData("UsingInIf", true)]
    [InlineData("UsingInElse", false)]
    [InlineData("UsingInElse", true)]
    [InlineData("UsingInLoop", false)]
    [InlineData("UsingInLoop", true)]
    [InlineData("LabeledUsing", false)]
    [InlineData("LabeledUsing", true)]
    [Scenario(TestScenario.Boundary)]
    public void UsingDeclaration_AfterTheBarrierOfABlock_DisposesAtItsEnd(string form, bool managed) =>
        Assert.Equal([312, 312], Run(form, managed, 3));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void CheckedBlock_ReadsWhatTheOtherThreadWrote_SeesItAfterTheBarrier(bool managed) =>
        Assert.Equal([4, 3], Run("Exchange", managed, 3));

    // The second thread disposes once more, where it continues
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void UsingDeclaration_AroundTheEndOfABranch_DisposesInEveryIteration(bool managed) =>
        Assert.Equal([312, 1312], Run("UsingWithReconvergence", managed, 3));

    // The second thread goes round once more
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void UsingDeclaration_AroundLanesThatMeet_DisposesInEveryIteration(bool managed) =>
        Assert.Equal([321, 31321], Run("MeetInUsingScope", managed, 3));

    [Theory]
    [InlineData("SeveralResources", false)]
    [InlineData("SeveralResources", true)]
    [InlineData("SeveralResourcesAfterBarrier", false)]
    [InlineData("SeveralResourcesAfterBarrier", true)]
    [Scenario(TestScenario.Boundary)]
    public void UsingDeclaration_SplitInALaterInitializer_DisposesEveryResource(string form, bool managed) =>
        Assert.Equal([43112, 43112], Run(form, managed, 3));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingDeclaration_SplitInALaterInitializerOfTheLastBlock_RunsOnTheStateMachine(bool managed) =>
        Assert.Equal([4311, 4311], Run("SeveralResourcesAtTheEnd", managed, 3));

    // 3 + 1 where the condition holds, 3 ^ 5 elsewhere
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void DeclaringStatement_BeforeAnElse_KeepsTheElse(bool managed) =>
        Assert.Equal([4, 6], Run("DeclarationBeforeElse", managed, 3));

    // 3 + 4 + 40 + 6; 3 + 5 - 15, then + 6 until it is 20 or more
    // mutant: wrapping the statement in a block of its own there ends the scope of the variable (CS0103)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void DeclaringStatement_InASwitchSectionOrUnderALabel_KeepsTheVariableInScope(bool managed) =>
        Assert.Equal([53, 23], Run("DeclarationInSectionAndLabel", managed, 3));

    // Each thread reads what the other wrote before the barrier: 3 and 4
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void LabeledUsingDeclaration_AroundABarrier_WaitsAndDisposes(bool managed) =>
        Assert.Equal([3412, 4312], Run("BarrierInLabeledScope", managed, 3));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void DeclaringStatement_NextToALocalNamedUnderscore_LeavesTheLocalAlone(bool managed) =>
        Assert.Equal([507, 507], Run("LocalNamedUnderscore", managed, 3));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void Parameter_ChangedInTheBlockAcrossItsBarrier_KeepsTheChanges(bool managed) =>
        Assert.Equal([41, 51], Run("ParameterAcrossBlock", managed, 3));

    private static int[] Run(string form, bool managed, int x)
    {
        var data = new int[2];
        int[] source = [x];
        if (managed)
        {
            ManagedKernelRun.Run(() => s_kernels[form](data, source, x));
        }
        else
        {
            s_kernels[form](data, source, x);
        }

        return data;
    }
}

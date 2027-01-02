#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Operands of a statement that a barrier splits run in the order of C#.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ArgumentSuspendOrderTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // The user-defined conversion of the operand runs before the barrier of the operand after it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SuspendedOperandForm.WritingConversionParenthesizedOperand, 1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionOperand, 1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionTupleItem, 1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionOperandInArgument, 5001, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionBareOperandInArgument, 5001, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionParenthesizedArgument, 1000, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionArgument, 1000, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionNestedCast, 1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionNegated, -1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionPlusOne, 2, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionProduct, 1, 99)]
    [InlineData(SuspendedOperandForm.WritingConversionConditional, 1, 99)]
    [InlineData(SuspendedOperandForm.ReadingConversionParenthesizedOperand, 5, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionOperand, 5, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionTupleItem, 5, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionOperandInArgument, 5005, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionBareOperandInArgument, 5005, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionParenthesizedArgument, 5000, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionArgument, 5000, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionNestedCast, 5, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionNegated, -5, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionPlusOne, 6, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionBesideARead, 5005, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionProduct, 25, 5)]
    [InlineData(SuspendedOperandForm.ReadingConversionConditional, 5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionParenthesizedOperand, 5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionOperand, 5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionTupleItem, 5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionOperandInArgument, 5005, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionBareOperandInArgument, 5005, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionParenthesizedArgument, 5000, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionArgument, 5000, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionNestedCast, 5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionNegated, -5, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionPlusOne, 6, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionBesideARead, 5005, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionProduct, 25, 5)]
    [InlineData(SuspendedOperandForm.ValueConversionConditional, 5, 5)]
    public void Arguments_ConversionBesideASuspendingCall_MatchCSharp(
        SuspendedOperandForm form, int first, int second) =>
        AssertValues(o => ArgumentSuspendOrderKernels.LaunchSuspendedOperandKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // The variable lives across a barrier, so the kernel keeps it in its frame
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SuspendedVariableForm.PointerBeforeTheBarrier, 5009, 9)]
    [InlineData(SuspendedVariableForm.PointerAfterTheBarrier, 5009, 9)]
    [InlineData(SuspendedVariableForm.AddressFromACall, 5009, 9)]
    [InlineData(SuspendedVariableForm.AddressInALongBeforeASuspendingArgument, 5004, 9)]
    [InlineData(SuspendedVariableForm.AddressInTwoIntsBeforeASuspendingArgument, 5004, 9)]
    [InlineData(SuspendedVariableForm.RefArgument, 5001, 9)]
    [InlineData(SuspendedVariableForm.Assignment, 5009, 9)]
    [InlineData(SuspendedVariableForm.Increment, 5005, 6)]
    [InlineData(SuspendedVariableForm.MutatingReceiver, 5001, 9)]
    [InlineData(SuspendedVariableForm.RefLocal, 5009, 9)]
    [InlineData(SuspendedVariableForm.IndexOfItsOwnWrite, 1, 0)]
    [InlineData(SuspendedVariableForm.BetweenTwoBarriers, -4, 9)]
    [InlineData(SuspendedVariableForm.UnalignedReceiverThatReadsVolatile, 9, 1280)]
    public void Arguments_VariableInTheFrame_MatchCSharp(SuspendedVariableForm form, int first, int second) =>
        AssertValues(o => ArgumentSuspendOrderKernels.LaunchSuspendedVariableKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // A call in the operand suspends, and what is left of the operand converts a value and writes memory
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SuspendedConversionForm.TupleConversionAfterSuspension, 5002, 99)]
    [InlineData(SuspendedConversionForm.TupleConversionBeforeARead, 2099, 99)]
    [InlineData(SuspendedConversionForm.RefStructConversionAfterSuspension, 5001, 99)]
    [InlineData(SuspendedConversionForm.RefStructConversionBeforeARead, 1099, 99)]
    [InlineData(SuspendedConversionForm.TupleConversionAsLaterArgument, 5002, 99)]
    [InlineData(SuspendedConversionForm.RefStructConversionAsLaterArgument, 5001, 99)]
    [InlineData(SuspendedConversionForm.RefStructConversionBeforeSuspension, 99001, 99)]
    public void Arguments_ConversionOfTheRestOfASplitOperand_MatchCSharp(
        SuspendedConversionForm form, int first, int second) =>
        AssertValues(o => ArgumentSuspendOrderKernels.LaunchSuspendedConversionKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    private static void AssertValues(Action<int[]> launch, int first, int second)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[12];
            using (GpuExecution.Use(execution))
            {
                launch(o);
            }

            Assert.True(o[0] == first && o[1] == second,
                $"{execution}: expected {first}, {second}, got {o[0]}, {o[1]}");
        }
    }
}

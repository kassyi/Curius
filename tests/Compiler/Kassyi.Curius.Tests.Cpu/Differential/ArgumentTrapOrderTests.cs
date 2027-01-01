#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// What an operand writes before another one throws, and which of two exceptions is thrown, follow the order of C#.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ArgumentTrapOrderTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // A write that is visible after the exception keeps its place beside the operand that throws
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(TrapOrderForm.DivisionThenArrayWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.ArrayWriteThenDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.OverflowThenDivision, 0, 0, typeof(OverflowException))]
    [InlineData(TrapOrderForm.DivisionThenOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.ArrayWritePlusDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.DivisionPlusArrayWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.DivisionInIndexOfWritingValue, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.NullArrayTargetOfWritingValue, 0, 7, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.DivisionInCompoundIndex, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.NullArrayCompoundTarget, 0, 0, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.NullElementByRefThenWrite, 0, 0, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.NullElementByRefThenDivision, 0, 0, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.DivisionThenNullArrayArgument, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.NullArrayArgumentThenDivision, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.NullArrayArgumentThenWrite, 0, 7, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.OverflowThenNullArrayArgument, 0, 0, typeof(OverflowException))]
    [InlineData(TrapOrderForm.NullArrayArgumentThenOverflow, 0, 0, typeof(OverflowException))]
    [InlineData(TrapOrderForm.NullElementThenDivision, 0, 0, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.DivisionThenNullElement, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.WriteThenNullElement, 0, 7, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.NullElementThenWrite, 0, 0, typeof(NullReferenceException))]
    [InlineData(TrapOrderForm.PointerWriteThenDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.DivisionThenPointerWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.PointerWritePlusDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.DivisionPlusPointerWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.DivisionInPointerIndexOfWritingValue, 0, 0, typeof(DivideByZeroException))]
    [InlineData(TrapOrderForm.PointerWriteThenNullValue, 0, 7, typeof(InvalidOperationException))]
    [InlineData(TrapOrderForm.NullValueThenPointerWrite, 0, 0, typeof(InvalidOperationException))]
    [InlineData(TrapOrderForm.PointerWriteThenOverflow, 0, 7, typeof(OverflowException))]
    [InlineData(TrapOrderForm.OverflowThenPointerWrite, 0, 0, typeof(OverflowException))]
    public void Arguments_WriteBesideAnException_ThrowAsInCSharp(
        TrapOrderForm form, int first, int second, Type exception) =>
        AssertThrows(o => ArgumentTrapOrderKernels.LaunchTrapOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second, exception);

    // The exception of the operand that C# evaluates first is the one that is thrown
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(CheckOrderForm.LoopThenWrite, 3001, 7)]
    public void Arguments_TwoChecks_MatchCSharp(CheckOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentTrapOrderKernels.LaunchCheckOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // The exception of the operand that C# evaluates first is the one that is thrown
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(CheckOrderForm.DivisionPlusOverflowInIndex, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowPlusDivisionInIndex, 0, 0, typeof(OverflowException))]
    [InlineData(CheckOrderForm.DivisionInIndexOverflowInValue, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowInIndexDivisionInValue, 0, 0, typeof(OverflowException))]
    [InlineData(CheckOrderForm.DivisionInIndexCompoundOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowInIndexCompoundDivision, 0, 0, typeof(OverflowException))]
    [InlineData(CheckOrderForm.DivisionShiftedByOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowDividedByDivision, 0, 0, typeof(OverflowException))]
    [InlineData(CheckOrderForm.DivisionDividedByOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.DivisionInCalleeThenOverflowInCallee, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowInCalleeThenDivisionInCallee, 0, 0, typeof(OverflowException))]
    [InlineData(CheckOrderForm.DivisionInConditionalThenOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.DivisionInRefLocalIndex, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.LoopThenDivision, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.DivisionThenLoop, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.ThrowingLoopThenWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.WriteThenThrowingLoop, 0, 7, typeof(DivideByZeroException))]
    [InlineData(CheckOrderForm.OverflowThenThrowingLoop, 0, 0, typeof(OverflowException))]
    public void Arguments_TwoChecks_ThrowAsInCSharp(CheckOrderForm form, int first, int second, Type exception) =>
        AssertThrows(o => ArgumentTrapOrderKernels.LaunchCheckOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second, exception);

    // An integer division of two int? throws as the division of two int does
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(LiftedTrapOrderForm.DivisionAlone, 0, 0, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.WriteThenDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.DivisionThenWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.WritePlusDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.DivisionPlusWrite, 0, 0, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.DivisionInIndexOfWritingValue, 0, 0, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.WriteThenRemainder, 0, 7, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.WriteThenCompoundDivision, 0, 7, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.OverflowThenDivision, 0, 0, typeof(OverflowException))]
    [InlineData(LiftedTrapOrderForm.DivisionThenOverflow, 0, 0, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.OverflowThenDivisionInCallee, 0, 0, typeof(OverflowException))]
    [InlineData(LiftedTrapOrderForm.WriteThenDivisionByInt, 0, 7, typeof(DivideByZeroException))]
    [InlineData(LiftedTrapOrderForm.TupleUnwrapAlone, 0, 0, typeof(InvalidOperationException))]
    [InlineData(LiftedTrapOrderForm.WriteThenTupleUnwrap, 0, 7, typeof(InvalidOperationException))]
    public void Arguments_LiftedDivision_ThrowAsInCSharp(
        LiftedTrapOrderForm form, int first, int second, Type exception) =>
        AssertThrows(o => ArgumentTrapOrderKernels.LaunchLiftedTrapOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second, exception);

    // Dispose reads the variable when an exception leaves the scope
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(UsingTrapOrderForm.NoException, 1010, 9)]
    [InlineData(UsingTrapOrderForm.CopiedResourceNoException, 0, 3)]
    [InlineData(UsingTrapOrderForm.RequiredParameterBesideInterface, 1, 3)]
    [InlineData(UsingTrapOrderForm.PatternBesideInterface, 1, 7)]
    public void Arguments_UsingVariable_MatchCSharp(UsingTrapOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentTrapOrderKernels.LaunchUsingTrapOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // Dispose reads the variable when an exception leaves the scope
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(UsingTrapOrderForm.DivisionAlone, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WriteThenDivision, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.DivisionThenWrite, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WritePlusDivision, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.DivisionPlusWrite, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WriteInIndexDivisionInValue, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.DivisionInIndexWriteInValue, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WriteInIndexCompoundDivision, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.UsingStatement, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WriteThenDivisionInCallee, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.DivisionThenWriteInCallee, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.CopiedResource, 0, 3, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.WriteThenThrowingCallee, 0, 9, typeof(InvalidOperationException))]
    [InlineData(UsingTrapOrderForm.WriteThenOverflow, 0, 9, typeof(OverflowException))]
    [InlineData(UsingTrapOrderForm.WriteThenNullValue, 0, 9, typeof(InvalidOperationException))]
    [InlineData(UsingTrapOrderForm.WritingGetterThenDivision, 0, 9, typeof(DivideByZeroException))]
    [InlineData(UsingTrapOrderForm.DivisionThenWritingGetter, 0, 3, typeof(DivideByZeroException))]
    public void Arguments_UsingVariable_ThrowAsInCSharp(
        UsingTrapOrderForm form, int first, int second, Type exception) =>
        AssertThrows(o => ArgumentTrapOrderKernels.LaunchUsingTrapOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second, exception);

    // An operand that may throw is evaluated once, whether its value is used or not
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SkippedValueForm.QuietFallback, 5, 1)]
    [InlineData(SkippedValueForm.QuietLambdaFallback, 5, 1)]
    [InlineData(SkippedValueForm.FallbackOfNull, 6, 1)]
    [InlineData(SkippedValueForm.QuietDivisor, 16, 1)]
    [InlineData(SkippedValueForm.LambdaDivisor, 16, 1)]
    [InlineData(SkippedValueForm.DivisorOfCompound, 16, 1)]
    public void Operand_ThatMayThrow_MatchCSharp(SkippedValueForm form, int first, int second) =>
        AssertValues(o => ArgumentTrapOrderKernels.LaunchSkippedValueKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // An operand that may throw is evaluated once, whether its value is used or not
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(SkippedValueForm.ThrowingFallback, 0, 1, typeof(InvalidOperationException))]
    [InlineData(SkippedValueForm.ThrowingLambdaFallback, 0, 1, typeof(InvalidOperationException))]
    [InlineData(SkippedValueForm.ThrowingDivisor, 0, 1, typeof(InvalidOperationException))]
    public void Operand_ThatMayThrow_ThrowAsInCSharp(SkippedValueForm form, int first, int second, Type exception) =>
        AssertThrows(o => ArgumentTrapOrderKernels.LaunchSkippedValueKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second, exception);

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

    private static void AssertThrows(Action<int[]> launch, int first, int second, Type exception)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[12];
            using (GpuExecution.Use(execution))
            {
                Assert.Throws(exception, () => launch(o));
            }

            Assert.True(o[0] == first && o[1] == second,
                $"{execution}: expected {first}, {second} before the exception, got {o[0]}, {o[1]}");
        }
    }
}

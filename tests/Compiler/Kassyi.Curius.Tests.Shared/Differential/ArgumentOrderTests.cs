#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Two operands of which one writes what the other reads run in the order of C#.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ArgumentOrderTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // A variable that the caller names itself, read by one operand and written by the other
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(VariableOrderForm.WriteThenRead, 9009, 9)]
    [InlineData(VariableOrderForm.WriteThenWrite, 1002, 2)]
    [InlineData(VariableOrderForm.CompoundOfItsOwnWrite, 14, 1)]
    [InlineData(VariableOrderForm.ReadThenPostfixIncrement, 5005, 6)]
    [InlineData(VariableOrderForm.ReadThenPrefixIncrement, 5006, 6)]
    [InlineData(VariableOrderForm.ThisByValueThenFieldWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenParenthesizedWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenNestedWrite, 5009, 18)]
    [InlineData(VariableOrderForm.ReboundTarget, 7, 6)]
    [InlineData(VariableOrderForm.ReboundRefArgument, 5006, 6)]
    [InlineData(VariableOrderForm.ConditionWriteThenRefConditional, 9, 509)]
    [InlineData(VariableOrderForm.FieldThenMutatingGetter, 5006, 6)]
    [InlineData(VariableOrderForm.GetterThenFieldWrite, 5009, 9)]
    [InlineData(VariableOrderForm.MethodThenFieldWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenRefArgument, 5001, 9)]
    [InlineData(VariableOrderForm.ReadThenOutArgument, 5001, 9)]
    [InlineData(VariableOrderForm.OutVariableThenRead, 1009, 9)]
    [InlineData(VariableOrderForm.InArgumentThenWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenWriteInInitializer, 5009, 9)]
    [InlineData(VariableOrderForm.WithExpressionThenFieldWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenLocalFunction, 5001, 9)]
    [InlineData(VariableOrderForm.ReadThenLambda, 5001, 9)]
    [InlineData(VariableOrderForm.ConditionalReadThenWrite, 5009, 9)]
    [InlineData(VariableOrderForm.NegatedReadThenWrite, -4991, 9)]
    [InlineData(VariableOrderForm.IndexThenWrite, 5001, 1)]
    [InlineData(VariableOrderForm.PointerOffsetThenWrite, 5001, 1)]
    [InlineData(VariableOrderForm.TupleItemThenWrite, 5009, 9)]
    [InlineData(VariableOrderForm.WriteThenCondition, 2, 0)]
    [InlineData(VariableOrderForm.ReadThenWriteInIndex, 5009, 1)]
    [InlineData(VariableOrderForm.FieldThenWholeStructWrite, 5009, 9)]
    [InlineData(VariableOrderForm.ReadThenConstructorRefArgument, 5001, 9)]
    [InlineData(VariableOrderForm.FieldThenMutatingMethod, 5001, 9)]
    [InlineData(VariableOrderForm.IndexerThenFieldWrite, 6009, 9)]
    [InlineData(VariableOrderForm.IndexerArgumentThenWrite, 10003, 3)]
    [InlineData(VariableOrderForm.RefConditionalThenWrite, 5009, 9)]
    [InlineData(VariableOrderForm.PointerMovedInValue, 7, 1)]
    [InlineData(VariableOrderForm.PointerMovedAfterRefArgument, 5001, 1)]
    [InlineData(VariableOrderForm.PointerMovedInElementRead, 7, 1)]
    [InlineData(VariableOrderForm.SpanMovedAfterElementRead, 5003, 3)]
    [InlineData(VariableOrderForm.ReadThenConstructorArgument, 5009, 9)]
    [InlineData(VariableOrderForm.ConditionalElementThenWrite, 5009, 9)]
    [InlineData(VariableOrderForm.WriteThenConditionalElement, 9009, 9)]
    public void Arguments_OneVariable_MatchCSharp(VariableOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentOrderKernels.LaunchVariableOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // The write of the later operand goes through another name of the variable
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(AliasOrderForm.FixedBufferPointer, 5009, 9)]
    [InlineData(AliasOrderForm.RefLocal, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromReceiver, 5009, 9)]
    [InlineData(AliasOrderForm.RefLocalOfField, 5009, 9)]
    [InlineData(AliasOrderForm.InlineArrayElement, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromDelegate, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromExtensionReceiver, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromReceiverInCallee, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromRefLocalInCallee, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromPinnableReference, 5009, 9)]
    [InlineData(AliasOrderForm.FixedBufferElement, 5009, 9)]
    [InlineData(AliasOrderForm.AddressAsLong, 5009, 9)]
    [InlineData(AliasOrderForm.ReceiverThroughPointer, 5001, 9)]
    [InlineData(AliasOrderForm.ReceiverThroughRef, 5001, 9)]
    [InlineData(AliasOrderForm.AddressReturned, 5009, 9)]
    [InlineData(AliasOrderForm.AddressInReturnedStruct, 5009, 9)]
    [InlineData(AliasOrderForm.AddressInRefStruct, 5009, 9)]
    [InlineData(AliasOrderForm.AddressThroughPointer, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromRecursiveCallee, 5009, 9)]
    [InlineData(AliasOrderForm.AddressFromMutuallyRecursiveCallees, 5009, 9)]
    public void Arguments_SecondNameOfTheVariable_MatchCSharp(AliasOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentOrderKernels.LaunchAliasOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // The later operand writes memory inside a function, or in code that no call syntax shows
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(CalleeWriteOrderForm.Constructor, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.Getter, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.Conversion, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.MutualRecursionWriterLast, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.MutualRecursionWriterFirst, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.ExtensionPinnableReference, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.RefPropertyInValue, 1, 0)]
    [InlineData(CalleeWriteOrderForm.RefPropertyAssignment, 5001, 9)]
    [InlineData(CalleeWriteOrderForm.RefPropertyAsRefArgument, 5001, 9)]
    [InlineData(CalleeWriteOrderForm.RefPropertyIncrement, 5001, 6)]
    [InlineData(CalleeWriteOrderForm.OperatorFalse, 8, 0)]
    [InlineData(CalleeWriteOrderForm.ConversionOfInArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.GetterArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.UsingStatement, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.UsingDeclaration, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.Lambda, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.LocalFunctionRefArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.LibraryOutArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.RightOperand, 5002, 99)]
    [InlineData(CalleeWriteOrderForm.RightOperandOfAnd, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.RefPropertyCompound, 5001, 14)]
    [InlineData(CalleeWriteOrderForm.RefPropertyParenthesized, 5001, 9)]
    [InlineData(CalleeWriteOrderForm.RefPropertyInTuple, 5001, 9)]
    [InlineData(CalleeWriteOrderForm.OperatorTrue, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.Setter, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.OperatorTrueArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.ArrowGetterArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.TupleConversion, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.ConversionOfConstant, 5001, 5)]
    [InlineData(CalleeWriteOrderForm.TupleCastInIndex, 1001, 99)]
    [InlineData(CalleeWriteOrderForm.TupleCastInAssignmentIndex, 99, 99)]
    [InlineData(CalleeWriteOrderForm.TupleCastInArgument, 5001, 99)]
    [InlineData(CalleeWriteOrderForm.PinningExtensionBesidePrivateMethod, 6, 99)]
    [InlineData(CalleeWriteOrderForm.FixedWithPinningExtensionBesidePrivateMethod, 5001, 99)]
    public void Arguments_WriteThatNoCallSyntaxShows_MatchCSharp(CalleeWriteOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentOrderKernels.LaunchCalleeWriteOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
            first, second);

    // The ref parameter of the lambda of Gpu.ForUnroll is another name of the variable
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(ForUnrollOrderForm.BothByLambdaParameter, 5009, 9)]
    [InlineData(ForUnrollOrderForm.VariableThenParameterWrite, 5009, 9)]
    [InlineData(ForUnrollOrderForm.VariableMinusParameterWrite, -4, 9)]
    [InlineData(ForUnrollOrderForm.VariableIndexParameterWrite, 1, 0)]
    [InlineData(ForUnrollOrderForm.ParameterThenVariableWrite, 5009, 9)]
    [InlineData(ForUnrollOrderForm.ParameterMinusVariableWrite, -4, 9)]
    [InlineData(ForUnrollOrderForm.ParameterIndexVariableWrite, 1, 0)]
    [InlineData(ForUnrollOrderForm.VariableThenRefArgument, 5001, 9)]
    [InlineData(ForUnrollOrderForm.ParameterThenVariableIncrement, 5005, 6)]
    [InlineData(ForUnrollOrderForm.FieldThenParameterWrite, 5009, 9)]
    [InlineData(ForUnrollOrderForm.NestedMacroWrite, 5009, 9)]
    [InlineData(ForUnrollOrderForm.AddressFromTheParameter, 5009, 9)]
    public void Arguments_ParameterOfTheForUnrollLambda_MatchCSharp(ForUnrollOrderForm form, int first, int second) =>
        AssertValues(o => ArgumentOrderKernels.LaunchForUnrollOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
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

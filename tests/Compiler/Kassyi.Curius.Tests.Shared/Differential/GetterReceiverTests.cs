#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A getter or indexer that takes a reference to its receiver, throws or reads a volatile field gives the value of C#.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class GetterReceiverTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // A getter is a const member function in C++ only when it uses its receiver as a value
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(GetterReceiverForm.PlainRead, 6, 5)]
    [InlineData(GetterReceiverForm.ThrowAndRead, 6, 5)]
    [InlineData(GetterReceiverForm.RefArgument, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndRefArgument, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndInArgument, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndFixed, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndRefLocal, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndMethod, 6, 5)]
    [InlineData(GetterReceiverForm.ThrowAndWritingMethod, 12, 7)]
    [InlineData(GetterReceiverForm.ThrowAndThisByRef, 5, 5)]
    [InlineData(GetterReceiverForm.ThrowAndThisByIn, 5, 5)]
    [InlineData(GetterReceiverForm.LambdaAndRefArgument, 6, 5)]
    [InlineData(GetterReceiverForm.LambdaAndRead, 6, 5)]
    [InlineData(GetterReceiverForm.InReceiver, 6, 5)]
    [InlineData(GetterReceiverForm.TemporaryReceiver, 6, 5)]
    [InlineData(GetterReceiverForm.ReadonlyFieldReceiver, 6, 5)]
    [InlineData(GetterReceiverForm.VolatileRead, 6, 5)]
    [InlineData(GetterReceiverForm.VolatileInReceiver, 6, 5)]
    [InlineData(GetterReceiverForm.VolatileReadTwice, 12, 5)]
    [InlineData(GetterReceiverForm.VolatileInNestedGetter, 7, 5)]
    [InlineData(GetterReceiverForm.VolatileInReadonlyMethod, 7, 5)]
    [InlineData(GetterReceiverForm.VolatileInReadonlyField, 6, 5)]
    [InlineData(GetterReceiverForm.VolatileThroughPointer, 6, 5)]
    [InlineData(GetterReceiverForm.VolatileThroughRefReadonly, 6, 5)]
    [InlineData(GetterReceiverForm.NestedMethod, 6, 5)]
    [InlineData(GetterReceiverForm.NestedGetter, 6, 5)]
    [InlineData(GetterReceiverForm.NestedWritingMethod, 6, 6)]
    [InlineData(GetterReceiverForm.NestedMethodWithoutThrow, 6, 5)]
    [InlineData(GetterReceiverForm.IndexerRead, 6, 5)]
    [InlineData(GetterReceiverForm.IndexerThrowAndRefArgument, 6, 5)]
    [InlineData(GetterReceiverForm.IndexerRefArgument, 6, 5)]
    [InlineData(GetterReceiverForm.RecursiveGetters, 5009, 100)]
    [InlineData(GetterReceiverForm.RecursiveGetterWithRefArgument, 6008, 8)]
    public void Getter_ThatUsesItsReceiver_MatchCSharp(GetterReceiverForm form, int first, int second) =>
        AssertValues(o => GetterReceiverKernels.LaunchGetterReceiverKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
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

#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Two operands of which one calls a function of another assembly run in the order of C#.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class CrossAssemblyOrderTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // The record of the function says what it writes and which references it hands on
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(CrossAssemblyOrderForm.KeptReferenceWritten, 5009, 9)]
    [InlineData(CrossAssemblyOrderForm.KeptReferenceRead, 5009, 9)]
    [InlineData(CrossAssemblyOrderForm.PickedReferenceWritten, 5009, 9)]
    [InlineData(CrossAssemblyOrderForm.OtherVariableOfThePick, 3009, 5)]
    [InlineData(CrossAssemblyOrderForm.ReadReference, 5009, 14)]
    [InlineData(CrossAssemblyOrderForm.SetReference, 5001, 9)]
    [InlineData(CrossAssemblyOrderForm.SetPointer, 5001, 9)]
    [InlineData(CrossAssemblyOrderForm.VolatileThenWrite, 5009, 9)]
    [InlineData(CrossAssemblyOrderForm.WriteThenVolatile, 9009, 9)]
    [InlineData(CrossAssemblyOrderForm.GetterByReferenceThenWrite, 5009, 9)]
    [InlineData(CrossAssemblyOrderForm.ReadThenWritingGetter, 5001, 9)]
    [InlineData(CrossAssemblyOrderForm.ReferenceFromForEach, 5000, 0)]
    public void Arguments_CallOfAnotherAssembly_MatchCSharp(CrossAssemblyOrderForm form, int first, int second) =>
        AssertValues(o => CrossAssemblyOrderKernels.LaunchCrossAssemblyOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1),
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

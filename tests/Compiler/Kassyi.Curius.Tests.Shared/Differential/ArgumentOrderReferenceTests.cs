#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An operand that reads through a reference keeps its place before a write of the whole variable.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ArgumentOrderReferenceTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // A write of one element happens to give the right value without the temporary, so the forms write all of them
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(ArgumentOrderReferenceForm.WholeAssigned, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.WholeAssignedAfterCondition, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.WholeAssignedAfterRebinding, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.AssignmentAsArgument, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.AssignmentAsFirstArgument, 0, 0)]
    [InlineData(ArgumentOrderReferenceForm.OperatorThenCall, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.OperatorThenElement, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ClearedByReference, 5001, 0)]
    [InlineData(ArgumentOrderReferenceForm.ClearedByOut, 5001, 0)]
    [InlineData(ArgumentOrderReferenceForm.DefaultAssigned, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.IndexOfTarget, 9, 0)]
    [InlineData(ArgumentOrderReferenceForm.InParameter, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ScopedLocal, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.HolderAssigned, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.HolderAssignedAsArgument, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.FieldAssignedAsArgument, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.FieldAssigned, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.InsideDeviceFunction, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ThroughRefLocal, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ThroughRefConditional, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.NestedLoops, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ElementOfLoopVariable, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.ReadByWritableLoop, 5000, 0)]
    [InlineData(ArgumentOrderReferenceForm.LoopThatKeepsNothing, 11000, 0)]
    public void Arguments_ReferenceFromForEach_MatchCSharp(ArgumentOrderReferenceForm form, int first, int second)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[2];
            using (GpuExecution.Use(execution))
            {
                ArgumentOrderReferenceKernels.LaunchReferenceOrderKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1);
            }

            Assert.True(o[0] == first && o[1] == second,
                $"{execution}: expected {first}, {second}, got {o[0]}, {o[1]}");
        }
    }
}

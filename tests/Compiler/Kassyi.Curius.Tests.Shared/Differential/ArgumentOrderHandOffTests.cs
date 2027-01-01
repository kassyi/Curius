#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An operand that reads a variable through a reference that a function handed on keeps its place before a write of it.
/// </summary>
/// <remarks>
/// x is 5. The expected values are what the kernel body gives as plain C#. Each form runs on the native (or
/// CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ArgumentOrderHandOffTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    // RebindingWritten, RebindingAsStatement, ExtensionByType and ExtensionThatWrites never missed the order
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(ArgumentOrderHandOffForm.RebindingReturned, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingOfRebinding, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingAsArgument, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingAsInitializer, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingInConditional, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingInLoop, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingReadOnly, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingPinned, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingAsReceiver, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingStoredThroughPointer, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingWritten, 5001, 9)]
    [InlineData(ArgumentOrderHandOffForm.RebindingAsStatement, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionPointer, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionPointerThroughHelper, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionInteger, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionStoredThroughPointer, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionReference, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionByType, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.ExtensionThatWrites, 5001, 9)]
    public void Arguments_ReferenceHandedOn_MatchCSharp(ArgumentOrderHandOffForm form, int first, int second)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[2];
            using (GpuExecution.Use(execution))
            {
                ArgumentOrderHandOffKernels.LaunchHandOffKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1);
            }

            Assert.True(o[0] == first && o[1] == second,
                $"{execution}: expected {first}, {second}, got {o[0]}, {o[1]}");
        }
    }

    // The ref parameter of the lambda is the variable that the macro is given. MacroParameterRead never missed the order
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(ArgumentOrderHandOffForm.MacroParameterWritten, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.MacroParameterPassed, 5001, 9)]
    [InlineData(ArgumentOrderHandOffForm.MacroParameterIncremented, 5005, 6)]
    [InlineData(ArgumentOrderHandOffForm.MacroParameterInOperator, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.MacroInsideMacro, 5009, 9)]
    [InlineData(ArgumentOrderHandOffForm.MacroParameterRead, 5009, 9)]
    public void Arguments_MacroParameterBeforeSuspension_MatchCSharp(ArgumentOrderHandOffForm form, int first, int second)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[2];
            using (GpuExecution.Use(execution))
            {
                ArgumentOrderHandOffKernels.LaunchHandOffMacroKernel(o, 5, (int)form, gridDimX: 1, blockDimX: 1);
            }

            Assert.True(o[0] == first && o[1] == second,
                $"{execution}: expected {first}, {second}, got {o[0]}, {o[1]}");
        }
    }
}

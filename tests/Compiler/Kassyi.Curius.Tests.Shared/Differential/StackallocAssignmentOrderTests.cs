#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>An assignment in the initializer of a stackalloc runs its setter on the variable that it names.</summary>
/// <remarks>
/// The expected values are what the kernel body gives as plain C#. Each form runs on the native (or CUDA) path and on
/// the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class StackallocAssignmentOrderTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(StackallocAssignmentForm.Pointer, 5006)]
    [InlineData(StackallocAssignmentForm.Span, 5006)]
    [InlineData(StackallocAssignmentForm.IndexOfTarget, 1)]
    [InlineData(StackallocAssignmentForm.Nested, 5011)]
    [InlineData(StackallocAssignmentForm.ObjectInitializer, 5003)]
    public void Arguments_SetterInStackallocInitializer_MatchCSharp(StackallocAssignmentForm form, int expected)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[2];
            using (GpuExecution.Use(execution))
            {
                Launch(form, o);
            }

            Assert.True(o[0] == expected && o[1] == 0, $"{execution}: expected {expected}, 0, got {o[0]}, {o[1]}");
        }
    }

    private static void Launch(StackallocAssignmentForm form, int[] o)
    {
        switch (form)
        {
            case StackallocAssignmentForm.Pointer:
                StackallocAssignmentOrderKernels.LaunchStackallocPointerKernel(o, gridDimX: 1, blockDimX: 1);
                break;
            case StackallocAssignmentForm.Span:
                StackallocAssignmentOrderKernels.LaunchStackallocSpanKernel(o, gridDimX: 1, blockDimX: 1);
                break;
            case StackallocAssignmentForm.IndexOfTarget:
                StackallocAssignmentOrderKernels.LaunchStackallocIndexOfTargetKernel(o, gridDimX: 1, blockDimX: 1);
                break;
            case StackallocAssignmentForm.Nested:
                StackallocAssignmentOrderKernels.LaunchStackallocNestedKernel(o, gridDimX: 1, blockDimX: 1);
                break;
            case StackallocAssignmentForm.ObjectInitializer:
                StackallocAssignmentOrderKernels.LaunchObjectInitializerMemberKernel(o, gridDimX: 1, blockDimX: 1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }
    }
}

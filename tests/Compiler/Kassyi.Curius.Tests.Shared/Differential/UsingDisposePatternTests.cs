#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A <c>using</c> of a <c>ref struct</c> calls the <c>Dispose</c> that C# binds.</summary>
/// <remarks>
/// The expected values are what the kernel body gives as plain C#: 7 is the implementation of the interface. Each form
/// runs on the native (or CUDA) path and on the managed path.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class UsingDisposePatternTests
{
    private static readonly KernelExecution[] s_executions = [KernelExecution.Default, KernelExecution.Managed];

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(UsingDisposePatternForm.DefaultValue, 3)]
    [InlineData(UsingDisposePatternForm.DefaultValueOfExpression, 3)]
    [InlineData(UsingDisposePatternForm.DefaultValueOfDeclaration, 3)]
    [InlineData(UsingDisposePatternForm.AssignedParameter, 13)]
    [InlineData(UsingDisposePatternForm.InParameter, 4)]
    [InlineData(UsingDisposePatternForm.DefaultValueBesideParams, 3)]
    [InlineData(UsingDisposePatternForm.Ambiguous, 7)]
    [InlineData(UsingDisposePatternForm.PrivateMethod, 7)]
    [InlineData(UsingDisposePatternForm.MethodWithResult, 7)]
    [InlineData(UsingDisposePatternForm.ResultBeforeDefaultValue, 7)]
    [InlineData(UsingDisposePatternForm.OperatorMacroBody, 6)]
    public void Using_RefStructWithSeveralDispose_CallsTheOneOfCSharp(UsingDisposePatternForm form, int expected)
    {
        foreach (var execution in s_executions)
        {
            var o = new int[2];
            using (GpuExecution.Use(execution))
            {
                UsingDisposePatternKernels.LaunchDisposePatternKernel(o, (int)form, gridDimX: 1, blockDimX: 1);
            }

            Assert.True(o[0] == expected && o[1] == 1, $"{execution}: expected {expected}, 1, got {o[0]}, {o[1]}");
        }
    }
}

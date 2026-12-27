#if CURIUS_CUDA || CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Syntax.ManagedMemberStackKernels;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberStackKernels"/> on the native target (CPU or CUDA): it runs them whether or not
/// the managed path does.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class ManagedMemberStackTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_OnStacks_IsDisposedOnce()
    {
        var result = new int[ManagedMemberCopyCases.UsingBarrier.Length];

        K.LaunchUsingKernel(result, blockDimX: 2);

        Assert.Equal(ManagedMemberCopyCases.UsingBarrier, result);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(nameof(K.ConstructorKernel))]
    [InlineData(nameof(K.ConstructorAttributeKernel))]
    [InlineData(nameof(K.ConstructorFunctionKernel))]
    public void Constructor_OnStacks_ComputesTheTarget(string kernel)
    {
        var result = new int[2];

        Launch(kernel, result);

        Assert.Equal([6, 6], result);
    }

    internal static void Launch(string kernel, int[] result)
    {
        switch (kernel)
        {
            case nameof(K.ConstructorKernel):
                K.LaunchConstructorKernel(result, blockDimX: 2);
                break;
            case nameof(K.ConstructorAttributeKernel):
                K.LaunchConstructorAttributeKernel(result, blockDimX: 2);
                break;
            case nameof(K.ConstructorFunctionKernel):
                K.LaunchConstructorFunctionKernel(result, blockDimX: 2);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kernel), kernel, null);
        }
    }
}
#endif

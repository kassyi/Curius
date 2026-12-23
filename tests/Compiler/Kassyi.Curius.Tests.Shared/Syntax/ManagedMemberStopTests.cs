using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberStopKernels"/> on the native target (CPU or CUDA), which expands the operator
/// macro of every member: what the managed path refuses (<c>ManagedMemberStopManagedTests</c>) runs here.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class ManagedMemberStopTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Constructor_WithMacro_ComputesTheTarget()
    {
        var results = new int[6][];
        for (var i = 0; i < results.Length; i++)
        {
            results[i] = new int[1];
        }

        ManagedMemberStopKernels.LaunchConstructorKernel(results[0], blockDimX: 1);
        ManagedMemberStopKernels.LaunchConstructorBarrierKernel(results[1], blockDimX: 1);
        ManagedMemberStopKernels.LaunchThroughCopyKernel(results[2], blockDimX: 1);
        ManagedMemberStopKernels.LaunchLibraryMemberKernel(results[3], blockDimX: 1);
        ManagedMemberStopKernels.LaunchLibraryFunctionKernel(results[4], blockDimX: 1);
        ManagedMemberStopKernels.LaunchThroughFunctionKernel(results[5], blockDimX: 1);

        Assert.All(results, static result => Assert.Equal([6], result));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ScopedVariable_RunsItsDispose()
    {
        var result = new int[2];

        ManagedMemberStopKernels.LaunchScopedUsingKernel(result, blockDimX: 1);

        Assert.Equal([0, 8], result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Property_UnscopedRef_GivesTheField()
    {
        var result = new int[2];

        ManagedMemberStopKernels.LaunchUnscopedPropertyKernel(result, blockDimX: 1);

        Assert.Equal([12, 26], result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_RegionInsideDeclaration_RunsEveryDispose()
    {
        var result = new int[2];

        ManagedMemberStopKernels.LaunchDirectiveUsingKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberStopCases.DirectiveUsing, result);
    }
}

/// <summary>The results that the native and the managed path share.</summary>
internal static class ManagedMemberStopCases
{
    // Twice 3 in the first slot; in the second one, twice 5 of the last resource and then twice 4
    public static readonly int[] DirectiveUsing = [6, 18];
}

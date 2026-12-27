#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Syntax.ManagedMemberStackKernels;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberStackKernels"/> on the managed path: a member with a copy runs its copy on
/// stacks too, and a launch that reaches a member without one throws before the kernel runs (#1073).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class ManagedMemberStackManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedOnStacks_IsDisposedOnce()
    {
        var result = new int[ManagedMemberCopyCases.UsingBarrier.Length];

        ManagedKernelRun.Run(() => K.LaunchUsingKernel(result, blockDimX: 2));

        Assert.Equal(ManagedMemberCopyCases.UsingBarrier, result);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(nameof(K.ConstructorKernel))]
    [InlineData(nameof(K.ConstructorAttributeKernel))]
    [InlineData(nameof(K.ConstructorFunctionKernel))]
    public void Launch_MemberWithoutCopyOnStacks_ThrowsAndNamesTheMember(string kernel)
    {
        var result = new int[2];

        var managed = Assert.Throws<NotSupportedException>(() =>
            ManagedKernelRun.Run(() => ManagedMemberStackTests.Launch(kernel, result)));

        Assert.Contains("MemberStopBox constructor", managed.Message, StringComparison.Ordinal);
        Assert.Contains("CURI0138", managed.Message, StringComparison.Ordinal);
        Assert.Equal([0, 0], result);
    }
}
#endif

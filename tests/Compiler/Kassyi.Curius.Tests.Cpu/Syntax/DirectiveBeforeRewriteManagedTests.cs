using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="DirectiveBeforeRewriteKernels"/> on the managed path. The values are those of
/// <see cref="DirectiveBeforeRewriteTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class DirectiveBeforeRewriteManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Copy_ManagedDirectiveBeforeRewrittenStatement_IsLeftOut()
    {
        var result = new int[DirectiveBeforeRewriteCases.Directive.Length];

        ManagedKernelRun.Run(() => DirectiveBeforeRewriteKernels.LaunchDirectiveKernel(result, blockDimX: 1));

        Assert.Equal(DirectiveBeforeRewriteCases.Directive, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Copy_ManagedRegionAfterBarrier_IsLeftOut()
    {
        var result = new int[DirectiveBeforeRewriteCases.RegionBarrier.Length];

        ManagedKernelRun.Run(() => DirectiveBeforeRewriteKernels.LaunchRegionBarrierKernel(result, blockDimX: 2));

        Assert.Equal(DirectiveBeforeRewriteCases.RegionBarrier, result);
    }
}

using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="DirectiveBeforeRewriteKernels"/> on the native target (CPU or CUDA), whose values the managed path must
/// reproduce (<c>DirectiveBeforeRewriteManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class DirectiveBeforeRewriteTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Copy_DirectiveBeforeRewrittenStatement_IsLeftOut()
    {
        var result = new int[DirectiveBeforeRewriteCases.Directive.Length];

        DirectiveBeforeRewriteKernels.LaunchDirectiveKernel(result, blockDimX: 1);

        Assert.Equal(DirectiveBeforeRewriteCases.Directive, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Copy_RegionAfterBarrier_IsLeftOut()
    {
        var result = new int[DirectiveBeforeRewriteCases.RegionBarrier.Length];

        DirectiveBeforeRewriteKernels.LaunchRegionBarrierKernel(result, blockDimX: 2);

        Assert.Equal(DirectiveBeforeRewriteCases.RegionBarrier, result);
    }
}

/// <summary>The expected values of <see cref="DirectiveBeforeRewriteKernels"/>.</summary>
internal static class DirectiveBeforeRewriteCases
{
    // (7 + 100) * 2, 7 + 100 + 100
    public static readonly int[] Directive = [214, 207];

    // 10 + the thread index
    public static readonly int[] RegionBarrier = [10, 11];
}

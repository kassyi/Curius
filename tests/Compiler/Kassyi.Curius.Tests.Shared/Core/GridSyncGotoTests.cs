#nullable enable
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A <c>goto</c> across <c>Gpu.SyncGrid()</c> runs correctly on CUDA and on both CPU paths, which is why no diagnostic
/// refuses it. The expected values are computed from the loop, not from the kernel.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.GlobalStateSequential)]
public class GridSyncGotoTests : TranspilerTestBase
{
    private const int Blocks = 2;
    private const int ThreadsPerBlock = 4;

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    public void BackwardGotoKernel_AcrossGridBarrier_RepeatsTheRounds(bool forceManaged, int rounds)
    {
        var data = new int[Blocks * ThreadsPerBlock];
        var expected = 0;
        for (var round = 1; round <= rounds; round++)
        {
            expected += round;
        }

        Run(forceManaged, () => GridSyncGotoKernels.LaunchBackwardGotoKernel(
            data, rounds, gridDimX: Blocks, blockDimX: ThreadsPerBlock));

        Assert.All(data, value => Assert.Equal(expected + GridSyncGotoKernels.Epilogue, value));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 2, 112)]
    [InlineData(false, 9, 100)]
    [InlineData(true, 2, 112)]
    [InlineData(true, 9, 100)]
    public void ForwardGotoKernel_OverGridBarrier_SkipsOrRunsTheBarrier(bool forceManaged, int n, int expected)
    {
        var data = new int[Blocks * ThreadsPerBlock];

        Run(forceManaged, () => GridSyncGotoKernels.LaunchForwardGotoKernel(
            data, n, gridDimX: Blocks, blockDimX: ThreadsPerBlock));

        Assert.All(data, value => Assert.Equal(expected, value));
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}

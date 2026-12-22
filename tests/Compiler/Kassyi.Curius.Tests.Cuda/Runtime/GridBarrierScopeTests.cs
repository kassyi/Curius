using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// <c>Gpu.SyncGrid()</c> in a <c>using</c> statement, in the scope of a <c>using</c> declaration and in a <c>fixed</c>
/// statement runs correctly on CUDA: every thread reads what the next block wrote before the barrier, and every thread
/// disposes its resource once. The CPU paths reject these forms (CURI0062), and a project built only for CUDA does not.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
public sealed class GridBarrierScopeTests
{
    private const int Blocks = 2;
    private const int ThreadsPerBlock = 4;
    private const int Threads = Blocks * ThreadsPerBlock;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void UsingStatementKernel_BarrierInBody_ReadsTheNextBlockAndDisposesEveryThread()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var values = new int[Threads];
        var result = new int[Threads];
        var disposed = new int[1];

        GridBarrierScopeKernels.LaunchUsingStatementKernel(values, result, disposed, gridDimX: Blocks,
            blockDimX: ThreadsPerBlock);

        AssertNextBlockValues(result);
        Assert.Equal(Threads, disposed[0]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void UsingDeclarationKernel_BarrierInScope_ReadsTheNextBlockAndDisposesEveryThread()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var values = new int[Threads];
        var result = new int[Threads];
        var disposed = new int[1];

        GridBarrierScopeKernels.LaunchUsingDeclarationKernel(values, result, disposed, gridDimX: Blocks,
            blockDimX: ThreadsPerBlock);

        AssertNextBlockValues(result);
        Assert.Equal(Threads, disposed[0]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FixedStatementKernel_BarrierInBody_ReadsTheNextBlock()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var values = new int[Threads];
        var result = new int[Threads];

        GridBarrierScopeKernels.LaunchFixedStatementKernel(values, result, gridDimX: Blocks,
            blockDimX: ThreadsPerBlock);

        AssertNextBlockValues(result);
    }

    private static void AssertNextBlockValues(int[] result)
    {
        for (var i = 0; i < Threads; i++)
        {
            Assert.Equal((i + ThreadsPerBlock) % Threads + 1, result[i]);
        }
    }
}

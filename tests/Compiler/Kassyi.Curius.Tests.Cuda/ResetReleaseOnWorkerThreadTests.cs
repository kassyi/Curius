using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// The reclaimer of the staging pool, which frees page-locked global-context memory on a thread-pool thread, does not
/// end the process when the primary context was reset: the reset freed that memory, and nothing is left to release.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ResetReleaseOnWorkerThreadTests
{
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void StagingPoolReclaimer_AfterPrimaryContextReset_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(StagingPoolReclaimer_AfterPrimaryContextReset_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ResetReleaseOnWorkerThreadTests), Name);
            return;
        }

        // Two buffers more than the pool keeps idle: the excess goes to the reclaimer, which frees it on a pool thread
        var buffers = new List<PinnedStagingBuffer>();
        for (var i = 0; i < PinnedStagingPool.MaxIdleBuffers + 2; i++)
        {
            buffers.Add(PinnedStagingPool.Rent());
        }

        Assert.Equal(buffers.Count, PinnedStagingPool.AllocatedCount);

        PrimaryContextReset.Run();
        foreach (var buffer in buffers)
        {
            buffer.Release();
        }

        var reclaimed = SpinWait.SpinUntil(
            static () => PinnedStagingPool.AllocatedCount == PinnedStagingPool.MaxIdleBuffers,
            TimeSpan.FromSeconds(10));
        Assert.True(reclaimed, "The reclaimer did not finish with the excess buffers.");
    }
}

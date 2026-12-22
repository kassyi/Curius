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
    public void StagingBufferDispose_AfterPrimaryContextReset_FreesNothingAndDoesNotThrow()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(StagingBufferDispose_AfterPrimaryContextReset_FreesNothingAndDoesNotThrow);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ResetReleaseOnWorkerThreadTests), Name);
            return;
        }

        var buffer = PinnedStagingPool.Rent();
        PrimaryContextReset.Run();

        // The reset freed the page-locked memory; the buffer must not ask the driver to free it again
        var thrown = Record.Exception(buffer.Dispose);

        Assert.Null(thrown);
        Assert.Equal(IntPtr.Zero, buffer.Pointer);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void StagingPoolReclaimer_WhenAFreeThrowsAnyException_DoesNotEndTheProcess()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const string Name = nameof(StagingPoolReclaimer_WhenAFreeThrowsAnyException_DoesNotEndTheProcess);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ResetReleaseOnWorkerThreadTests), Name);
            return;
        }

        var buffers = new List<PinnedStagingBuffer>();
        for (var i = 0; i < PinnedStagingPool.MaxIdleBuffers + 2; i++)
        {
            buffers.Add(PinnedStagingPool.Rent());
        }

        // The free of an excess buffer throws a NotSupportedException on the pool thread, not a CudaException
        using (GpuKernelLoader.SimulateDriverStateForTests(CudaDriverState.Unsupported, "Simulated unsupported driver."))
        {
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

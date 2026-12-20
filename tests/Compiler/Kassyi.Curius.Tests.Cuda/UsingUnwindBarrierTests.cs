using System.Runtime.CompilerServices;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// A thread that fails inside a <c>using</c> and waits in the <c>Dispose</c> at a barrier that counts a fixed number of
/// arrivals reports its failure and does not hang: the failure is recorded before the <c>Dispose</c> runs, so the
/// waiters of the barrier, the thread itself included, leave on it. A <c>Dispose</c> that fails after that replaces
/// the failure in flight, as C# throws the exception of a <c>finally</c> block instead of the one in flight.
/// </summary>
/// <remarks>
/// [WHY] The timeout fails a test instead of waiting for a hang that the driver would end only by resetting the GPU.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class UsingUnwindBarrierTests
{
    private const int Untouched = -7;
    private const int BlockSize = 32;

    // [WHY] A wait checks the abort word every 1024 polls, so only a slow arrival (spin) reaches the check; with spin 0
    // the wait completes before it. The abort word is set when the failure is recorded, which comes before the
    // Dispose: a wait that reaches the check leaves the thread inside the Dispose, so the cleanup after the wait
    // (log[1]) does not run
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 1)]
    [InlineData(200000, 0)]
    public async Task DisposeWaitsAtMBarrier_ThreadFailedInBody_ReportsTheFailure(int spin, int cleanupAfterWait)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [2, 0, 1, 0];
        var log = new int[2];
        var result = new int[64];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsAtMBarrierKernel(keys, log, result, spin, blockDimX: 64)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal(1, log[0]);
        Assert.Equal(cleanupAfterWait, log[1]);
    }

    // [WHY] The failing thread waits in its Dispose for its own arrival, which it never makes: nothing but its own
    // record makes that wait end
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeWaitsForOwnArrival_MBarrier_ThrowsTheCheck()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var keys = new int[BlockSize];
        keys[5] = UsingUnwindBarrierKernels.FailKey;
        var result = Filled(BlockSize);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
        AssertArrivedThreadsWrote(result, 5);
    }

    // [WHY] The same without a failure: the kernel itself does not hang
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public async Task DisposeWaitsForOwnArrival_MBarrier_NoFailure_EveryThreadPassesTheBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var keys = new int[BlockSize];
        var result = Filled(BlockSize);

        var launch = Task.Run(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, blockDimX: BlockSize));
        await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Enumerable.Range(1, BlockSize), result);
    }

    // [WHY] Two threads of different warps owe their arrivals: the second record is dropped, one error is thrown, and
    // both leave their waits
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeWaitsForOwnArrival_TwoThreadsFail_ThrowsOneAndDoesNotHang()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const int Threads = 64;
        var keys = new int[Threads];
        keys[3] = UsingUnwindBarrierKernels.FailKey;
        keys[40] = UsingUnwindBarrierKernels.FailKey;
        var result = Filled(Threads);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, blockDimX: Threads)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Contains(ex.Data["Curius.ThreadIndex"], new object?[] { "(3,0,0)", "(40,0,0)" });
        AssertArrivedThreadsWrote(result, 3, 40);
    }

    // [WHY] The Dispose of thread 0 waits at the grid barrier, whose block barrier waits for the threads of its block that
    // wait at an mbarrier for the arrival of thread 0 (a wait for a wait): both leave on the record of the failure,
    // the block of the other threads that wait at the grid barrier too
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeAtGridBarrier_MatesWaitAtMBarrierForThread_ThrowsTheCheck()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [UsingUnwindBarrierKernels.FailKey];
        var result = Filled(2 * BlockSize);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeAtGridBarrierKernel(keys, result, gridDimX: 2,
                blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal("(0,0,0)", ex.Data["Curius.ThreadIndex"]);
        Assert.All(result, static value => Assert.Equal(Untouched, value));
    }

    // [WHY] The same without a failure: the kernel itself does not hang
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public async Task DisposeAtGridBarrier_NoFailure_EveryThreadPasses()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [0];
        var result = Filled(2 * BlockSize);

        var launch = Task.Run(() =>
            UsingUnwindBarrierKernels.LaunchDisposeAtGridBarrierKernel(keys, result, gridDimX: 2,
                blockDimX: BlockSize));
        await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Enumerable.Range(0, 2 * BlockSize).Select(static i => i % BlockSize + 1), result);
    }

    // [WHY] A Dispose that fails after the failure of the body replaces it: the host throws the exception of the
    // Dispose, as C# throws the one of a finally block
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeFailsAfterCheck_InlineIndexCheck_ReplacesTheFailure()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [UsingUnwindBarrierKernels.FailKey];
        var data = new int[4];
        var result = Filled(BlockSize);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeFailsAfterCheckKernel(keys, data, result, blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<IndexOutOfRangeException>(thrown);
        Assert.Equal("(0,0,0)", ex.Data["Curius.ThreadIndex"]);
        AssertArrivedThreadsWrote(result, 0);
    }

    // [WHY] A launch captured into a CUDA graph records into the shared record and signals through the abort word of its
    // capture epoch: the failing thread leaves its wait there as well, the synchronization after each replay throws, and
    // a replay with no failure and a launch outside the graph pass
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public Task GraphLaunch_DisposeWaitsForOwnArrival_ThrowsTheCheckAtEveryReplay()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        return Task.Run(() =>
        {
            var failing = new int[BlockSize];
            failing[5] = UsingUnwindBarrierKernels.FailKey;
            var result = new int[BlockSize];
            using var scope = new GpuKernelLoader.CudaContextScope();
            using var stream = new CudaStream();
            using var dKeys = new GpuBuffer<int>(BlockSize);
            using var dResult = new GpuBuffer<int>(BlockSize);
            dKeys.CopyToDevice(failing);
            using (var graph = CapturedGraph.Capture(stream, hStream =>
                UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernelPtr(dKeys.ToProxy(),
                    dResult.ToProxy(), blockDimX: BlockSize, hStream: hStream)))
            {
                for (int replay = 0; replay < 2; replay++)
                {
                    dResult.CopyToDevice(Filled(BlockSize));
                    graph.Launch(stream);
                    var ex = Assert.Throws<SwitchExpressionException>(stream.Synchronize);
                    Assert.Null(ex.InnerException);
                    Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
                    dResult.CopyToHost(result);
                    AssertArrivedThreadsWrote(result, 5);
                }

                dKeys.CopyToDevice(new int[BlockSize]);
                dResult.CopyToDevice(Filled(BlockSize));
                graph.Launch(stream);
                stream.Synchronize();
                dResult.CopyToHost(result);
                Assert.Equal(Enumerable.Range(1, BlockSize), result);
            }

            var direct = Filled(BlockSize);
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(new int[BlockSize], direct,
                blockDimX: BlockSize);
            Assert.Equal(Enumerable.Range(1, BlockSize), direct);
        }).WaitAsync(TimeSpan.FromSeconds(60));
    }

    // The threads that arrived write tid + 1 before their wait, and the failing threads write nothing
    private static void AssertArrivedThreadsWrote(int[] result, params int[] failed)
    {
        for (int tid = 0; tid < result.Length; tid++)
        {
            Assert.Equal(Array.IndexOf(failed, tid) >= 0 ? Untouched : tid + 1, result[tid]);
        }
    }

    private static int[] Filled(int length)
    {
        var values = new int[length];
        Array.Fill(values, Untouched);
        return values;
    }
}

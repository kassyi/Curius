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

    // [WHY] With spin 0 thread 0 fails only after every other thread arrived, so its wait completes at its first poll and
    // the cleanup after the wait (log[1]) runs. With a slow arrival the wait normally reaches its check of the abort word
    // (every 1024 polls) and leaves the thread inside the Dispose, but no delay guarantees that the arrival comes later,
    // so either outcome is accepted there; DisposeWaitsForOwnArrival has an arrival that never comes, so no thread may run
    // on after its wait
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(200000)]
    public async Task DisposeWaitsAtMBarrier_ThreadFailedInBody_ReportsTheFailure(int spin)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [2, 0, 1, 0];
        var log = new int[2];
        var result = new int[64];
        var arrived = new int[1];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsAtMBarrierKernel(keys, log, result, spin, arrived,
                blockDimX: 64)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal(1, log[0]);
        if (spin == 0)
        {
            Assert.Equal(1, log[1]);
        }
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
        var passed = new int[1];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, passed, blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
        AssertArrivedThreadsWrote(result, 5);
        Assert.Equal(0, passed[0]);
    }

    // [WHY] The same without a failure: the kernel itself does not hang
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public async Task DisposeWaitsForOwnArrival_MBarrier_NoFailure_EveryThreadPassesTheBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var keys = new int[BlockSize];
        var result = Filled(BlockSize);
        var passed = new int[1];

        var launch = Task.Run(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, passed, blockDimX: BlockSize));
        await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Enumerable.Range(1, BlockSize), result);
        Assert.Equal(BlockSize, passed[0]);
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
        var passed = new int[1];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(keys, result, passed, blockDimX: Threads)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Contains((string)ex.Data["Curius.ThreadIndex"], new[] { "(3,0,0)", "(40,0,0)" });
        AssertArrivedThreadsWrote(result, 3, 40);
        Assert.Equal(0, passed[0]);
    }

    // [WHY] The Dispose of thread 0 waits at an mbarrier for threads that wait at the grid barrier, whose block barrier
    // waits for thread 0 (a wait for a wait): both leave on the record of the failure, the other block too
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeWaitsForMatesAtGridBarrier_ThreadFailedInBody_ThrowsTheCheck()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [UsingUnwindBarrierKernels.FailKey];
        var result = Filled(2 * BlockSize);
        var passed = new int[1];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForMatesAtGridBarrierKernel(keys, result, passed, gridDimX: 2,
                blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal("(0,0,0)", ex.Data["Curius.ThreadIndex"]);
        Assert.All(result, static value => Assert.Equal(Untouched, value));
        Assert.Equal(0, passed[0]);
    }

    // [WHY] The record of thread 0 is replaceable only by thread 0 itself: a thread of another warp that fails
    // while the Dispose of thread 0 is still waiting must not take it over. Without the check of the coordinates of
    // the record, thread 32 replaces it and the host throws its ArgumentException
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task OtherWarpFailsAfterDisposeStarted_ThreadFailedInBody_KeepsTheFailureOfTheOwner()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [UsingUnwindBarrierKernels.FailKey];
        var flag = new int[1];
        var result = Filled(64);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchOtherWarpFailsAfterDisposeStartedKernel(keys, flag, result,
                blockDimX: 64)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal("(0,0,0)", ex.Data["Curius.ThreadIndex"]);
    }

    // [WHY] Lane 5 owns the record, lane 3 is the leader of the warp when both Dispose calls throw converged: the
    // exception of the Dispose is the final one, so it replaces the record of lane 5. A Dispose cannot call a warp
    // barrier and an mbarrier wait there ends on the record, so the lanes cannot be forced to throw converged: they
    // wait for each other in the Dispose and throw close to each other, and the launch is repeated. Apart, each lane
    // replaces in its own turn, so a run where they do not converge passes without proving the case
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task ConvergedLanesFailInDispose_OwnerIsNotTheLeader_ReplacesTheFailure()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");

        await AssertConvergedLanesReplaceAsync();
    }

    // [WHY] The same when the record of the launch holds the error of another launch (a record that is not complete,
    // as of a launch that still runs): the failure of the lane 5 goes to the shared record, and the lane that records
    // for the warp has to be looked for there as well
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task ConvergedLanesFailInDispose_RecordOfLaunchHeldByAnotherLaunch_ReplacesTheFailureInTheSharedRecord()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        GpuKernelLoader.EnsureInitialized();

        using var held = new ForeignRecords();
        await AssertConvergedLanesReplaceAsync();
    }

    private static async Task AssertConvergedLanesReplaceAsync()
    {
        const int Launches = 50;
        var keys = new int[BlockSize];
        keys[5] = UsingUnwindBarrierKernels.FailKey;
        keys[3] = UsingUnwindBarrierKernels.FailKey;

        for (var launchIndex = 0; launchIndex < Launches; launchIndex++)
        {
            var flag = new int[1];
            var result = Filled(BlockSize);

            var launch = Task.Run(() => Record.Exception(() =>
                UsingUnwindBarrierKernels.LaunchConvergedLanesFailInDisposeKernel(keys, flag, result,
                    blockDimX: BlockSize)));
            var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

            var ex = Assert.IsType<InvalidOperationException>(thrown);
            Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
        }
    }

    // Every record of the ring holds an error that is not complete, as of another launch that still runs: a launch
    // cannot take its own record and records into the shared one
    private sealed unsafe class ForeignRecords : IDisposable
    {
        private const uint ForeignEpoch = 0x7F000001u;
        private readonly nint[] _records = new nint[(int)LaunchErrorRecords.Records];

        public ForeignRecords()
        {
            for (var index = 0; index < _records.Length; index++)
            {
                var record = LaunchErrorRecords.RecordForTest((uint)index);
                Assert.True(record != null, "the per-launch records were not allocated");
                _records[index] = (nint)record;
                Volatile.Write(ref *(ulong*)record, (uint)CuriusErrorCode.IndexOutOfRange | ((ulong)ForeignEpoch << 32));
            }
        }

        public void Dispose()
        {
            foreach (var record in _records)
            {
                Volatile.Write(ref *(ulong*)record, 0ul);
            }
        }
    }

    // [WHY] A Dispose that fails after the failure of the body replaces it: the host throws the exception of the
    // Dispose, as C# throws the one of a finally block
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task DisposeFailsAfterCheck_ThrowInDispose_ReplacesTheFailure()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [UsingUnwindBarrierKernels.FailKey];
        var data = new int[4];
        var result = Filled(BlockSize);

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeFailsAfterCheckKernel(keys, data, result, blockDimX: BlockSize)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        var ex = Assert.IsType<InvalidOperationException>(thrown);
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
            var passed = new int[1];
            using var scope = new GpuKernelLoader.CudaContextScope();
            using var stream = new CudaStream();
            using var dKeys = new GpuBuffer<int>(BlockSize);
            using var dResult = new GpuBuffer<int>(BlockSize);
            using var dPassed = new GpuBuffer<int>(1);
            dKeys.CopyToDevice(failing);
            using (var graph = CapturedGraph.Capture(stream, hStream =>
                UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernelPtr(dKeys.ToProxy(),
                    dResult.ToProxy(), dPassed.ToProxy(), blockDimX: BlockSize, hStream: hStream)))
            {
                for (int replay = 0; replay < 2; replay++)
                {
                    dResult.CopyToDevice(Filled(BlockSize));
                    dPassed.CopyToDevice(new int[1]);
                    graph.Launch(stream);
                    var ex = Assert.Throws<SwitchExpressionException>(stream.Synchronize);
                    Assert.Null(ex.InnerException);
                    Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
                    dResult.CopyToHost(result);
                    AssertArrivedThreadsWrote(result, 5);
                    dPassed.CopyToHost(passed);
                    Assert.Equal(0, passed[0]);
                }

                dKeys.CopyToDevice(new int[BlockSize]);
                dResult.CopyToDevice(Filled(BlockSize));
                graph.Launch(stream);
                stream.Synchronize();
                dResult.CopyToHost(result);
                Assert.Equal(Enumerable.Range(1, BlockSize), result);
            }

            var direct = Filled(BlockSize);
            UsingUnwindBarrierKernels.LaunchDisposeWaitsForOwnArrivalKernel(new int[BlockSize], direct, passed,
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

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Kassyi.Curius.Compiler.Targets;
using Kassyi.Curius.Generated;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// The CUDA grid barrier (<c>Gpu.SyncGrid</c>): once a thread of the launch failed, every block leaves the barrier
/// instead of running the code after it, whether threads, warps, thread (0,0,0) or a whole block failed; repeated
/// barriers over the largest cooperative grid stay exact; and the writes before a barrier are visible to every block
/// after it.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
public sealed class GridBarrierTests
{
    private const int Untouched = -7;
    private const int BlockSize = 128;
    private const int Blocks = 4;
    private const int Rounds = 64;

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void GridBarrier_PartOfEveryWarpAndThreadZeroFail_EveryBlockLeavesBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        // Every third thread fails, thread 0 of every block among them, so the arriving thread of each block is elected
        // among the others; thread 1 writes the block value
        var keys = new int[Blocks * BlockSize];
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = i % BlockSize % 3 == 0 ? GridBarrierKernels.FailKey : i % 2;
        }

        AssertGridSyncAfterFail(keys);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void GridBarrier_WholeWarpsFail_EveryBlockLeavesBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        // Threads 32 to 95 of every block, two whole warps, fail; in block 2 the first warp fails as well, thread 1 aside
        var keys = new int[Blocks * BlockSize];
        for (int b = 0; b < Blocks; b++)
        {
            for (int t = 32; t < 96; t++)
            {
                keys[b * BlockSize + t] = GridBarrierKernels.FailKey;
            }
        }

        keys[2 * BlockSize] = GridBarrierKernels.FailKey;
        for (int t = 2; t < 32; t++)
        {
            keys[2 * BlockSize + t] = GridBarrierKernels.FailKey;
        }

        AssertGridSyncAfterFail(keys);
    }

    // [WHY] Block 0 still has threads that reach the barrier after its thread 5 failed. Its arriving thread sees the
    // abort word and does not arrive, so the barrier does not complete and the healthy blocks that wait at it leave as
    // well; an arrival would complete the barrier and let them run the code after it. The timeout fails the test
    // instead of waiting for a hang that the driver would end only by resetting the GPU.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task GridBarrier_OneThreadFailsInOneBlock_NoBlockPassesBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var keys = new int[Blocks * BlockSize];
        keys[5] = GridBarrierKernels.FailKey;
        int[] result = Filled(keys.Length);

        var launch = Task.Run(() => Assert.Throws<SwitchExpressionException>(() =>
            GridBarrierKernels.LaunchWholeBlockFailsBeforeGridSyncKernel(keys, result, gridDimX: Blocks,
                blockDimX: BlockSize)));
        var ex = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
        Assert.All(result, static value => Assert.Equal(Untouched, value));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_WithoutBarrier_FailingThreadExits()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [0, GridBarrierKernels.FailKey, 1, 0];
        int[] result = Filled(keys.Length);

        var ex = Assert.Throws<SwitchExpressionException>(() =>
            GridBarrierKernels.LaunchCooperativeFailKernel(keys, result, blockDimX: (uint)keys.Length));

        Assert.Null(ex.InnerException);
        Assert.Equal([0, Untouched, -2, 3], result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void GridBarrier_LargestCooperativeGrid_ExecutesThousandRoundsExactly()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const int ThreadsPerBlock = 256;
        const int ThousandRounds = 1000;

        // The largest grid that a cooperative launch of this kernel accepts: blocks per multiprocessor from 32 down
        int multiprocessors = MultiprocessorCount();
        for (int perMultiprocessor = 32; perMultiprocessor > 0; perMultiprocessor--)
        {
            int blocks = multiprocessors * perMultiprocessor;
            var buffer = new int[2 * blocks * ThreadsPerBlock];
            try
            {
                GridBarrierKernels.LaunchGridSyncRoundsKernel(buffer, ThousandRounds, gridDimX: (uint)blocks,
                    blockDimX: ThreadsPerBlock);
            }
            catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "gridDimX")
            {
                continue;
            }

            // An even number of rounds ends in the first half; every value there is the number of rounds
            int threads = blocks * ThreadsPerBlock;
            for (int i = 0; i < threads; i++)
            {
                Assert.Equal(ThousandRounds, buffer[i]);
            }

            return;
        }

        Assert.Fail("No cooperative grid of this kernel could be launched.");
    }

    // [WHY] CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE carries no number: the exception has to say how many blocks fit.
    // The launch with the blocks that the message names must run, and one block more in x must fail the same way. Each
    // row changes one input of the limit, so that a limit computed without it turns one row red: the y and z blocks of
    // the grid, the y and z threads of the block, and the dynamic shared memory.
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1u, 1u, 256u, 1u, 1u, 0u)]
    [InlineData(1u, 1u, 256u, 1u, 1u, 40000u)]
    [InlineData(3u, 2u, 256u, 1u, 1u, 0u)]
    [InlineData(1u, 1u, 8u, 8u, 4u, 0u)]
    [InlineData(3u, 2u, 8u, 8u, 4u, 0u)]
    public void CooperativeLaunch_GridTooLarge_ThrowsWithTheBlocksThatFit(uint gridDimY, uint gridDimZ, uint blockDimX,
        uint blockDimY, uint blockDimZ, uint sharedMemBytes)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const uint TooManyBlocksInX = 4096;
        long threadsPerBlock = (long)blockDimX * blockDimY * blockDimZ;
        long blocksPerX = (long)gridDimY * gridDimZ;

        // The kernel indexes by x only, so the threads of other y and z write the same values: no value is checked here
        var tooLarge = Assert.Throws<ArgumentOutOfRangeException>(() =>
            GridBarrierKernels.LaunchGridSyncRoundsKernel(new int[2 * TooManyBlocksInX * blockDimX], 1,
                gridDimX: TooManyBlocksInX, gridDimY: gridDimY, gridDimZ: gridDimZ, blockDimX: blockDimX,
                blockDimY: blockDimY, blockDimZ: blockDimZ, sharedMemBytes: sharedMemBytes));

        Assert.Equal("gridDimX", tooLarge.ParamName);
        Assert.Null(tooLarge.InnerException);
        Assert.Contains("CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE", tooLarge.Message);
        Assert.Contains("GridBarrierKernels.GridSyncRoundsKernel", tooLarge.Message);
        Assert.Contains($"has {TooManyBlocksInX * blocksPerX} blocks (gridDimX {TooManyBlocksInX}, gridDimY {gridDimY}, " +
            $"gridDimZ {gridDimZ}) of {threadsPerBlock} threads, but at most ", tooLarge.Message);
#pragma warning disable RS0030 // The numbers of the message text are what is checked
        var match = Regex.Match(tooLarge.Message,
            @"but at most (\d+) fit on this GPU at once \((\d+) per multiprocessor, (\d+) multiprocessors\)");
#pragma warning restore RS0030
        Assert.True(match.Success, tooLarge.Message);
        long fits = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        int perMultiprocessor = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        int multiprocessors = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        Assert.Equal(MultiprocessorCount(), multiprocessors);
        Assert.Equal((long)perMultiprocessor * multiprocessors, fits);

        // The largest grid in x that the limit allows runs; one more block in x does not
        uint largestX = (uint)(fits / blocksPerX);
        Assert.True(largestX >= 1, tooLarge.Message);
        var buffer = new int[2 * (largestX + 1) * blockDimX];
        GridBarrierKernels.LaunchGridSyncRoundsKernel(buffer, 2, gridDimX: largestX, gridDimY: gridDimY,
            gridDimZ: gridDimZ, blockDimX: blockDimX, blockDimY: blockDimY, blockDimZ: blockDimZ,
            sharedMemBytes: sharedMemBytes);
        Assert.Equal(2, buffer[0]);
        var oneMore = Assert.Throws<ArgumentOutOfRangeException>(() =>
            GridBarrierKernels.LaunchGridSyncRoundsKernel(buffer, 2, gridDimX: largestX + 1, gridDimY: gridDimY,
                gridDimZ: gridDimZ, blockDimX: blockDimX, blockDimY: blockDimY, blockDimZ: blockDimZ,
                sharedMemBytes: sharedMemBytes));
        Assert.Equal("gridDimX", oneMore.ParamName);
        Assert.Contains($"at most {fits} fit", oneMore.Message);
    }

    // [WHY] A block whose registers exceed a multiprocessor makes the driver reject every grid of the kernel with the
    // same error, so the exception names the block size instead of the grid. The same kernel runs with a smaller block.
    // The kernel keeps more than 64 registers per thread on the devices checked, which a newer compiler or device may
    // not: the occupancy query says whether one block of 1024 threads fits, and the test is skipped when it does.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_NoBlockFits_ThrowsForTheBlockSize()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const uint Threads = 1024;
        Skip.If(ManyRegistersBlocksPerMultiprocessor(Threads, 0) > 0,
            "One block of 1024 threads of the ManyRegistersKernel fits on this device.");

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            CooperativeRegisterKernels.LaunchManyRegistersKernel(new long[Threads], new long[Threads], 1, gridDimX: 1,
                blockDimX: Threads));

        Assert.Equal("blockDimX", ex.ParamName);
        Assert.Null(ex.InnerException);
        Assert.Contains("no block of 1024 threads (blockDimX 1024, blockDimY 1, blockDimZ 1) with 0 bytes of dynamic " +
            "shared memory fits on a multiprocessor of this GPU", ex.Message);
        Assert.Contains("lower the block size; the GPU rejects", ex.Message);
        Assert.DoesNotContain("sharedMemBytes", ex.Message);
        Assert.Contains("CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE (CooperativeRegisterKernels.ManyRegistersKernel)",
            ex.Message);

        var result = new long[256];
        CooperativeRegisterKernels.LaunchManyRegistersKernel(new long[256], result, 1, gridDimX: 1, blockDimX: 256);
        Assert.NotEqual(0L, result[1]);
    }

    // [WHY] The driver reports error 720 for a grid that fits as well when something else than the limit is wrong; the
    // exception for the grid must not be thrown then, because it would name a limit that the grid is within. The
    // result is an argument, so the case is reached with a real function and a grid of one block.
    // mutant: CooperativeLaunchLimit.cs:ThrowIfError `blocks > (long)blocksPerSm * multiprocessors` forced to true
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfError_TooLargeResultForAGridWithinTheLimit_KeepsTheDriverError()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const uint Threads = 256;
        Skip.IfNot(ManyRegistersBlocksPerMultiprocessor(Threads, 0) > 0,
            "No block of 256 threads of the ManyRegistersKernel fits on this device.");

        // The queries of the limit need the context that a launch has current
        using var scope = new GpuKernelLoader.CudaContextScope();
        var ex = Assert.Throws<CudaException>(() => CooperativeLaunchLimit.ThrowIfError(
            CUresult.CudaErrorCooperativeLaunchTooLarge, ManyRegistersFunction(), 1, 1, 1, Threads, 1, 1, 0, "K.Coop"));

        Assert.Equal(CUresult.CudaErrorCooperativeLaunchTooLarge, ex.Result);
    }

    // [WHY] A query that fails leaves the error of the launch as it is: the limit cannot be known, and an explanation
    // made of guesses would hide the error. A block of no threads and a function that does not exist make the
    // occupancy query fail.
    // mutant: CooperativeLaunchLimit.cs:TryQueryFit returns true whatever the queries returned
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, 0u)]
    [InlineData(true, 256u)]
    public void ThrowIfError_QueryFails_KeepsTheDriverError(bool noFunction, uint blockDimX)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var hfunc = noFunction ? IntPtr.Zero : ManyRegistersFunction();

        // The context is current, so that the query fails for the function or the block and not for the missing context
        using var scope = new GpuKernelLoader.CudaContextScope();
        var ex = Assert.Throws<CudaException>(() => CooperativeLaunchLimit.ThrowIfError(
            CUresult.CudaErrorCooperativeLaunchTooLarge, hfunc, 1u << 20, 1, 1, blockDimX, 1, 1, 0, "K.Coop"));

        Assert.Equal(CUresult.CudaErrorCooperativeLaunchTooLarge, ex.Result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void GridBarrier_WritesBeforeBarrier_VisibleToOtherBlocksAfterBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const int ThreadsPerBlock = 64;
        int blocks = MultiprocessorCount();
        int threads = blocks * ThreadsPerBlock;
        var values = new int[threads];
        var result = new int[threads];

        GridBarrierKernels.LaunchCrossBlockVisibilityKernel(values, result, gridDimX: (uint)blocks,
            blockDimX: ThreadsPerBlock);

        for (int i = 0; i < threads; i++)
        {
            Assert.Equal(3 * ((i + ThreadsPerBlock) % threads) + 1, result[i]);
        }
    }

    // [WHY] A block whose threads all failed never arrives at the grid barrier; the waiters read the abort word of
    // their launch, which the failing threads set, and the threads of their blocks exit after the barrier instead of
    // running the code after it. The timeout fails the test instead of waiting for a hang that the driver would end
    // only by resetting the GPU. A host synchronization that consumes the record first does not keep the waiters
    // waiting (LaunchEpochTests in Tests.Cuda, which delays the barrier).
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task GridBarrier_WholeBlockFailsBeforeGridBarrier_WaitersLeaveAndLaunchThrows()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        // Every thread of block 1 fails
        var keys = new int[Blocks * BlockSize];
        for (int t = 0; t < BlockSize; t++)
        {
            keys[BlockSize + t] = GridBarrierKernels.FailKey;
        }

        int[] result = Filled(keys.Length);
        var launch = Task.Run(() => Assert.Throws<SwitchExpressionException>(() =>
            GridBarrierKernels.LaunchWholeBlockFailsBeforeGridSyncKernel(keys, result, gridDimX: Blocks,
                blockDimX: BlockSize)));
        var ex = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("(1,0,0)", ex.Data["Curius.BlockIndex"]);
        Assert.Null(ex.InnerException);
        // The barrier never completes, so no thread writes after it
        Assert.All(result, static value => Assert.Equal(Untouched, value));
    }

    // [WHY] A launch of one block waits with block barriers instead of the global counter. Thread 5 fails before the
    // barrier and the other threads reach it; none of them may run the code after it, as with several blocks.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task GridBarrier_OneBlockOneThreadFails_NoThreadPassesBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var keys = new int[BlockSize];
        keys[5] = GridBarrierKernels.FailKey;
        int[] result = Filled(keys.Length);

        var launch = Task.Run(() => Assert.Throws<SwitchExpressionException>(() =>
            GridBarrierKernels.LaunchWholeBlockFailsBeforeGridSyncKernel(keys, result, gridDimX: 1u,
                blockDimX: BlockSize)));
        var ex = await launch.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("(5,0,0)", ex.Data["Curius.ThreadIndex"]);
        Assert.All(result, static value => Assert.Equal(Untouched, value));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void GridBarrier_OneBlockPartOfEveryWarpFails_NoThreadPassesBarrier()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        // Every third thread fails, thread 0 among them; thread 1 writes the block value
        var keys = new int[BlockSize];
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = i % 3 == 0 ? GridBarrierKernels.FailKey : i % 2;
        }

        AssertGridSyncAfterFail(keys, blocks: 1);
    }

    // Each value is the number of rounds only if every barrier of the one block waited for the other warps and made
    // their writes visible
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void GridBarrier_OneBlock_ExecutesThousandRoundsExactly()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        const int ThreadsPerBlock = 1024;
        const int ThousandRounds = 1000;
        var buffer = new int[2 * ThreadsPerBlock];

        GridBarrierKernels.LaunchNextWarpRoundsKernel(buffer, ThousandRounds, gridDimX: 1u,
            blockDimX: ThreadsPerBlock);

        // An even number of rounds ends in the first half
        for (int i = 0; i < ThreadsPerBlock; i++)
        {
            Assert.Equal(ThousandRounds, buffer[i]);
        }
    }

    private static void AssertGridSyncAfterFail(int[] keys, int blocks = Blocks)
    {
        int[] result = Filled(keys.Length);
        var blockValues = new int[blocks];

        var ex = Assert.Throws<SwitchExpressionException>(() =>
            GridBarrierKernels.LaunchGridSyncAfterFailKernel(keys, Rounds, blockValues, result, gridDimX: (uint)blocks,
                blockDimX: BlockSize));
        Assert.Null(ex.InnerException);

        // The threads failed before the first barrier, so every block leaves it: no surviving thread gets to its write.
        // A launch captured into a graph does the same (LaunchEpochTests in Tests.Cuda).
        Assert.All(result, static value => Assert.Equal(Untouched, value));
    }

    private static IntPtr ManyRegistersFunction() =>
        KernelFunction("CooperativeRegisterKernels__ManyRegistersKernel");

    private static IntPtr KernelFunction(string kernel)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        var module = CuriusModuleContext_Kassyi_x00002eCurius_x00002eTests_x00002eCuda.GetOrLoadModule();
        return GpuKernelLoader.GetFunction(module, "__curius_k_Kassyi__Curius__Tests__Shared__Runtime__" + kernel);
    }

    // The table that the CPU launch check and CURI0135 read, against the driver of the machine: a capacity below the
    // driver's would reject a grid that the GPU runs. The kernel uses few registers, so small blocks reach the capacity
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeCapacity_EveryBlock_IsNeverBelowTheDriver()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var major = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMajor);
        var minor = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMinor);
        var capacity = GpuArchitectureLimits.Table
            .FirstOrDefault(row => row.Major == major && row.Minor == minor)
            .Cooperative;
        Skip.If(capacity.MaxMultiprocessors == 0, $"The table has no cooperative capacity for {major}.{minor}.");
        Assert.InRange(MultiprocessorCount(), Math.Max(1, capacity.MinMultiprocessors), capacity.MaxMultiprocessors);
        Assert.Equal(DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxSharedMemoryPerMultiprocessor),
            capacity.SharedMemory);

        var hfunc = KernelFunction("GridBarrierKernels__CrossBlockVisibilityKernel");
        var reached = 0;
        using var scope = new GpuKernelLoader.CudaContextScope();
        for (var threads = 1; threads <= 1024; threads++)
        {
            foreach (var shared in (uint[])[0, 1024, 6400, 6401, 20000, 40000])
            {
                CudaException.ThrowIfError(CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(out var driver,
                    hfunc, threads, shared));
                var computed = capacity.GetBlocksPerMultiprocessor(threads, shared);
                Assert.True(driver <= computed,
                    $"{threads} threads, {shared} bytes: the driver allows {driver}, the table {computed}");
                reached += driver == computed ? 1 : 0;
            }
        }

        // A table far above the driver would pass the comparison without saying anything
        Assert.True(reached > 1024, $"Only {reached} of 6144 blocks reach the capacity.");
    }

    private static int DeviceAttribute(CudaDriverApi.CuDeviceAttribute attribute)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out var value, attribute, device));
        return value;
    }

    private static int ManyRegistersBlocksPerMultiprocessor(uint threadsPerBlock, uint sharedMemBytes)
    {
        var hfunc = ManyRegistersFunction();
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(out var blocks, hfunc,
            (int)threadsPerBlock, sharedMemBytes));
        return blocks;
    }

    private static int MultiprocessorCount()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(
            CudaDriverApi.cuDeviceGetAttribute(out var count, CudaDriverApi.CuDeviceAttribute.MultiprocessorCount, device)
        );
        return count;
    }

    private static int[] Filled(int length)
    {
        var values = new int[length];
        Array.Fill(values, Untouched);
        return values;
    }
}

#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// The managed path keeps the thread contexts of one block and runs the blocks of a kernel that is not cooperative on
/// them in turn: each block starts as if its contexts were new, and the size of the grid does not count.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public sealed class ManagedBlockContextTests
{
    private const int Threads = 4;

#if CURIUS_MANAGED_STACK
    // The stack form numbers the threads of a launch in 64 bits, which the largest grid with 32 threads per block passes
    private const uint LargeGridDimZ = 1;
#else
    private const uint LargeGridDimZ = LaunchLimits.MaxGridDimYZ;
#endif

    // Thread 1 of block 0 and thread 2 of block 1 fail inside the device function, after its barrier: the same threads
    // of the next blocks call it from its start, the other threads and blocks run on, and the first failure is thrown
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_ThreadFailsInsideACall_TheNextBlocksCallItFromTheStart(bool isUnsafe)
    {
        const int Blocks = 4;
        const int Count = Blocks * Threads;
        int[] values = [70];
        var indices = new int[Count];
        var divisors = Enumerable.Repeat(10, Count).ToArray();
        var output = new int[Count];
        indices[1] = 5;
        divisors[Threads + 2] = 0;

        Assert.Throws<IndexOutOfRangeException>(() => ManagedKernelRun.Run(() =>
        {
            if (isUnsafe)
            {
                ManagedBlockContextKernels.LaunchNestedCallUnsafeKernel(values, indices, divisors, output,
                    gridDimX: Blocks, blockDimX: Threads);
            }
            else
            {
                ManagedBlockContextKernels.LaunchNestedCallKernel(values, indices, divisors, output,
                    gridDimX: Blocks, blockDimX: Threads);
            }
        }));

        Assert.Equal(
            Enumerable.Range(0, Count).Select(static g => g is 1 or Threads + 2 ? 0 : 7 + (g + 1) * 10 + 1),
            output);
    }

    // The same for a frame that the caller holds as an object
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_ThreadFailsInsideACallWithAHiddenFrame_TheNextBlocksCallItFromTheStart(bool isUnsafe)
    {
        const int Blocks = 3;
        const int Count = Blocks * Threads;
        int[] values = [7];
        var indices = new int[Count];
        var output = new int[Count];
        indices[1] = 5;

        Assert.Throws<IndexOutOfRangeException>(() => ManagedKernelRun.Run(() =>
        {
            if (isUnsafe)
            {
                ManagedBlockContextKernels.LaunchHiddenFrameUnsafeKernel(values, indices, output,
                    gridDimX: Blocks, blockDimX: Threads);
            }
            else
            {
                ManagedBlockContextKernels.LaunchHiddenFrameKernel(values, indices, output,
                    gridDimX: Blocks, blockDimX: Threads);
            }
        }));

        Assert.Equal(Enumerable.Range(0, Count).Select(static g => g == 1 ? 0 : 7 + (g + 1) * 10 + 1), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_AddressOfALocalInEachBlock_PointsIntoTheThreadsOwnContext()
    {
        const int Blocks = 3;
        var output = new int[Blocks * Threads];

        ManagedKernelRun.Run(() =>
            ManagedBlockContextKernels.LaunchAddressOfLocalKernel(output, gridDimX: Blocks, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Blocks * Threads).Select(static g => g + 101), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_StorageThatStartsAsZeros_IsZeroInEveryBlock()
    {
        const int Blocks = 3;
        var output = new int[Blocks * Threads];

        ManagedKernelRun.Run(() =>
            ManagedBlockContextKernels.LaunchZeroedStorageKernel(output, gridDimX: Blocks, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Blocks * Threads).Select(static g => g + 1), output);
    }

    // The lanes of a warp meet by how often each has visited a call, which the exited lanes of block 0 leave uneven
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_LanesExitBeforeTheShufflesOfABlock_AllLanesMeetInTheNextBlocks(bool isUnsafe)
    {
        const int Blocks = 3;
        var output = new int[Blocks * 32];

        ManagedKernelRun.Run(() =>
        {
            if (isUnsafe)
            {
                ManagedBlockContextKernels.LaunchShuffleAfterExitUnsafeKernel(output, gridDimX: Blocks, blockDimX: 32);
            }
            else
            {
                ManagedBlockContextKernels.LaunchShuffleAfterExitKernel(output, gridDimX: Blocks, blockDimX: 32);
            }
        });

        // v = g ^ 2 (the block starts at a multiple of 32), then v plus the v of lane ^ 2, which is g
        Assert.Equal(
            Enumerable.Range(0, Blocks * 32).Select(static g => g < 32 && (g & 1) != 0 ? 0 : (g ^ 2) + g),
            output);
    }

    // The lanes tell the two calls of PairSum apart by the numbers of the frames, which every block must have: without
    // them the halves of the warp would meet in block 1 and exchange their values
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_HalvesOfTheWarpAtTwoCallsInALaterBlock_ThrowsThatTheyNeverMeet(bool isUnsafe)
    {
        var output = new int[64];

        var exception = Assert.Throws<InvalidOperationException>(() => ManagedKernelRun.Run(() =>
        {
            if (isUnsafe)
            {
                ManagedBlockContextKernels.LaunchSplitWarpUnsafeKernel(output, 1, gridDimX: 2, blockDimX: 32);
            }
            else
            {
                ManagedBlockContextKernels.LaunchSplitWarpKernel(output, 1, gridDimX: 2, blockDimX: 32);
            }
        }));

        Assert.Contains("never reach the same call", exception.Message);
        Assert.Equal(Enumerable.Range(0, 64).Select(static g => g < 32 ? g + (g ^ 1) : 0), output);
    }

    // The largest grid of every GPU, about 2^63 blocks (2^47 on the stack form). Block 0 ends the launch, since the halves of its warp wait for
    // each other, so the launch gets there only when the contexts do not depend on the grid
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_LargestGridOfTheGpu_StartsItsFirstBlock(bool isUnsafe)
    {
        var output = new int[32];

        var exception = Assert.Throws<InvalidOperationException>(() => ManagedKernelRun.Run(() =>
        {
            if (isUnsafe)
            {
                ManagedBlockContextKernels.LaunchStallUnsafeKernel(output, gridDimX: LaunchLimits.MaxGridDimX,
                    gridDimY: LaunchLimits.MaxGridDimYZ, gridDimZ: LargeGridDimZ, blockDimX: 32);
            }
            else
            {
                ManagedBlockContextKernels.LaunchStallKernel(output, gridDimX: LaunchLimits.MaxGridDimX,
                    gridDimY: LaunchLimits.MaxGridDimYZ, gridDimZ: LargeGridDimZ, blockDimX: 32);
            }
        }));

        Assert.Contains("never reach the same call", exception.Message);
        Assert.Equal(Enumerable.Repeat(1, 32), output);
    }

    // The blocks in y and z, and the result of each thread at its index in the grid
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_ReturningKernelOnAGridOfThreeDimensions_GivesEachThreadItsOwnResult()
    {
        int[]? result = null;

        ManagedKernelRun.Run(() => result = ManagedBlockContextKernels.LaunchGridCoordinatesKernel(100, gridDimX: 3,
            gridDimY: 2, gridDimZ: 2, blockDimX: Threads));

        Assert.Equal(
            Enumerable.Range(0, 12).SelectMany(static b =>
                Enumerable.Range(0, Threads).Select(t => ((b / 6 * 10 + b / 3 % 2) * 10 + b % 3) * 100 + t)),
            result);
    }

    // Every block of a cooperative kernel is running at once, so its contexts are those of the grid. The check of the
    // blocks that fit on the target architecture rejects this grid before the managed path counts them; the limit of the
    // contexts itself is tested in LaunchLimitsTests
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_CooperativeGridBeyondTheArrayLimit_ThrowsBeforeABlockRuns()
    {
        var output = new int[1];

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => ManagedKernelRun.Run(() =>
            ManagedBlockContextKernels.LaunchCooperativeKernel(output, gridDimX: LaunchLimits.MaxGridDimX)));

        Assert.Equal("gridDimX", exception.ParamName);
        Assert.Contains("the cooperative launch has 2147483647 blocks", exception.Message);
        Assert.Contains("ManagedBlockContextKernels.CooperativeKernel", exception.Message);
        Assert.Equal(0, output[0]);
    }

#if !CURIUS_MANAGED_STACK
    // An unsafe context is a struct, so the array of the contexts is all that a launch allocates for them
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_UnsafeContextsOfManyBlocks_AllocatesAsMuchAsOneBlock()
    {
        var output = new int[256 * Threads];
        long one = 0;
        long many = 0;

        ManagedKernelRun.Run(() =>
        {
            one = Measure(() => ManagedBlockContextKernels.LaunchAddressOfLocalKernel(output, blockDimX: Threads));
            many = Measure(() => ManagedBlockContextKernels.LaunchAddressOfLocalKernel(output, gridDimX: 256,
                blockDimX: Threads));
        });

        Assert.Equal(one, many);
    }

    // The least of several launches, the steady cost
    private static long Measure(Action launch)
    {
        var least = long.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            launch();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
#endif
}

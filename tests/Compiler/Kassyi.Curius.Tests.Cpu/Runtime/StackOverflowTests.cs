#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Kassyi.Curius.Tests.Cpu.Core;
using Kassyi.Curius.Tests.Shared.Differential;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class StackOverflowTests
{
    private const int Sentinel = -77;

    // Far past any stack: the recursion ends at the floor of the stack, not at the end of the recursion
    private const int Endless = 100_000_000;

    private static readonly string s_dllPath = DiffPaths.NativeLibraryPath(typeof(StackOverflowTests).Assembly);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LargeLocalAcrossBarrier_OnNativeStack_Runs()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        const uint blocks = 4;
        const uint threadsPerBlock = 32;
        var (input, expected) = BuildLargeLocalInputs(blocks, threadsPerBlock);
        var output = new int[(int)(blocks * threadsPerBlock)];

        StackModelKernels.LaunchNativeLargeLocalAcrossBarrierKernel(
            input, output, gridDimX: blocks, blockDimX: threadsPerBlock);

        Assert.Equal(expected, output);
    }

    // Recursion is the one way to run out of stack that the floor catches before the guard region does
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RecursionAfterBarrier_OnNativeStack_StopsAtTheFloorAndOtherThreadsFinish()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        const int Threads = 4;
        int[] depths = [10, Endless, 20, 30];
        var output = Enumerable.Repeat(Sentinel, Threads).ToArray();

        var exception = Assert.Throws<InsufficientExecutionStackException>(() =>
            StackModelKernels.LaunchRecursionAfterBarrierKernel(depths, output, blockDimX: Threads));

        Assert.Equal("(1,0,0)", exception.Data["Curius.ThreadIndex"]);
        Assert.Equal([10, 1, 20, 30], output);

        // The stack of the thread that stopped is the same as the others' for the next launch
        depths[1] = 40;
        StackModelKernels.LaunchRecursionAfterBarrierKernel(depths, output, blockDimX: Threads);
        Assert.Equal([10, 40, 20, 30], output);
    }

    // The frame that is larger than the whole stack jumps over the floor: the guard region at the low end stops it
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void HugeLocal_OnNativeStack_ReportsOverflowAndOtherThreadsFinish()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        SkipWhereTheGuardEndsTheProcess();
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        AssertHugeLocalOverflow();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LaunchAfterOverflow_OnNativeStack_Runs()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        SkipWhereTheGuardEndsTheProcess();
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        AssertHugeLocalOverflow();

        const uint blocks = 4;
        const uint threadsPerBlock = 32;
        var (input, expected) = BuildLargeLocalInputs(blocks, threadsPerBlock);
        var output = new int[(int)(blocks * threadsPerBlock)];

        StackModelKernels.LaunchNativeLargeLocalAcrossBarrierKernel(
            input, output, gridDimX: blocks, blockDimX: threadsPerBlock);

        Assert.Equal(expected, output);
    }

    // The stack that reached the guard region is freed at the end of its block, and the other three are kept for the
    // next launch. A thread that throws there must not make the runtime read the exception record on the freed stack.
    // [WHY] CoreCLR reads that record only when the record of the new exception lies below it. The threads that fill
    // the free gaps and the new launching thread make an address order in which one of the three stacks does. Only one
    // GPU thread throws, as the first throw replaces the record. The overflow launch has one block: a second one could
    // run on another OS thread, which has its own last exception, or take the freed addresses again
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.Boundary)]
    public void RecursionToTheFloor_AfterOverflowOnFreedStack_Throws(int throwingThread)
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        SkipWhereTheGuardEndsTheProcess();
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        const int FillerThreads = 64;
        const int StackBytes = 1024 * 1024;
        using var release = new ManualResetEventSlim();
        var fillers = new List<Thread>(FillerThreads);
        Exception? failure = null;
        var launcher = new Thread(() =>
        {
            try
            {
                AssertHugeLocalOverflow(blocks: 1);
                AssertRecursionStops(throwingThread);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }, StackBytes);
        try
        {
            for (int i = 0; i < FillerThreads; i++)
            {
                var filler = new Thread(release.Wait, StackBytes);
                filler.Start();
                fillers.Add(filler);
            }

            launcher.Start();
            launcher.Join();
        }
        finally
        {
            // Also when a thread does not start: the waiting ones would keep the test host alive
            release.Set();
            foreach (Thread filler in fillers)
            {
                filler.Join();
            }
        }

        Assert.Null(failure);
    }

    private static void AssertRecursionStops(int throwingThread)
    {
        // The threads that run on the three stacks that the overflow launch left
        int[] depths = [10, 20, 30];
        int[] expected = [10, 20, 30];
        depths[throwingThread] = Endless;
        expected[throwingThread] = throwingThread;
        var output = Enumerable.Repeat(Sentinel, depths.Length).ToArray();

        Assert.Throws<InsufficientExecutionStackException>(() =>
            StackModelKernels.LaunchRecursionAfterBarrierKernel(depths, output, blockDimX: (uint)depths.Length));

        Assert.Equal(expected, output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedNullReferenceException_AfterNativeStackLaunch_OnCallingAndOtherThread_ThrowsNullReferenceException()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        DiffPaths.EnsureNativeLibrary(s_dllPath);

        // Where the guard ends the process there is no overflow to survive: the launch and the null references still
        // run
        if (!GuardEndsTheProcess())
        {
            AssertHugeLocalOverflow();
        }

        const uint blocks = 4;
        const uint threadsPerBlock = 32;
        var (input, expected) = BuildLargeLocalInputs(blocks, threadsPerBlock);
        var output = new int[(int)(blocks * threadsPerBlock)];
        StackModelKernels.LaunchNativeLargeLocalAcrossBarrierKernel(
            input, output, gridDimX: blocks, blockDimX: threadsPerBlock);
        Assert.Equal(expected, output);

#pragma warning disable CS8604 // The null reference is what the test dereferences
        Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));
#pragma warning restore CS8604

        Exception? otherThreadFailure = null;
        var otherThread = new Thread(() =>
        {
            try
            {
#pragma warning disable CS8604 // The null reference is what the test dereferences
                Assert.Throws<NullReferenceException>(() => DereferenceNullValues(default(NullArrayHolder).Values));
#pragma warning restore CS8604
            }
            catch (Exception ex)
            {
                otherThreadFailure = ex;
            }
        });
        otherThread.Start();
        otherThread.Join();
        Assert.Null(otherThreadFailure);
    }

    // [WHY] Linux under AddressSanitizer installs no SIGSEGV handler for the guard region (the sanitizer owns the
    // signal): a frame that reaches the guard is reported by the sanitizer as a stack overflow and ends the process
    private static bool GuardEndsTheProcess() =>
        OperatingSystem.IsLinux() && NativeStackTests.IsAddressSanitizedBuild();

    private static void SkipWhereTheGuardEndsTheProcess() =>
        Skip.If(
            GuardEndsTheProcess(),
            "AddressSanitizer on Linux ends the process when a stack reaches its guard region; " +
            "the floor test covers recursion.");

    // Each stack reserves four times the bytes under AddressSanitizer
    private static int ExpectedStackKiB() => NativeStackTests.IsAddressSanitizedBuild() ? 4096 : 1024;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DereferenceNullValues(int[] values) => values.Length;

    private struct NullArrayHolder
    {
#pragma warning disable CS0649 // Never assigned: the test dereferences its default null
        public int[] Values;
#pragma warning restore CS0649
    }

    private static void AssertHugeLocalOverflow(uint blocks = 2)
    {
        const uint threadsPerBlock = 4;
        var output = Enumerable.Repeat(Sentinel, (int)(blocks * threadsPerBlock)).ToArray();

        var exception = Assert.Throws<InsufficientExecutionStackException>(() =>
            StackModelKernels.LaunchHugeLocalOverflowKernel(output, gridDimX: blocks, blockDimX: threadsPerBlock));

        Assert.Contains("thread (1,0,0) of block (0,0,0)", exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"overflowed its stack of {ExpectedStackKiB()} KiB",
            exception.Message,
            StringComparison.Ordinal);
        if (NativeStackTests.IsAddressSanitizedBuild())
        {
            Assert.Contains(
                $"overflowed its stack of {ExpectedStackKiB()} KiB " +
                "(4 times the value of CuriusNativeStackBytes under AddressSanitizer) on the native CPU path",
                exception.Message,
                StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(
                $"overflowed its stack of {ExpectedStackKiB()} KiB on the native CPU path",
                exception.Message,
                StringComparison.Ordinal);
        }
        Assert.Contains("CuriusNativeStackBytes", exception.Message, StringComparison.Ordinal);
        Assert.Equal("(1,0,0)", exception.Data["Curius.ThreadIndex"]);
        Assert.Equal("(0,0,0)", exception.Data["Curius.BlockIndex"]);

        for (int i = 0; i < output.Length; i++)
        {
            Assert.Equal(i == 1 ? Sentinel : 1, output[i]);
        }
    }

    private static (int[] Input, int[] Expected) BuildLargeLocalInputs(uint blocks, uint threadsPerBlock)
    {
        int total = (int)(blocks * threadsPerBlock);
        var input = new int[total];
        var expected = new int[total];
        for (int i = 0; i < total; i++)
        {
            int v = (i * 37 + 11) & 0xFFFF;
            input[i] = v;
            int checksum = 0;
            for (int offset = 4096; offset < 300 * 1024 - 1; offset += 4096)
            {
                checksum += (byte)((v + (offset >> 12)) & 0xFF);
            }

            int mirrored = (int)threadsPerBlock - 1 - (i % (int)threadsPerBlock);
            expected[i] = (v & 0xFF) + ((v >> 8) & 0xFF) * 256 + checksum + mirrored;
        }

        return (input, expected);
    }
}

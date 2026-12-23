#nullable enable
using System.Runtime.InteropServices;
using System.Threading;
using Kassyi.Curius.Tests.Shared.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Kassyi.Curius.Tests.Cpu.Core;

// The stacks that an OS thread keeps between launches (StackThreads.hpp). Process-wide: the probes go through
// NativeLibrary.Load and run OpenMP regions
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public sealed class NativeStackKeptStacksTests(ITestOutputHelper output)
{
    static NativeStackKeptStacksTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void StackPool_RepeatedLaunchesOnOneThread_ReuseTheKeptStacks()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackKeep.cpp", "stack_keep_reuse");
        var reset = (delegate* unmanaged[Cdecl]<void>)library.GetExport("ProbeKeepReset");
        var launch = (delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)library.GetExport("ProbeKeepLaunch");

        ulong created1 = 0, kept1 = 0, created2 = 0, kept2 = 0;
        reset();
        launch(8, &created1, &kept1);
        launch(8, &created2, &kept2);
        reset();

        // mutant: __curius_stack_trim_kept sets want to 0: created2 becomes 8
        Assert.Equal([8UL, 8UL, 0UL, 8UL], [created1, kept1, created2, kept2]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_BlockLargerThanTheCap_KeepsOnly256Stacks()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackKeep.cpp", "stack_keep_cap");
        var reset = (delegate* unmanaged[Cdecl]<void>)library.GetExport("ProbeKeepReset");
        var launch = (delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)library.GetExport("ProbeKeepLaunch");

        ulong created1 = 0, kept1 = 0, created2 = 0, kept2 = 0;
        reset();
        launch(300, &created1, &kept1);
        launch(300, &created2, &kept2);
        reset();

        // mutant: perThread is not applied (want = usable): kept 300 and created2 0
        Assert.Equal([300UL, 256UL, 44UL, 256UL], [created1, kept1, created2, kept2]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_StackOfAnotherSize_IsNeitherReusedNorKept()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackKeep.cpp", "stack_keep_size");
        var otherSize =
            (delegate* unmanaged[Cdecl]<ulong*, ulong*, ulong*, void>)library.GetExport("ProbeKeepOtherSize");

        ulong createdInPool = 0, keptAfter = 0, createdNext = 0;
        otherSize(&createdInPool, &keptAfter, &createdNext);

        // mutants: acquire takes any size: createdInPool 1; trim keeps any size: keptAfter 2
        Assert.Equal([2UL, 1UL, 1UL], [createdInPool, keptAfter, createdNext]);
    }

    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_FiberThatCommittedMoreThan64KiB_IsNotKept()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The commit of a fiber stack is read on Windows x64 only.");
        Skip.IfNot(
            RuntimeInformation.ProcessArchitecture == Architecture.X64,
            "The commit of a fiber stack is read on Windows x64 only.");
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackKeep.cpp", "stack_keep_deep");
        var deep = (delegate* unmanaged[Cdecl]<ulong*, void>)library.GetExport("ProbeKeepDeepFiber");

        ulong kept = 0;
        deep(&kept);

        // mutants: trim does not compare committed, or fiber_main does not record it: kept 4
        Assert.Equal(3UL, kept);
    }

    // A thread that ran before the library was loaded frees its stacks when it ends: MSVC registers the destructor of a
    // thread_local that is a constant initializer only for threads that start after the load
    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_ThreadThatRanBeforeTheLibraryLoaded_FreesItsStacksWhenItEnds()
    {
        Skip.IfNot(
            OperatingSystem.IsWindows(),
            "MSVC registers the destructors of thread_local objects at the load of the library on Windows only.");
        using var early = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        var results = new ulong[3];
        Exception? failure = null;
        nint launchAddress = 0;
        nint totalAddress = 0;
        OsThreadEnd? osThreadEnd = null;
        var thread = new Thread(() =>
        {
            early.Set();
            proceed.Wait();
            if (launchAddress == 0 || totalAddress == 0)
            {
                // the library was not built (skipped or failed): nothing to run
                return;
            }

            try
            {
                osThreadEnd = OsThreadEnd.OfCurrentThread();
                ulong created = 0, kept = 0;
                ((delegate* unmanaged[Cdecl]<uint, ulong*, ulong*, void>)launchAddress)(8, &created, &kept);
                results[0] = kept;
                results[1] = ((delegate* unmanaged[Cdecl]<ulong>)totalAddress)();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.Start();
        early.Wait();

        try
        {
            using var library = NativeStackProbeLibrary.BuildForHostX64(
                "Tasks/NativeStack/StackKeep.cpp", "stack_keep_early");
            var launch = library.GetExport("ProbeKeepLaunch");
            var total = library.GetExport("__curius_stack_get_kept_total");
            ulong before = ((delegate* unmanaged[Cdecl]<ulong>)total)();
            launchAddress = launch;
            totalAddress = total;
            proceed.Set();
            thread.Join();
            Assert.Null(failure);
            Assert.NotNull(osThreadEnd);

            // [WHY] Join returns once .NET marks the thread dead, which can be before the OS thread ends. The
            // destructors of its thread_local objects run at the end of the OS thread, so that end is waited for
            osThreadEnd.WaitOne();
            ulong after = ((delegate* unmanaged[Cdecl]<ulong>)total)();

            // mutant: the constructor of __curius_stack_kept_release is = default: the total does not return
            Assert.Equal([8UL, before + 8UL, before], [results[0], results[1], after]);
        }
        finally
        {
            // a skipped or failed build must not leave the thread waiting: it would keep the test host alive
            proceed.Set();
            thread.Join();
            osThreadEnd?.Dispose();
        }
    }

    // Signaled when the OS thread that created it has ended. The handle is duplicated while that thread runs: opening
    // the thread by its ID later could find another thread that got the same ID
    private sealed class OsThreadEnd : WaitHandle
    {
        private const uint Synchronize = 0x0010_0000;

        private OsThreadEnd(SafeWaitHandle thread)
        {
            SafeWaitHandle = thread;
        }

        public static OsThreadEnd OfCurrentThread()
        {
            nint process = GetCurrentProcess();
            if (!DuplicateHandle(process, GetCurrentThread(), process, out var thread, Synchronize, false, 0))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            }

            return new OsThreadEnd(thread);
        }

        [DllImport("kernel32.dll")]
        private static extern nint GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern nint GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DuplicateHandle(
            nint sourceProcess,
            nint source,
            nint targetProcess,
            out SafeWaitHandle target,
            uint access,
            [MarshalAs(UnmanagedType.Bool)] bool inherit,
            uint options);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void BlockFrames_ResetToFewerAndMoreFrames_ValueInitializesEachFrame()
    {
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/BlockFrames.cpp", "block_frames");
        var reset = (delegate* unmanaged[Cdecl]<int>)library.GetExport("ProbeBlockFramesReset");

        // mutant: reset constructs with ::new (...) TContext; (default initialization): 3 or 4
        Assert.Equal(0, reset());
    }

    // The fibers of the threads that were started and not finished when a block aborted must be destroyed, not kept:
    // a kept one would resume the old kernel body in a later launch
    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackPool_LaunchAfterABlockAbortedAfterBarriers_DoesNotResumeUnfinishedFibers()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Unfinished fibers are told apart from finished ones on Windows only.");
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackAbort.cpp", "stack_abort");
        var launch = (delegate* unmanaged[Cdecl]<int, int, uint, uint, int, int, int*, ulong*, int*, int>)
            library.GetExport("ProbeAbortLaunch");

        var dropKept = (delegate* unmanaged[Cdecl]<int, void>)library.GetExport("ProbeAbortDropKept");
        var values = new int[AbortBlocks * AbortThreadsPerBlock];
        var wrongRounds = new List<string>();
        try
        {
            for (int round = 0; round < 6; round++)
            {
                string? wrongRound = RunAbortRound(launch, round, values);
                if (wrongRound is not null)
                {
                    wrongRounds.Add(wrongRound);
                }
            }
        }
        finally
        {
            // the OpenMP threads of the launches keep their stacks: free them, as the test host lives on
            dropKept(AbortThreads);
        }

        // mutant: ~__curius_stack_block_of keeps every fiber that did not overflow (if (!thread.overflowed) {): the
        // launch after the abort ends more bodies than it has threads
        Assert.Empty(wrongRounds);
    }

    private const uint AbortBlocks = 64;
    private const uint AbortThreadsPerBlock = 64;
    private const int AbortBlock = 5;
    private const int AbortThreads = 8;

    // One launch of the abort probe (rounds 1 and 3 abort block 5 after its barriers); null when every output and the
    // number of finished bodies are the expected ones, else a description of the round
    private unsafe string? RunAbortRound(
        delegate* unmanaged[Cdecl]<int, int, uint, uint, int, int, int*, ulong*, int*, int> launch,
        int round,
        int[] values)
    {
        int mode = round is 1 or 3 ? 1 : 0;
        int salt = 1000 * (round + 1);
        Array.Fill(values, -1);
        ulong created = 0;
        int ends = 0;
        int aborted;
        fixed (int* pValues = values)
        {
            aborted = launch(
                mode, AbortThreads, AbortBlocks, AbortThreadsPerBlock, salt, AbortBlock, pValues, &created, &ends);
        }

        int wrong = 0;
        for (uint gid = 0; gid < AbortBlocks * AbortThreadsPerBlock; gid++)
        {
            if (mode == 1 && gid / AbortThreadsPerBlock == AbortBlock)
            {
                continue;
            }

            if (values[gid] != 64 * ((int)gid * 7 + salt) + 2016 + salt)
            {
                wrong++;
            }
        }

        int expectedEnds = (int)(AbortBlocks * AbortThreadsPerBlock) - (mode == 1 ? (int)AbortThreadsPerBlock : 0);
        if (ends != expectedEnds || aborted != mode)
        {
            wrong++;
        }

        output.WriteLine(
            $"round={round} mode={mode} aborted={aborted} created={created} wrong={wrong} " +
            $"ends={ends}/{expectedEnds}");
        return wrong == 0 ? null : $"round {round}: wrong={wrong} ends={ends}/{expectedEnds} aborted={aborted}";
    }
}

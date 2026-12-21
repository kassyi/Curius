#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Kassyi.Curius.Tests.Shared.Differential;
using Kassyi.Curius.Tests.Shared.Tasks;

namespace Kassyi.Curius.Tests.Cpu.Core;

// The stack model under AddressSanitizer (StackThreads.hpp): what a launch leaves in the state of the sanitizer. The
// modules need the runtime of the sanitizer in the process, which the sanitized test run (`just test-sanitized
// --stack-model`) provides; elsewhere these tests skip. Process-wide: the probes go through NativeLibrary.Load
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public sealed class NativeStackAsanTests(ITestOutputHelper output)
{
    private const string ProbeCase = "Tasks/NativeStack/StackAsan.cpp";
    private const int ThreadsPerBlock = 8;

    static NativeStackAsanTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    private static readonly string s_dllPath = DiffPaths.NativeLibraryPath(typeof(NativeStackAsanTests).Assembly);

    private readonly record struct AsanLaunch(
        ulong Residue,
        ulong CreatedNext,
        ulong Kept,
        int Disposed,
        int FirstKept,
        int Escaped);

    private static void RequireSanitizedProbe()
    {
        Skip.IfNot(
            NativeStackTests.IsAddressSanitizedBuild(),
            "Needs the sanitized build with the runtime of AddressSanitizer in the process " +
            "(just test-sanitized --stack-model).");
        Skip.IfNot(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "Native stacks run on Windows and Linux.");
    }

    private static unsafe AsanLaunch Launch(NativeStackProbeLibrary library, int mode)
    {
        var launch = (delegate* unmanaged[Cdecl]<int, uint, ulong*, ulong*, ulong*, int*, int*, int*, void>)
            library.GetExport("ProbeAsanLaunch");
        ulong residue = 0, createdNext = 0, kept = 0;
        int disposed = 0, firstKept = 0, escaped = 0;
        launch(mode, ThreadsPerBlock, &residue, &createdNext, &kept, &disposed, &firstKept, &escaped);
        return new AsanLaunch(residue, createdNext, kept, disposed, firstKept, escaped);
    }

    // A thread that ends leaves nothing behind: the fake stack it used is destroyed by its last switch, and its frames
    // are poisoned no more
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StackAsan_BlockBarrierKernels_ReportNothingAndLeaveNoResidue()
    {
        Skip.IfNot(NativeStackTests.IsStackBuild(), "Runs only when CuriusNativeBarrierModel=Stack.");
        Skip.IfNot(NativeStackTests.IsAddressSanitizedBuild(), "Runs only in a build with AddressSanitizer.");
        DiffPaths.EnsureNativeLibrary(s_dllPath);
        const int Blocks = 64;
        const int Threads = 32;
        ulong before = ReadResidue();
        var buffer = new int[Blocks * Threads];
        var output = new int[Blocks * Threads];
        var scratch = new int[Threads];
        var loopOutput = new int[Threads];

        NativeStackKernels.LaunchMultiBlockNeighbourKernel(buffer, output, gridDimX: Blocks, blockDimX: Threads);
        NativeStackKernels.LaunchLoopBarrierLocalsKernel(scratch, loopOutput, blockDimX: Threads);
        ulong after = ReadResidue();

        // mutant: __curius_stack_yield does not clear asan_fake after the switch back: a thread that waited at a
        // barrier and ended still carries the old value at the release (Linux): the residue grows
        Assert.Equal(10002, output[0]);
        Assert.Equal((Blocks * 10000) + 1, output[(Blocks * Threads) - 1]);
        Assert.Equal(before, after);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackAsan_ThreadsThatAllEnd_LeaveNoResidueAndTheStacksAreKept()
    {
        RequireSanitizedProbe();
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            ProbeCase, "stack_asan_end", sanitizers: NativeSanitizers.Address);

        var result = Launch(library, mode: 0);
        output.WriteLine(result.ToString());

        Assert.Equal(0, result.Escaped);
        Assert.Equal(0UL, result.Residue);
        Assert.Equal((ulong)ThreadsPerBlock, result.Kept);
        Assert.Equal(0UL, result.CreatedNext);
    }

    // Threads that wait at the barrier while the block is dropped are never resumed. On Linux the launcher destroys the
    // fake stack of each by a pseudo switch and the stacks go back to the pool; on Windows the fibers are deleted
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void StackAsan_BlockDroppedWithWaitingThreads_LeavesNoResidue()
    {
        RequireSanitizedProbe();
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            ProbeCase, "stack_asan_drop", sanitizers: NativeSanitizers.Address);

        var result = Launch(library, mode: 1);
        output.WriteLine(result.ToString());

        // mutants: the pseudo switch is dropped: Linux counts the fake stacks (residue 7); the unpoison is dropped:
        // both count the poison of the frame of 96 KiB that each waiting thread holds, which is too large for the fake
        // stack and so lives on the real stack
        Assert.Equal(1, result.Escaped);
        Assert.Equal(1, result.FirstKept);
        Assert.Equal(0UL, result.Residue);
        if (OperatingSystem.IsLinux())
        {
            // Every stack went back to the pool, the one of the thread that ended included
            Assert.Equal((ulong)ThreadsPerBlock, result.Kept);
            Assert.Equal(0UL, result.CreatedNext);
        }
        else
        {
            // Only the fiber of the thread that ended is kept: the others were deleted
            Assert.Equal(1UL, result.Kept);
            Assert.Equal((ulong)ThreadsPerBlock - 1, result.CreatedNext);
        }
    }

    // The thread that waits does not run its Dispose (a state machine that is dropped does not either), and the failure
    // that the launch reports is the first one
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void StackAsan_BlockDroppedWithWaitingThreadsInUsing_RunsNoDispose()
    {
        RequireSanitizedProbe();
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            ProbeCase, "stack_asan_using", sanitizers: NativeSanitizers.Address);

        var result = Launch(library, mode: 2);
        output.WriteLine(result.ToString());

        Assert.Equal(1, result.Escaped);
        Assert.Equal(0, result.Disposed);
        Assert.Equal(1, result.FirstKept);
        Assert.Equal(0UL, result.Residue);
    }

    // An exception that leaves three instrumented frames and is caught at the root of the stack leaves their redzones
    // poisoned, unless the sanitizer is told that the frames are gone
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void StackAsan_FailureThreeFramesDeep_CaughtAtTheRootLeavesNoResidue()
    {
        RequireSanitizedProbe();
        using var library = NativeStackProbeLibrary.BuildForHostX64(
            ProbeCase, "stack_asan_deep", sanitizers: NativeSanitizers.Address);

        var result = Launch(library, mode: 3);
        output.WriteLine(result.ToString());

        Assert.Equal(0, result.Escaped);
        Assert.Equal(0UL, result.Residue);
        Assert.Equal((ulong)ThreadsPerBlock, result.Kept);
    }

    // The frames are larger under the sanitizer, so a stack reserves four times the bytes
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackAsan_Reserve_IsFourTimesTheDefaultUnderTheSanitizerOnly()
    {
        RequireSanitizedProbe();
        using var sanitized = NativeStackProbeLibrary.BuildForHostX64(
            ProbeCase, "stack_asan_reserve", sanitizers: NativeSanitizers.Address);
        using var plain = NativeStackProbeLibrary.BuildForHostX64(ProbeCase, "stack_plain_reserve");

        ulong sanitizedReserve = ((delegate* unmanaged[Cdecl]<ulong>)sanitized.GetExport("ProbeAsanReserve"))();
        ulong plainReserve = ((delegate* unmanaged[Cdecl]<ulong>)plain.GetExport("ProbeAsanReserve"))();

        Assert.Equal(4UL * 1024UL * 1024UL, sanitizedReserve);
        Assert.Equal(1024UL * 1024UL, plainReserve);
    }

    // Each suspended thread holds a fake stack, a mapping of its own, so a stack costs three VMAs of the budget under
    // the sanitizer and two without it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public unsafe void StackAsan_ThreadLimit_CountsTheFakeStackOfEveryThread()
    {
        RequireSanitizedProbe();
        Skip.IfNot(OperatingSystem.IsLinux(), "The VMA budget of the stacks applies on Linux only.");
        using var sanitized = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackVmaBudget.cpp", "stack_asan_vma", sanitizers: NativeSanitizers.Address);
        using var plain = NativeStackProbeLibrary.BuildForHostX64(
            "Tasks/NativeStack/StackVmaBudget.cpp", "stack_plain_vma");

        const ulong ThreadsPerBlock = 2;
        const nuint Budget = 12;
        int sanitizedLimit =
            ((delegate* unmanaged[Cdecl]<ulong, long, nuint, int>)sanitized.GetExport("ProbeThreadLimit"))(
                ThreadsPerBlock, 1_000L, Budget);
        int plainLimit =
            ((delegate* unmanaged[Cdecl]<ulong, long, nuint, int>)plain.GetExport("ProbeThreadLimit"))(
                ThreadsPerBlock, 1_000L, Budget);
        int maxOmpThreads = ((delegate* unmanaged[Cdecl]<int>)plain.GetExport("ProbeMaxOmpThreads"))();
        output.WriteLine($"maxOmpThreads={maxOmpThreads}, sanitized={sanitizedLimit}, plain={plainLimit}");

        // 12 VMAs hold 6 stacks of 2 VMAs or 4 stacks of 3 VMAs; a block has 2 threads, so 3 or 2 blocks run at once
        Assert.Equal(Math.Min(maxOmpThreads, (int)(Budget / 3 / ThreadsPerBlock)), sanitizedLimit);
        Assert.Equal(Math.Min(maxOmpThreads, (int)(Budget / 2 / ThreadsPerBlock)), plainLimit);
    }

    // The residue of the launches so far in the module of the kernels of this assembly
    private static unsafe ulong ReadResidue()
    {
        var export = NativeLibrary.GetExport(NativeLibrary.Load(s_dllPath), "__curius_stack_get_asan_residue_count");
        return ((delegate* unmanaged[Cdecl]<ulong>)export)();
    }
}

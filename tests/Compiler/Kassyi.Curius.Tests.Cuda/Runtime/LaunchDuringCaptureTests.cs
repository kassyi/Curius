#nullable enable
using System.Buffers;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Tests.Shared.Differential;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cuda.Runtime;

/// <summary>
/// A launch through a generated launcher while a stream is being captured into a CUDA graph: it succeeds and leaves the
/// capture alone when the capture is of another stream, and it throws before it touches the capture when the two conflict.
/// </summary>
/// <remarks>
/// While a context of <c>cuCtxCreate</c> is alive, a call that the driver refuses during a capture ends the process with
/// an access violation (NVIDIA bug 7081224), so the tests with such a context run in a child process.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class LaunchDuringCaptureTests
{
    private const uint BlockingStream = 0;
    private const uint NonBlockingStream = 1;

    private static readonly CUstreamCaptureMode[] s_modes =
        [CUstreamCaptureMode.Global, CUstreamCaptureMode.ThreadLocal, CUstreamCaptureMode.Relaxed];

    // mutant: RelaxedDriverCalls.cs:MemAllocAsyncAndCopy `using (relaxed)` removed (the thread stays relaxed)
    // mutant: LaunchDriverCalls.cs:Wait calls CudaDriverApi.cuStreamSynchronize (the child ends with 0xC0000005)
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchArray));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefAndOutLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchRefAndOut));

    // mutant: LaunchDriverCalls.cs:Allocate calls CudaDriverApi.cuMemAllocAsync
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StructLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchStruct));

    // The launcher copies nothing and still waits for the launch
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ScalarOnlyLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchScalarOnly));

    // The device pointer launcher of a kernel that returns a value allocates the result and waits for it
    // mutant: LaunchDriverCalls.cs:Free calls CudaDriverApi.cuMemFreeAsync
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReturningPointerLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchReturningPointer));

    // The device pointer launcher of a cooperative kernel with AsParallel() allocates and frees its scratch in the call
    // that launches
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch does not enter the relaxed mode
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ParallelAggregatePointerLaunch_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchParallelSum));

    // mutant: ModuleKernelLaunchEmitter.cs:EmitLaunchSynchronization writes CudaDriverApi.cuStreamSynchronize
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ModuleLaunchWithAStream_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () => AssertSucceedsDuringCaptures(LaunchModuleOnStream, capturesBlocking: false));

    // A module launcher without a stream parameter waits for its whole context, so the capture is of another context
    // mutant: LaunchDriverCalls.cs:WaitForContext calls CudaDriverApi.cuCtxSynchronize
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ModuleLaunchWithoutAStream_WhileAnotherContextCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () =>
        {
            using var context = IsolatedContext.Create();
            var (primary, isolated) = (Primary(), Isolated(context));
            foreach (var mode in s_modes)
            {
                AssertSucceedsDuringCapture(LaunchModule, isolated, primary, NonBlockingStream, mode, true);
                AssertSucceedsDuringCapture(LaunchModule, primary, isolated, BlockingStream, mode, true);
            }
        });

    // Without a context of cuCtxCreate the driver returns CUDA_ERROR_STREAM_CAPTURE_UNSUPPORTED for the refused calls
    // and invalidates the capture
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Launches_InThePrimaryContextDuringACapture_SucceedAndKeepTheCapture()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var primary = Primary();
        foreach (var launch in new Action<IntPtr>[] { LaunchArray, LaunchStruct, LaunchParallelSum })
        {
            AssertSucceedsDuringCapture(launch, primary, primary, BlockingStream, CUstreamCaptureMode.Global,
                capturesOnThisThread: true);
        }
    }

    // The first launch in a context loads the module while the stream captures
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FirstLaunchInTheContext_WhileAnotherStreamCaptures_SucceedsAndKeepsTheCapture() =>
        RunInChild(static () =>
        {
            using var context = IsolatedContext.Create();
            var isolated = Isolated(context);
            AssertSucceedsDuringCapture(LaunchArray, isolated, isolated, NonBlockingStream,
                CUstreamCaptureMode.Global, capturesOnThisThread: true, launchesBefore: false);
        });

    // mutant: LaunchDriverCalls.cs:ThrowIfCapturing `launcherWaits && ` with `status != None` negated
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `kernel.ReturnsValue ||` removed (LaunchReturningPointer)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WaitingLaunches_OnTheCapturedStream_ThrowAndKeepTheCapture() =>
        RunInChild(static () =>
        {
            using var isolated = IsolatedContext.Create();
            foreach (var context in new[] { Primary(), Isolated(isolated) })
            {
                foreach (var kind in new[] { BlockingStream, NonBlockingStream })
                {
                    foreach (var mode in s_modes)
                    {
                        AssertOwnStreamRefused(LaunchArray, "LaunchDuringCaptureKernels.AddOneKernel", context, kind, mode);
                        AssertOwnStreamRefused(LaunchRefAndOut, "LaunchDuringCaptureKernels.AddToTotalKernel", context, kind, mode);
                        AssertOwnStreamRefused(LaunchReturningPointer, "LaunchDuringCaptureKernels.TwiceKernel", context, kind, mode);
                        AssertOwnStreamRefused(LaunchModuleOnStream, "ModuleArgumentKernels.ScaleOnStream", context, kind, mode);
                        if (DiffPaths.IsCudaCheckedBuild)
                        {
                            // The launchers of the checked build do not wait after a captured launch
                            continue;
                        }

                        AssertOwnStreamRefused(LaunchStruct, "LaunchDuringCaptureKernels.AddOneToHeldKernel", context, kind, mode);
                        AssertOwnStreamRefused(LaunchScalarOnly, "LaunchDuringCaptureKernels.ScalarOnlyKernel", context, kind, mode);
                    }
                }
            }
        });

    // The default stream waits for the blocking streams of its context, so every launch on it conflicts, one that only
    // launches included
    // mutant: LaunchDriverCalls.cs:ThrowIfCapturing the CudaErrorStreamCaptureImplicit branch removed
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launches_OnTheDefaultStreamWhileABlockingStreamCaptures_ThrowAndKeepTheCapture() =>
        RunInChild(static () =>
        {
            using var isolated = IsolatedContext.Create();
            foreach (var context in new[] { Primary(), Isolated(isolated) })
            {
                foreach (var mode in s_modes)
                {
                    AssertDefaultStreamRefused(LaunchArray, "LaunchDuringCaptureKernels.AddOneKernel", context, mode);
                    AssertDefaultStreamRefused(LaunchPointer, "LaunchDuringCaptureKernels.AddOneKernel", context, mode);
                    AssertDefaultStreamRefused(LaunchParallelSum, "LaunchDuringCaptureKernels.ParallelSumKernel", context, mode);
                    AssertDefaultStreamRefused(LaunchModule, "ModuleArgumentKernels.Scale", context, mode);
                    AssertDefaultStreamRefused(LaunchModuleOnStream, "ModuleArgumentKernels.ScaleOnStream", context, mode);
                }
            }
        });

    // A ref array that the kernel may assign has a check of its own in front of the epoch
    // mutant: ArrayReferenceMatch.cs:ThrowIfCapturing the query calls CudaDriverApi.cuStreamIsCapturing
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SlotCheck_OnTheDefaultStreamWhileABlockingStreamCaptures_ThrowsAndKeepsTheCapture()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        AssertRefused("SomeKernel", Primary(), BlockingStream, CUstreamCaptureMode.Global,
            static _ => ArrayReferenceMatch.ThrowIfCapturing(IntPtr.Zero, "SomeKernel", "a"));
    }

    // The launch itself is on another stream; its buffers are copied back on the default stream
    // mutant: ModuleKernelLaunchEmitter.cs:EmitCopyBackCheck returns at once
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ModuleLaunchWithAStream_WhileABlockingStreamCaptures_ThrowsOnlyWhenItCopiesBack()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var primary = Primary();
        using var other = InContext(primary, static () => new CudaStream());
        AssertRefused("ModuleArgumentKernels.ScaleOnStream", primary, BlockingStream, CUstreamCaptureMode.Global,
            _ => LaunchModuleOnStream(other.Handle));

        // An empty array has nothing to copy back
        // mutant: ModuleKernelLaunchEmitter.cs:EmitCopyBackCheck writes `Length >= 0`
        AssertSucceedsDuringCapture(
            static stream => ModuleArgumentKernels.ScaleOnStream([], 0, 2f, 1, stream), primary, primary,
            BlockingStream, CUstreamCaptureMode.Global, capturesOnThisThread: true);
    }

    // A wait for the whole context conflicts with a non-blocking stream that is being captured, which no query shows
    // beforehand: the driver refuses the wait and invalidates the capture, and the process goes on
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ModuleLaunchWithoutAStream_WhileANonBlockingStreamOfItsContextCaptures_ThrowsTheErrorOfTheDriver() =>
        RunInChild(static () =>
        {
            using var isolated = IsolatedContext.Create();
            isolated.Run(static () =>
            {
                var stream = CreateStream(NonBlockingStream);
                CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Global));
                var thrown = Record.Exception(static () => LaunchModule(IntPtr.Zero));
                var mode = ExchangeMode(CUstreamCaptureMode.Global);
                var end = CudaDriverApi.cuStreamEndCapture(stream, out _);
                CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));

                Assert.Equal(CUresult.CudaErrorStreamCaptureUnsupported, Assert.IsType<CudaException>(thrown).Result);
                Assert.Equal(CUresult.CudaErrorStreamCaptureInvalidated, end);
                Assert.Equal(CUstreamCaptureMode.Global, mode);
                LaunchModule(IntPtr.Zero);
            });
        });

    // A launcher that only launches is recorded, as is the scratch of AsParallel(): the graph runs it at the replay
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture returns true
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RecordablePointerLaunches_OnTheCapturedStream_RunAtTheReplay()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var counter = new GpuBuffer<int>(1);
        using var data = new GpuBuffer<int>(8);
        using var sums = new GpuBuffer<int>(4);
        counter.CopyToDevice([40]);
        data.CopyToDevice([1, 2, 3, 4, 5, 6, 7, 8]);
        sums.CopyToDevice([0, 0, 0, 0]);

        using var graph = CapturedGraph.Capture(stream, handle =>
        {
            LaunchDuringCaptureKernels.LaunchAddOneKernelPtr(counter.ToProxy(), blockDimX: 1, hStream: handle);
            LaunchDuringCaptureKernels.LaunchParallelSumKernelPtr(data.ToProxy(), sums.ToProxy(), gridDimX: 2,
                blockDimX: 2, hStream: handle);
        });
        Assert.Equal([40], Read(counter));
        Assert.Equal([0, 0, 0, 0], Read(sums));

        graph.Launch(stream);
        stream.Synchronize();
        Assert.Equal([41], Read(counter));
        Assert.Equal([36, 36, 36, 36], Read(sums));
    }

    // The launchers of the checked build do not wait after a captured launch, so one that copies nothing is recorded
    // mutant: LaunchDriverCalls.cs:ThrowIfCapturing `launcherWaits && ` removed
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NextLaunchEpoch_OnTheCapturedStream_RefusesOnlyALauncherThatWaits()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        var stream = CreateStream(NonBlockingStream);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.ThreadLocal));
        var recorded = LaunchErrorRecords.NextLaunchEpoch(stream, launcherConsumes: true, launcherWaits: false, "K");
        var thrown = Record.Exception(() =>
            LaunchErrorRecords.NextLaunchEpoch(stream, launcherConsumes: true, launcherWaits: true, "K"));
        EndAndDestroy(stream);

        Assert.Equal(0u, recorded);
        Assert.IsType<InvalidOperationException>(thrown);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ScalarOnlyLaunch_OfTheCheckedBuildOnTheCapturedStream_IsRecorded()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        Skip.IfNot(DiffPaths.IsCudaCheckedBuild, "Only the launcher of the checked build does not wait.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        using var graph = CapturedGraph.Capture(stream, LaunchScalarOnly);
        graph.Launch(stream);
        stream.Synchronize();

        Assert.Null(Record.Exception(static () => DeviceErrorSlot.ThrowIfDeviceError()));
    }

    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `IsInReference: false, ` removed
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InLaunchWithAnEmptyArray_OfTheCheckedBuildOnTheCapturedStream_IsRecorded()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        Skip.IfNot(DiffPaths.IsCudaCheckedBuild, "Only the launcher of the checked build does not wait.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        using var graph = CapturedGraph.Capture(stream, static handle =>
            LaunchDuringCaptureKernels.LaunchAddInToArrayKernel([], 3, blockDimX: 1, hStream: handle));
        graph.Launch(stream);
        stream.Synchronize();

        Assert.Null(Record.Exception(static () => DeviceErrorSlot.ThrowIfDeviceError()));
    }

    // An in argument inside an array that a struct holds shares its copy, which waits: the launcher finds that when it
    // compares the arguments, in a checked build. The epoch of a kernel that waits at a grid barrier adds a node to the
    // graph, which a refused launch must not leave there
    // mutant: KernelLaunchEmitter.cs:RefusesOverlapDuringCapture returns false (checked build)
    // mutant: KernelLaunchEmitter.cs:TakesEpochAfterGroups returns false (checked build)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void LaunchWithOverlappingArguments_OnTheCapturedStream_ThrowsAndKeepsTheCapture()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        AssertOwnStreamRefused(LaunchOverlappingStruct, "LaunchDuringCaptureKernels.AddToHeldKernel", Primary(),
            NonBlockingStream, CUstreamCaptureMode.ThreadLocal);
        AssertOwnStreamRefused(LaunchOverlappingStructWithBarrier,
            "LaunchDuringCaptureKernels.AddToHeldAndSyncKernel", Primary(), NonBlockingStream,
            CUstreamCaptureMode.ThreadLocal);
    }

    // The same launches on a stream that is not captured
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LaunchWithOverlappingArguments_OnAStreamThatIsNotCaptured_AddsTheValueOnce()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        LaunchOverlappingStruct(stream.Handle);
        LaunchOverlappingStructWithBarrier(stream.Handle);
    }

    // The Span of a Memory<T> argument runs code of the caller, which keeps the capture mode of the thread
    // mutant: LaunchDriverCalls.cs:Allocate enters RelaxedCaptureMode without leaving it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LaunchWithAMemory_RunsTheCodeOfTheCallerInItsOwnCaptureMode()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var manager = new ModeRecordingMemory([4]);
        var before = ExchangeMode(CUstreamCaptureMode.ThreadLocal);
        try
        {
            LaunchDuringCaptureKernels.LaunchAddOneToMemoryKernel(manager.Memory, blockDimX: 1, hStream: stream.Handle);
        }
        finally
        {
            ExchangeMode(before);
        }

        Assert.Equal([5], manager.Values);
        Assert.NotEmpty(manager.Modes);
        Assert.All(manager.Modes, static mode => Assert.Equal(CUstreamCaptureMode.ThreadLocal, mode));
    }

    // A driver call of the launch that fails restores the mode of the thread
    // mutant: RelaxedDriverCalls.cs:MemAllocAsyncAndCopy `using (relaxed)` removed
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AllocateAndCopy_AfterAFailedAllocation_RestoresTheCaptureMode()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        var before = ExchangeMode(CUstreamCaptureMode.ThreadLocal);
        var device = new IntPtr(1);
        var handle = stream.Handle;
        var thrown = Record.Exception(() =>
            LaunchDriverCalls.AllocateAndCopy(out device, IntPtr.Zero, new IntPtr(1L << 50), handle));
        var after = ExchangeMode(before);

        Assert.NotNull(thrown);
        Assert.Equal(IntPtr.Zero, device);
        Assert.Equal(CUstreamCaptureMode.ThreadLocal, after);
    }

    private static void LaunchArray(IntPtr stream)
    {
        int[] data = [4];
        LaunchDuringCaptureKernels.LaunchAddOneKernel(data, blockDimX: 1, hStream: stream);
        Assert.Equal([5], data);
    }

    private static void LaunchRefAndOut(IntPtr stream)
    {
        var total = 10;
        LaunchDuringCaptureKernels.LaunchAddToTotalKernel(3, ref total, out var copy, blockDimX: 1, hStream: stream);
        Assert.Equal((13, 3), (total, copy));
    }

    private static void LaunchStruct(IntPtr stream)
    {
        var holder = new LaunchDuringCaptureHolder { Items = [6] };
        LaunchDuringCaptureKernels.LaunchAddOneToHeldKernel(holder, blockDimX: 1, hStream: stream);
        Assert.Equal([7], holder.Items);
    }

    private static void LaunchOverlappingStruct(IntPtr stream)
    {
        var holder = new LaunchDuringCaptureHolder { Items = [6] };
        LaunchDuringCaptureKernels.LaunchAddToHeldKernel(holder, in holder.Items[0], blockDimX: 1, hStream: stream);
        Assert.Equal([12], holder.Items);
    }

    private static void LaunchOverlappingStructWithBarrier(IntPtr stream)
    {
        var holder = new LaunchDuringCaptureHolder { Items = [6] };
        LaunchDuringCaptureKernels.LaunchAddToHeldAndSyncKernel(holder, in holder.Items[0], blockDimX: 1,
            hStream: stream);
        Assert.Equal([12], holder.Items);
    }

    private static void LaunchScalarOnly(IntPtr stream) =>
        LaunchDuringCaptureKernels.LaunchScalarOnlyKernel(1, blockDimX: 1, hStream: stream);

    private static void LaunchReturningPointer(IntPtr stream) =>
        Assert.Equal([42], LaunchDuringCaptureKernels.LaunchTwiceKernelPtr(21, blockDimX: 1, hStream: stream));

    private static void LaunchPointer(IntPtr stream)
    {
        using var data = new GpuBuffer<int>(1);
        LaunchDuringCaptureKernels.LaunchAddOneKernelPtr(data.ToProxy(), blockDimX: 1, hStream: stream);
    }

    // The results are read on the stream of the launch: GpuBuffer<T>.CopyToHost uses the default stream
    private static unsafe void LaunchParallelSum(IntPtr stream)
    {
        using var data = new GpuBuffer<int>(8);
        using var sums = new GpuBuffer<int>(4);
        data.CopyToDevice([1, 2, 3, 4, 5, 6, 7, 8]);
        LaunchDuringCaptureKernels.LaunchParallelSumKernelPtr(data.ToProxy(), sums.ToProxy(), gridDimX: 2,
            blockDimX: 2, hStream: stream);
        var values = new int[4];
        fixed (int* host = values)
        {
            CudaException.ThrowIfError(
                CudaDriverApi.cuMemcpyDtoHAsync_v2((IntPtr)host, sums.DevicePointer, 4 * sizeof(int), stream));
            CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(stream));
        }

        Assert.Equal([36, 36, 36, 36], values);
    }

    private static void LaunchModuleOnStream(IntPtr stream)
    {
        float[] data = [3];
        ModuleArgumentKernels.ScaleOnStream(data, 1, 2f, 1, stream);
        Assert.Equal([6f], data);
    }

    private static void LaunchModule(IntPtr stream)
    {
        float[] data = [3];
        ModuleArgumentKernels.Scale(data, 1, 2f, 1, 1);
        Assert.Equal([6f], data);
    }

    // With a context of cuCtxCreate alive: the capture and the launch in that context, in the primary context, or in one
    // each; both kinds of captured stream; every capture mode; the capture on the launching thread or on another one
    private static void AssertSucceedsDuringCaptures(Action<IntPtr> launch, bool capturesBlocking = true)
    {
        using var context = IsolatedContext.Create();
        var (primary, isolated) = (Primary(), Isolated(context));
        (NamedContext Captures, NamedContext Launches)[] contexts =
            [(isolated, isolated), (primary, primary), (isolated, primary), (primary, isolated)];
        uint[] kinds = capturesBlocking ? [NonBlockingStream, BlockingStream] : [NonBlockingStream];
        foreach (var (captures, launches) in contexts)
        {
            foreach (var kind in kinds)
            {
                foreach (var mode in s_modes)
                {
                    AssertSucceedsDuringCapture(launch, captures, launches, kind, mode, capturesOnThisThread: true);
                    AssertSucceedsDuringCapture(launch, captures, launches, kind, mode, capturesOnThisThread: false);
                }
            }
        }
    }

    // Launches on a stream of its own while another stream captures: the launch checks its result, the mode of the
    // thread is the one it had, and the capture is still valid and holds nothing of the launch
    private static void AssertSucceedsDuringCapture(Action<IntPtr> launch, NamedContext capturing,
        NamedContext launching, uint kind, CUstreamCaptureMode mode, bool capturesOnThisThread,
        bool launchesBefore = true)
    {
        InCase($"capture in the {capturing.Name} context on {(capturesOnThisThread ? "this" : "another")} thread, " +
               $"{KindName(kind)} stream, mode {mode}; launch in the {launching.Name} context, " +
               $"{(launchesBefore ? "not " : "")}the first one", () =>
        {
            var other = InContext(launching, static () => CreateStream(NonBlockingStream));
            if (launchesBefore)
            {
                InContext(launching, () => { launch(other); return 0; });
            }

            Exception? thrown = null;
            var threadMode = CUstreamCaptureMode.Relaxed;
            CaptureWhile(capturing, kind, mode, capturesOnThisThread, () => InContext(launching, () =>
            {
                thrown = Record.Exception(() => launch(other));
                threadMode = ExchangeMode(CUstreamCaptureMode.Global);
                return 0;
            }));

            Assert.Null(thrown);
            Assert.Equal(CUstreamCaptureMode.Global, threadMode);
            InContext(launching, () =>
            {
                launch(other);
                CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(other));
                return 0;
            });
        });
    }

    // Runs body on this thread while a stream of the context captures, begun and ended on this thread or on another one (a
    // thread-local capture ends on the thread that began it); the capture is then still valid and empty
    private static void CaptureWhile(NamedContext context, uint kind, CUstreamCaptureMode mode, bool onThisThread, Action body)
    {
        using var begun = new ManualResetEventSlim();
        using var bodyEnded = new ManualResetEventSlim();
        if (onThisThread)
        {
            Capture(body);
            return;
        }

        Exception? error = null;
        var thread = new Thread(() =>
        {
            error = Record.Exception(() => Capture(() => { begun.Set(); bodyEnded.Wait(); }));
            begun.Set();
        });
        thread.Start();
        begun.Wait();
        try
        {
            body();
        }
        finally
        {
            bodyEnded.Set();
            thread.Join();
        }

        Assert.Null(error);

        void Capture(Action whileCapturing) => InContext(context, () =>
        {
            var captured = CreateStream(kind);
            CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(captured, mode));
            whileCapturing();
            AssertCurrent(context);
            AssertCaptureIsValidAndEmpty(captured);
            return 0;
        });
    }

    private static void AssertOwnStreamRefused(Action<IntPtr> launch, string kernel, NamedContext context, uint kind,
        CUstreamCaptureMode mode) =>
        AssertRefused(kernel, context, kind, mode, launch);

    private static void AssertDefaultStreamRefused(Action<IntPtr> launch, string kernel, NamedContext context,
        CUstreamCaptureMode mode) =>
        AssertRefused(kernel, context, BlockingStream, mode, _ => launch(IntPtr.Zero));

    // Launches while a stream of the context captures; the argument of the launch is the captured stream. The launch
    // names the kernel, the mode of the thread is the one it had, and the capture is still valid and holds nothing of it
    private static void AssertRefused(string kernel, NamedContext context, uint kind, CUstreamCaptureMode mode,
        Action<IntPtr> launch) =>
        InCase($"{kernel}, {KindName(kind)} stream captured in the {context.Name} context, mode {mode}", () =>
            InContext(context, () =>
            {
                var captured = CreateStream(kind);
                CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(captured, mode));
                var thrown = Record.Exception(() => launch(captured));
                var threadMode = ExchangeMode(CUstreamCaptureMode.Global);
                AssertCurrent(context);
                AssertCaptureIsValidAndEmpty(captured);

                var error = Assert.IsType<InvalidOperationException>(thrown);
                Assert.Contains($"'{kernel}'", error.Message);
                Assert.Contains("captured into a CUDA Graph", error.Message);
                Assert.Equal(CUstreamCaptureMode.Global, threadMode);
                return 0;
            }));

    // Ends the capture and destroys the stream
    private static void AssertCaptureIsValidAndEmpty(IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        Assert.Equal(CUresult.CudaSuccess, end);
        nuint nodes = 0;
        CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes));
        CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal((nuint)0, nodes);
    }

    private static void EndAndDestroy(IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(stream, out var graph));
        CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));
    }

    private static IntPtr CreateStream(uint kind)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, kind));
        CudaException.ThrowIfError(CudaDriverApi.cuStreamGetCtx(stream, out var owner));
        Assert.Equal(CurrentContext(), owner);
        return stream;
    }

    private static CUstreamCaptureMode ExchangeMode(CUstreamCaptureMode mode)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode));
        return mode;
    }

    private static int[] Read(GpuBuffer<int> buffer)
    {
        var values = new int[buffer.Length];
        buffer.CopyToHost(values);
        return values;
    }

    // The primary context, whatever scope this thread has open: a new thread has none
    private static NamedContext Primary()
    {
        var handle = IntPtr.Zero;
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(() =>
        {
            handle = CudaTestEnvironment.InContext(static () => CurrentContext());
        }));
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.NotEqual(IntPtr.Zero, handle);
        return new NamedContext("primary", handle);
    }

    private static NamedContext Isolated(IsolatedContext context)
    {
        Assert.NotEqual(IntPtr.Zero, context.Handle);
        Assert.NotEqual(Primary().Handle, context.Handle);
        return new NamedContext("isolated", context.Handle);
    }

    // [WHY] The context is always a handle: a scope of IntPtr.Zero keeps the context of the scope around it
    private static T InContext<T>(NamedContext context, Func<T> action)
    {
        Assert.NotEqual(IntPtr.Zero, context.Handle);
        using var scope = new GpuKernelLoader.CudaContextScope(context.Handle);
        AssertCurrent(context);
        return action();
    }

    private static void AssertCurrent(NamedContext context) => Assert.Equal(context.Handle, CurrentContext());

    private static IntPtr CurrentContext()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out var current));
        return current;
    }

    private static string KindName(uint kind) => kind == BlockingStream ? "blocking" : "non-blocking";

    // Names the combination that failed; an access violation ends the process before the assertion, so the name is also
    // written first, and a failed child shows it
    private static void InCase(string description, Action body)
    {
        Console.Error.WriteLine($"Case: {description}");
        var error = Record.Exception(body);
        Assert.True(error is null, $"Case: {description}\n{error}");
    }

    private static void RunInChild(Action body, [CallerMemberName] string testMethodName = "")
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (IsolatedTestProcess.IsChild(testMethodName))
        {
            body();
            return;
        }

        IsolatedTestProcess.Run(typeof(LaunchDuringCaptureTests), testMethodName);
    }

    private readonly record struct NamedContext(string Name, IntPtr Handle);

    // Records the capture mode of the thread whenever a launcher reads the memory
    private sealed class ModeRecordingMemory(int[] values) : MemoryManager<int>
    {
        public int[] Values => values;

        public List<CUstreamCaptureMode> Modes { get; } = [];

        public override Span<int> GetSpan()
        {
            var mode = ExchangeMode(CUstreamCaptureMode.Global);
            ExchangeMode(mode);
            Modes.Add(mode);
            return values;
        }

        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        public override void Unpin() => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
        }
    }
}

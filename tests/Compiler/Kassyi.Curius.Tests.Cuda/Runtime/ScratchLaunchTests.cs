#nullable enable
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Tests.Shared.Differential;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Cuda.Runtime;

/// <summary>
/// The launch that allocates and frees its grid scratch in one relaxed scope
/// (<see cref="RelaxedDriverCalls.LaunchCooperativeWithScratch{TDriver}"/>): whichever call fails, the thread gets its
/// capture mode back, the scratch is freed once if it was allocated, and the launcher throws what separate calls throw.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public unsafe class ScratchLaunchTests
{
    private static readonly IntPtr s_address = 0x1000;

    private static readonly CUstreamCaptureMode[] s_modes =
        [CUstreamCaptureMode.Global, CUstreamCaptureMode.ThreadLocal, CUstreamCaptureMode.Relaxed];

    private enum LaunchStream
    {
        Other,
        Default,
        Captured
    }

    private enum GridSize
    {
        Fits,
        TooLargeToLaunch,
        TooLargeForScratch
    }

    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch `using (relaxed)` removed (the mode after the call)
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch the check of the allocation removed (the calls)
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch `TDriver.Free(...)` removed (the calls)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(CUresult.CudaSuccess, CUresult.CudaSuccess, CUresult.CudaSuccess, CUresult.CudaSuccess,
        "allocate launch free")]
    [InlineData(CUresult.CudaErrorOutOfMemory, CUresult.CudaSuccess, CUresult.CudaSuccess,
        CUresult.CudaErrorOutOfMemory, "allocate")]
    [InlineData(CUresult.CudaSuccess, CUresult.CudaErrorInvalidValue, CUresult.CudaSuccess,
        CUresult.CudaErrorInvalidValue, "allocate launch free")]
    [InlineData(CUresult.CudaSuccess, CUresult.CudaSuccess, CUresult.CudaErrorInvalidValue, CUresult.CudaSuccess,
        "allocate launch free")]
    [InlineData(CUresult.CudaSuccess, CUresult.CudaErrorCooperativeLaunchTooLarge, CUresult.CudaErrorInvalidValue,
        CUresult.CudaErrorCooperativeLaunchTooLarge, "allocate launch free")]
    public void LaunchCooperativeWithScratch_ACallThatFails_FreesOnceAndRestoresTheMode(CUresult allocation,
        CUresult launch, CUresult release, CUresult expected, string calls)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        foreach (var mode in new[] { CUstreamCaptureMode.Global, CUstreamCaptureMode.ThreadLocal })
        {
            FakeDriver.Start(allocation, launch, release);
            var (result, thrown, after) = LaunchWithFakeDriver(mode);

            Assert.Null(thrown);
            Assert.Equal(expected, result);
            Assert.Equal(calls, string.Join(' ', FakeDriver.Calls));
            Assert.All(FakeDriver.Modes, static inside => Assert.Equal(CUstreamCaptureMode.Relaxed, inside));
            Assert.Equal(mode, after);
        }
    }

    // A driver without the function: the call throws instead of returning
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch the free moved from the finally block behind the launch
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void LaunchCooperativeWithScratch_ALaunchThatThrows_FreesOnceAndRestoresTheMode()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        FakeDriver.Start(CUresult.CudaSuccess, launch: null, CUresult.CudaSuccess);
        var (_, thrown, after) = LaunchWithFakeDriver(CUstreamCaptureMode.ThreadLocal);

        Assert.IsType<EntryPointNotFoundException>(thrown);
        Assert.Equal("allocate launch free", string.Join(' ', FakeDriver.Calls));
        Assert.Equal(CUstreamCaptureMode.ThreadLocal, after);
    }

    // The joined call gives a failed allocation to CooperativeLaunchLimit.ThrowIfError, which throws the exception of the
    // separate allocation
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PointerLaunch_ScratchThatDoesNotFit_ThrowsTheExceptionOfASeparateAllocation()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        var handle = stream.Handle;
        const uint GridDimX = int.MaxValue;
        const uint GridDimY = 65535;
        const long Bytes = ((long)GridDimX * GridDimY + 1) * 16;
        var separate = Record.Exception(() => LaunchDriverCalls.Allocate(out _, new IntPtr(Bytes), handle));

        var (thrown, after) = LaunchThatFails(handle, GridDimX, GridDimY);

        var expected = Assert.IsType<CudaException>(separate);
        var actual = Assert.IsType<CudaException>(thrown);
        Assert.Equal((expected.Result, expected.Message), (actual.Result, actual.Message));
        Assert.Equal(CUstreamCaptureMode.ThreadLocal, after);
    }

    // The managed-array launcher keeps the separate calls, so its exception for the same grid is the expected one
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PointerLaunch_GridThatDoesNotFit_ThrowsTheExceptionOfASeparateLaunch()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        var handle = stream.Handle;
        const uint GridDimX = 100_000;
        var separate = Record.Exception(() => LaunchDuringCaptureKernels.LaunchParallelSumKernel([1], [0],
            gridDimX: GridDimX, blockDimX: 2, hStream: handle));

        var (thrown, after) = LaunchThatFails(handle, GridDimX, 1);

        var expected = Assert.IsType<ArgumentOutOfRangeException>(separate);
        var actual = Assert.IsType<ArgumentOutOfRangeException>(thrown);
        Assert.Equal((expected.ParamName, expected.Message), (actual.ParamName, actual.Message));
        Assert.Equal(CUstreamCaptureMode.ThreadLocal, after);
    }

    // An exception filter runs before the finally blocks of the launcher: the launcher throws in the mode of the caller
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch throws the failure of the launch inside the scope
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(100_000u, 1u)]
    [InlineData(2_147_483_647u, 65_535u)]
    public void PointerLaunch_ThatFails_RunsTheExceptionFilterInTheModeOfTheCaller(uint gridDimX, uint gridDimY)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var data = new GpuBuffer<int>(1);
        var before = ExchangeMode(CUstreamCaptureMode.ThreadLocal);
        var inFilter = CUstreamCaptureMode.Relaxed;
        var caught = false;
        try
        {
            LaunchDuringCaptureKernels.LaunchParallelSumKernelPtr(data.ToProxy(), data.ToProxy(), gridDimX: gridDimX,
                gridDimY: gridDimY, blockDimX: 2, hStream: stream.Handle);
        }
        catch (Exception exception) when (SeesMode(exception))
        {
            caught = true;
        }
        finally
        {
            ExchangeMode(before);
        }

        Assert.True(caught);
        Assert.Equal(CUstreamCaptureMode.ThreadLocal, inFilter);

        bool SeesMode(Exception exception)
        {
            inFilter = CurrentMode();
            return exception is CudaException or ArgumentOutOfRangeException;
        }
    }

    // The results of every combination, measured with a launcher that called the driver separately: the joined call
    // changes none of them. The process has only the primary context, in which a refused call ends as an error.
    // mutant: LaunchDriverCalls.cs:ThrowIfCapturing the CudaErrorStreamCaptureImplicit branch removed
    // mutant: RelaxedDriverCalls.cs:LaunchCooperativeWithScratch `TDriver.Free(...)` removed (the nodes)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PointerLaunch_WhileAStreamOfItsContextCaptures_EndsAsSeparateCallsDo()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        Skip.If(DiffPaths.IsCudaCheckedBuild, "The launcher of the checked build makes separate calls.");
        const string TestName = nameof(PointerLaunch_WhileAStreamOfItsContextCaptures_EndsAsSeparateCallsDo);
        if (!IsolatedTestProcess.IsChild(TestName))
        {
            IsolatedTestProcess.Run(typeof(ScratchLaunchTests), TestName);
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out var context));
        foreach (var target in Enum.GetValues<LaunchStream>())
        {
            foreach (var blocking in new[] { true, false })
            {
                foreach (var size in Enum.GetValues<GridSize>())
                {
                    foreach (var mode in s_modes)
                    {
                        AssertEndsAsSeparateCalls(target, blocking, size, mode, capturesOnThisThread: true, context);
                        AssertEndsAsSeparateCalls(target, blocking, size, mode, capturesOnThisThread: false, context);
                    }
                }
            }
        }
    }

    private static (Type? Error, CUstreamCaptureStatus Status, int Nodes) SeparateCalls(LaunchStream target,
        bool blocking, GridSize size) => (target, size) switch
        {
            // Refused before the first driver call: the default stream waits for the blocking streams
            (LaunchStream.Default, _) when blocking => (typeof(InvalidOperationException), CUstreamCaptureStatus.Active, 0),
            (LaunchStream.Captured, GridSize.Fits) => (null, CUstreamCaptureStatus.Active, 4),
            (LaunchStream.Captured, GridSize.TooLargeToLaunch) =>
                (typeof(ArgumentOutOfRangeException), CUstreamCaptureStatus.Invalidated, 0),
            // The failed allocation stays in the graph
            (LaunchStream.Captured, GridSize.TooLargeForScratch) =>
                (typeof(CudaException), CUstreamCaptureStatus.Active, 1),
            (_, GridSize.Fits) => (null, CUstreamCaptureStatus.Active, 0),
            (_, GridSize.TooLargeToLaunch) => (typeof(ArgumentOutOfRangeException), CUstreamCaptureStatus.Active, 0),
            (_, GridSize.TooLargeForScratch) => (typeof(CudaException), CUstreamCaptureStatus.Active, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(size))
        };

    // The mode is the one of the capture and of the launching thread
    private static void AssertEndsAsSeparateCalls(LaunchStream target, bool blocking, GridSize size,
        CUstreamCaptureMode mode, bool capturesOnThisThread, IntPtr context)
    {
        using var data = new GpuBuffer<int>(8);
        using var sums = new GpuBuffer<int>(4);
        data.CopyToDevice([1, 2, 3, 4, 5, 6, 7, 8]);
        sums.CopyToDevice([0, 0, 0, 0]);
        using var other = new CudaStream();
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var captured, blocking ? 0u : 1u));
        var stream = target switch
        {
            LaunchStream.Other => other.Handle,
            LaunchStream.Captured => captured,
            _ => IntPtr.Zero
        };
        var (gridDimX, gridDimY) = size switch
        {
            GridSize.Fits => (2u, 1u),
            GridSize.TooLargeToLaunch => (100_000u, 1u),
            _ => ((uint)int.MaxValue, 65_535u)
        };
        var (dataProxy, sumsProxy) = (data.ToProxy(), sums.ToProxy());

        Exception? thrown = null;
        var after = CUstreamCaptureMode.Global;
        var (status, graph) = CaptureWhile(captured, mode, capturesOnThisThread, context, () =>
        {
            var before = ExchangeMode(mode);
            thrown = Record.Exception(() => LaunchDuringCaptureKernels.LaunchParallelSumKernelPtr(dataProxy, sumsProxy,
                gridDimX: gridDimX, gridDimY: gridDimY, blockDimX: 2, hStream: stream));
            after = ExchangeMode(before);
        });

        nuint nodes = 0;
        var replayed = new int[4];
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes));
            if (thrown is null && target == LaunchStream.Captured)
            {
                Assert.Equal([0, 0, 0, 0], ReadAfter(other, sums));
                CudaException.ThrowIfError(CudaDriverApi.cuGraphInstantiate(out var exec, graph, IntPtr.Zero, IntPtr.Zero, 0));
                CudaException.ThrowIfError(CudaDriverApi.cuGraphLaunch(exec, other.Handle));
                replayed = ReadAfter(other, sums);
                CudaException.ThrowIfError(CudaDriverApi.cuGraphExecDestroy(exec));
            }

            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(captured));
        var name = $"{target}, blocking {blocking}, {size}, {mode}, captured on this thread {capturesOnThisThread}";
        var expected = SeparateCalls(target, blocking, size);
        Assert.Equal((name, expected.Error, expected.Status, expected.Nodes, mode),
            (name, thrown?.GetType(), status, (int)nodes, after));
        int[] sum = expected.Error is null ? [36, 36, 36, 36] : [0, 0, 0, 0];
        Assert.Equal(sum, target == LaunchStream.Captured && thrown is null ? replayed : ReadAfter(other, sums));
    }

    // The graph is zero when the capture became invalid
    private static (CUstreamCaptureStatus Status, IntPtr Graph) CaptureWhile(IntPtr stream, CUstreamCaptureMode mode,
        bool onThisThread, IntPtr context, Action body)
    {
        if (onThisThread)
        {
            return Capture(body);
        }

        using var begun = new ManualResetEventSlim();
        using var bodyEnded = new ManualResetEventSlim();
        (CUstreamCaptureStatus, IntPtr) result = default;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            error = Record.Exception(() =>
            {
                using var scope = new GpuKernelLoader.CudaContextScope(context);
                result = Capture(() =>
                {
                    begun.Set();
                    bodyEnded.Wait();
                });
            });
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
        return result;

        (CUstreamCaptureStatus, IntPtr) Capture(Action whileCapturing)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, mode));
            whileCapturing();
            CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
            var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
            Assert.Equal(
                status == CUstreamCaptureStatus.Active ? CUresult.CudaSuccess : CUresult.CudaErrorStreamCaptureInvalidated,
                end);
            return (status, end == CUresult.CudaSuccess ? graph : IntPtr.Zero);
        }
    }

    private static int[] ReadAfter(CudaStream stream, GpuBuffer<int> buffer)
    {
        stream.Synchronize();
        var values = new int[buffer.Length];
        buffer.CopyToHost(values);
        return values;
    }

    private static (Exception? Thrown, CUstreamCaptureMode After) LaunchThatFails(IntPtr stream, uint gridDimX,
        uint gridDimY)
    {
        using var data = new GpuBuffer<int>(1);
        var proxy = data.ToProxy();
        var before = ExchangeMode(CUstreamCaptureMode.ThreadLocal);
        var thrown = Record.Exception(() => LaunchDuringCaptureKernels.LaunchParallelSumKernelPtr(proxy, proxy,
            gridDimX: gridDimX, gridDimY: gridDimY, blockDimX: 2, hStream: stream));
        return (thrown, ExchangeMode(before));
    }

    private static (CUresult Result, Exception? Thrown, CUstreamCaptureMode After) LaunchWithFakeDriver(
        CUstreamCaptureMode mode)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        var before = ExchangeMode(mode);
        var result = CUresult.CudaErrorInvalidContext;
        var thrown = Record.Exception(() =>
        {
            IntPtr scratch;
            result = RelaxedDriverCalls.LaunchCooperativeWithScratch<FakeDriver>(&scratch, 16, default);
        });
        return (result, thrown, ExchangeMode(before));
    }

    private static CUstreamCaptureMode CurrentMode()
    {
        var mode = ExchangeMode(CUstreamCaptureMode.Global);
        ExchangeMode(mode);
        return mode;
    }

    private static CUstreamCaptureMode ExchangeMode(CUstreamCaptureMode mode)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode));
        return mode;
    }

    // Returns the results it was given (null: the launch throws) and notes its calls with the mode of the thread; the
    // tests of one class do not run at the same time
    private readonly struct FakeDriver : IScratchLaunchDriver
    {
        private static CUresult s_allocation;
        private static CUresult? s_launch;
        private static CUresult s_release;

        public static List<string> Calls { get; } = [];

        public static List<CUstreamCaptureMode> Modes { get; } = [];

        public static void Start(CUresult allocation, CUresult? launch, CUresult release)
        {
            (s_allocation, s_launch, s_release) = (allocation, launch, release);
            Calls.Clear();
            Modes.Clear();
        }

        public static CUresult Allocate(out IntPtr scratch, IntPtr bytes, IntPtr stream)
        {
            Note("allocate");
            scratch = s_allocation == CUresult.CudaSuccess ? s_address : IntPtr.Zero;
            return s_allocation;
        }

        public static CUresult Launch(in CooperativeLaunch launch)
        {
            Note("launch");
            return s_launch ?? throw new EntryPointNotFoundException();
        }

        public static CUresult Free(IntPtr scratch, IntPtr stream)
        {
            Note("free");
            Assert.Equal(s_address, scratch);
            return s_release;
        }

        private static void Note(string call)
        {
            Calls.Add(call);
            Modes.Add(CurrentMode());
        }
    }
}

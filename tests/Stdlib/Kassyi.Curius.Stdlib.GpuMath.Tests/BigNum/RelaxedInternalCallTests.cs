#nullable enable
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The calls that Curius makes for itself (allocations, frees, the wait for its own stream, the instantiation of a
/// graph) are made in relaxed capture mode, so a workspace works while another workspace captures a graph in global or
/// thread-local mode, in the global context and in the context of an isolated workspace.
/// </summary>
/// <remarks>
/// Each test runs in a child process: without the relaxed mode a context of <c>cuCtxCreate</c> ends the process with an
/// access violation instead of returning an error (NVIDIA bug 7081224). The capturing workspace captures nothing but
/// holds the capture open; the workspace that makes the calls is a second one in the global context.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class RelaxedInternalCallTests
{
    private static readonly string[] s_operations =
    [
        "NewBigUIntPoolMiss", "GpuBufferLifecycle", "NewWorkspace", "Product", "CompileToGraph", "CudaStreamGate"
    ];

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SharedWorkspaceCapturesThreadLocal_CuriusCallsOnTheSameThread_Succeed() =>
        RunInChild(nameof(SharedWorkspaceCapturesThreadLocal_CuriusCallsOnTheSameThread_Succeed),
            isolatedCapture: false, CUstreamCaptureMode.ThreadLocal, otherThread: false);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SharedWorkspaceCapturesGlobal_CuriusCallsOnTheSameThread_Succeed() =>
        RunInChild(nameof(SharedWorkspaceCapturesGlobal_CuriusCallsOnTheSameThread_Succeed),
            isolatedCapture: false, CUstreamCaptureMode.Global, otherThread: false);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SharedWorkspaceCapturesGlobal_CuriusCallsOnAnotherThread_Succeed() =>
        RunInChild(nameof(SharedWorkspaceCapturesGlobal_CuriusCallsOnAnotherThread_Succeed),
            isolatedCapture: false, CUstreamCaptureMode.Global, otherThread: true);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedWorkspaceCapturesThreadLocal_CuriusCallsOnTheSameThread_Succeed() =>
        RunInChild(nameof(IsolatedWorkspaceCapturesThreadLocal_CuriusCallsOnTheSameThread_Succeed),
            isolatedCapture: true, CUstreamCaptureMode.ThreadLocal, otherThread: false);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedWorkspaceCapturesGlobal_CuriusCallsOnTheSameThread_Succeed() =>
        RunInChild(nameof(IsolatedWorkspaceCapturesGlobal_CuriusCallsOnTheSameThread_Succeed),
            isolatedCapture: true, CUstreamCaptureMode.Global, otherThread: false);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsolatedWorkspaceCapturesGlobal_CuriusCallsOnAnotherThread_Succeed() =>
        RunInChild(nameof(IsolatedWorkspaceCapturesGlobal_CuriusCallsOnAnotherThread_Succeed),
            isolatedCapture: true, CUstreamCaptureMode.Global, otherThread: true);

    private static void RunInChild(string name, bool isolatedCapture, CUstreamCaptureMode mode, bool otherThread)
    {
        CudaCapability.EnsureGpuAvailable();
        if (!IsolatedTestProcess.IsChild(name))
        {
            IsolatedTestProcess.Run(typeof(RelaxedInternalCallTests), name);
            return;
        }

        // mutant: src/Runtime/Kassyi.Curius.Runtime/Interop/RelaxedDriverCalls.cs:MemAlloc
        // `RelaxedCaptureMode.TryEnter(out var relaxed)` replaced by a default scope (all six tests fail)
        // mutant: src/Runtime/Kassyi.Curius.Runtime/Interop/RelaxedDriverCalls.cs:StreamSynchronize
        // `RelaxedCaptureMode.TryEnter(out var relaxed)` replaced by a default scope (all six tests fail)
        using var caller = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot);
        using var capturing = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, isolatedCapture);

        // A module that loads for the first time during a capture is refused by the driver: its set-up copies to the
        // device through the legacy stream, which a capture of a blocking stream rejects in relaxed mode too. The
        // modules of the kernels used below are loaded first.
        Perform("Product", caller);
        Perform("CompileToGraph", caller);

        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(capturing.Stream, mode));
        var failures = new List<string>();
        var invalidated = false;
        foreach (var operation in s_operations)
        {
            var failure = otherThread
                ? RunOnAnotherThread(operation, caller)
                : Record.Exception(() => Perform(operation, caller));
            if (failure is not null)
            {
                failures.Add($"{operation}: {failure.GetType().Name}: {failure.Message}");
            }

            // A refused call that is not relaxed invalidates the capture without any exception on the calling side
            CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(capturing.Stream, out var status));
            if (status == CUstreamCaptureStatus.Invalidated && !invalidated)
            {
                invalidated = true;
                failures.Add($"{operation}: the capture was invalidated");
            }
        }

        var end = CudaDriverApi.cuStreamEndCapture(capturing.Stream, out var graph);
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }

        Assert.Empty(failures);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    private static Exception? RunOnAnotherThread(string operation, GpuWorkspace caller)
    {
        Exception? failure = null;
        var thread = new Thread(() => failure = Record.Exception(() => Perform(operation, caller)));
        thread.Start();
        thread.Join();
        return failure;
    }

    private static void Perform(string operation, GpuWorkspace caller)
    {
        // The calls are made in the global context, whichever context the capturing workspace has
        using var scope = new GpuKernelLoader.CudaContextScope();
        switch (operation)
        {
            case "NewBigUIntPoolMiss":
                new GpuBigUInt(caller, 1 << 20).Dispose();
                break;
            case "GpuBufferLifecycle":
                using (var buffer = new GpuBuffer<uint>(4096))
                {
                    buffer.CopyToDevice(new uint[4096]);
                }

                break;
            case "NewWorkspace":
                new GpuWorkspace(64, GpuExecutionEngine.CuriusAot).Dispose();
                break;
            case "Product":
                using (var left = GpuBigUInt.FromBigInteger(caller, 12345, 4))
                using (var right = GpuBigUInt.FromBigInteger(caller, 6789, 4))
                using (var product = new GpuBigUInt(caller, 8))
                {
                    GpuBigIntMath.Mul(left, right, product);
                    Assert.Equal(12345 * 6789, product.ToBigInteger());
                }

                break;
            case "CompileToGraph":
                using (var a = GpuBigUInt.FromBigInteger(caller, 12345, 4))
                using (var b = GpuBigUInt.FromBigInteger(caller, 6789, 4))
                using (var target = new GpuBigUInt(caller, 16))
                {
                    var expression = (GpuBigIntExpr)new GpuBigInt(a.AsBorrowed(), false)
                        * new GpuBigInt(b.AsBorrowed(), true);
                    using var graph = expression.CompileToGraph(caller, target);
                    graph.Execute();
                    Assert.Equal(-12345 * 6789, graph.Result.Value.ToBigInteger(graph.Result.IsNegative));
                }

                break;
            case "CudaStreamGate":
                using (new CudaStreamGate())
                {
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation), operation, null);
        }
    }
}

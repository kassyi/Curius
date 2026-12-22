#nullable enable
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// The calls that Curius makes for itself are made in relaxed capture mode and leave the mode of the thread as it was:
/// a call of the user that the driver refuses during a thread-local capture is refused again after them.
/// </summary>
/// <remarks>
/// Everything runs in the primary context, where the driver returns the error instead of ending the process.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class RelaxedDriverCallsTests
{
    private const int Bytes = 1 << 20;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void MemAllocAndMemFree_DuringThreadLocalCapture_SucceedAndKeepTheCaptureValid()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        var (alloc, free, end) = InCapture(stream.Handle, static () =>
        {
            var allocResult = RelaxedDriverCalls.MemAlloc(out var pointer, Bytes);
            var freeResult = allocResult == CUresult.CudaSuccess ? RelaxedDriverCalls.MemFree(pointer) : allocResult;
            return (allocResult, freeResult);
        });

        Assert.Equal(CUresult.CudaSuccess, alloc);
        Assert.Equal(CUresult.CudaSuccess, free);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void UserAllocation_AfterARelaxedCall_IsRefusedAgain()
    {
        // mutant: RelaxedDriverCalls.cs:MemAlloc `using (relaxed)` removed (the thread stays relaxed: the user call
        // succeeds)
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        var (relaxed, user, end) = InCapture(stream.Handle, static () =>
        {
            var relaxedResult = RelaxedDriverCalls.MemAlloc(out var pointer, Bytes);
            RelaxedDriverCalls.MemFree(pointer);
            return (relaxedResult, CudaDriverApi.cuMemAlloc_v2(out _, Bytes));
        });

        Assert.Equal(CUresult.CudaSuccess, relaxed);
        Assert.Equal(CUresult.CudaErrorStreamCaptureUnsupported, user);
        Assert.Equal(CUresult.CudaErrorStreamCaptureInvalidated, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void UserAllocation_AfterAFailedRelaxedCall_IsRefusedAgain()
    {
        // The wrapped call fails (a pointer the driver does not know): the mode is restored all the same.
        // mutant: RelaxedDriverCalls.cs:MemFree `using (relaxed)` removed (the thread stays relaxed)
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        var (failed, user, end) = InCapture(stream.Handle, static () =>
            (RelaxedDriverCalls.MemFree(new IntPtr(0x10)), CudaDriverApi.cuMemAlloc_v2(out _, Bytes)));

        Assert.NotEqual(CUresult.CudaSuccess, failed);
        Assert.Equal(CUresult.CudaErrorStreamCaptureUnsupported, user);
        Assert.Equal(CUresult.CudaErrorStreamCaptureInvalidated, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void LegacyStreamCall_InRelaxedMode_DuringCaptureOfABlockingStream_IsStillRefused()
    {
        // The relaxed mode lifts the refusal of an unsafe call, not the implicit dependency of a call on the legacy
        // stream (a synchronous memset or copy): such a call cannot be made relaxed
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuMemAlloc_v2(out var device, Bytes));
        try
        {
            var (entered, fill, end) = InCapture(stream, () =>
            {
                var enterResult = RelaxedCaptureMode.TryEnter(out var relaxed);
                using (relaxed)
                {
                    return (enterResult, CudaDriverApi.cuMemsetD8_v2(device, 0, Bytes));
                }
            });

            Assert.Equal(CUresult.CudaSuccess, entered);
            Assert.Equal(CUresult.CudaErrorStreamCaptureImplicit, fill);
            Assert.Equal(CUresult.CudaErrorStreamCaptureInvalidated, end);
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuMemFree_v2(device));
            CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ThreadMode_AfterARelaxedCall_IsTheModeItHad()
    {
        // mutant: RelaxedDriverCalls.cs:MemFree `using (relaxed)` removed (the thread stays relaxed)
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        var mode = CUstreamCaptureMode.ThreadLocal;
        CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode));
        try
        {
            RelaxedDriverCalls.MemFree(new IntPtr(0x10));

            var current = CUstreamCaptureMode.Global;
            CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref current));
            Assert.Equal(CUstreamCaptureMode.ThreadLocal, current);
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode));
        }
    }

    // Runs the body while the stream captures in thread-local mode; returns its results and the result of ending the
    // capture
    private static (CUresult First, CUresult Second, CUresult End) InCapture(
        IntPtr stream, Func<(CUresult First, CUresult Second)> body)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.ThreadLocal));
        (CUresult First, CUresult Second) results;
        try
        {
            results = body();
        }
        catch
        {
            CudaDriverApi.cuStreamEndCapture(stream, out var abandoned);
            if (abandoned != IntPtr.Zero)
            {
                CudaDriverApi.cuGraphDestroy(abandoned);
            }

            throw;
        }

        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }

        return (results.First, results.Second, end);
    }
}

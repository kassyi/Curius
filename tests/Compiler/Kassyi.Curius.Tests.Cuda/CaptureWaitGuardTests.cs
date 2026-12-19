#nullable enable
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// A wait that the user makes for a stream that is capturing a CUDA graph is refused with an exception that names the
/// capture, before the driver call: the capture of the user stays valid.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class CaptureWaitGuardTests
{
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CudaStreamSynchronize_WhileTheStreamCaptures_ThrowsNotSupportedAndKeepsTheCapture()
    {
        // mutant: CudaStream.cs:Synchronize `StreamCaptureGuard.ThrowIfCapturing(handle, ...)` removed (the driver call
        // fails with CudaErrorStreamCaptureUnsupported and invalidates the capture)
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        var (thrown, status, end) = InCapture(stream.Handle, stream.Synchronize);

        var refused = Assert.IsType<NotSupportedException>(thrown);
        Assert.Contains("CudaStream.Synchronize", refused.Message);
        Assert.Contains("capturing", refused.Message);
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CudaEventTimerSynchronize_WhileItsStreamCaptures_ThrowsNotSupportedAndKeepsTheCapture()
    {
        // mutant: CudaEventTimer.cs:Synchronize `StreamCaptureGuard.ThrowIfCapturing(_endStream, ...)` removed
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var timer = new CudaEventTimer();

        var (thrown, status, end) = InCapture(stream.Handle, () =>
        {
            timer.Start(stream.Handle);
            timer.Stop(stream.Handle);
            timer.Synchronize();
        });

        var refused = Assert.IsType<NotSupportedException>(thrown);
        Assert.Contains("CudaEventTimer.Synchronize", refused.Message);
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaStreamSynchronize_WhenNothingCaptures_Returns()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();

        Assert.Null(Record.Exception(stream.Synchronize));
    }

    private static (Exception? Thrown, CUstreamCaptureStatus Status, CUresult End) InCapture(IntPtr stream, Action body)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Relaxed));
        var thrown = Record.Exception(body);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }

        return (thrown, status, end);
    }
}

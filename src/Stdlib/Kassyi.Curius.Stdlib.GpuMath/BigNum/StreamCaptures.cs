#pragma warning disable RS0030 // Banned API: ends a capture that a failure left on a stream

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>The end of a capture that a failure left running on a stream that GpuMath owns.</summary>
internal static class StreamCaptures
{
    /// <summary>
    /// Ends a capture that is still running on <paramref name="stream"/> and destroys the graph that comes of it. Used for
    /// the stream of a capture and, when a workspace is disposed, for the workspace stream.
    /// </summary>
    /// <exception cref="CudaException">
    /// The capture could not be ended (thrown after the graph is destroyed); the invalidation of an invalidated capture is
    /// expected and not thrown.
    /// </exception>
    public static void EndLeaked(IntPtr stream)
    {
        if (CudaDriverApi.cuStreamIsCapturing(stream, out var status) != CUresult.CudaSuccess ||
            status == CUstreamCaptureStatus.None)
        {
            return;
        }

        var ended = CudaDriverApi.cuStreamEndCapture(stream, out var leakedGraph);
        if (leakedGraph != IntPtr.Zero)
        {
            CudaDriverApi.cuGraphDestroy(leakedGraph);
        }

        // Ending an invalidated capture reports the invalidation it ends: that is expected, and the exception that
        // invalidated it is the one the caller sees
        if (status == CUstreamCaptureStatus.Invalidated && ended == CUresult.CudaErrorStreamCaptureInvalidated)
        {
            return;
        }

        CudaException.ThrowIfError(ended);
    }
}

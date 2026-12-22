namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Refuses, with an exception that names the capture, a wait of the user for a stream that is capturing a CUDA graph.
/// </summary>
/// <remarks>
/// <para>
/// A wait for the stream that is being captured is refused by the driver in every capture mode, so it is checked in
/// managed code first: the exception says what happened, and the capture of the user is not invalidated by the refused
/// call.
/// </para>
/// <para>
/// Only the stream that is passed can be checked. The driver offers no query for a capture of another stream, thread or
/// context, so a wait of the user for a stream that is not capturing is the driver call itself: while another stream
/// captures in global mode (or this thread captures another stream in thread-local mode) the driver refuses it, and
/// for a context made by <c>cuCtxCreate</c> it can end the process (NVIDIA bug 7081224). The waits that Curius makes
/// for itself are made in relaxed capture mode (<see cref="RelaxedDriverCalls"/>) and do not have this limit.
/// </para>
/// </remarks>
internal static class StreamCaptureGuard
{
    /// <summary>Throws when <paramref name="stream"/> is capturing a CUDA graph.</summary>
    /// <param name="stream">
    /// The stream that the caller is about to wait for; zero (the legacy stream) is not checked.
    /// </param>
    /// <param name="operation">The name of the operation of the user, for the message.</param>
    /// <exception cref="NotSupportedException">The stream is capturing.</exception>
    public static void ThrowIfCapturing(IntPtr stream, string operation)
    {
        if (IsCapturing(stream))
        {
            throw Refused(operation);
        }
    }

    /// <summary>Gets whether <paramref name="stream"/> is capturing a CUDA graph now; zero is never capturing.</summary>
    /// <param name="stream">A live stream handle.</param>
    public static bool IsCapturing(IntPtr stream)
    {
        if (stream == IntPtr.Zero)
        {
            return false;
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        return status != CUstreamCaptureStatus.None;
    }

    /// <summary>
    /// Creates the exception for a wait of the user that a capture cannot record: for a stream that is capturing now, or
    /// for an event that was recorded while its stream captured.
    /// </summary>
    /// <param name="operation">The name of the operation of the user, for the message.</param>
    public static NotSupportedException Refused(string operation) =>
        new(operation + " waits for a stream that is capturing a CUDA graph, which the capture cannot record. "
            + "End the capture first.");
}

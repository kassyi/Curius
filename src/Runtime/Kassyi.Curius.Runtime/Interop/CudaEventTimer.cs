
namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// A helper class to measure precise GPU kernel execution time using CUDA Events.
/// </summary>
public sealed class CudaEventTimer : IDisposable
{
    private readonly bool _isFallback;
    private IntPtr _startEvent;
    private IntPtr _endEvent;
    private IntPtr _endStream;
    private long _startTimestamp;
    private long _endTimestamp;
    private bool _endRecordedWhileCapturing;
    private bool _hasStarted;
    private bool _hasStopped;
    private bool _disposed;

#pragma warning disable IDE0051 // Intended for external kernel consumers
    // ReSharper disable UnusedMember.Global

    /// <summary>
    /// Initializes a new instance of the <see cref="CudaEventTimer"/> class.
    /// </summary>
    public CudaEventTimer()
    {
        if (GpuKernelLoader.IsCpuFallbackMode)
        {
            _isFallback = true;
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();

        // CU_EVENT_DEFAULT = 0x0
        CudaException.ThrowIfError(CudaDriverApi.cuEventCreate(out _startEvent, 0));
        try
        {
            CudaException.ThrowIfError(CudaDriverApi.cuEventCreate(out _endEvent, 0));
        }
        catch
        {
            CudaDriverApi.cuEventDestroy_v2(_startEvent);
            _startEvent = IntPtr.Zero;
            throw;
        }
    }

    /// <summary>
    /// Records the start event in the specified stream.
    /// </summary>
    /// <param name="hStream">The stream to record the event in.</param>
    public void Start(IntPtr hStream = 0)
    {
        ThrowIfDisposed();
        if (_isFallback)
        {
            _startTimestamp = Stopwatch.GetTimestamp();
            _hasStarted = true;
            _hasStopped = false;
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuEventRecord(_startEvent, hStream));
        _hasStarted = true;
        _hasStopped = false;
    }

    /// <summary>
    /// Records the end event in the specified stream.
    /// </summary>
    /// <param name="hStream">The stream to record the event in.</param>
    public void Stop(IntPtr hStream = 0)
    {
        ThrowIfDisposed();
        if (!_hasStarted)
        {
            throw new InvalidOperationException("Cannot stop a CudaEventTimer before Start has been called.");
        }

        if (_isFallback)
        {
            _endTimestamp = Stopwatch.GetTimestamp();
            _hasStopped = true;
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuEventRecord(_endEvent, hStream));
        _endRecordedWhileCapturing = StreamCaptureGuard.IsCapturing(hStream);
        _endStream = hStream;
        _hasStopped = true;
    }

    /// <summary>
    /// Synchronizes the host thread until the end event has been recorded.
    /// </summary>
    public void Synchronize()
    {
        ThrowIfDisposed();
        ThrowIfNotStopped();
        if (_isFallback)
        {
            return;
        }

        // The stream is borrowed and may be destroyed by now, so it is never queried here (see Stop)
        if (_endRecordedWhileCapturing)
        {
            throw RefusedEndEvent("CudaEventTimer.Synchronize");
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuEventSynchronize(_endEvent));
    }

    /// <summary>
    /// Asynchronously waits until the end event has been recorded, without blocking the calling thread.
    /// </summary>
    /// <param name="cancellationToken">A token that detaches the awaiter; the GPU work itself is not canceled.</param>
    /// <returns>A <see cref="ValueTask"/> that completes once <see cref="GetElapsedTimeMilliseconds"/> can be called.</returns>
    /// <remarks>
    /// Waits for the stream passed to <see cref="Stop"/> to drain. This is a superset of the end event, because the
    /// event is the last recorded item on that stream at the time of <see cref="Stop"/>. The stream must stay alive
    /// until the returned task completes, as for <see cref="CudaStreamCompletion.WaitAsync"/>.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The timer has been disposed.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Start"/> and <see cref="Stop"/> have not both been called.</exception>
    /// <exception cref="NotSupportedException"><see cref="Stop"/> recorded the end event while its stream captured a CUDA graph.</exception>
    public ValueTask SynchronizeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ThrowIfNotStopped();
        if (_isFallback)
        {
            return ValueTask.CompletedTask;
        }

        // The flag recorded at Stop decides, as in Synchronize: the stream is borrowed and may be capturing another
        // graph or be gone, so it is not queried to find out whether the end event was recorded in a capture
        if (_endRecordedWhileCapturing)
        {
            throw RefusedEndEvent("CudaEventTimer.SynchronizeAsync");
        }

        return CudaStreamCompletion.WaitAsync(_endStream, cancellationToken);
    }

    // The end event of a capture is a node of the graph and has no timestamp: waiting for it does nothing useful, and a
    // later Stop outside a capture records a real one
    private static NotSupportedException RefusedEndEvent(string operation) =>
        new(operation + " waits for an end event that Stop recorded while its stream captured a CUDA graph, which "
            + "the capture cannot time. Call Stop again outside a capture.");

    /// <summary>
    /// Computes the elapsed time between Start and Stop events in milliseconds.
    /// </summary>
    /// <returns>The elapsed execution time in milliseconds.</returns>
    /// <remarks>Both start and stop events must have been recorded and synchronized before calling this method.</remarks>
    public float GetElapsedTimeMilliseconds()
    {
        ThrowIfDisposed();
        ThrowIfNotStopped();
        if (_isFallback)
        {
            return (float)((_endTimestamp - _startTimestamp) * 1000.0 / Stopwatch.Frequency);
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuEventElapsedTime(out var ms, _startEvent, _endEvent));
        return ms;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void ThrowIfNotStopped()
    {
        if (!_hasStarted || !_hasStopped)
        {
            throw new InvalidOperationException("Both Start and Stop must be called before synchronizing or reading elapsed time.");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (!_isFallback)
        {
            using var scope = new GpuKernelLoader.CudaContextScope();

            if (_startEvent != IntPtr.Zero)
            {
                CudaDriverApi.cuEventDestroy_v2(_startEvent);
                _startEvent = IntPtr.Zero;
            }

            if (_endEvent != IntPtr.Zero)
            {
                CudaDriverApi.cuEventDestroy_v2(_endEvent);
                _endEvent = IntPtr.Zero;
            }
        }

        _disposed = true;
    }

    // ReSharper restore UnusedMember.Global
#pragma warning restore IDE0051
}

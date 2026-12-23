#pragma warning disable RS0030 // Banned API: the record of the gate: it creates its stream and adds the node to the capture of the user

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// One operation of GpuMath recorded for a capture that the user runs on the workspace stream: its work goes to a graph of
/// its own, on a stream of its own, and that graph becomes one child node of the graph of the user when the operation
/// succeeds.
/// </summary>
/// <remarks>
/// <para>
/// <b>Failure:</b> until <see cref="AddToUserGraph"/>, the graph and the stream of the user are only read, so a record that
/// is disposed without it leaves no trace there. Its buffers are cleared on the stream of the record, never on the stream of
/// the user, and the calling thread waits for the clears.
/// </para>
/// <para>
/// <b>Buffers:</b> the graph of the user writes the temporaries of a recorded operation at every launch, and its owner
/// destroys it without telling GpuMath, so they stay out of the pool until the workspace is disposed.
/// </para>
/// </remarks>
internal sealed class UserCaptureRecord : IDisposable
{
    private const uint NonBlockingStreamFlag = 1; // CU_STREAM_NON_BLOCKING
    private const uint ReplaceDependencies = 1; // CU_STREAM_SET_CAPTURE_DEPENDENCIES

    private readonly DefaultGpuMemoryManager _manager;
    private readonly GpuKernelLoader.CudaContextScope _context;
    private IntPtr _stream;
    private IntPtr _graph;
    private CaptureDeferral? _session;
    private bool _added;

    private UserCaptureRecord(DefaultGpuMemoryManager manager)
    {
        _manager = manager;
        _context = new GpuKernelLoader.CudaContextScope(manager.Context);
    }

    /// <summary>
    /// Starts a record; the work of the calling thread on the workspace goes to it until it is disposed. A second thread
    /// that records into the same capture waits for the first one.
    /// </summary>
    /// <exception cref="CudaException">The capture of the user is invalidated, or a driver call failed.</exception>
    /// <exception cref="InvalidOperationException">Another thread runs a capture of GpuMath on the workspace.</exception>
    public static UserCaptureRecord Begin(DefaultGpuMemoryManager manager)
    {
        Monitor.Enter(manager.UserCaptureLock);
        UserCaptureRecord? record = null;
        try
        {
            record = new UserCaptureRecord(manager);
            record.Start();
            return record;
        }
        catch
        {
            if (record is null)
            {
                Monitor.Exit(manager.UserCaptureLock);
            }
            else
            {
                record.Dispose();
            }

            throw;
        }
    }

    private void Start()
    {
        // Asked first, so that an invalidated capture fails here and not after the work of the operation
        GetUserCapture(_manager.WorkspaceStream);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out _stream, NonBlockingStreamFlag));
        _session = _manager.Sessions.BeginForUserCapture(_stream);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(_stream, CUstreamCaptureMode.Relaxed));
    }

    /// <summary>Ends the record and adds its graph to the graph of the user, after the nodes captured so far.</summary>
    /// <exception cref="CudaException">
    /// A driver call failed. The graph of the user is unchanged, unless only the last call failed (the user ended the
    /// capture on another thread meanwhile): a captured node cannot be removed.
    /// </exception>
    public unsafe void AddToUserGraph()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(_stream, out _graph));
        nuint nodes = 0;
        CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(_graph, IntPtr.Zero, ref nodes));
        if (nodes == 0)
        {
            // An allocation served by the pool, or a member that turned out to have nothing to do
            _added = true;
            return;
        }

        var user = _manager.WorkspaceStream;
        var (target, dependencies, count) = GetUserCapture(user);
        CudaException.ThrowIfError(
            CudaDriverApi.cuGraphAddChildGraphNode(out var node, target, dependencies, count, _graph));
        _added = true;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamUpdateCaptureDependencies(
            user, (IntPtr)(&node), IntPtr.Zero, 1, ReplaceDependencies));
    }

    // The graph the user captures into and the nodes that the next node must follow. Edge data is not asked for: the driver
    // then fails for an edge that has some, and dropping it would lose an order the user asked for.
    private static (IntPtr Graph, IntPtr Dependencies, nuint Count) GetUserCapture(IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamGetCaptureInfo(
            stream, out var status, out _, out var graph, out var dependencies, IntPtr.Zero, out var count));
        return status == CUstreamCaptureStatus.Active
            ? (graph, dependencies, count)
            : throw new CudaException(CUresult.CudaErrorStreamCaptureInvalidated);
    }

    /// <summary>Ends the record; without <see cref="AddToUserGraph"/> before it, drops its work.</summary>
    public void Dispose()
    {
        List<Exception>? errors = null;
        if (_stream != IntPtr.Zero)
        {
            CapturedStreamGraph.RunCleanupStep(_stream, StreamCaptures.EndLeaked, ref errors);
        }

        if (_session is not null)
        {
            CapturedStreamGraph.RunCleanupStep(this, static record => record.EndSession(), ref errors);
        }

        if (_graph != IntPtr.Zero)
        {
            CapturedStreamGraph.RunCleanupStep(_graph,
                static graph => CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph)), ref errors);
        }

        if (_stream != IntPtr.Zero)
        {
            CapturedStreamGraph.RunCleanupStep(_stream,
                static stream => CudaException.ThrowIfError(CudaDriverApi.cuStreamDestroy(stream)), ref errors);
        }

        _context.Dispose();
        Monitor.Exit(_manager.UserCaptureLock);

        // [WHY] Logged and not thrown: the exception of the operation is on its way to the caller when the record is
        // dropped, and nothing depends on the cleanup. A buffer that could not be cleared stays out of the pool.
        foreach (var error in errors ?? [])
        {
            Logger.Warning(nameof(UserCaptureRecord), $"Cleaning up a recorded operation failed: {error.Message}");
        }
    }

    private void EndSession()
    {
        // Not null: Dispose checked it
        var session = _session!;
        var captured = _manager.Sessions.End(session);
        if (_added)
        {
            // The graph of the user writes the buffers at every launch: they stay parked
            return;
        }

        // The clears of the allocations were dropped with the record, so a buffer that somebody still holds is cleared too
        _manager.ClearDiscarded(captured.Buffers, session.Leased(), _stream);
        CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(_stream));
        _manager.ReturnCleared(captured.Buffers);
    }
}

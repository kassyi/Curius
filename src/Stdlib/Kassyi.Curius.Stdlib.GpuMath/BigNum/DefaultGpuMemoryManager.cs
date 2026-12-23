using System.Collections.Concurrent;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Provides a pooled device memory manager implementation for GPU large-integer operations.
/// </summary>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> Frequent small device allocations (<c>cuMemAlloc</c>) introduce significant driver overhead and host-device synchronization stalls.
/// <see cref="DefaultGpuMemoryManager"/> maintains size-segregated concurrent pools of reusable device buffers to minimize allocation latency.
/// </para>
/// <para>
/// <b>Thread Safety:</b> Thread-safe across concurrent GPU stream staging and disposal operations.
/// </para>
/// <para>
/// <b>Double free:</b> the wrappers are value types, so two copies of one handle can both be freed. The pool keeps the
/// buffer objects, and each lease of a buffer has a generation (<see cref="GpuBigIntDeviceBuffer.TryRetire"/>): only the
/// first free of a lease returns the buffer, and a later free of a stale copy does nothing, even after the buffer has
/// been handed to a new owner. <see cref="Dispose"/> ends every lease the same way, so a value disposed after its
/// workspace never frees device memory a second time.
/// </para>
/// <para>
/// <b>CUDA graphs:</b> a buffer freed while the workspace stream is captured stays out of the shared pool, because
/// the graph keeps using it on every launch. Inside a capture started by <see cref="CapturedStreamGraph"/> (<see
/// cref="CaptureSessionSlot.Begin(IntPtr)"/>) it goes to the capture's own free list, from which later allocations of
/// the same capture take it in stream order; the buffers left there belong to the graph and come back to the pool
/// when it is disposed (<see cref="ReturnDeferred"/>). A buffer freed during a capture that the user started on the
/// workspace stream is parked until the workspace is disposed, unless the operation that leased it was dropped
/// (<see cref="UserCaptureRecord"/>). <see cref="Dispose"/> frees every deferred buffer that
/// has not come back. <see cref="CaptureGate"/> decides which of the three a free is. A capture of <see
/// cref="CapturedStreamGraph"/> records on a non-blocking stream of its own; the graph runs on the workspace stream.
/// </para>
/// <para>
/// <b>Execution mode:</b> the buffers belong to the mode the workspace was created in. A caller can hold the manager, or
/// a <see cref="ScopedBigIntMemory"/>, across a change of the mode: an allocation then throws, and a release runs in the
/// mode of the workspace.
/// </para>
/// </remarks>
internal sealed class DefaultGpuMemoryManager(
    GpuWorkspace workspace, IGpuExecutionProvider provider, IntPtr stream, IntPtr context = 0)
    : IGpuMemoryManager, IDisposable
{
    // Free buffers per word count; a handle is created for each lease, so a sub-range handle never enters the pool
    private readonly ConcurrentDictionary<int, Lazy<ConcurrentBag<GpuBigIntDeviceBuffer>>> _tempPool = new();
    // Leased buffers, released by Dispose; whoever removes a buffer from here releases it
    private readonly ConcurrentDictionary<IntPtr, GpuBigIntDeviceBuffer> _activeAllocations = new();
    private int _disposed;

    // Buffers freed during a capture and not yet returned: held by a graph, or parked until Dispose
    private readonly ConcurrentDictionary<GpuBigIntDeviceBuffer, byte> _deferred = new();

    // Allocation counters (GetStatistics); updated with Interlocked, read with Volatile
    private int _liveBuffers;
    private long _liveWords;
    private int _peakLiveBuffers;
    private int _pooledBuffers;
    private long _pooledWords;
    private long _driverAllocations;
    private long _driverFrees;

    // Told of every lease and every release, in order; null except in tests that record the order in which an
    // evaluation rents and returns its buffers
    internal IGpuMemoryObserver? Observer { get; set; }

    /// <summary>
    /// Allocates or reuses a device memory handle for the specified word count.
    /// </summary>
    /// <param name="numWords">The number of 32-bit limbs to allocate.</param>
    /// <returns>A <see cref="GpuBigIntMemoryHandle"/> referencing the device buffer.</returns>
    /// <exception cref="ObjectDisposedException">The manager (its workspace) has been disposed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The workspace was created on the GPU and <see cref="GpuKernelLoader.IsCpuFallbackMode"/> is on now, or the
    /// reverse.
    /// </exception>
    public GpuBigIntMemoryHandle Allocate(int numWords)
    {
        ThrowIfDisposed();
        workspace.ThrowIfExecutionModeChanged();
        if (numWords == 0)
        {
            return default;
        }

        return CaptureGate.Run(this, numWords, static (manager, words) => manager.AllocateBuffer(words), nameof(Allocate));
    }

    /// <summary>Refuses an operation whose workspace is gone, before anything uses its stream or context.</summary>
    /// <exception cref="ObjectDisposedException">The manager (its workspace) has been disposed.</exception>
    internal void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

    private GpuBigIntMemoryHandle AllocateBuffer(int numWords)
    {
        var session = Sessions.Current;
        if (session?.TryTakeFree(numWords) is { } reused)
        {
            // Taken again in the same capture: it now belongs to its new owner, not to the graph's deferred set
            _deferred.TryRemove(reused, out _);
            return Lease(reused, session);
        }

        if (_tempPool.TryGetValue(numWords, out var lazyBag) && lazyBag.IsValueCreated &&
            lazyBag.Value.TryTake(out var pooled))
        {
            Interlocked.Decrement(ref _pooledBuffers);
            Interlocked.Add(ref _pooledWords, -pooled.TotalWords);
            if (session is { ForUser: true })
            {
                // The pool cleared the buffer once, but every launch of the graph allocates it again: what a node wrote
                // into it must not be there at the next launch. Deferred meanwhile, so that a refused clear loses nothing
                _deferred.TryAdd(pooled, 0);
                ClearOnGateStream(pooled.Pointer, pooled.TotalWords);
                _deferred.TryRemove(pooled, out _);
            }

            return Lease(pooled, session);
        }

        var ptr = provider.AllocateMemory(numWords);
        Interlocked.Increment(ref _driverAllocations);
        try
        {
            ClearOnGateStream(ptr, numWords);
        }
        catch
        {
            // The stream refused the clear (for example a capture that has been invalidated): nobody holds the memory
            provider.FreeMemory(ptr);
            Interlocked.Increment(ref _driverFrees);
            throw;
        }

        return Lease(new GpuBigIntDeviceBuffer(ptr, numWords, this), session);
    }

    // Read the generation after taking the buffer: the free that released it advanced the generation before that
    private GpuBigIntMemoryHandle Lease(GpuBigIntDeviceBuffer buffer, CaptureDeferral? session)
    {
        _activeAllocations.TryAdd(buffer.Pointer, buffer);
        CountLease(buffer.TotalWords);
        session?.MarkLeased(buffer);
        Observer?.Leased(buffer.Pointer, buffer.TotalWords);
        return GpuBigIntMemoryHandle.CreateOwned(buffer);
    }

    /// <summary>
    /// Allocates a temporary, scope-bound device memory handle.
    /// </summary>
    /// <param name="numWords">The required word count.</param>
    /// <returns>A <see cref="ScopedBigIntMemory"/> managing the scoped allocation.</returns>
    public ScopedBigIntMemory AllocateTemp(int numWords)
    {
        var handle = Allocate(numWords);
        return new ScopedBigIntMemory(handle);
    }

    /// <summary>
    /// Ends the lease of the buffer of <paramref name="handle"/> and returns the buffer to the pool.
    /// </summary>
    /// <param name="handle">
    /// The owning handle of a whole buffer, as returned by <see cref="Allocate"/>. A borrowed handle (a view or a slice)
    /// is rejected even when its lease has already ended.
    /// </param>
    /// <remarks>
    /// Freeing a default handle, a handle of external memory, or a handle whose lease has already ended (a second free of
    /// a copy, or a free after <see cref="Dispose"/>) does nothing. A free works in any execution mode.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="handle"/> was allocated by another memory manager.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="handle"/> is borrowed or covers only part of its buffer; only the owning handle of a whole buffer
    /// can be freed. The public <c>Dispose</c> methods never pass such a handle, so this is an error inside GpuMath.
    /// </exception>
    public void Free(GpuBigIntMemoryHandle handle)
    {
        if (handle.IsDefault || handle.Buffer.Manager is null)
        {
            return;
        }

        if (!ReferenceEquals(handle.Buffer.Manager, this))
        {
            throw new ArgumentException("The handle was allocated by the memory manager of another workspace.",
                nameof(handle));
        }

        var buffer = handle.Buffer;
        if (!handle.OwnsBuffer || handle.WordOffset != 0 || handle.NumWords != buffer.TotalWords)
        {
            throw new InvalidOperationException(
                "Only the owning handle of a whole buffer can be freed; a view or slice is borrowed.");
        }

        if (!buffer.TryRetire(handle.Generation) || !_activeAllocations.TryRemove(buffer.Pointer, out _))
        {
            return;
        }

        using var ownMode = workspace.EnterOwnExecutionMode();
        CountRelease(buffer.TotalWords);
        Observer?.Released(buffer.Pointer, buffer.TotalWords);
        ReleaseToPool(buffer);

        // A Dispose that ran concurrently may already have drained the pool; release what it could not see
        if (Volatile.Read(ref _disposed) == 1)
        {
            DrainPool(null);
        }
    }

    // A graph being captured keeps using the buffer on every launch, so the buffer reaches the shared pool only when the
    // gate confirms that no capture records the work of this thread.
    private void ReleaseToPool(GpuBigIntDeviceBuffer buffer)
    {
        try
        {
            if (CaptureGate.RunsDirectly(this))
            {
                ClearOnGateStream(buffer.Pointer, buffer.TotalWords);
                AddToPool(buffer);
            }
            else
            {
                Defer(buffer);
            }
        }
        catch
        {
            // The clear failed (for example without a usable context): the buffer is parked, not lost, and Dispose
            // frees it
            _deferred.TryAdd(buffer, 0);
            throw;
        }
    }

    // Keeps a buffer that a graph may use out of the pool. Only a capture of GpuMath takes it again, and only a record for
    // a graph of the user leaves out the buffers it did not lease: an earlier part of that graph may write them. In a
    // capture that the user runs, outside a record, the buffer stays parked until Dispose.
    private void Defer(GpuBigIntDeviceBuffer buffer)
    {
        // Recorded before the clear, so that the buffer comes back (ReturnDeferred clears it again) even when a failed
        // capture refuses the clear. The clear is a node of the graph, so a later node takes a zero buffer.
        _deferred.TryAdd(buffer, 0);
        if (Sessions.Current is { } session && (!session.ForUser || session.Owns(buffer)))
        {
            session.AddFree(buffer);
            ClearOnGateStream(buffer.Pointer, buffer.TotalWords);
        }
    }

    private void ClearOnGateStream(IntPtr pointer, int numWords) =>
        provider.ClearMemoryAsync(pointer, numWords, CaptureGate.TakeForManager(this));

    private void AddToPool(GpuBigIntDeviceBuffer buffer)
    {
        var bag = _tempPool.GetOrAdd(buffer.TotalWords,
            static _ => new Lazy<ConcurrentBag<GpuBigIntDeviceBuffer>>(static () => [])).Value;

        // Counted before the bag takes it, so that a drain on another thread never subtracts a buffer that is not
        // counted yet and the counters never read below the buffers in the pool
        Interlocked.Increment(ref _pooledBuffers);
        Interlocked.Add(ref _pooledWords, buffer.TotalWords);
        bag.Add(buffer);
    }

    /// <summary>
    /// Gives back the buffers a graph held (when it is disposed, or when its capture failed).
    /// </summary>
    /// <param name="buffers">The buffers from <see cref="CapturedResources.Buffers"/>.</param>
    /// <remarks>
    /// A buffer that is no longer deferred (the workspace was disposed and freed it) is skipped, so a graph disposed
    /// after its workspace frees nothing twice.
    /// </remarks>
    internal void ReturnDeferred(GpuBigIntDeviceBuffer[] buffers)
    {
        // Dispose frees what is still deferred; its stream may be gone
        if (buffers.Length == 0 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        foreach (var buffer in buffers)
        {
            if (_deferred.TryRemove(buffer, out _))
            {
                ReleaseToPool(buffer);
            }
        }

        if (Volatile.Read(ref _disposed) == 1)
        {
            DrainPool(null);
        }
    }

    /// <summary>
    /// Clears the buffers of a record that was dropped: the clears of its allocations were dropped with it.
    /// </summary>
    /// <param name="freed">The buffers freed during the record, which stay deferred.</param>
    /// <param name="leased">The buffers leased during the record; those still held are cleared.</param>
    /// <param name="recordStream">The stream of the record, which captures no more.</param>
    internal void ClearDiscarded(GpuBigIntDeviceBuffer[] freed, GpuBigIntDeviceBuffer[] leased, IntPtr recordStream)
    {
        foreach (var buffer in freed)
        {
            provider.ClearMemoryAsync(buffer.Pointer, buffer.TotalWords, recordStream);
        }

        foreach (var buffer in leased)
        {
            if (_activeAllocations.TryGetValue(buffer.Pointer, out var held) && ReferenceEquals(held, buffer))
            {
                provider.ClearMemoryAsync(buffer.Pointer, buffer.TotalWords, recordStream);
            }
        }
    }

    /// <summary>Puts deferred buffers whose clears have finished into the pool.</summary>
    internal void ReturnCleared(GpuBigIntDeviceBuffer[] buffers)
    {
        foreach (var buffer in buffers)
        {
            if (_deferred.TryRemove(buffer, out _))
            {
                AddToPool(buffer);
            }
        }

        if (Volatile.Read(ref _disposed) == 1)
        {
            DrainPool(null);
        }
    }

    /// <summary>
    /// Gets the capture session slot of this workspace: the capture the calling thread runs, if any, and the starts and
    /// ends of captures.
    /// </summary>
    internal CaptureSessionSlot Sessions { get; } = new(stream);

    /// <summary>
    /// Gets the workspace stream, whatever is captured: for <see cref="CaptureGate"/>, which decides about its use, and for
    /// the teardown.
    /// </summary>
    internal IntPtr WorkspaceStream { get; } = stream;

    /// <summary>Gets the isolated context of the workspace, or zero for the global one.</summary>
    internal IntPtr Context { get; } = context;

    /// <summary>
    /// Gets the lock that lets one thread at a time record an operation for a capture of the user
    /// (<see cref="UserCaptureRecord"/>).
    /// </summary>
    internal object UserCaptureLock { get; } = new();

    /// <summary>
    /// Reads the allocation counters.
    /// </summary>
    /// <returns>A snapshot of the counters; see <see cref="GpuMemoryStatistics"/>.</returns>
    internal GpuMemoryStatistics GetStatistics() => new(
        Volatile.Read(ref _liveBuffers),
        Volatile.Read(ref _liveWords),
        Volatile.Read(ref _peakLiveBuffers),
        Volatile.Read(ref _pooledBuffers),
        Volatile.Read(ref _driverAllocations),
        Volatile.Read(ref _driverFrees),
        _deferred.Count
    );

    /// <summary>The total number of 32-bit words of the buffers in the pool.</summary>
    internal long PooledWords => Volatile.Read(ref _pooledWords);

    /// <summary>
    /// Frees every pooled buffer through the driver, in stream order. The pool keeps a freed buffer per exact word
    /// count and never shrinks; a caller whose temporaries take many different sizes (each operation of a half-gcd
    /// does) calls this to bound it. The frees are stream ordered, so during a capture they would be recorded into the
    /// graph instead of run: the pool then stays as it is.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The manager (its workspace) has been disposed.</exception>
    internal void TrimPool()
    {
        ThrowIfDisposed();
        using var ownMode = workspace.EnterOwnExecutionMode();
        if (CaptureGate.RunsDirectly(this))
        {
            DrainPool(null);
        }
    }

    // Retires and frees every pooled buffer. Without a list (a Free that raced with Dispose) a failure is rethrown to
    // that caller, since the workspace stream may already be destroyed and nothing else would report it.
    private void DrainPool(List<Exception>? exceptions)
    {
        foreach (var lazyBag in _tempPool.Values)
        {
            if (!lazyBag.IsValueCreated)
            {
                continue;
            }

            while (lazyBag.Value.TryTake(out var pooled))
            {
                Interlocked.Decrement(ref _pooledBuffers);
                Interlocked.Add(ref _pooledWords, -pooled.TotalWords);
                ReleaseToDriver(pooled, immediate: false, exceptions);
            }
        }
    }

    // Ends the lease of buffer, so that a surviving copy of a handle never reaches FreeMemory again, and frees it
    // through the driver: in stream order on the workspace stream, or with the immediate device-wide free (also while the
    // workspace stream captures, which would record the free). A failure is
    // added to exceptions, or rethrown without a list.
    private void ReleaseToDriver(GpuBigIntDeviceBuffer buffer, bool immediate, List<Exception>? exceptions)
    {
        buffer.TryRetire(buffer.Generation);
        try
        {
            if (!immediate && CaptureGate.RunsDirectly(this))
            {
                provider.FreeMemory(buffer.Pointer, CaptureGate.TakeForManager(this));
            }
            else
            {
                provider.FreeMemory(buffer.Pointer);
            }

            Interlocked.Increment(ref _driverFrees);
        }
        catch (Exception ex) when (exceptions is not null)
        {
            exceptions.Add(ex);
        }
    }

    private void CountLease(int numWords)
    {
        var live = Interlocked.Increment(ref _liveBuffers);
        Interlocked.Add(ref _liveWords, numWords);
        var peak = Volatile.Read(ref _peakLiveBuffers);
        while (live > peak)
        {
            var observed = Interlocked.CompareExchange(ref _peakLiveBuffers, live, peak);
            if (observed == peak)
            {
                break;
            }

            peak = observed;
        }
    }

    private void CountRelease(int numWords)
    {
        Interlocked.Decrement(ref _liveBuffers);
        Interlocked.Add(ref _liveWords, -numWords);
    }

    /// <summary>
    /// Ends every lease without a call of the driver, for a workspace whose device objects cannot be released (their
    /// context is gone). Afterwards the manager is disposed: a later operation is refused before it enters the destroyed
    /// context, and freeing a value does nothing.
    /// </summary>
    internal void Abandon()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        foreach (var ptr in _activeAllocations.Keys)
        {
            if (_activeAllocations.TryRemove(ptr, out var live))
            {
                CountRelease(live.TotalWords);
                live.TryRetire(live.Generation);
            }
        }
    }

    /// <summary>
    /// Releases all pooled device buffers and unmanaged resources.
    /// </summary>
    /// <remarks>
    /// Buffers are released in stream order on the workspace stream, which every buffer of this manager is used on.
    /// The calling thread therefore neither waits for that stream nor for unrelated streams of the device. A
    /// stream-ordered free still pending when its stream is destroyed never returns the memory (#659), so the owner of
    /// the stream must synchronize it before destroying it; <see cref="GpuWorkspace"/> does so in its disposal.
    /// The stream must not be capturing a CUDA Graph at this point.
    /// Every lease is ended before its buffer is released, so a handle that survives the manager reads as freed
    /// (<see cref="ObjectDisposedException"/>) and freeing it does nothing.
    /// The deferred buffers of graphs that were not disposed are released with the immediate, device-wide free, which
    /// waits for a launch of such a graph that may still be running.
    /// </remarks>
    [ExcludeFromCodeCoverage] public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Sessions.Close();
        var exceptions = new List<Exception>();
        DrainPool(exceptions);

        foreach (var deferred in _deferred.Keys)
        {
            // A graph disposed concurrently returns the buffer itself
            if (!_deferred.TryRemove(deferred, out _))
            {
                continue;
            }

            ReleaseToDriver(deferred, immediate: true, exceptions);
        }

        foreach (var ptr in _activeAllocations.Keys)
        {
            // A concurrent Free that removed the buffer first releases it itself
            if (!_activeAllocations.TryRemove(ptr, out var live))
            {
                continue;
            }

            CountRelease(live.TotalWords);
            ReleaseToDriver(live, immediate: false, exceptions);
        }

        if (exceptions.Count > 0)
        {
            throw new AggregateException("Errors occurred during GPU memory disposal.", exceptions);
        }
    }
}


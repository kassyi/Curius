namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// Says whether one CUDA context still exists, for every object that keeps the context, or memory, a stream or an event
/// of it.
/// </summary>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> the driver gives the address of a destroyed context to a later one, and it ends the process when a
/// destroyed handle is passed to it, so a stored handle cannot say that its context is gone. The object keeps this
/// instance instead of the handle. <see cref="GpuKernelLoader.DestroyContext"/> closes the instance and then destroys
/// the context. A closed instance opens again only when the driver refused to destroy the context.
/// </para>
/// <para>
/// <b>[NOTE]:</b> the check of the closed mark and the one driver call that passes the handle (<c>cuCtxSetCurrent</c>,
/// or the push, the release and the pop of a release) run under one lock, which <see cref="Close"/> takes too. The
/// context is destroyed after the lock is left, so a thread that is inside the lock never uses a handle that another
/// thread is about to destroy. Nothing is counted, and no user code or wait runs inside the lock: a thread holds one
/// lock of this type at a time, so the locks cannot wait for each other in a cycle.
/// </para>
/// </remarks>
internal sealed class CudaContextLifetime
{
    private static readonly ConcurrentDictionary<IntPtr, CudaContextLifetime> s_live = new();
    private static long s_lastId;

    private readonly Lock _sync = new();
    private int _closed;

    // The ID the driver gave the context, which it never gives to another one: finds a context that was destroyed
    // without DestroyContext (a direct cuCtxDestroy, a reset of the primary context)
    private readonly ulong _driverId;
    private readonly bool _isGlobal;

    private CudaContextLifetime(IntPtr handle, ulong driverId, bool isGlobal)
    {
        Handle = handle;
        _driverId = driverId;
        _isGlobal = isGlobal;
        Id = Interlocked.Increment(ref s_lastId);
    }

    /// <summary>The handle of the context. It is passed to the driver only under <see cref="TryEnter"/>.</summary>
    public IntPtr Handle { get; }

    /// <summary>The number of this context, which no other context gets, unlike <see cref="Handle"/>.</summary>
    public long Id { get; }

    /// <summary>Gets whether <see cref="GpuKernelLoader.DestroyContext"/> closed the context (one read).</summary>
    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>
    /// Returns the instance of the live context at <paramref name="handle"/>, created at the first request. A context
    /// that the driver created at the address of a destroyed one gets a new instance.
    /// </summary>
    /// <exception cref="CudaException">No context exists at <paramref name="handle"/>.</exception>
    public static CudaContextLifetime Of(IntPtr handle)
    {
        while (true)
        {
            if (s_live.TryGetValue(handle, out var known) && (known._isGlobal || known.IsTheContextOfTheDriver()))
            {
                return known;
            }

            CudaException.ThrowIfError(CudaDriverApi.cuCtxGetId(handle, out var id));
            var created = new CudaContextLifetime(handle, id, isGlobal: false);
            if (known is null)
            {
                return s_live.GetOrAdd(handle, created);
            }

            // The known instance is of a context that was destroyed without DestroyContext (or is being destroyed
            // by it), and the driver gave its address to this context
            known.MarkClosed();
            if (s_live.TryUpdate(handle, created, known))
            {
                return created;
            }
        }
    }

    /// <summary>
    /// Returns the known instance at <paramref name="handle"/> as it is, without asking the driver, or what
    /// <see cref="Of"/> returns when none is known.
    /// </summary>
    /// <remarks>
    /// For a scope, which holds the instance only while it is open. An object that keeps the instance asks for
    /// <see cref="Confirm"/> first: the instance may be of a context that the user destroyed with <c>cuCtxDestroy</c>
    /// when the driver gave its address to the context in the scope.
    /// </remarks>
    public static CudaContextLifetime OfKnown(IntPtr handle) =>
        s_live.TryGetValue(handle, out var known) ? known : Of(handle);

    /// <summary>
    /// Returns this instance when the driver still has this context at <see cref="Handle"/>, else the instance of the
    /// context that the driver has there now (as <see cref="Of"/>). A closed instance and the global one are returned
    /// as they are.
    /// </summary>
    /// <remarks>
    /// Asks the driver under the lock that <see cref="Close"/> takes, so that the handle is not passed to it while
    /// <see cref="GpuKernelLoader.DestroyContext"/> destroys the context.
    /// </remarks>
    public CudaContextLifetime Confirm()
    {
        if (_isGlobal)
        {
            return this;
        }

        if (TryEnter())
        {
            Exit();
            return this;
        }

        return IsClosed ? this : Of(Handle);
    }

    /// <summary>Registers the global context, which Curius never destroys.</summary>
    /// <remarks>
    /// It takes the place of an instance that <see cref="Of"/> made for the same context before Curius was initialized,
    /// as for a primary context that the user passed to <see cref="GpuKernelLoader.DestroyContext"/>.
    /// </remarks>
    public static CudaContextLifetime OfGlobal(IntPtr handle, ulong driverId)
    {
        if (s_live.TryGetValue(handle, out var known) && known._isGlobal)
        {
            return known;
        }

        var created = new CudaContextLifetime(handle, driverId, isGlobal: true);
        s_live[handle] = created;
        return created;
    }

    /// <summary>
    /// Returns the instance of the context at <paramref name="handle"/> when one is known, else null.
    /// </summary>
    public static CudaContextLifetime? Find(IntPtr handle) => s_live.TryGetValue(handle, out var known) ? known : null;

    /// <summary>Gets whether the driver still has this context under its ID (one driver call).</summary>
    public bool IsTheContextOfTheDriver() =>
        CudaDriverApi.cuCtxGetId(Handle, out var id) == CUresult.CudaSuccess && id == _driverId;

    /// <summary>
    /// Enters the lock that excludes <see cref="Close"/> when the context is open and the driver still has it, to
    /// release something in it; otherwise returns <see langword="false"/>, with the lock not held. Never throws.
    /// </summary>
    /// <remarks>
    /// Call <see cref="Exit"/> when it returns <see langword="true"/>. It asks the driver for the ID, so it also finds
    /// a context that was destroyed by a direct <c>cuCtxDestroy</c> or by a reset of the primary context.
    /// </remarks>
    public bool TryEnter()
    {
        _sync.Enter();
        if (Volatile.Read(ref _closed) == 0 && IsTheContextOfTheDriver())
        {
            return true;
        }

        _sync.Exit();
        return false;
    }

    /// <summary>
    /// Enters the lock that excludes <see cref="Close"/> when the context is open, to make it current; otherwise
    /// returns <see langword="false"/>, with the lock not held. Never throws.
    /// </summary>
    /// <remarks>
    /// It reads only the closed mark, with no driver call: a context that was destroyed by a direct
    /// <c>cuCtxDestroy</c> is not found here. Call <see cref="Exit"/> when it returns <see langword="true"/>.
    /// </remarks>
    public bool TryEnterToUse()
    {
        _sync.Enter();
        if (Volatile.Read(ref _closed) == 0)
        {
            return true;
        }

        _sync.Exit();
        return false;
    }

    /// <summary>Leaves the lock that <see cref="TryEnter"/> or <see cref="TryEnterToUse"/> entered.</summary>
    public void Exit() => _sync.Exit();

    /// <summary>
    /// Marks the context as closed, after waiting for a thread that is inside the lock. The context is destroyed by
    /// <see cref="Destroy"/>, which the caller calls next.
    /// </summary>
    /// <exception cref="CudaException">The context was closed before (error 709).</exception>
    public void Close()
    {
        _sync.Enter();
        try
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
            {
                throw new CudaException(CUresult.CudaErrorContextIsDestroyed);
            }
        }
        finally
        {
            _sync.Exit();
        }
    }

    private void MarkClosed() => Interlocked.Exchange(ref _closed, 1);

    /// <summary>
    /// Destroys the context with <c>cuCtxDestroy</c>, outside the lock, and forgets the instance. Call it once after
    /// each <see cref="Close"/>.
    /// </summary>
    /// <remarks>
    /// The driver refuses a context that <c>cuCtxCreate</c> did not make, such as the primary context of a device. The
    /// context is alive then, so the instance opens again and stays registered.
    /// </remarks>
    public CUresult Destroy()
    {
        // The registry entry goes after the call: until then Of finds this closed instance and tells a new context at
        // the same address apart by its driver ID, where removing it first would let Of build an instance for the
        // context that is being destroyed
        var result = CudaDriverApi.cuCtxDestroy_v2(Handle);
        if (result is not (CUresult.CudaSuccess or CUresult.CudaErrorContextIsDestroyed) && IsTheContextOfTheDriver())
        {
            Volatile.Write(ref _closed, 0);
            return result;
        }

        s_live.TryRemove(new KeyValuePair<IntPtr, CudaContextLifetime>(Handle, this));
        return result;
    }

    /// <summary>
    /// Enters <paramref name="context"/> and pushes it, to release something that belongs to it. The result is not
    /// open when the context is null, destroyed or reset: its memory, streams and events were released with it.
    /// </summary>
    /// <remarks>
    /// Never throws and waits only while another thread makes the context current or releases something in it, so a
    /// finalizer may call it. Dispose the result, also when it is not open.
    /// </remarks>
    public static Release OpenForRelease(CudaContextLifetime? context)
    {
        if (context is null || !context.TryEnter())
        {
            return default;
        }

        if (CudaDriverApi.cuCtxPushCurrent_v2(context.Handle) == CUresult.CudaSuccess)
        {
            return new Release(context);
        }

        context.Exit();
        return default;
    }

    /// <summary>Creates the exception for the use of a context that was destroyed.</summary>
    public static ObjectDisposedException Gone() =>
        new("CUDA context", "The CUDA context of this object was destroyed.");

    /// <summary>A pushed context, popped and left at <see cref="Dispose"/>.</summary>
    public readonly ref struct Release : IDisposable
    {
        private readonly CudaContextLifetime? _context;

        internal Release(CudaContextLifetime context) => _context = context;

        /// <summary>Gets whether the context was entered and pushed, so that the caller may release in it.</summary>
        public bool IsOpen => _context is not null;

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_context is { } entered)
            {
                CudaDriverApi.cuCtxPopCurrent_v2(out _);
                entered.Exit();
            }
        }
    }
}

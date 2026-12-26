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
/// thread is about to destroy. Nothing is counted, and no user code runs inside the lock. A release inside it may wait
/// in the driver for the work of the context. A thread holds one <c>_sync</c> at a time, so the locks cannot wait for
/// each other in a cycle.
/// </para>
/// <para>
/// <b>[NOTE]:</b> two more locks keep the table of the known contexts true. Neither is taken inside <c>_sync</c>.
/// <c>s_registration</c> joins the question for the ID of a context with its entry in the table, so that a context
/// that another thread destroys in between never gets an open instance. <c>_destroying</c> is held from the closed
/// mark until <c>cuCtxDestroy</c> has returned and the entry is gone, so that a thread that finds the closed instance
/// can wait and then ask the driver what is at the address. The destruction waits for the work of the context, which
/// may need the thread that would wait here: a thread that only restores the context later does not wait
/// (<see cref="OfPrevious"/>).
/// </para>
/// </remarks>
internal sealed class CudaContextLifetime
{
    private static readonly ConcurrentDictionary<IntPtr, CudaContextLifetime> s_live = new();
    private static readonly Lock s_registration = new();
    private static long s_lastId;

    // Stands for a context that the driver no longer has
    private static readonly CudaContextLifetime s_gone = new(IntPtr.Zero, driverId: 0, isGlobal: false) { _closed = 1 };

    private readonly Lock _sync = new();
    private readonly Lock _destroying = new();
    private int _closed;

    // The instance of the context that the driver created at the address of this one, which the user destroyed without
    // DestroyContext; null for a context that DestroyContext destroyed. Written before the closed mark.
    private CudaContextLifetime? _successor;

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

    /// <summary>
    /// The handle of the context. It is made current or destroyed only under the lock that <see cref="TryEnter"/> and
    /// <see cref="TryEnterToUse"/> enter, or by the thread that closed the instance. The global context, which never
    /// closes, needs no lock.
    /// </summary>
    public IntPtr Handle { get; }

    /// <summary>The number of this context, which no other context gets, unlike <see cref="Handle"/>.</summary>
    public long Id { get; }

    /// <summary>
    /// Gets whether the context is known to be gone (one read): <see cref="GpuKernelLoader.DestroyContext"/> closed it,
    /// or the driver has another context at its address.
    /// </summary>
    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>
    /// Returns the instance to use for a scope that was opened on this one: itself while it is open, the instance of
    /// the context that took its address, or null when <see cref="GpuKernelLoader.DestroyContext"/> destroyed it.
    /// </summary>
    /// <remarks>
    /// A scope on a handle does not ask the driver, so it can hold the instance of an earlier context at the address
    /// until an object that is created in it asks. The scope is on the new context all the time, unless it was opened
    /// before the user destroyed the earlier one with <c>cuCtxDestroy</c>.
    /// </remarks>
    public CudaContextLifetime? FindOpen()
    {
        var candidate = this;
        while (candidate is { IsClosed: true })
        {
            candidate = Volatile.Read(ref candidate._successor);
        }

        return candidate;
    }

    /// <summary>
    /// Returns the instance of the live context at <paramref name="handle"/>, created at the first request. A context
    /// that the driver created at the address of a destroyed one gets a new instance.
    /// </summary>
    /// <exception cref="CudaException">No context exists at <paramref name="handle"/>.</exception>
    public static CudaContextLifetime Of(IntPtr handle)
    {
        var result = TryOf(handle, out var lifetime);
        return lifetime ?? throw GpuKernelLoader.CreateExceptionForDriverError(result);
    }

    /// <summary>
    /// Finds or creates the instance as <see cref="Of"/> does, or returns the answer of the driver, with
    /// <paramref name="lifetime"/> null, when it gives no ID for <paramref name="handle"/>.
    /// </summary>
    /// <remarks>
    /// Waits while <see cref="GpuKernelLoader.DestroyContext"/> destroys the context at the address: the driver may
    /// give the address to a new context before that call has returned.
    /// </remarks>
    public static CUresult TryOf(IntPtr handle, out CudaContextLifetime? lifetime) =>
        TryOf(handle, waitsForDestroy: true, out lifetime);

    // Without the wait, the closed instance of a context that is being destroyed is returned as it is
    private static CUresult TryOf(IntPtr handle, bool waitsForDestroy, out CudaContextLifetime? lifetime)
    {
        while (true)
        {
            var known = Find(handle);
            if (known is not null)
            {
                if (known._isGlobal)
                {
                    lifetime = known;
                    return CUresult.CudaSuccess;
                }

                if (known.TryEnter())
                {
                    known.Exit();
                    lifetime = known;
                    return CUresult.CudaSuccess;
                }

                if (known.IsClosed)
                {
                    if (!waitsForDestroy)
                    {
                        lifetime = known;
                        return CUresult.CudaSuccess;
                    }

                    known.WaitForDestroy();
                    continue;
                }
            }

            // Either nothing is known, or the known context was destroyed without DestroyContext
            lock (s_registration)
            {
                if (Find(handle) != known)
                {
                    continue;
                }

                var result = CudaDriverApi.cuCtxGetId(handle, out var id);
                if (result != CUresult.CudaSuccess)
                {
                    lifetime = null;
                    return result;
                }

                if (known is not null && known._driverId == id)
                {
                    // The driver refused to destroy the context, and its instance opened again in the meantime
                    continue;
                }

                lifetime = new CudaContextLifetime(handle, id, isGlobal: false);
                s_live[handle] = lifetime;
                known?.ReplaceWith(lifetime);
                return CUresult.CudaSuccess;
            }
        }
    }

    // The table has the successor already, so a thread that finds this instance closed finds the other one next
    private void ReplaceWith(CudaContextLifetime successor)
    {
        Volatile.Write(ref _successor, successor);
        Volatile.Write(ref _closed, 1);
    }

    private void WaitForDestroy()
    {
        lock (_destroying)
        {
            // The entry of this instance left the table, or the instance is open again
        }
    }

    /// <summary>
    /// Returns the known instance at <paramref name="handle"/> as it is, without asking the driver, or what
    /// <see cref="Of"/> returns when none is known or the known one is closed.
    /// </summary>
    /// <remarks>
    /// For a scope, which holds the instance only while it is open. An object that keeps the instance asks for
    /// <see cref="Confirm"/> first: the instance may be of a context that the user destroyed with <c>cuCtxDestroy</c>
    /// when the driver gave its address to the context in the scope.
    /// </remarks>
    public static CudaContextLifetime OfKnown(IntPtr handle) =>
        Find(handle) is { IsClosed: false } known ? known : Of(handle);

    /// <summary>
    /// Returns the instance of the context that a scope found current and restores when it closes. The scope does not
    /// fail when the driver has no such context any more: it gets a closed instance then.
    /// </summary>
    /// <remarks>
    /// A context that <c>cuCtxCreate</c> left current gets its instance here, so that the scope learns when
    /// <see cref="GpuKernelLoader.DestroyContext"/> destroys it. The instance of a context that is being destroyed is
    /// returned at once, closed: the destruction waits for the work of the context, which this thread may have to
    /// release (a stream that waits at a <see cref="CudaStreamGate"/>). When the driver has given the address to a new
    /// context before that destruction returned, the scope therefore restores the shared context and not the new one.
    /// </remarks>
    public static CudaContextLifetime OfPrevious(IntPtr handle)
    {
        if (Find(handle) is { } known)
        {
            return known;
        }

        _ = TryOf(handle, waitsForDestroy: false, out var lifetime);
        return lifetime ?? s_gone;
    }

    /// <summary>
    /// Returns this instance when the driver still has this context at <see cref="Handle"/>, else the instance of the
    /// context that the driver has there now (as <see cref="Of"/>). The global instance, and one that
    /// <see cref="GpuKernelLoader.DestroyContext"/> closed, are returned as they are.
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

        return IsClosed && Volatile.Read(ref _successor) is null ? this : Of(Handle);
    }

    /// <summary>Registers the global context, which Curius never destroys.</summary>
    /// <remarks>
    /// It takes the place of an instance that <see cref="Of"/> made for the same context before Curius was initialized,
    /// as for a primary context that the user passed to <see cref="GpuKernelLoader.DestroyContext"/>.
    /// </remarks>
    public static CudaContextLifetime OfGlobal(IntPtr handle, ulong driverId)
    {
        lock (s_registration)
        {
            if (Find(handle) is { _isGlobal: true } known)
            {
                return known;
            }

            var created = new CudaContextLifetime(handle, driverId, isGlobal: true);
            s_live[handle] = created;
            return created;
        }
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

    // Waits for a thread that is inside the lock; the ones that come later find the closed mark
    private void Close()
    {
        lock (_sync)
        {
            if (IsClosed)
            {
                throw new CudaException(CUresult.CudaErrorContextIsDestroyed);
            }

            Volatile.Write(ref _closed, 1);
        }
    }

    /// <summary>
    /// Marks the context as closed, after waiting for a thread that is inside the lock, drops what Curius keeps for
    /// it, destroys it with <c>cuCtxDestroy</c> and forgets the instance.
    /// </summary>
    /// <returns>The answer of <c>cuCtxDestroy</c>.</returns>
    /// <exception cref="CudaException">The context was closed before (error 709).</exception>
    /// <remarks>
    /// The driver refuses a context that <c>cuCtxCreate</c> did not make, such as the primary context of a device. The
    /// context is alive then, so the instance opens again and stays registered.
    /// </remarks>
    public CUresult Destroy()
    {
        lock (_destroying)
        {
            Close();
            var destroyed = false;
            try
            {
                CudaModuleCache.ForgetContext(Handle);
                RecursiveLaunchNote.ForgetContext(Handle);

                var result = CudaDriverApi.cuCtxDestroy_v2(Handle);
                destroyed = result is CUresult.CudaSuccess or CUresult.CudaErrorContextIsDestroyed ||
                            !IsTheContextOfTheDriver();
                return result;
            }
            finally
            {
                if (destroyed)
                {
                    // After the driver call: until then a thread that asks for the handle finds this closed instance
                    // and waits, where an empty table would let it ask the driver for a context that is being destroyed
                    s_live.TryRemove(new KeyValuePair<IntPtr, CudaContextLifetime>(Handle, this));
                }
                else
                {
                    Volatile.Write(ref _closed, 0);
                }
            }
        }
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

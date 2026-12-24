using Kassyi.Curius.Runtime.Fatbin;

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// Manages CUDA thread contexts, module loading, and function pointer caches for compiled GPU kernels.
/// </summary>
// ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
public static unsafe class GpuKernelLoader
{
    private static volatile bool s_isGlobalInit;
    private static IntPtr s_globalContext;
    private static ulong s_globalContextId;
    private static volatile CudaContextLifetime? s_globalLifetime;
    private static readonly Lock s_initLock = new();
    private static CudaDriverState s_driverState;
    private static string? s_driverUnavailableReason;
    private static readonly Func<CudaDriverState> s_getDriverState = GetDriverState;
    private static int s_deviceMajor;
    private static int s_deviceMinor;

    /// <summary>
    /// Gets the global CUDA context handle: the primary context of device 0, which Curius retains until the process ends.
    /// </summary>
    /// <remarks>
    /// The primary context is the one the CUDA Runtime and the libraries built on it (cuBLAS, cuFFT) use, so streams
    /// and events of the global context can be passed to them directly. A library that resets the device
    /// (<c>cudaDeviceReset</c>, <c>cuDevicePrimaryCtxReset</c>) destroys this context as well: the device memory,
    /// modules and page-locked memory of Curius go with it, and every later Curius call that makes the global context current
    /// throws <see cref="InvalidOperationException"/>, also after the CUDA Runtime has initialized the primary context
    /// again.
    /// </remarks>
    /// <exception cref="NotSupportedException">The NVIDIA driver is older than the CUDA 13.0 driver.</exception>
    public static IntPtr GlobalContext
    {
        get
        {
            EnsureInitialized();
            return s_globalContext;
        }
    }

    // The global context never closes, so a scope on it takes no lock
    internal static CudaContextLifetime GlobalLifetime
    {
        get
        {
            if (s_globalLifetime is { } lifetime)
            {
                return lifetime;
            }

            EnsureInitialized();
            return s_globalLifetime ??
                   throw new InvalidOperationException("The global CUDA context is not available.");
        }
    }

    private static readonly AsyncLocal<bool> s_forceCpuFallback = new();

    /// <summary>
    /// Gets or sets a value indicating whether to forcibly emulate GPU runtime on CPU host memory.
    /// </summary>
    public static bool ForceCpuFallback
    {
        get => s_forceCpuFallback.Value;
        set => s_forceCpuFallback.Value = value;
    }

    /// <summary>
    /// Gets a value indicating whether the runtime is operating in CPU host fallback mode.
    /// </summary>
    /// <remarks>
    /// <see langword="true"/> when <see cref="ForceCpuFallback"/> is set (the driver is not touched then), or when
    /// there is no driver, no device or a driver call failed. A driver older than the CUDA 13.0 driver is not a
    /// fallback case: the property is <see langword="false"/>, <see cref="DriverUnavailableReason"/> says why, and GPU
    /// use throws.
    /// </remarks>
    public static bool IsCpuFallbackMode =>
        CudaDriverStatus.DecideGpuUse(ForceCpuFallback, s_getDriverState) == GpuUse.Cpu;

    /// <summary>
    /// Scoped RAII structure that activates a CUDA context on the current thread and restores the previous context upon disposal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A scope keeps what it needs to restore the previous context as lifetimes of the contexts, not as handles: the
    /// driver gives the address of a destroyed context to a later one, and it ends the process when a destroyed handle
    /// is passed to it. A scope passes a handle to the driver only after it has found the context open, under the lock
    /// that <see cref="DestroyContext"/> takes to close it, so a context that another thread destroys never meets a
    /// scope that is about to make it current.
    /// </para>
    /// <para>
    /// Opening a scope on a context that <see cref="DestroyContext"/> destroyed throws <see cref="CudaException"/>, as
    /// the driver has no context at the handle; a scope that is opened for an object that kept the context (a
    /// <see cref="GpuBuffer{T}"/>) throws <see cref="ObjectDisposedException"/>. Closing a scope whose previous context
    /// was destroyed meanwhile makes the shared context current in its place.
    /// </para>
    /// <para>
    /// A scope on an isolated context checks that the primary context was not reset (the device error slot that every
    /// launch and copy reads is memory of the primary context), except a scope inside an open scope of the same
    /// context: it relies on the check of the outer scope, so a reset made by another component while the outer scope
    /// is open is not found by the nested one, and the next launch may read freed memory. Scopes that are not nested
    /// (one after the other) check every time.
    /// </para>
    /// <para>
    /// <b>[NOTE]:</b> close a scope on the thread that opened it, in the reverse order of opening. A scope that is
    /// closed on another thread (an activation kept across an <c>await</c>) or before a scope opened inside it leaves
    /// its context as the default of the thread, although no scope is open: later scopes without a context use it, and
    /// later scopes on it do not check for a reset.
    /// </para>
    /// <para>
    /// A context that is destroyed while a thread has it open (a thread other than the one that calls
    /// <see cref="DestroyContext"/>) stays current on that thread, and the driver fails the calls that use it. The
    /// thread must not use it again: see <see cref="DestroyContext"/>.
    /// </para>
    /// </remarks>
    public readonly struct CudaContextScope : IDisposable
    {
        [ThreadStatic]
        private static CudaContextLifetime? t_activeContext;

        /// <summary>The context that a scope opened without a custom context activates on this thread.</summary>
        internal static CudaContextLifetime DefaultLifetime => Default(t_activeContext, GlobalLifetime);

        /// <summary>
        /// The active context of the thread (see <see cref="CudaContextLifetime.FindOpen"/>), or the shared one when
        /// none is active or it was destroyed.
        /// </summary>
        private static CudaContextLifetime Default(CudaContextLifetime? active, CudaContextLifetime global) =>
            active is { IsClosed: false } ? active : active?.FindOpen() ?? global;

        /// <summary>The handle of <see cref="DefaultLifetime"/>.</summary>
        internal static IntPtr DefaultTarget => DefaultLifetime.Handle;

        private readonly IntPtr _prevContext;
        private readonly CudaContextLifetime? _prevLifetime;
        private readonly CudaContextLifetime? _target;
        private readonly CudaContextLifetime? _prevActiveContext;
        private readonly bool _restoresActive;

        /// <summary>
        /// Initializes a new instance of the <see cref="CudaContextScope"/> struct using the global primary context.
        /// </summary>
        public CudaContextScope() : this(IntPtr.Zero, null)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="CudaContextScope"/> struct with a custom CUDA context.
        /// </summary>
        /// <param name="customContext">The explicit CUDA context handle to activate.</param>
        /// <exception cref="NotSupportedException">
        /// The NVIDIA driver is older than the CUDA 13.0 driver and <see cref="ForceCpuFallback"/> is not set.
        /// </exception>
        /// <exception cref="CudaException">
        /// The driver has no context at <paramref name="customContext"/>, as after <see cref="DestroyContext"/>.
        /// </exception>
        /// <exception cref="ObjectDisposedException">
        /// <see cref="DestroyContext"/> closed the context at <paramref name="customContext"/> while the scope opened.
        /// </exception>
        public CudaContextScope(IntPtr customContext) : this(customContext, null)
        {
        }

        internal CudaContextScope(CudaContextLifetime context) : this(IntPtr.Zero, context)
        {
        }

        private CudaContextScope(IntPtr customContext, CudaContextLifetime? customLifetime)
        {
            var use = CudaDriverStatus.DecideGpuUse(ForceCpuFallback, s_getDriverState);
            if (use == GpuUse.Unsupported)
            {
                throw UnsupportedDriver();
            }

            // An object that kept its context has device memory, also when the thread is in CPU fallback mode now
            if (use == GpuUse.Cpu && customLifetime is null)
            {
                return;
            }

            var explicitContext = customLifetime ??
                                  (customContext != IntPtr.Zero ? CudaContextLifetime.OfKnown(customContext) : null);
            var active = t_activeContext;
            _prevActiveContext = active;
            var global = GlobalLifetime;
            var target = explicitContext ?? Default(active, global);
            if (target == global || (explicitContext is not null && target != active))
            {
                // The device error slot that each launch and copy reads is memory of the global context, also when the
                // scope is on another context. A scope inside an open scope of the same context (the thread's active
                // one, which a scope on another context or the first scope on this one has checked) does not ask again
                ThrowIfGlobalContextReset();
            }

            CudaDriverApi.cuCtxGetCurrent(out _prevContext);
            if (_prevContext != target.Handle)
            {
                // Kept as a lifetime, because the handle may be destroyed before this scope closes
                _prevLifetime = _prevContext == IntPtr.Zero || _prevContext == s_globalContext
                    ? null
                    : active?.Handle == _prevContext
                        ? active
                        : CudaContextLifetime.OfPrevious(_prevContext);
                MakeCurrent(target);
            }
            else if (target.IsClosed)
            {
                throw CudaContextLifetime.Gone();
            }

            // After the last call that can throw: a scope that fails to open must leave the default of the thread as it was
            _target = target;
            // No active context means the global one, so the usual launch (global, nothing active) writes nothing here
            if (target != (active ?? global))
            {
                t_activeContext = target;
                _restoresActive = true;
            }
        }

        /// <summary>Gets the context that this scope made current, for an object that keeps it.</summary>
        /// <remarks>
        /// Not available for a scope opened in CPU fallback mode, which has no context. A scope on a handle does not
        /// ask the driver whether the context it knows is still the one at the handle; an object that keeps the
        /// instance does (one driver call, as against the allocation that follows).
        /// </remarks>
        internal CudaContextLifetime Lifetime =>
            (_target ?? throw new InvalidOperationException("A scope in CPU fallback mode has no CUDA context."))
            .Confirm();

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_target is not { } target)
            {
                return;
            }

            if (_restoresActive)
            {
                t_activeContext = _prevActiveContext;
            }

            if (_prevContext != target.Handle)
            {
                RestorePrevious();
            }
        }

        // The check that the context is open and the call that passes its handle to the driver, under the lock of the
        // context that DestroyContext takes before it destroys it. The global context is never destroyed.
        private static void MakeCurrent(CudaContextLifetime target)
        {
            if (target == s_globalLifetime)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(target.Handle));
                return;
            }

            if (!target.TryEnterToUse())
            {
                throw CudaContextLifetime.Gone();
            }

            CUresult result;
            try
            {
                result = CudaDriverApi.cuCtxSetCurrent(target.Handle);
            }
            finally
            {
                target.Exit();
            }

            CudaException.ThrowIfError(result);
        }

        private void RestorePrevious()
        {
            if (_prevLifetime is not { } previous)
            {
                CudaDriverApi.cuCtxSetCurrent(_prevContext);
                return;
            }

            while (previous.FindOpen() is { } saved)
            {
                if (!saved.TryEnterToUse())
                {
                    // It closed after it was found: another context may have taken its address
                    continue;
                }

                try
                {
                    CudaDriverApi.cuCtxSetCurrent(_prevContext);
                }
                finally
                {
                    saved.Exit();
                }

                return;
            }

            // The saved context was destroyed. The shared context takes its place, so that the depth of the context
            // stack stays what the scopes around this one expect.
            CudaDriverApi.cuCtxSetCurrent(s_globalContext);
        }

        /// <summary>
        /// Prepares the destruction of <paramref name="context"/> while a scope on this thread may still hold it open.
        /// </summary>
        /// <remarks>
        /// An open scope has replaced the top of the context stack with its context, and <c>cuCtxDestroy</c> of the
        /// current context pops it, so the scope would later replace the context below it with the one it saved.
        /// Making the shared context current first leaves the context to destroy off the stack, and the scope closes
        /// without a change. Nothing happens when no scope of this thread holds <paramref name="context"/>.
        /// </remarks>
        internal static void LeaveBeforeDestroy(CudaContextLifetime context)
        {
            if (t_activeContext?.FindOpen() != context ||
                CudaDriverApi.cuCtxGetCurrent(out var current) != CUresult.CudaSuccess || current != context.Handle)
            {
                return;
            }

            CudaException.ThrowIfError(CudaDriverApi.cuCtxSetCurrent(s_globalContext));
        }
    }

    /// <summary>
    /// Gets a value indicating whether the CUDA driver is available and initialized.
    /// </summary>
    /// <remarks>
    /// Never throws: <see langword="false"/> for a missing or faulty driver, no device, or a driver older than the
    /// CUDA 13.0 driver; <see cref="DriverUnavailableReason"/> says which. <see cref="ForceCpuFallback"/> does not
    /// change it.
    /// </remarks>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static bool IsDriverAvailable => GetDriverState() == CudaDriverState.Usable;

    /// <summary>
    /// Gets why the CUDA driver cannot be used, or <see langword="null"/> when it can.
    /// </summary>
    /// <remarks>
    /// For a driver older than the CUDA 13.0 driver, the message of the <see cref="NotSupportedException"/> that GPU
    /// use throws (the CUDA version found and the one required); otherwise the failed driver call or the missing
    /// library.
    /// </remarks>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static string? DriverUnavailableReason
    {
        get
        {
            GetDriverState();
            return s_driverUnavailableReason;
        }
    }

    /// <summary>
    /// Ensures that the global CUDA driver and primary context are initialized in a thread-safe manner.
    /// Falls back to CPU emulation mode if the CUDA driver or hardware is unavailable.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The installed NVIDIA driver is older than the CUDA 13.0 driver (R580). The message names the CUDA version the
    /// driver supports and the one required. The driver is initialized once; later calls throw the same message.
    /// </exception>
    public static void EnsureInitialized()
    {
        if (GetDriverState() == CudaDriverState.Unsupported)
        {
            throw UnsupportedDriver();
        }
    }

    private static NotSupportedException UnsupportedDriver() => new(s_driverUnavailableReason);

    // Initializes the driver once per process and returns its state; never throws
    private static CudaDriverState GetDriverState()
    {
        // ReSharper disable once InconsistentlySynchronizedField -- Double-checked locking pattern
        if (s_isGlobalInit)
        {
            return s_driverState;
        }

        lock (s_initLock)
        {
            if (!s_isGlobalInit)
            {
                var classification = InitializeDriver();
                if (classification.State == CudaDriverState.Usable)
                {
                    classification = CreateGlobalContext();
                }

                s_driverState = classification.State;
                s_driverUnavailableReason = classification.Reason;
                s_isGlobalInit = true;
            }

            return s_driverState;
        }
    }

    // cuInit and cuDriverGetVersion, classified by CudaDriverStatus.Classify
    private static CudaDriverClassification InitializeDriver()
    {
        try
        {
            var initResult = CudaDriverApi.cuInit(0);
            var driverVersion = 0;
            var versionResult = initResult == CUresult.CudaSuccess
                ? CudaDriverApi.cuDriverGetVersion(out driverVersion)
                : initResult;
            var classification = CudaDriverStatus.Classify(initResult, versionResult, driverVersion);
            if (classification.State == CudaDriverState.CpuFallback)
            {
                Logger.Warning(nameof(GpuKernelLoader), $"EnsureInitialized failed: {classification.Reason}");
            }

            return classification;
        }
        catch (DllNotFoundException ex)
        {
            // Expected when CUDA is not installed; the CPU fallback handles it
            return new CudaDriverClassification(CudaDriverState.CpuFallback, ex.Message);
        }
    }

    // The global context on device 0, the device error slot and the compute capability
    private static CudaDriverClassification CreateGlobalContext()
    {
        try
        {
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
            // [WHY] The primary context, not a context of cuCtxCreate: while one created context is alive in the process,
            // the driver ends the process with an access violation instead of returning
            // CUDA_ERROR_STREAM_CAPTURE_UNSUPPORTED for a potentially unsafe call (cuMemAlloc, cuMemFree, cuEventQuery)
            // made in any context, this one included, during a global or thread-local stream capture (NVIDIA bug
            // 7081224, driver 621.14). The retain is never released: the context lives until the process
            // ends, as the device error slot and the staging buffers expect. Its ID tells a later reset apart
            // (ThrowIfGlobalContextReset).
            CudaException.ThrowIfError(CudaDriverApi.cuDevicePrimaryCtxRetain(out s_globalContext, device));
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(s_globalContext));
            CudaException.ThrowIfError(CudaDriverApi.cuCtxGetId(s_globalContext, out s_globalContextId));
            s_globalLifetime = CudaContextLifetime.OfGlobal(s_globalContext, s_globalContextId);
            DeviceErrorSlot.AllocateInCurrentContext();
            // Immediately pop to avoid poisoning the ThreadPool thread
            CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));

            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out s_deviceMajor,
                CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMajor, device));
            CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out s_deviceMinor,
                CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMinor, device));
            return CudaDriverClassification.Usable;
        }
        catch (CudaException ex)
        {
            // Expected when CUDA is installed but the driver is faulty or no device is available
            Logger.Warning(nameof(GpuKernelLoader), $"EnsureInitialized failed: {ex.Message}");
            return new CudaDriverClassification(CudaDriverState.CpuFallback, ex.Message);
        }
    }

    /// <summary>
    /// Throws when the primary context that Curius initialized as its global context was reset since (by
    /// <c>cudaDeviceReset</c> or <c>cuDevicePrimaryCtxReset</c> in another component of the process).
    /// </summary>
    /// <exception cref="InvalidOperationException">The global context was reset.</exception>
    /// <remarks>
    /// <b>[WHY]:</b> a reset frees the device error slot and the staging buffers, which are page-locked host memory
    /// of the global context. The primary context keeps its handle when the CUDA Runtime initializes it again, so
    /// <c>cuCtxSetCurrent</c> succeeds and Curius would read freed host memory (an access violation). The context ID
    /// changes on every initialization (<c>cuCtxGetId</c>), and the call fails while the context is destroyed. One
    /// driver call per check; it runs once per context scope (a launch, a copy), never per element.
    /// </remarks>
    internal static void ThrowIfGlobalContextReset()
    {
        if (IsGlobalContextReset(out var result))
        {
            throw GlobalContextResetException(result);
        }
    }

    // One driver call; result is the answer of the context ID check
    private static bool IsGlobalContextReset(out CUresult result)
    {
        result = CudaDriverApi.cuCtxGetId(s_globalContext, out var id);
        return result != CUresult.CudaSuccess || id != s_globalContextId;
    }

    private static InvalidOperationException GlobalContextResetException(CUresult result) =>
        new(
            "The primary CUDA context of device 0, which Curius uses as its global context, was reset by another " +
            "component of the process (cudaDeviceReset or cuDevicePrimaryCtxReset; context ID check returned " +
            $"{result}). The device memory, modules and page-locked memory of Curius went with it, so Curius cannot " +
            "be used in this process any more. Do not reset the device while Curius is in use.");

    /// <summary>
    /// Makes <paramref name="context"/> current for the release of the objects that live in it, without throwing for
    /// the states in which that is impossible. For the code that releases device objects on a finalizer or thread-pool
    /// thread or after a failed constructor, where an exception ends the process or hides the original error.
    /// </summary>
    /// <param name="context">The context to enter; zero for the default context of the thread.</param>
    /// <param name="scope">
    /// The open scope when the result is <see cref="TeardownEntry.Entered"/>, which the caller disposes; otherwise
    /// <see langword="default"/>, whose <c>Dispose</c> does nothing.
    /// </param>
    /// <param name="failure">
    /// The exception that <c>new CudaContextScope(context)</c> would throw, for every result except
    /// <see cref="TeardownEntry.Entered"/> and <see cref="TeardownEntry.CpuFallback"/>; otherwise <see langword="null"/>.
    /// The global context reset is reported also when <paramref name="context"/> is another context.
    /// </param>
    /// <returns>Why the context was entered or not.</returns>
    internal static TeardownEntry TryEnterForTeardown(IntPtr context, out CudaContextScope scope,
        out Exception? failure)
    {
        scope = default;
        failure = null;
        var use = CudaDriverStatus.DecideGpuUse(ForceCpuFallback, s_getDriverState);
        if (use == GpuUse.Cpu)
        {
            return TeardownEntry.CpuFallback;
        }

        if (use == GpuUse.Unsupported)
        {
            failure = UnsupportedDriver();
            return TeardownEntry.UnsupportedDriver;
        }

        // For every target: a context created for an isolated workspace survives the reset, but what its teardown reads
        // from the global context (the page-locked error slot) does not
        if (IsGlobalContextReset(out var result))
        {
            failure = GlobalContextResetException(result);
            return TeardownEntry.GlobalContextReset;
        }

        try
        {
            scope = new CudaContextScope(context);
            return TeardownEntry.Entered;
        }
        catch (Exception ex)
        {
            // The reset may have come after the check above
            if (IsGlobalContextReset(out var resetAfterCheck))
            {
                failure = GlobalContextResetException(resetAfterCheck);
                return TeardownEntry.GlobalContextReset;
            }

            failure = ex;
            return TeardownEntry.Failed;
        }
    }

    /// <summary>
    /// Makes <see cref="GetDriverState"/> report <paramref name="state"/> in the whole process until the returned scope
    /// is disposed, so that a test can run the code for a driver that Curius does not support on a machine that has a
    /// supported one. The device and the global context stay as they are.
    /// </summary>
    /// <param name="state">The state to report.</param>
    /// <param name="reason">The text of <see cref="DriverUnavailableReason"/>, and the message of the exception for <see cref="CudaDriverState.Unsupported"/>.</param>
    /// <returns>The scope, which restores the real state when disposed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The process is not a child that <c>IsolatedTestProcess</c> started: the state is process-wide, and a test that
    /// shares its process with others must not change it.
    /// </exception>
    internal static IDisposable SimulateDriverStateForTests(CudaDriverState state, string reason)
    {
        if (Environment.GetEnvironmentVariable(IsolatedTestChildVariable) is null)
        {
            throw new InvalidOperationException(
                "SimulateDriverStateForTests changes the driver state of the whole process. Call it only in a child " +
                "process that IsolatedTestProcess started.");
        }

        // Initializes the real state first, so that the restore has something to return to. The child runs its test
        // on one thread: nothing reads the state while it is replaced.
        GetDriverState();
        var simulation = new DriverStateSimulation(s_driverState, s_driverUnavailableReason);
        (s_driverState, s_driverUnavailableReason) = (state, reason);
        return simulation;
    }

    // The name that IsolatedTestProcess (ChildVariable, in the shared test helpers) gives the child it starts; the
    // runtime cannot reference the test project, so the literal is kept in both places
    private const string IsolatedTestChildVariable = "CURIUS_TEST_ISOLATED_METHOD";

    private sealed class DriverStateSimulation(CudaDriverState state, string? reason) : IDisposable
    {
        public void Dispose() => (s_driverState, s_driverUnavailableReason) = (state, reason);
    }

    /// <summary>
    /// Registers an error site table for the specified AOT fatbin binary.
    /// </summary>
    /// <param name="aotFatbin">The raw byte span of the AOT Fatbin binary.</param>
    /// <param name="sites">The 1-based error site table.</param>
    public static void RegisterErrorSites(ReadOnlySpan<byte> aotFatbin, ReadOnlySpan<CuriusErrorSite> sites) =>
        DeviceErrorSlot.RegisterErrorSites(aotFatbin, sites);

    /// <summary>
    /// Consumes any recorded device error and throws the corresponding standard .NET exception.
    /// </summary>
    /// <param name="innerException">Optional inner <see cref="CudaException"/> from the CUDA driver.</param>
    /// <remarks>
    /// <b>[NOTE]:</b> This consumes the error of any launch whose launcher is not about to read it itself, also of a
    /// launch on another stream that has not been synchronized yet; a generated launcher consumes only the error of its
    /// own launch (<see cref="LaunchErrorRecords"/>).
    /// </remarks>
    public static void ThrowIfDeviceError(Exception? innerException = null) =>
        DeviceErrorSlot.ThrowIfDeviceError(innerException);

    /// <summary>
    /// Creates a managed exception for a non-success <see cref="CUresult"/>, translating any recorded device trap slot into the matching standard .NET exception.
    /// </summary>
    /// <param name="result">The non-success <see cref="CUresult"/> returned by the CUDA driver.</param>
    /// <param name="fallbackMessage">An optional fallback message for the <see cref="CudaException"/>.</param>
    /// <returns>The standard .NET exception if the device error slot contains a record; otherwise, a <see cref="CudaException"/>.</returns>
    public static Exception CreateExceptionForDriverError(CUresult result, string? fallbackMessage = null) =>
        DeviceErrorSlot.CreateExceptionForDriverError(result, fallbackMessage);

    internal static bool TryConsumeDeviceErrorSlot(out CuriusDeviceErrorSlot slot) =>
        DeviceErrorSlot.TryConsumeSlot(out slot);

#pragma warning disable IDE0051 // Justification: Public API for library
    /// <summary>
    /// Unloads all cached GPU modules and clears the module cache. A later launch loads its module again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It also drops the recursion note of every context (<see cref="RecursiveLaunchNote"/>), so a later illegal address
    /// fault names only a kernel submitted after the call.
    /// </para>
    /// <para>
    /// Do not call it while another thread launches a kernel or loads a module: such a launch can still use a function
    /// of a module that is being unloaded.
    /// </para>
    /// </remarks>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static void Shutdown()
    {
        DynamicSharedMemoryOptIn.Clear();
        CooperativeLaunchOccupancy.Clear();
        RecursiveLaunchNote.Reset();

        if (!s_isGlobalInit || s_driverState == CudaDriverState.Unsupported)
        {
            CudaModuleCache.Clear();
            return;
        }

        try
        {
            CudaModuleCache.UnloadAll();
            using var scope = new CudaContextScope();
            DeviceErrorSlot.FreeInCurrentContext();
        }
        // smell-scan: ignore swallowed-exception -- the failure is reported through Logger.Warning; shutdown must not
        // throw from a context that can no longer be made current
        catch (Exception ex)
        {
            Logger.Warning(nameof(GpuKernelLoader), $"Context initialization failed during shutdown: {ex.Message}");
        }
        finally
        {
            CudaModuleCache.Clear();
        }
    }

    /// <summary>
    /// Blocks until the device has completed all preceding requested tasks.
    /// </summary>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static void SynchronizeDevice()
    {
        using var scope = new CudaContextScope();
        CudaException.ThrowIfError(RelaxedDriverCalls.CtxSynchronize());
        ThrowIfDeviceError();
    }

    /// <summary>
    /// Faults every pending stream wait on <paramref name="context"/>, then destroys the context with <c>cuCtxDestroy</c>.
    /// </summary>
    /// <param name="context">A context created with <c>cuCtxCreate</c>. It must not be used after this call.</param>
    /// <exception cref="CudaException">
    /// <c>cuCtxDestroy</c> failed. A context that the driver refused to destroy (one that <c>cuCtxCreate</c> did not
    /// make) stays usable. Destroying the same context twice, also on two threads at once, is not defined: the second
    /// call may throw this exception (error 709, <c>CUDA_ERROR_CONTEXT_IS_DESTROYED</c>) or end the process.
    /// </exception>
    /// <exception cref="TimeoutException">A watchdog tick did not leave the driver in time; the context was not destroyed.</exception>
    /// <remarks>
    /// <para>
    /// <b>[WHY]:</b> <see cref="CudaStreamCompletion.WaitAsync"/> polls the awaited stream from a watchdog timer that makes
    /// the stream's context current. The driver forbids using a context while <c>cuCtxDestroy</c> runs (it drains
    /// outstanding work first), and a destroyed handle crashes the process instead of returning an error. Destroying a
    /// context through this method detaches those waits before the driver call.
    /// </para>
    /// <para>
    /// Destroying a context with <c>cuCtxDestroy</c> directly bypasses this protection while a wait is pending. It also
    /// bypasses the next one: Curius does not know that the context is gone. The release of a
    /// <see cref="GpuBuffer{T}"/> asks the driver and does nothing when the driver answers that the context is gone. A
    /// scope on the handle does not ask when Curius knows the context, and passes the handle to the driver. The driver
    /// does not define a call with a destroyed handle: it may end the process instead of answering, more likely some
    /// time after the destroy than right after it.
    /// </para>
    /// <para>
    /// The method marks the context as destroyed, under a lock that a <see cref="CudaContextScope"/> and the release of
    /// a <see cref="GpuBuffer{T}"/> take for their one driver call, and then calls <c>cuCtxDestroy</c>. Afterwards the
    /// objects of the context behave as follows. A <see cref="GpuBuffer{T}"/> of the context throws
    /// <see cref="ObjectDisposedException"/> when it is read or written, and does nothing when it is disposed or
    /// finalized (the driver released its memory with the context). A <see cref="CudaContextScope"/> opened on the
    /// context throws <see cref="CudaException"/> when the driver answers that it has no context at the handle; the
    /// driver does not define that call, so it may end the process instead. A scope that is open on another thread
    /// stays open and its thread keeps working: when it closes, the shared context is made current in the place of the
    /// destroyed one.
    /// </para>
    /// <para>
    /// <b>[NOTE]:</b> the caller must make sure that no other thread is inside an operation on the context (a launch, a
    /// copy, a synchronization, a read or write of a buffer, a dispose of one of its objects) while it calls this
    /// method, as <c>cuCtxDestroy</c> requires; a call that is in progress finds its stream and memory gone and can end
    /// the process. The method does not wait for such an operation and does not protect against it.
    /// </para>
    /// <para>
    /// If <paramref name="context"/> is the active context of the calling thread (an open <c>CudaContextScope</c> of
    /// the thread holds it), the shared context becomes current on the thread before the destroy, also when the
    /// context was already current before the scope opened.
    /// </para>
    /// <para>
    /// Awaiters of the faulted waits observe an <see cref="ObjectDisposedException"/>. The GPU work they were waiting for
    /// is not canceled; it is drained or torn down together with the context.
    /// </para>
    /// </remarks>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static void DestroyContext(IntPtr context)
    {
        CudaStreamCompletionSource.AbandonContext(context);

        // The zero handle names no context (the driver takes it for the current one), and the global context is never
        // closed: cuCtxDestroy decides what happens with these two
        if (context == IntPtr.Zero || context == s_globalContext)
        {
            DestroyUnknown(context);
            return;
        }

        // A context that Curius has not seen yet gets its lifetime here, so that the first scope that another thread
        // opens on it meanwhile finds the closed mark
        var answer = CudaContextLifetime.TryOf(context, out var lifetime);
        if (lifetime is null)
        {
            if (answer is CUresult.CudaErrorContextIsDestroyed or CUresult.CudaErrorInvalidContext)
            {
                throw CreateExceptionForDriverError(answer);
            }

            // The context exists but gives no ID, as the driver may do after a kernel fault: only a destroy helps it
            lifetime = CudaContextLifetime.Find(context);
            if (lifetime is null)
            {
                DestroyUnknown(context);
                return;
            }
        }

        // Before the close: when it throws, the context is still open for its buffers and scopes
        CudaContextScope.LeaveBeforeDestroy(lifetime);
        CudaException.ThrowIfError(lifetime.Destroy());
    }

    private static void DestroyUnknown(IntPtr context)
    {
        CudaModuleCache.ForgetContext(context);
        RecursiveLaunchNote.ForgetContext(context);
        CudaException.ThrowIfError(CudaDriverApi.cuCtxDestroy_v2(context));
    }

    /// <summary>
    /// Loads an Ahead-Of-Time (AOT) compiled Fatbin into the CUDA context current for a launch on this thread, once per
    /// context, and returns the function of <paramref name="kernelName"/> in it.
    /// </summary>
    /// <param name="aotFatbin">The raw byte span of the AOT Fatbin binary.</param>
    /// <param name="kernelName">The name of the kernel entry point to load.</param>
    /// <returns>A native handle (<see cref="IntPtr"/>) to the loaded CUDA kernel function (<c>CUfunction</c>).</returns>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static IntPtr LoadAotKernel(ReadOnlySpan<byte> aotFatbin, string kernelName) =>
        CudaModuleCache.GetOrLoadFunction(aotFatbin, kernelName);

    /// <summary>
    /// Loads a fatbin module into the CUDA context current for a launch on this thread, once per context, and returns
    /// the module handle, which is valid only in that context.
    /// </summary>
    /// <param name="binaryData">The raw byte array containing the Fatbin module binary.</param>
    /// <returns>A native handle (<see cref="IntPtr"/>) to the loaded CUDA module (<c>CUmodule</c>).</returns>
    public static IntPtr LoadModule(byte[] binaryData)
    {
        ArgumentNullException.ThrowIfNull(binaryData);
        return CudaModuleCache.GetOrLoadModule(binaryData);
    }

    /// <summary>The compute capability of device 0, read by <see cref="EnsureInitialized"/>.</summary>
    internal static (int Major, int Minor) DeviceComputeCapability => (s_deviceMajor, s_deviceMinor);

    /// <summary>Creates the exception for a failed <c>cuModuleLoadDataEx</c> call on a fatbin module.</summary>
    /// <remarks>
    /// <see cref="FatbinItemInfo.IsCompatibleWith"/> accepts everything the driver may accept, so the driver can still
    /// refuse a module that passed it (an architecture-specific cuBIN such as <c>sm_90a</c>, or a desktop cuBIN on a
    /// Tegra GPU). That refusal (<see cref="CUresult.CudaErrorNoBinaryForGpu"/>) gets the same message as the pre-check.
    /// A driver older than the toolkit that wrote the PTX cannot JIT-compile it
    /// (<see cref="CUresult.CudaErrorUnsupportedPtxVersion"/>); that message names the cause and the two fixes. Both keep
    /// the driver's error as the inner exception.
    /// </remarks>
    internal static Exception CreateModuleLoadException(CUresult result, FatbinImage? fatbin, int deviceMajor,
        int deviceMinor)
    {
        var driverError = new CudaException(result, $"cuModuleLoadDataEx failed with {result} for fatbin module.");
        return result switch
        {
            CUresult.CudaErrorNoBinaryForGpu =>
                new InvalidOperationException(DescribeIncompatibleFatbin(fatbin, deviceMajor, deviceMinor), driverError),
            CUresult.CudaErrorUnsupportedPtxVersion =>
                new InvalidOperationException(DescribeUnsupportedPtx(fatbin, deviceMajor, deviceMinor), driverError),
            _ => driverError
        };
    }

    /// <summary>Describes a fatbin module that holds no image the current GPU can run, listing the images it holds.</summary>
    internal static string DescribeIncompatibleFatbin(FatbinImage? fatbin, int deviceMajor, int deviceMinor)
    {
        var message = new StringBuilder();
        message.Append(
            $"The FATBIN module does not contain any PTX or cuBIN compatible with the current GPU (sm_{deviceMajor}{deviceMinor}). ");
        AppendContents(message, fatbin);
        AppendArchitectureHint(message, deviceMajor, deviceMinor);
        return message.ToString();
    }

    /// <summary>Describes a fatbin module whose PTX the driver is too old to JIT-compile.</summary>
    internal static string DescribeUnsupportedPtx(FatbinImage? fatbin, int deviceMajor, int deviceMinor)
    {
        var message = new StringBuilder();
        message.Append(
            $"The GPU driver cannot JIT-compile the PTX of the FATBIN module for the current GPU (sm_{deviceMajor}{deviceMinor}) because the driver is older than the CUDA Toolkit that built the module. ");
        AppendContents(message, fatbin);
        message.Append(" Update the NVIDIA driver, or build native code for this GPU so that no JIT is needed:");
        AppendArchitectureHint(message, deviceMajor, deviceMinor);
        return message.ToString();
    }

    private static void AppendContents(StringBuilder message, FatbinImage? fatbin)
    {
        if (fatbin is null)
        {
            message.Append("Its contents are unknown because the FATBIN header could not be parsed.");
            return;
        }

        if (fatbin.Items.Count == 0)
        {
            message.Append("It contains no images.");
            return;
        }

        message.Append("It contains: ");
        for (var i = 0; i < fatbin.Items.Count; i++)
        {
            var item = fatbin.Items[i];
            if (i > 0)
            {
                message.Append(", ");
            }

            message.Append(item.Type switch
            {
                FatbinItemInfo.TypePtx => $"PTX compute_{item.Major}{item.Minor}",
                FatbinItemInfo.TypeCubin => $"cuBIN sm_{item.Major}{item.Minor}",
                _ => $"type {item.Type} ({item.ComputeVersion})"
            });
        }

        message.Append('.');
    }

    // The default entries stay in the list: setting the property replaces the default instead of adding to it
    private static void AppendArchitectureHint(StringBuilder message, int deviceMajor, int deviceMinor) =>
        message.Append(
            $" Add this architecture to the CuriusTargetArchitectures MSBuild property and keep the default entries (for example compute_86,sm_86;compute_86,compute_86;compute_{deviceMajor}{deviceMinor},sm_{deviceMajor}{deviceMinor}).");

    /// <summary>
    /// Retrieves a function pointer from a loaded CUDA module.
    /// </summary>
    /// <param name="hModule">The handle to the loaded CUDA module (<c>CUmodule</c>).</param>
    /// <param name="kernelName">The entry point function name to retrieve.</param>
    /// <returns>A native handle (<see cref="IntPtr"/>) to the CUDA kernel function (<c>CUfunction</c>).</returns>
    public static IntPtr GetFunction(IntPtr hModule, string kernelName)
    {
        using var scope = new CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuModuleGetFunction(out var hfunc, hModule, kernelName));
        return hfunc;
    }

    /// <summary>
    /// Represents hardware and register resources consumed by a compiled kernel function.
    /// </summary>
    /// <param name="NumRegs">The number of registers used by each thread in the kernel.</param>
    /// <param name="LocalSizeBytes">The amount of local memory used by each thread in bytes.</param>
    /// <param name="SharedSizeBytes">The amount of shared memory used by each block in bytes.</param>
    /// <param name="ConstSizeBytes">The amount of constant memory used by the kernel in bytes.</param>
    public readonly record struct KernelResourceAttributes(
        int NumRegs,
        int LocalSizeBytes,
        int SharedSizeBytes,
        int ConstSizeBytes);

    /// <summary>
    /// Queries the hardware resource attributes of a compiled kernel function from the CUDA driver.
    /// </summary>
    /// <param name="hfunc">The native handle to the CUDA kernel function (<c>CUfunction</c>).</param>
    /// <returns>A <see cref="KernelResourceAttributes"/> containing hardware register and memory resource metrics.</returns>
    public static KernelResourceAttributes GetKernelAttributes(IntPtr hfunc)
    {
        if (hfunc == IntPtr.Zero)
        {
            throw new ArgumentException("Kernel function handle cannot be zero.", nameof(hfunc));
        }

        EnsureInitialized();
        CudaException.ThrowIfError(
            CudaDriverApi.cuFuncGetAttribute(out var numRegs, CuFunctionAttribute.NumRegs, hfunc));
        CudaException.ThrowIfError(
            CudaDriverApi.cuFuncGetAttribute(out var localBytes, CuFunctionAttribute.LocalSizeBytes, hfunc));
        CudaException.ThrowIfError(CudaDriverApi.cuFuncGetAttribute(out var sharedBytes,
            CuFunctionAttribute.SharedSizeBytes, hfunc));
        CudaException.ThrowIfError(
            CudaDriverApi.cuFuncGetAttribute(out var constBytes, CuFunctionAttribute.ConstSizeBytes, hfunc));
        return new KernelResourceAttributes(numRegs, localBytes, sharedBytes, constBytes);
    }
}

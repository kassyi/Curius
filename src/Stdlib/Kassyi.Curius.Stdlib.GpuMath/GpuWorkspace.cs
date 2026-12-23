using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Constants;

namespace Kassyi.Curius.Stdlib.GpuMath;

/// <summary>
/// Represents a GPU execution context managing memory allocation pools, device workspaces, and backend providers for large integer computations.
/// </summary>
/// <remarks>
/// <para>Instantiating <see cref="GpuWorkspace"/> allocates workspace memory on the active CUDA device. Ensure instances are properly disposed to prevent device memory exhaustion.</para>
/// <para><b>Thread Safety:</b> Instance members are thread-safe for allocation pooling.</para>
/// </remarks>
public class GpuWorkspace : IGpuResourceScope
{
    /// <summary>
    /// Gets the maximum number of 32-bit limbs (words) supported in this context's fixed allocations.
    /// </summary>
    public int MaxWords
    {
        get;
    }

    /// <summary>
    /// Gets the raw native device pointer to the allocated workspace scratchpad memory.
    /// </summary>
    [Obsolete("Legacy native workspace pointers are deprecated and always IntPtr.Zero.")]
    public IntPtr WorkspacePointer => IntPtr.Zero;

    /// <summary>
    /// Gets the active GPU execution engine type.
    /// </summary>
    public GpuExecutionEngine Engine
    {
        get;
    }

    /// <summary>
    /// Gets the active GPU arithmetic execution provider implementation.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The workspace was created on the GPU and <see cref="GpuKernelLoader.IsCpuFallbackMode"/> is on now, or the
    /// reverse.
    /// </exception>
    public IGpuExecutionProvider Provider
    {
        get
        {
            ThrowIfExecutionModeChanged();
            return CuriusKernelProvider.Instance;
        }
    }

    /// <summary>
    /// Gets the dedicated CUDA Stream for this context, used for operations, CUDA Graph playback and captures
    /// started on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// While GpuMath captures an internal graph (<c>GpuBigIntExpr.CompileToGraph</c> or wide <c>ModPow</c>), this
    /// property returns the capture's dedicated non-blocking stream to the capturing thread and always returns this
    /// workspace's own stream to other threads. The resulting graph replays on this workspace's stream.
    /// </para>
    /// <para>
    /// Buffers freed during an internal capture belong to the graph and return to the pool when it is disposed; other
    /// threads using the workspace meanwhile go through the shared pool.
    /// </para>
    /// <para>
    /// While you capture this stream yourself, each GpuMath operation becomes one child graph node of your graph, and
    /// every launch computes it from the values that its operands hold then. An operation that needs a value of the
    /// device to go on (a comparison, a division, a square root) or that copies host memory (the graph would keep the
    /// address of the host memory and not its words) throws <see cref="NotSupportedException"/> and leaves your graph and
    /// the capture as they were. Buffers freed during your capture stay parked until the workspace is disposed, because
    /// your graph may still write them. A size that the pool lacks is allocated from the driver, in relaxed capture mode.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The workspace was created on the GPU and <see cref="GpuKernelLoader.IsCpuFallbackMode"/> is on now, or the
    /// reverse.
    /// </exception>
    public IntPtr Stream
    {
        get
        {
            ThrowIfExecutionModeChanged();
            return _manager?.Sessions.CurrentStream ?? _stream;
        }
    }

    /// <summary>
    /// Gets the stream that GpuMath enqueues the work of an operation on. Every launch and copy inside GpuMath takes its
    /// stream here, so that <see cref="CaptureGate"/> decides whether it runs, is recorded or is refused.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The user captures the stream, and the operation is not recorded (<see cref="CaptureGate.Take"/>).
    /// </exception>
    /// <exception cref="InvalidOperationException">The workspace belongs to the other execution mode.</exception>
    internal IntPtr OperationStream
    {
        get
        {
            ThrowIfExecutionModeChanged();
            return _manager is { } manager ? CaptureGate.Take(manager) : _stream;
        }
    }

    // The workspace's own CUDA stream, ignoring any active capture session on the current thread.
    internal IntPtr BaseStream => _stream;

    /// <summary>
    /// Gets the number of streaming multiprocessors (SMs) on the active CUDA device.
    /// This value is used to clamp grid dimensions for cooperative kernel launches.
    /// </summary>
    public int DeviceSmCount
    {
        get; internal set; /*set this value only for tests*/
    }

    /// <summary>
    /// Gets the CUDA device ordinal (<c>CUdevice</c>) of this workspace, or <c>0</c> in CPU fallback mode.
    /// </summary>
    internal int DeviceOrdinal { get; }

    private readonly IntPtr _stream;
    private readonly DefaultGpuMemoryManager? _manager;

    // Whether the constructor ran on the CPU: the buffers are host memory then, and device memory otherwise. The
    // finalizer thread has no ForceCpuFallback, so the workspace records it.
    private readonly bool _isCpuFallback;
    private int _disposed;
    private int _inverseSqrtDoublingRuns;
    private int _inverseSqrtLadderRuns;
    private readonly List<IDisposable> _trackedResources = [];

    /// <summary>
    /// Gets the isolated context of this workspace (zero without one) and the number <c>CudaModuleCache</c> gives it,
    /// so that the caches keyed by that number drop its entries when the workspace destroys the context.
    /// </summary>
    internal (IntPtr Handle, long Id) IsolatedContext { get; }

    /// <summary>
    /// Gets the memory manager for this context.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The workspace was created on the GPU and <see cref="GpuKernelLoader.IsCpuFallbackMode"/> is on now, or the
    /// reverse.
    /// </exception>
    public IGpuMemoryManager MemoryManager
    {
        get
        {
            ThrowIfExecutionModeChanged();
            return OwnMemoryManager;
        }
    }

    // The memory manager in any execution mode, for a release and for the counters
    internal DefaultGpuMemoryManager OwnMemoryManager =>
        _manager ?? throw new InvalidOperationException("The workspace has not been initialized.");

    /// <summary>
    /// Throws when the calling thread runs in another execution mode than the one the workspace was created in: the CPU
    /// code would read device addresses, or a kernel host addresses, which ends the process or faults the GPU.
    /// </summary>
    internal void ThrowIfExecutionModeChanged()
    {
        if (GpuKernelLoader.IsCpuFallbackMode != _isCpuFallback)
        {
            ThrowExecutionModeChanged(_isCpuFallback);
        }
    }

    [DoesNotReturn]
    private static void ThrowExecutionModeChanged(bool createdOnCpu) =>
        throw new InvalidOperationException(createdOnCpu
            ? "The GpuWorkspace was created in CPU fallback mode, so its numbers are in host memory, and it cannot " +
              "be used on the GPU. Create a workspace after GpuKernelLoader.ForceCpuFallback is turned off."
            : "The GpuWorkspace was created on the GPU, so its numbers are in device memory, and it cannot be used " +
              "in CPU fallback mode. Create a workspace after GpuKernelLoader.ForceCpuFallback is turned on.");

    /// <summary>
    /// Runs the calling thread in the execution mode the workspace was created in until the scope is disposed. Only for
    /// a release: a buffer must go back to the allocator it came from, and a <c>Dispose</c> must not throw because the
    /// mode changed.
    /// </summary>
    internal ExecutionModeScope EnterOwnExecutionMode() => new(_isCpuFallback);

    /// <summary>
    /// Returns the buffer of <paramref name="handle"/> to the pool of this workspace, in any execution mode.
    /// </summary>
    internal void Free(GpuBigIntMemoryHandle handle) => OwnMemoryManager.Free(handle);

    /// <summary>The execution mode of a workspace on the calling thread, and the previous one after it.</summary>
    internal readonly ref struct ExecutionModeScope
    {
        private readonly bool _previous;

        public ExecutionModeScope(bool cpuFallback)
        {
            _previous = GpuKernelLoader.ForceCpuFallback;
            if (GpuKernelLoader.IsCpuFallbackMode != cpuFallback)
            {
                GpuKernelLoader.ForceCpuFallback = cpuFallback;
            }
        }

        public void Dispose()
        {
            if (GpuKernelLoader.ForceCpuFallback != _previous)
            {
                GpuKernelLoader.ForceCpuFallback = _previous;
            }
        }
    }

    /// <summary>
    /// Gets the device words through which unconverged on-device corrections are reported, or <see langword="null"/> in
    /// CPU fallback mode.
    /// </summary>
    internal GpuCorrectionStatus? CorrectionStatus
    {
        get;
    }

    /// <summary>
    /// Gets the status words of <see cref="CorrectionStatus"/> as a kernel array argument, or a null array without one.
    /// </summary>
    /// <remarks>
    /// Only a CPU fallback workspace has no status words, and it launches no kernel: its operations compute on the host.
    /// The kernels therefore take the status as a non-nullable array; a null one throws where a kernel reads it.
    /// </remarks>
    internal CuriusArrayProxy CorrectionStatusProxy =>
        CorrectionStatus is { } status ? new CuriusArrayProxy(status.DevicePointer, GpuCorrectionStatus.DeviceWords) : default;

    /// <summary>
    /// Gets or sets the bit length threshold for algorithm selection in poly-algorithms like ModPow.
    /// Values smaller than the threshold will use intermediate-scale algorithms (e.g., Host-Loop),
    /// while values greater than or equal to the threshold will dispatch to giant-scale MegaKernels (e.g., NTT).
    /// Default is 1024 bits.
    /// </summary>
    public int PolyAlgorithmThreshold { get; set; } = 1024;

    /// <summary>
    /// Gets or sets the size of a square root, in 32-bit words, above which it takes a half-precision inverse square
    /// root by host-driven precision doubling and one Karp-Markstein step instead of a full-precision one.
    /// Default is 262142 words.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The size is the word count of the root: <c>r</c> words for an operand of <c>2r</c> words of
    /// <c>GpuBigIntDivRem.Sqrt</c>, and the significand words of a big-float square root. A root of at most this many
    /// words takes a full-precision inverse square root: the precision-doubling ladder, whose short levels run on the
    /// host and the others in one launch, or the Newton-Raphson iterations of one cooperative kernel when the ladder
    /// does not apply. A wider root runs a chain of ordinary launches doubling from two words to half the root, then
    /// two products and two squarings at most as wide as it.
    /// </para>
    /// <para>
    /// The result is exactly the same either way; only the time differs. The size at which the two take the same time
    /// depends on the GPU (its number of SMs and its launch latency), so measure it on yours and set it here. The
    /// default, 262142 root words, is the largest size whose ladder transforms fit 524288 points; from 262143 words
    /// they need 1048576 points. Measured on an RTX 3070 Ti with an idle CPU, the ladder is faster or level up to
    /// 262140 words. At 262141 and 262142 words its shorter levels also need longer transforms, and it is about 10%
    /// slower than the precision doubling. Above 262142 words the precision doubling is faster. 0 sends every root to
    /// the host-driven precision doubling, <see cref="int.MaxValue"/> every root to the full-precision inverse square
    /// root.
    /// </para>
    /// <para>
    /// The ladder takes more device memory, which the workspace keeps for its next call: 108 MB against 48 MB for a
    /// root of 262142 words. Lower the value when device memory matters more than the time of a wide root.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int SqrtPrecisionDoublingThresholdWords
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    } = 262142;

    /// <summary>
    /// Gets the tuning parameters of the big-float transcendental functions (<c>Exp</c>, <c>Log</c>, <c>Pow</c>) run on
    /// this workspace, on the GPU and in CPU fallback mode alike.
    /// </summary>
    public GpuBigFloatTranscendentalOptions Transcendental
    {
        get;
    } = new();

    /// <summary>
    /// Gets when the big-float <c>Divide</c> and <c>Rsqrt</c> on the GPU cut a divisor or radicand much wider than the
    /// result to its top words; the tests and the benchmarks change it to force the cut on or off.
    /// </summary>
    internal WideOperandOptions WideOperands
    {
        get;
    } = new();

    /// <summary>
    /// Gets the counts of the truncated wide-operand paths of the big-float <c>Divide</c> and <c>Rsqrt</c> on this
    /// workspace, which the tests read to see which path ran.
    /// </summary>
    internal WideOperandCounters WideOperandCounters
    {
        get;
    } = new();

    /// <summary>
    /// Gets the number of inverse square roots this workspace computed by precision doubling, which the tests read to
    /// see which path ran.
    /// </summary>
    internal int InverseSqrtDoublingRuns => Volatile.Read(ref _inverseSqrtDoublingRuns);

    /// <summary>Counts an inverse square root computed by precision doubling.</summary>
    internal void CountInverseSqrtDoubling() => Interlocked.Increment(ref _inverseSqrtDoublingRuns);

    /// <summary>
    /// Gets the number of approximate inverse square roots this workspace computed by the precision-doubling ladder
    /// kernel, which the tests read to see which path ran.
    /// </summary>
    internal int InverseSqrtLadderRuns => Volatile.Read(ref _inverseSqrtLadderRuns);

    /// <summary>Counts an approximate inverse square root computed by the precision-doubling ladder kernel.</summary>
    internal void CountInverseSqrtLadder() => Interlocked.Increment(ref _inverseSqrtLadderRuns);

    /// <summary>
    /// Gets the device copies of the constants that the big-float transcendental functions share (ln 2), uploaded on
    /// first use and released with the workspace.
    /// </summary>
    internal GpuBigFloatConstantCache Constants
    {
        get;
    }

    /// <summary>
    /// Registers a disposable resource to be tracked and deterministically disposed upon workspace disposal.
    /// </summary>
    /// <param name="resource">The disposable resource to track.</param>
    public void Track(IDisposable resource)
    {
        lock (_trackedResources)
        {
            _trackedResources.Add(resource);
        }
    }

    /// <summary>
    /// Creates a nested GPU resource scope. Not currently supported on the root workspace.
    /// </summary>
    /// <returns>A new <see cref="IGpuResourceScope"/> instance.</returns>
    /// <exception cref="NotImplementedException">Thrown unconditionally as nested scopes are not yet supported on the root workspace.</exception>
    [ExcludeFromCodeCoverage] public IGpuResourceScope CreateScope() =>
        throw new NotImplementedException("Nested scopes are not yet supported on GpuWorkspace.");

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuWorkspace"/> class with the specified limb capacity and engine backend.
    /// </summary>
    /// <param name="maxWords">The maximum word count for BigInteger operations.</param>
    /// <param name="engine">The GPU execution backend engine to utilize.</param>
    /// <param name="useIsolatedContext">
    /// Whether to create and use an isolated CUDA context instead of the shared global context. The calls that
    /// Curius makes for itself (allocations, frees, waits for its own streams) are made in relaxed capture mode, so
    /// they work while any stream captures in global or thread-local mode, with two exceptions: a wait for the
    /// stream of this workspace while that stream captures cannot be recorded, so an operation that reads a value back
    /// throws <see cref="NotSupportedException"/> and the capture goes on; and the launch methods
    /// that Curius generates for kernels can call <c>cuStreamSynchronize</c>, <c>cuCtxSynchronize</c>,
    /// <c>cuMemAllocAsync</c> and <c>cuMemFreeAsync</c> directly, in Debug and Release builds, so call no generated
    /// launch method while another stream captures in global mode.
    /// A direct call of the driver is affected too: a
    /// potentially unsafe call of the user (an allocation, a free, or an event query) while a stream captures fails,
    /// and in a context of <c>cuCtxCreate</c> the driver currently ends the process with an access violation instead
    /// of returning <c>CUDA_ERROR_STREAM_CAPTURE_UNSUPPORTED</c> (NVIDIA bug 7081224).
    /// </param>
    /// <exception cref="InvalidOperationException">Thrown when CUDA context or native workspace allocation fails.</exception>
    public GpuWorkspace(int maxWords, GpuExecutionEngine engine = GpuExecutionEngine.CuriusAot,
        bool useIsolatedContext = false)
    {
        MaxWords = maxWords;
        Engine = engine;

        Constants = new GpuBigFloatConstantCache(this);

        _isCpuFallback = GpuKernelLoader.IsCpuFallbackMode;
        if (_isCpuFallback)
        {
            DeviceSmCount = 1;
            _manager = new DefaultGpuMemoryManager(this, Provider, _stream);
            return;
        }

        try
        {
            // Throws on a driver older than the CUDA 13.0 driver before an isolated context is created
            GpuKernelLoader.EnsureInitialized();
            var isolatedContext = useIsolatedContext ? CreateIsolatedContext() : IntPtr.Zero;
            IsolatedContext = (isolatedContext, 0);

            using (new GpuKernelLoader.CudaContextScope(isolatedContext))
            {
                if (useIsolatedContext)
                {
                    // The number is that of the context the scope makes current
                    IsolatedContext = (isolatedContext, CudaModuleCache.CurrentContextId);
                }

#pragma warning disable RS0030 // Banned API: creates the stream that the gate guards
                CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 0)); // CU_STREAM_DEFAULT
                _stream = stream;

                CudaDriverApi.cuCtxGetDevice(out var device);
                DeviceOrdinal = device;
                CudaDriverApi.cuDeviceGetAttribute(out var smCount,
                    CudaDriverApi.CuDeviceAttribute.MultiprocessorCount, device);
                DeviceSmCount = smCount > 0 ? smCount : 16; // fallback if query fails
#pragma warning restore RS0030

                _manager = new DefaultGpuMemoryManager(this, Provider, _stream, IsolatedContext.Handle);
                CorrectionStatus = new GpuCorrectionStatus(Provider, _stream, IsolatedContext.Handle);
            }
        }
        catch
        {
            // The scope is closed here. Release what the constructor made (the stream and the isolated context
            // included): the caller gets no object to dispose, and the finalizer has nothing left to do. The caller
            // gets the exception of the constructor, also when the driver cannot be entered any more.
            DisposeCore(false);
            throw;
        }
    }

    // cuCtxCreate pushes the new context on the context stack of the calling thread. Pop it at once: the caller's
    // current context stays what it was, and no thread keeps a context that another thread may destroy.
    private static IntPtr CreateIsolatedContext()
    {
#pragma warning disable RS0030 // Banned API: creates a context, no stream
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGet(out var device, 0));
        CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out var context, 0, device));
        var popped = CudaDriverApi.cuCtxPopCurrent_v2(out _);
        if (popped != CUresult.CudaSuccess)
        {
            // The new context is still current on this thread: destroying it also takes it off the stack
            CudaDriverApi.cuCtxDestroy_v2(context);
#pragma warning restore RS0030
            throw new CudaException(popped);
        }

        return context;
    }

    /// <summary>
    /// Activates the CUDA context associated with this workspace for the lifetime of the returned scope.
    /// </summary>
    /// <returns>An <see cref="IDisposable"/> token restoring the previous CUDA context upon disposal.</returns>
    public IDisposable ActivateContext() => new GpuKernelLoader.CudaContextScope(IsolatedContext.Handle);

    /// <summary>
    /// Waits for the work queued on this workspace and throws the errors that its kernels reported since the previous
    /// read of the workspace stream.
    /// </summary>
    /// <remarks>
    /// Kernels report their errors without a synchronization; GpuMath throws them at the next read of the workspace
    /// stream (a copy to the host, a comparison, a bit length). Call this method to check at a point of your choice,
    /// for example after a sequence of operations whose results stay on the device. In CPU fallback mode the operations
    /// throw at the call, and this method does nothing.
    /// </remarks>
    /// <exception cref="OverflowException">
    /// A result did not fit in the buffer the caller chose, or an unsigned result was below zero (a domain error).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// An on-device correction did not converge, the workspace stream is capturing a CUDA graph, which cannot wait, or
    /// the workspace belongs to the other execution mode.
    /// </exception>
    /// <exception cref="AggregateException">Both a domain error and a correction failure were reported.</exception>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    public void ThrowIfDeviceErrors()
    {
        ThrowIfExecutionModeChanged();
        if (_isCpuFallback)
        {
            return;
        }

        // Before the context is entered: Dispose destroyed an isolated one
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        using (ActivateContext())
        {
            if (CaptureGate.RunsDirectly(this))
            {
                Provider.SynchronizeStream(OperationStream);
            }
            else
            {
                throw new InvalidOperationException(
                    "The workspace stream is capturing a CUDA graph, which cannot wait for the device; check " +
                    "after the graph is launched instead.");
            }
        }
    }

    /// <summary>
    /// Releases all device memory resources, temporary pooled buffers, and workspace handles held by this context.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the unmanaged resources used by the <see cref="GpuWorkspace"/> and optionally releases the managed resources.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> to release both managed and unmanaged resources; <see langword="false"/> to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing) => DisposeCore(disposing);

    // The body of Dispose(bool), which the constructor calls too when it fails (it must not call a virtual method)
    private void DisposeCore(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        using var ownMode = EnterOwnExecutionMode();
        List<Exception>? exceptions = disposing ? [] : null;

        IDisposable? contextScope = null;
        var canReleaseDeviceObjects = true;
        // A workspace built on the CPU owns no device object and enters no context, whatever thread disposes it
        if (Engine == GpuExecutionEngine.CuriusAot && !_isCpuFallback)
        {
            var entry = GpuKernelLoader.TryEnterForTeardown(IsolatedContext.Handle, out var scope, out var failure);
            switch (entry)
            {
                case TeardownEntry.Entered:
                    contextScope = scope;
                    break;
                case TeardownEntry.CpuFallback:
                    // Not expected: the disposing thread is in the mode of the workspace by now, and that mode is the
                    // GPU. Without a context to enter, the release goes on as before
                    break;
                case TeardownEntry.UnsupportedDriver:
                case TeardownEntry.GlobalContextReset:
                    // The stream, the buffers and the status words belong to a context that is gone, or to a driver that
                    // must not be called, and their release reads memory of the global context: release nothing, and
                    // report why (dropped on the finalizer thread, which must not throw). An isolated context is
                    // destroyed below, which frees what it holds.
                    canReleaseDeviceObjects = false;
                    AddFailure(exceptions, failure);
                    break;
                case TeardownEntry.Failed:
                    // The context could not be made current: still release what can be released, and report the failure
                    // with the other teardown errors
                    AddFailure(exceptions, failure);
                    break;
                default:
                    // A new kind of entry must be handled above: releasing on an unknown state could read freed memory
                    throw new InvalidOperationException($"Unhandled teardown entry {entry}.");
            }
        }

        try
        {
            if (canReleaseDeviceObjects)
            {
                ReleaseDeviceObjects(exceptions);
            }
            else
            {
                // The values that outlive the workspace ask the manager, which must not let them enter the context
                _manager?.Abandon();
            }
        }
        finally
        {
            try
            {
                contextScope?.Dispose();
            }
            catch (Exception ex)
            {
                exceptions?.Add(ex);
            }

            // After the scope, so that the scope of this method does not hold the context when it is destroyed. An
            // activation of the caller that still holds it is left by DestroyContext.
            DestroyIsolatedContext(exceptions);
        }

        if (exceptions is { Count: > 0 })
        {
            throw new AggregateException("One or more errors occurred while disposing GpuWorkspace.", exceptions);
        }
    }

    private static void AddFailure(List<Exception>? exceptions, Exception? failure)
    {
        if (failure is not null)
        {
            exceptions?.Add(failure);
        }
    }

    private void ReleaseDeviceObjects(List<Exception>? exceptions)
    {
        // Must precede every release: stream-ordered frees on a capturing stream would become nodes of the
        // discarded graph instead of releasing memory.
        AbortLeakedCapture(exceptions);
        DisposeTrackedResources(exceptions);
        // Before the memory manager, which owns the buffers of the constants.
        DisposeMember(Constants, exceptions);
        // The manager releases its buffers in stream order on _stream; DisposeEngineResources waits for those
        // frees before it destroys the stream.
        DisposeMember(_manager, exceptions);
        // Stream-ordered release of the device words; the page-locked slot goes back to the process-wide pool
        // once no read copies into it.
        DisposeMember(CorrectionStatus, exceptions);

        DisposeEngineResources(exceptions);
    }

    private void AbortLeakedCapture(List<Exception>? exceptions)
    {
        if (Engine != GpuExecutionEngine.CuriusAot || _stream == IntPtr.Zero)
        {
            return;
        }

        try
        {
            // Abort and discard an uncommitted graph of a stream abandoned in a capturing state (e.g., due to an
            // exception), to prevent cross-test / cross-task contamination
            StreamCaptures.EndLeaked(_stream);
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    // Disposes one owned member and collects its error, so that the next members are still released.
    private static void DisposeMember(IDisposable? member, List<Exception>? exceptions)
    {
        try
        {
            member?.Dispose();
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    private void DisposeTrackedResources(List<Exception>? exceptions)
    {
        // Enforce safe teardown. Never let unhandled exceptions escape the finalizer thread.
        lock (_trackedResources)
        {
            foreach (var res in _trackedResources)
            {
                try
                {
                    res.Dispose();
                }
                catch (Exception ex)
                {
                    exceptions?.Add(ex);
                }
            }

            _trackedResources.Clear();
        }
    }

    private void DisposeEngineResources(List<Exception>? exceptions)
    {
        if (_stream == IntPtr.Zero)
        {
            return;
        }

        try
        {
            // The memory manager freed its buffers in stream order on _stream. A stream-ordered free still pending when
            // its stream is destroyed never returns the memory to the driver (#659), so wait for this stream (only
            // this one, not the whole device) before destroying it. A failed wait is reported, and the stream is
            // still destroyed.
#pragma warning disable RS0030 // Banned API: teardown: waits for the stream before it goes
            CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(_stream));
#pragma warning restore RS0030
            GpuKernelLoader.ThrowIfDeviceError();
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }

        try
        {
#pragma warning disable RS0030 // Banned API: teardown
            CudaDriverApi.cuStreamDestroy(_stream);
#pragma warning restore RS0030

            if (IsolatedContext.Handle != IntPtr.Zero)
            {
                // Releases device memory: still inside the scope of the context
                CuriusKernelProvider.Instance.KernelAdvancedMath.Twiddles.Forget(IsolatedContext.Id);
            }
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    private void DestroyIsolatedContext(List<Exception>? exceptions)
    {
        if (IsolatedContext.Handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            GpuKernelLoader.DestroyContext(IsolatedContext.Handle);
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="GpuWorkspace"/> class.
    /// </summary>
    ~GpuWorkspace()
    {
        Dispose(false);
    }

    /// <summary>
    /// Reads the allocation counters of <see cref="MemoryManager"/>, also after the workspace has been disposed
    /// and in the other execution mode.
    /// </summary>
    /// <returns>A snapshot of the counters; see <see cref="GpuMemoryStatistics"/>.</returns>
    internal GpuMemoryStatistics GetMemoryStatistics() => OwnMemoryManager.GetStatistics();

    /// <summary>The total number of 32-bit words of the freed buffers the pool keeps for reuse.</summary>
    internal long PooledWords => OwnMemoryManager.PooledWords;

    /// <summary>Frees the buffers the pool keeps for reuse; see <see cref="PooledWords"/>.</summary>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    internal void TrimMemoryPool() => OwnMemoryManager.TrimPool();

    /// <summary>
    /// Rents a temporary buffer from the pool; the caller owns it and returns it with <c>Dispose</c>.
    /// </summary>
    /// <param name="numWords">The number of 32-bit words.</param>
    /// <returns>An owned <see cref="GpuBigUInt"/> whose contents are zero.</returns>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    internal GpuBigUInt RentTemp(int numWords)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        return new GpuBigUInt(this, MemoryManager.Allocate(numWords));
    }

    // Launch shapes and graph launch counts that the tests read, kept in their own type.
    private readonly GpuWorkspaceLaunchRecord _launchRecord = new();

    internal uint LastModPowNttBlockDim => _launchRecord.LastModPowNttBlockDim;

    internal void RecordModPowNttBlockDim(uint blockDim) => _launchRecord.RecordModPowNttBlockDim(blockDim);

    internal BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape LastInverseSqrtMegaLaunchShape =>
        _launchRecord.LastInverseSqrtMegaLaunchShape;

    internal void RecordInverseSqrtMegaLaunchShape(uint blockDim, uint gridDim, uint sharedMemBytes) =>
        _launchRecord.RecordInverseSqrtMegaLaunchShape(blockDim, gridDim, sharedMemBytes);

    internal GpuWorkspaceLaunchRecord.LadderLaunchShapes LastInverseSqrtLadderLaunchShapes =>
        _launchRecord.LastInverseSqrtLadderLaunchShapes;

    internal void RecordInverseSqrtLadderLaunchShapes(
        BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape? singleBlock,
        BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape? full,
        int hostLevels) =>
        _launchRecord.RecordInverseSqrtLadderLaunchShapes(singleBlock, full, hostLevels);

    internal BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape LastReciprocalMegaLaunchShape =>
        _launchRecord.LastReciprocalMegaLaunchShape;

    internal void RecordReciprocalMegaLaunchShape(uint blockDim, uint gridDim, uint sharedMemBytes) =>
        _launchRecord.RecordReciprocalMegaLaunchShape(blockDim, gridDim, sharedMemBytes);

    internal long ModPowGraphLaunches => _launchRecord.ModPowGraphLaunches;

    internal void CountModPowGraphLaunch() => _launchRecord.CountModPowGraphLaunch();

    internal GridWideLaunchCounts AddSubtractLaunches => _launchRecord.AddSubtract;

    internal GridWideLaunchCounts ScalarSubtractLaunches => _launchRecord.ScalarSubtract;
}




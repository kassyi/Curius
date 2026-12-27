using System.Runtime.ExceptionServices;

// The block driver owns pinned copies, events and graph launches; it takes its stream from the gate and checks it
// before the first copy
#pragma warning disable RS0030 // Banned API: pinned copies, events and graph launches of the block driver

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Runs one block of <c>T</c> divsteps: <c>T / S</c> turns, each a host subtree of <c>S</c> steps
/// (<see cref="HostDivstepSubtree"/>) followed by the device segment that composes its matrix
/// (<see cref="DivstepDeviceTree"/>), from <c>delta</c> and <c>X(0, T)</c> in <c>Window(Levels)</c> to the block matrix
/// <c>M(0, T)</c> in <c>Matrix(Levels)</c> and the <c>delta</c> after the block.
/// </summary>
/// <remarks>
/// <para>
/// Turn <c>t</c> (<c>u = t + 1</c>, <c>nu = v_2(u)</c>): the host runs the subtree on the low <c>S</c> bits of the
/// window the previous turn downloaded, converts the four entries to two's complement in a pinned upload buffer, and
/// enqueues
/// the descriptor, the upload, the captured segment graph of shape <c>nu</c>, the download of the low <c>S</c> bits of
/// <c>f</c> and <c>g</c> of <c>Window(nu)</c> and the fault word, and an event. It then calls the background, waits for
/// the event and reads the fault word. The last turn (<c>nu = Levels</c>) applies nothing and downloads only the fault.
/// </para>
/// <para>
/// A thread the driver owns runs the turns, pinned to the caller processor of the subtree's layout with the workspace
/// context current, so the affinity and priority of the thread that calls <see cref="RunBlock"/> never change. Any
/// failure inside a block poisons the driver: it accepts no further block. When the stream does not go idle within the
/// abort bound after a failure, the driver is <see cref="StreamAbandoned"/> and leaks its pinned buffers.
/// </para>
/// <para>
/// A block has no time limit: it also waits for the work the caller enqueued before it and for the background pieces,
/// and slow work is not a failure. A wait ends when its event completes, when CUDA reports an error, or when another
/// thread calls <see cref="Dispose"/>.
/// </para>
/// </remarks>
internal sealed unsafe class DivstepBlockDriver : IDisposable
{
    private const uint EventDisableTiming = 2; // CU_EVENT_DISABLE_TIMING

    private readonly GpuWorkspace _workspace;
    private readonly DivstepDeviceTree _tree;
    private readonly HostDivstepSubtree _subtree;
    private readonly int _levels;
    private readonly int _turns;
    private readonly int _windowWords;
    private readonly int _entryWords;
    private readonly int _uploadWords;
    private readonly int _downloadWords;
    private readonly long _maxDelta;
    private readonly CapturedStreamGraph?[] _graphs;
    private readonly ulong[] _f;
    private readonly ulong[] _g;
    private readonly ulong[] _entry;
    private readonly Lock _gate = new();
    private readonly Lock _disposeGate = new();

    // The hand-over to the driver thread: _pending and _abort are a state that the driver thread waits for under this
    // monitor, not a count, so an interrupt of a thread that takes the monitor cannot leave a stale or a lost wake-up.
    // A plain object, because Monitor.Wait needs one
    private readonly object _handOver = new();
    private readonly Thread? _thread;
    private IntPtr _upload;
    private IntPtr _download;
    private IntPtr _turnEvent;
    private IntPtr _abortEvent;
    private IntPtr _lastEvent;

    // The stream the current block took from the gate, or zero before it took one
    private IntPtr _blockStream;

    // The block handed to the driver thread and not taken yet
    private BlockRequest? _pending;
    private long _blockIndex;
    private int _waiting;

    private int _disposed;
    private int _abort;
    private Exception? _poison;
    private int _abandoned;
    private int _hostTouchingPinned;
    private int _subtreeRunning;
    private int _turnsEnqueued;
    private bool _contextReported;

    /// <summary>
    /// Creates the driver: warms the tree up, captures one graph per segment shape, allocates the pinned buffers and
    /// starts the driver thread. The constructor runs on the calling thread with the workspace context current.
    /// </summary>
    /// <exception cref="ArgumentException">The tree belongs to another workspace, or the subtree's steps differ from
    /// the tree's subtree steps.</exception>
    /// <exception cref="NotSupportedException">The user captures the workspace stream.</exception>
    public DivstepBlockDriver(GpuWorkspace workspace, DivstepDeviceTree tree, HostDivstepSubtree subtree)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(subtree);
        if (!ReferenceEquals(tree.Workspace, workspace))
        {
            // The graphs capture this workspace's stream; a tree of another workspace enqueues on its own stream, so
            // every graph would be empty and each block would return the unchanged device state
            throw new ArgumentException("The tree belongs to another workspace.", nameof(tree));
        }

        var shape = tree.Shape;
        if (shape.SubtreeSteps != subtree.SubtreeSteps)
        {
            throw new ArgumentException(
                $"The tree takes subtrees of {shape.SubtreeSteps} steps, the subtree runs {subtree.SubtreeSteps}.",
                nameof(subtree));
        }

        _workspace = workspace;
        _tree = tree;
        _subtree = subtree;
        _levels = tree.Levels;
        _turns = 1 << _levels;
        _windowWords = shape.SubtreeSteps / 32;
        _entryWords = tree.EntryWords(0);
        _uploadWords = 1 + (4 * _entryWords);
        _downloadWords = (2 * _windowWords) + 1;
        _maxDelta = (1L << 62) - (shape.SubtreeSteps - subtree.LeafSteps) - (shape.BlockSteps - shape.SubtreeSteps);
        _f = new ulong[shape.SubtreeSteps / 64];
        _g = new ulong[shape.SubtreeSteps / 64];
        _entry = new ulong[subtree.EntryWords];
        _graphs = new CapturedStreamGraph?[_levels + 1];

        using (workspace.ActivateContext())
        {
            try
            {
                // The first launch of the warm-up takes its stream from the gate, which refuses a capture of the user
                // before anything is enqueued
                tree.WarmUp();
                for (var nu = 0; nu <= _levels; nu++)
                {
                    var segment = nu;
                    _graphs[nu] = CapturedStreamGraph.Capture(workspace, () => tree.IssueSegment(segment));
                }

                var portable = CudaDriverApi.MemHostAllocPortable;
                Check(RelaxedDriverCalls.MemHostAlloc(out _upload, _uploadWords * sizeof(uint), portable));
                Check(RelaxedDriverCalls.MemHostAlloc(out _download, _downloadWords * sizeof(uint), portable));
                Check(CudaDriverApi.cuEventCreate(out _turnEvent, EventDisableTiming));
                Check(CudaDriverApi.cuEventCreate(out _abortEvent, EventDisableTiming));
                Check(RelaxedDriverCalls.StreamSynchronize(workspace.OperationStream));

                // Inside the cleanup: a thread that cannot start leaves no driver to dispose
                _thread = new Thread(DriverMain) { IsBackground = true, Name = "DivstepBlockDriver" };
                _thread.Start();
            }
            catch (Exception failure)
            {
                // No graph has been launched and no block runs, so nothing on the stream refers to what is freed; a
                // failing free does not hide the cause
                if (ReleaseResources() is { } cleanup)
                {
                    throw new AggregateException("The block driver could not start, and freeing its buffers failed.",
                        failure, cleanup);
                }

                throw;
            }
        }
    }

    /// <summary>One call of <see cref="RunBlock"/>, its own result and its own end, so that no later call can overwrite
    /// or take either; the lock of <see cref="Complete"/> and <see cref="WaitThroughInterrupts"/> orders the writes
    /// before the reads.</summary>
    private sealed class BlockRequest(long delta, IDivstepBackground? background)
    {
        // A plain monitor object: Monitor.Wait needs one, System.Threading.Lock has no condition wait
        private readonly object _sync = new();

        // Set once by the driver thread when this block ended, never reset and never shared with another block: a state,
        // not a count, so an interrupt of the waiting caller cannot leave a stale wake-up for the next block
        private bool _completed;

        public long Delta { get; } = delta;

        public IDivstepBackground? Background { get; } = background;

        public long Result { get; set; }

        public Exception? Error { get; set; }

        /// <summary>Marks the block ended and wakes its caller; called once, by the driver thread.</summary>
        public void Complete()
        {
            lock (_sync)
            {
                _completed = true;
                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>
        /// Waits until the block ended, also when the thread is interrupted during the wait or while it takes the lock;
        /// returns whether it was. Each pass reads the state again, so an interrupt at any point only repeats the wait.
        /// </summary>
        public bool WaitThroughInterrupts()
        {
            var interrupted = false;
            while (true)
            {
                try
                {
                    lock (_sync)
                    {
                        while (!_completed)
                        {
                            Monitor.Wait(_sync);
                        }
                    }

                    return interrupted;
                }
                catch (ThreadInterruptedException)
                {
                    // Kept, not dropped: the caller sets the interrupt again on its thread once the wait is over
                    interrupted = true;
                }
            }
        }
    }

    /// <summary>A hook of the tests on the pinned upload of a turn: the descriptor word, then the four
    /// entries.</summary>
    internal delegate void UploadHook(int turn, Span<uint> upload);

    /// <summary>A hook of the tests on the downloaded window <c>X(uS, S)</c>, the low <c>S</c> bits of f and
    /// g.</summary>
    internal delegate void WindowHook(int u, ReadOnlySpan<uint> f, ReadOnlySpan<uint> g);

    /// <summary>Gets or sets the hook of the tests on the upload, called before the turn is enqueued.</summary>
    internal UploadHook? UploadWritten { get; set; }

    /// <summary>Gets or sets the hook of the tests on each downloaded window, called after its turn ended.</summary>
    internal WindowHook? WindowDownloaded { get; set; }

    /// <summary>Gets or sets the hook of the tests on the points of a turn.</summary>
    internal Action<DivstepDriverPoint, int>? PointReached { get; set; }

    /// <summary>Gets or sets the hook of the tests that sees the current context at the first enqueue of the driver
    /// thread.</summary>
    internal Action<IntPtr>? ContextAtFirstEnqueue { get; set; }

    /// <summary>Gets or sets the hook of the tests called on the driver thread after it released a block's
    /// caller.</summary>
    internal Action? BlockEnded { get; set; }

    /// <summary>Gets whether a block was handed over that the driver thread has not taken yet; for the tests.</summary>
    internal bool HasRequest => Volatile.Read(ref _pending) is not null;

    /// <summary>Gets whether a <see cref="Dispose"/> told the driver thread to stop; for the tests.</summary>
    internal bool IsAborting => Volatile.Read(ref _abort) != 0;

    /// <summary>Gets whether the driver thread has ended, or never started; for the tests.</summary>
    internal bool ThreadEnded => _thread is not { IsAlive: true };

    /// <summary>Gets the monitor of the hand-over to the driver thread, so that the tests can hold it; for the
    /// tests.</summary>
    internal object HandOverMonitor => _handOver;

    /// <summary>
    /// Gets or sets the hook of the tests that takes over each free of a pinned buffer: it receives the buffer's name
    /// and whether a copy or a subtree was running, and the buffer is leaked instead of freed.
    /// </summary>
    internal Action<string, bool>? PinnedFreeTaken { get; set; }

    /// <summary>Gets or sets how long the abort path waits for the stream to go idle (3 s; tests lower it).</summary>
    internal TimeSpan AbortBound { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets the number of turns the driver has enqueued since it was created.</summary>
    internal int TurnsEnqueued => Volatile.Read(ref _turnsEnqueued);

    /// <summary>
    /// Gets whether an abort, after a failure or a <see cref="Dispose"/> during a block, found the stream still busy
    /// after the abort bound, also when the work ahead of it was only slow, or could not ask the stream. Work on the
    /// stream may then write to the tree, the block node, the workspace's buffers and the buffers of background pieces:
    /// the caller must not dispose any of them and must keep them referenced (the finalizer of the workspace waits for
    /// the stream), and the driver has leaked its pinned buffers, its events and its graphs. <see cref="Dispose"/> does
    /// not throw for it: check this after a <see cref="Dispose"/> that ended a block.
    /// </summary>
    public bool StreamAbandoned => Volatile.Read(ref _abandoned) != 0;

    /// <summary>
    /// Runs one block from <c>Window(Levels)</c> and <paramref name="delta"/>; <c>M(0, T)</c> is in
    /// <c>tree.Matrix(Levels)</c> afterwards. One block at a time: a call from another thread while a block runs is
    /// refused. Other work on the same workspace from another thread during a block is not supported. The call has no
    /// time limit: it also waits for the work enqueued on the stream before it, and only a <see cref="Dispose"/> from
    /// another thread ends it early.
    /// </summary>
    /// <param name="delta">The start value, in <c>[-2^62, 2^62 - (S - L) - (T - S)]</c>.</param>
    /// <param name="background">Work to enqueue behind each turn but the last, or <see langword="null"/>.</param>
    /// <returns>The <c>delta</c> after the block.</returns>
    /// <exception cref="ObjectDisposedException">The driver is disposed, before or during the block.</exception>
    /// <exception cref="InvalidOperationException">A block is already running on another thread (the driver stays
    /// usable), the driver is poisoned by an earlier failure, the device reported a fault, a subtree failed, or the
    /// stream was abandoned after a failure.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is out of range; the driver stays
    /// usable.</exception>
    /// <exception cref="NotSupportedException">The user captures the workspace stream; the driver stays usable when the
    /// capture is seen before the hand-over.</exception>
    /// <exception cref="ThreadInterruptedException">The calling thread was interrupted before the block was handed over;
    /// no block ran. An interrupt after the hand-over does not end the call: it returns or throws as the block ended,
    /// and the interrupt is set again on the calling thread, so its next blocking wait throws it.</exception>
    public long RunBlock(long delta, IDivstepBackground? background = null)
    {
        if (_thread is { } own && Thread.CurrentThread == own)
        {
            throw new InvalidOperationException(
                "A block cannot be run from the driver's own thread (from a background callback).");
        }

        var request = new BlockRequest(delta, background);
        bool interrupted;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            if (Volatile.Read(ref _waiting) != 0)
            {
                throw new InvalidOperationException(
                    "A block is already running on another thread; the driver runs one block at a time.");
            }

            if (Volatile.Read(ref _poison) is { } first)
            {
                throw new InvalidOperationException(
                    $"The block driver is poisoned by an earlier failure and accepts no further block: {first.Message}",
                    first);
            }

            if (delta < -(1L << 62) || delta > _maxDelta)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(delta), delta, "delta must lie in [-2^62, 2^62 - (S - L) - (T - S)].");
            }

            // Refused before the hand-over, so the driver stays usable
            ThrowIfCapturing();
            if ((_blockIndex + 1) * _turns > uint.MaxValue)
            {
                throw new InvalidOperationException("The turn values of this driver would wrap; create a new driver.");
            }

            // The monitor is taken before any state changes, and an interrupt while the thread waits for it only repeats
            // the wait: an interrupt can neither leave a block handed over that the driver thread is not told of nor
            // refuse the call after the checks above
            interrupted = EnterThroughInterrupts(_handOver);
            try
            {
                Volatile.Write(ref _pending, request);
                Interlocked.Increment(ref _waiting);
                Monitor.Pulse(_handOver);
            }
            finally
            {
                Monitor.Exit(_handOver);
            }
        }

        // The caller leaves only after its own block ended: leaving earlier would let the next call start while this block
        // still runs. An interrupt during the wait is kept and set again on this thread afterwards, so that neither the
        // block's result or failure nor the interrupt is lost
        interrupted |= request.WaitThroughInterrupts();
        Interlocked.Decrement(ref _waiting);
        if (interrupted)
        {
            Thread.CurrentThread.Interrupt();
        }

        if (request.Error is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
        }

        return request.Result;
    }

    private void DriverMain()
    {
        IDisposable? context = null;
        Exception? startup = null;
        try
        {
            HostThreadAffinity.PinWorker(_subtree.Layout.CallerProcessor);
            context = _workspace.ActivateContext();
        }
        catch (Exception failure)
        {
            // Every block, the one already handed over included, gets this failure
            startup = failure;
            Interlocked.CompareExchange(ref _poison, failure, null);
        }

        try
        {
            Serve(startup);
        }
        finally
        {
            context?.Dispose();
        }
    }

    private void Serve(Exception? startup)
    {
        while (true)
        {
            BlockRequest? request;
            lock (_handOver)
            {
                while (Volatile.Read(ref _pending) is null && Volatile.Read(ref _abort) == 0)
                {
                    Monitor.Wait(_handOver);
                }

                request = Interlocked.Exchange(ref _pending, null);
            }

            if (request is null)
            {
                // Only Dispose wakes the thread without a request. It is the only way out: a block handed over before the
                // Dispose is still taken, and ends through the abort flag, so that its caller is always released
                return;
            }

            try
            {
                request.Result = startup is null
                    ? RunTurns(request.Delta, request.Background)
                    : throw new InvalidOperationException("The block driver thread could not start.", startup);
            }
            catch (Exception failure)
            {
                request.Error = Fail(failure);
            }
            finally
            {
                _blockIndex++;
            }

            request.Complete();
            BlockEnded?.Invoke();
        }
    }

    private long RunTurns(long delta, IDivstepBackground? background)
    {
        _blockStream = IntPtr.Zero;
        ThrowIfAborting();

        // RunBlock refused a capture already; the gate refuses one the user began during the hand-over, before the
        // block took its stream
        var stream = _workspace.OperationStream;
        _blockStream = stream;
        var download = new Span<uint>((void*)_download, _downloadWords);
        var upload = new Span<uint>((void*)_upload, _uploadWords);

        // X(0, S) from Window(Levels), behind whatever the caller enqueued before the block
        ReportContext();
        EnqueueWindowDownload(_levels, stream);
        Check(CudaDriverApi.cuEventRecord(_turnEvent, stream));
        _lastEvent = _turnEvent;
        Wait(_turnEvent, -1);
        WindowDownloaded?.Invoke(0, download[.._windowWords], download.Slice(_windowWords, _windowWords));

        for (var t = 0; t < _turns; t++)
        {
            var u = t + 1;
            var nu = BitOperations.TrailingZeroCount(u);

            Volatile.Write(ref _hostTouchingPinned, 1);
            MemoryMarshal.Cast<uint, ulong>(download[.._windowWords]).CopyTo(_f);
            MemoryMarshal.Cast<uint, ulong>(download.Slice(_windowWords, _windowWords)).CopyTo(_g);
            Volatile.Write(ref _hostTouchingPinned, 0);

            Volatile.Write(ref _subtreeRunning, 1);
            try
            {
                delta = _subtree.Run(delta, _f, _g);
            }
            finally
            {
                Volatile.Write(ref _subtreeRunning, 0);
            }

            Volatile.Write(ref _hostTouchingPinned, 1);
            upload[0] = nu < _levels
                ? (uint)(u == 1 << nu ? _levels : BitOperations.TrailingZeroCount(u - (1 << nu)))
                : 0u;
            for (var e = 0; e < 4; e++)
            {
                var negative = _subtree.CopyEntry(e >> 1, e & 1, _entry);
                WriteTwosComplement(_entry, negative, upload.Slice(1 + (e * _entryWords), _entryWords));
            }

            UploadWritten?.Invoke(t, upload);
            Volatile.Write(ref _hostTouchingPinned, 0);
            ThrowIfAborting();

            EnqueueTurn(t, nu, stream);
            PointReached?.Invoke(DivstepDriverPoint.EventRecorded, t);
            if (background is not null && t < _turns - 1)
            {
                background.EnqueueAfter(t);
            }

            Wait(_turnEvent, t);
            if (download[2 * _windowWords] != 0)
            {
                throw new InvalidOperationException(
                    $"The device divstep tree reported a fault in the segment of shape {nu} of turn {t} " +
                    $"(turn value {TurnValue(t)}).");
            }

            if (nu < _levels)
            {
                WindowDownloaded?.Invoke(u, download[.._windowWords], download.Slice(_windowWords, _windowWords));
            }
        }

        return delta;
    }

    private void EnqueueTurn(int t, int nu, IntPtr stream)
    {
        if (nu < _levels)
        {
            Check(CudaDriverApi.cuMemcpyHtoDAsync_v2(_tree.Descriptor.DevicePointer, _upload, sizeof(uint), stream));
        }

        var destination = t % 2 == 0 ? _tree.Matrix(0) : _tree.RightSubtreeMatrix;
        Check(CudaDriverApi.cuMemcpyHtoDAsync_v2(
            destination.DevicePointer, _upload + sizeof(uint), 4 * _entryWords * sizeof(uint), stream));
        Graph(nu).Launch();
        if (nu < _levels)
        {
            EnqueueWindowDownload(nu, stream);
        }

        Check(CudaDriverApi.cuMemcpyDtoHAsync_v2(
            _download + (2 * _windowWords * sizeof(uint)), _tree.Fault.DevicePointer, sizeof(uint), stream));
        Check(CudaDriverApi.cuEventRecord(_turnEvent, stream));
        _lastEvent = _turnEvent;
        Interlocked.Increment(ref _turnsEnqueued);
    }

    // The low S bits of f and g of Window(level) into the download buffer: one copy when they are adjacent (level 0)
    private void EnqueueWindowDownload(int level, IntPtr stream)
    {
        var window = _tree.Window(level).DevicePointer;
        var rowBytes = _windowWords * sizeof(uint);
        if (_tree.WindowWords(level) == _windowWords)
        {
            Check(CudaDriverApi.cuMemcpyDtoHAsync_v2(_download, window, 2 * rowBytes, stream));
            return;
        }

        Check(CudaDriverApi.cuMemcpyDtoHAsync_v2(_download, window, rowBytes, stream));
        Check(CudaDriverApi.cuMemcpyDtoHAsync_v2(
            _download + rowBytes, window + (_tree.WindowWords(level) * sizeof(uint)), rowBytes, stream));
    }

    private CapturedStreamGraph Graph(int nu) =>
        _graphs[nu] ?? throw new InvalidOperationException("The segment graphs of the driver are released.");

    private void ReportContext()
    {
        if (_contextReported)
        {
            return;
        }

        _contextReported = true;
        if (ContextAtFirstEnqueue is { } hook)
        {
            Check(CudaDriverApi.cuCtxGetCurrent(out var current));
            hook(current);
        }
    }

    // The magnitude (S / 64 + 1 words) and sign of an entry as S / 32 + 1 words of two's complement
    private static void WriteTwosComplement(ulong[] magnitude, bool negative, Span<uint> destination)
    {
        MemoryMarshal.Cast<ulong, uint>(magnitude.AsSpan())[..destination.Length].CopyTo(destination);
        if (!negative)
        {
            return;
        }

        var carry = 1UL;
        for (var i = 0; i < destination.Length; i++)
        {
            var sum = (ulong)~destination[i] + carry;
            destination[i] = (uint)sum;
            carry = sum >> 32;
        }
    }

    // A block copies host memory to the device and reads values back, which a capture of the user cannot record. The
    // gate asks with the context of the workspace, so a calling thread with another context current gets the right
    // answer
    private void ThrowIfCapturing()
    {
        if (!CaptureGate.RunsDirectly(_workspace))
        {
            throw new NotSupportedException(
                "A divstep block copies host memory to the device and reads values back, which a CUDA graph capture " +
                "cannot record. Run the block outside the capture.");
        }
    }

    private long TurnValue(int t) => (_blockIndex * _turns) + t + 1;

    private void ThrowIfAborting()
    {
        if (Volatile.Read(ref _abort) != 0)
        {
            throw new ObjectDisposedException(
                nameof(DivstepBlockDriver), "The block driver was disposed during the block.");
        }
    }

    // Spins on the event: the query also enters the CUDA driver, which submits batched launches. The end of a turn is
    // reported at the query that saw it, so that nothing of the turn loop can run between the end and the report.
    // No deadline: the event also waits for work of the caller and of the background, whose length the driver does not
    // know, so elapsed time cannot tell slow work from a hang. An error of the device ends the wait through the query,
    // a Dispose through the abort flag
    private void Wait(IntPtr cudaEvent, int turn)
    {
        while (true)
        {
            var result = RelaxedDriverCalls.EventQuery(cudaEvent);
            if (result == CUresult.CudaSuccess)
            {
                if (turn >= 0)
                {
                    PointReached?.Invoke(DivstepDriverPoint.EndSeen, turn);
                }

                return;
            }

            if (result != CUresult.CudaErrorNotReady)
            {
                Check(result);
            }

            ThrowIfAborting();
        }
    }

    // Any throw from the hand-over on: poison, stop enqueuing and wait for the stream to go idle behind a new event
    private Exception Fail(Exception failure)
    {
        Interlocked.CompareExchange(ref _poison, failure, null);
        Volatile.Write(ref _hostTouchingPinned, 0);
        var abandoned = AbortPath(failure);
        if (Volatile.Read(ref _abort) == 0)
        {
            return abandoned ?? failure;
        }

        // Disposed during the block: the waiting RunBlock throws ObjectDisposedException, with the abort's own
        // exception inside when the abort path threw
        if (abandoned is null && failure is ObjectDisposedException)
        {
            return failure;
        }

        return new ObjectDisposedException("The block driver was disposed during the block.", abandoned ?? failure);
    }

    // The event of the last turn is not enough: a background piece may run behind it. A block that failed before it
    // took its stream enqueued nothing, and the earlier blocks ended idle
    private Exception? AbortPath(Exception failure)
    {
        var stream = _blockStream;
        if (stream == IntPtr.Zero)
        {
            return null;
        }

        var recorded = CudaDriverApi.cuEventRecord(_abortEvent, stream);
        if (recorded != CUresult.CudaSuccess)
        {
            return Abandon(failure, $"recording the abort event failed ({recorded})");
        }

        _lastEvent = _abortEvent;
        var deadline = Stopwatch.GetTimestamp() + (long)(AbortBound.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            var result = RelaxedDriverCalls.EventQuery(_abortEvent);
            if (result == CUresult.CudaSuccess)
            {
                return null;
            }

            if (result != CUresult.CudaErrorNotReady)
            {
                return Abandon(failure, $"querying the abort event failed ({result})");
            }

            if (Stopwatch.GetTimestamp() > deadline)
            {
                return Abandon(failure, $"it did not go idle within {AbortBound.TotalMilliseconds} ms");
            }

            Thread.Yield();
        }
    }

    private InvalidOperationException Abandon(Exception failure, string why)
    {
        Volatile.Write(ref _abandoned, 1);
        return new InvalidOperationException(
            $"A divstep block failed and the stream was abandoned: {why}. The pinned upload and download buffers are " +
            "leaked; do not dispose the tree, the block node, the workspace or the buffers of background pieces.",
            failure);
    }

    // Whether a pinned buffer may still be read or written: by the host, by a subtree, or by a copy on the stream
    private bool PinnedBusy()
    {
        if (Volatile.Read(ref _hostTouchingPinned) != 0 || Volatile.Read(ref _subtreeRunning) != 0)
        {
            return true;
        }

        return _lastEvent != IntPtr.Zero && RelaxedDriverCalls.EventQuery(_lastEvent) == CUresult.CudaErrorNotReady;
    }

    /// <summary>
    /// Stops the driver: a block in progress ends through the abort path and its <see cref="RunBlock"/> throws
    /// <see cref="ObjectDisposedException"/>; then frees what no stream work can reach. After
    /// <see cref="StreamAbandoned"/> it frees nothing the stream may reach. Does not dispose the tree or the subtree. A
    /// call during another <see cref="Dispose"/> returns after that one ended. Between blocks, the free may wait for
    /// work the caller has on the workspace's streams.
    /// </summary>
    /// <remarks>
    /// An interrupt of the calling thread does not end the call early: it returns or throws only after the driver thread
    /// ended and the free ran, and the interrupt is set again on the calling thread, so its next blocking wait throws it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Called on the driver thread (from a background callback): the
    /// driver cannot wait for its own thread.</exception>
    public void Dispose()
    {
        if (_thread is { } own && Thread.CurrentThread == own)
        {
            throw new InvalidOperationException(
                "The block driver cannot be disposed on its own thread (from a background callback).");
        }

        var interrupted = false;
        try
        {
            // A second Dispose returns only after the first freed everything: its caller may dispose the workspace next
            interrupted |= EnterThroughInterrupts(_disposeGate);
            try
            {
                interrupted |= EnterThroughInterrupts(_gate);
                try
                {
                    if (_disposed != 0)
                    {
                        return;
                    }

                    _disposed = 1;
                }
                finally
                {
                    _gate.Exit();
                }

                StopAndRelease(ref interrupted);
            }
            finally
            {
                _disposeGate.Exit();
            }
        }
        finally
        {
            if (interrupted)
            {
                Thread.CurrentThread.Interrupt();
            }
        }
    }

    // Enters the lock, also when the thread is interrupted while it waits for it; returns whether it was
    private static bool EnterThroughInterrupts(Lock gate)
    {
        var interrupted = false;
        while (true)
        {
            try
            {
                gate.Enter();
                return interrupted;
            }
            catch (ThreadInterruptedException)
            {
                // Kept, not dropped: the caller sets the interrupt again on its thread at the end
                interrupted = true;
            }
        }
    }

    // Enters the monitor, also when the thread is interrupted while it waits for it; returns whether it was
    private static bool EnterThroughInterrupts(object monitor)
    {
        var interrupted = false;
        while (true)
        {
            var taken = false;
            try
            {
                Monitor.Enter(monitor, ref taken);
                return interrupted;
            }
            catch (ThreadInterruptedException)
            {
                // Kept, not dropped: the caller sets the interrupt again on its thread at the end
                interrupted = true;
                if (taken)
                {
                    return interrupted;
                }
            }
        }
    }

    private void StopAndRelease(ref bool interrupted)
    {
        // As in RunBlock: the monitor is taken before the state changes, and an interrupt only repeats the wait for it
        interrupted |= EnterThroughInterrupts(_handOver);
        try
        {
            Volatile.Write(ref _abort, 1);
            Monitor.PulseAll(_handOver);
        }
        finally
        {
            Monitor.Exit(_handOver);
        }

        // An interrupt must not leave the join: the frees below would then never run, and a second Dispose returns at
        // once because _disposed is set
        while (_thread is { } thread)
        {
            try
            {
                thread.Join();
                break;
            }
            catch (ThreadInterruptedException)
            {
                // Kept, not dropped: Dispose sets the interrupt again on its thread at the end
                interrupted = true;
            }
        }

        // No wait for a RunBlock that is still leaving: the driver thread completed its request before it ended, and after
        // that the caller reads only its own request, never what the free below releases. A wait here would be one more
        // wait that an interrupt can end before the free
        if (ReleaseResources() is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <summary>
    /// Frees the pinned buffers, the events and the graphs of a driver that was abandoned, after the caller made the
    /// stream idle; for the tests.
    /// </summary>
    internal void FreeAbandonedBuffers()
    {
        Volatile.Write(ref _abandoned, 0);
        PinnedFreeTaken = null;
        if (ReleaseResources() is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    // Tries every free even when one fails, so that one failure strands nothing else; returns the first failure
    private Exception? ReleaseResources()
    {
        if (StreamAbandoned)
        {
            return null;
        }

        Exception? first = null;
        IDisposable current;
        try
        {
            current = _workspace.ActivateContext();
        }
        catch (Exception failure)
        {
            // Without the context nothing can be freed; the caller throws this failure
            return failure;
        }

        using var context = current;
        Attempt(ref first, () => FreePinned(ref _upload, "upload"));
        Attempt(ref first, () => FreePinned(ref _download, "download"));
        _lastEvent = IntPtr.Zero;
        Attempt(ref first, () => DestroyEvent(ref _turnEvent));
        Attempt(ref first, () => DestroyEvent(ref _abortEvent));
        for (var nu = 0; nu < _graphs.Length; nu++)
        {
            var graph = _graphs[nu];
            _graphs[nu] = null;
            Attempt(ref first, () => graph?.Dispose());
        }

        return first;
    }

    private static void Attempt(ref Exception? first, Action release)
    {
        try
        {
            release();
        }
        catch (Exception failure)
        {
            // Kept for the caller, which throws the first one after the rest was tried
            first ??= failure;
        }
    }

    private void FreePinned(ref IntPtr buffer, string name)
    {
        if (buffer == IntPtr.Zero)
        {
            return;
        }

        if (PinnedFreeTaken is { } hook)
        {
            hook(name, PinnedBusy());
            buffer = IntPtr.Zero;
            return;
        }

        Check(RelaxedDriverCalls.MemFreeHost(buffer));
        buffer = IntPtr.Zero;
    }

    private static void DestroyEvent(ref IntPtr cudaEvent)
    {
        if (cudaEvent == IntPtr.Zero)
        {
            return;
        }

        Check(CudaDriverApi.cuEventDestroy_v2(cudaEvent));
        cudaEvent = IntPtr.Zero;
    }

    private static void Check(CUresult result) => CudaException.ThrowIfError(result);
}

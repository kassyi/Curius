using System.Collections.Concurrent;
using System.Threading.Tasks.Sources;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Stdlib.GpuMath;

/// <summary>
/// Carries the failures of on-device corrections and the domain errors of kernels to the host without adding a
/// synchronization: four device words per <see cref="GpuWorkspace"/> (a failure count, the code of the last failure, a
/// domain error count and the code of the last domain error), read together with the reads that GpuMath already makes
/// on the workspace stream.
/// </summary>
/// <remarks>
/// <para>
/// <b>Writers:</b> the final corrections of <c>ReduceZeroSync</c> (<c>BarrettCorrectionKernel</c>), <c>ReciprocalMega</c>,
/// <c>InverseSqrtMega</c>, <c>SqrtFloor</c> (<c>SqrtFloorCorrectionKernel</c>) and the n-word Barrett reduction
/// (<c>NWordBarrettCorrectionKernel</c>) add 1 to the count with an atomic add and
/// store their code (<see cref="GpuBigIntDivRemKernels.ReduceZeroSyncCorrectionFailed"/> and the four after it) in the
/// second word when they
/// cannot confirm their result within their step limit (the n-word correction also when its input is negative); that
/// result is then wrong. The count only grows: nothing resets
/// it. The host marks the status pending (<see cref="MarkPending"/>) right after launching such a kernel or a graph.
/// </para>
/// <para>
/// <b>Domain errors:</b> a kernel whose result does not fit in the buffer the caller chose, or whose unsigned result is
/// below zero, adds 1 to word <see cref="GpuDomainErrors.CountWord"/> and stores its code
/// (<see cref="GpuDomainErrors.ScalarAddOverflow"/> and the codes after it) in word
/// <see cref="GpuDomainErrors.CodeWord"/> (<see cref="GpuDomainErrors.Report"/>). The host marks the status pending
/// after launching such a kernel. A new domain error count is thrown as <see cref="OverflowException"/> at the next
/// read, in the same way as a correction failure; a read that finds both throws <see cref="AggregateException"/> with
/// the two.
/// </para>
/// <para>
/// <b>Readers:</b> <see cref="CuriusKernelProvider.CopyDeviceToHost"/>, <see cref="CuriusKernelProvider.ReadWord"/>,
/// <see cref="CuriusKernelProvider.SynchronizeStream"/> and their asynchronous forms, the kernel-result read of
/// <see cref="KernelBasicMathHandler"/> (bit lengths, comparisons) and the chunk wait of the ModPow mega kernel. When the
/// status is pending and the stream is not being captured, <see cref="BeginRead()"/> enqueues an asynchronous copy of
/// the two words into a page-locked slot; the reader calls <see cref="PendingRead.EndRead"/> after its own wait. A
/// count above the largest count already reported is thrown as <see cref="InvalidOperationException"/> once (the
/// largest count is updated with a compare-and-exchange); for the asynchronous forms the returned
/// <see cref="ValueTask"/> completes with it. Reads while nothing is pending cost nothing. A read that ends without its
/// wait (an exception or a cancellation) marks the status pending again, so the next read copies the words.
/// </para>
/// <para>
/// <b>Host failures:</b> a failure that the host finds itself (<see cref="ReportHostFailure"/>) is counted beside the
/// device count. A read takes the host count when it begins, so the read that begins after the failure reports it and
/// a read that began before does not; the code of the failure is chosen by the read that reports it.
/// </para>
/// <para>
/// <b>Several threads:</b> a workspace may be used from several threads at once. Because the count only grows and copies
/// on one stream land in stream order, the slot never goes back to a smaller count, so concurrent readers, and kernels
/// launched between a copy and its check, cannot hide a failure: every increase of the count is reported by exactly one
/// read, which may cover several failures.
/// </para>
/// <para>
/// <b>Not reported at the next read:</b> reads on the legacy null stream (<c>stream</c> = <see cref="IntPtr.Zero"/>); waits
/// that bypass GpuMath (<c>cuStreamSynchronize</c> or <c>cuMemcpyDtoH</c> called directly, for example by a caller that
/// synchronizes the stream itself and then reads <see cref="GpuBigUInt.DevicePointer"/>), which leave the status pending for
/// the next GpuMath read; and CPU fallback mode, which has no device words. A graph captured on one workspace and replayed
/// on another stream (or with <c>cuGraphLaunch</c> directly) counts into the capturing workspace's words without marking
/// it pending, so its failure is reported only after that workspace launches a correction or a graph again and then
/// reads.
/// </para>
/// <para>
/// <b>Slots:</b> the page-locked slots come from pages allocated once per process and never freed, because
/// <c>cuMemFreeHost</c> waits for every stream of the device. A disposed workspace returns its slot once no read that
/// copies into it is in flight. A slot that a read abandoned before its wait (its copy may still land) is never reused;
/// that happens only after a failed or cancelled read, so the number of such slots does not grow in normal use.
/// </para>
/// </remarks>
internal sealed class GpuCorrectionStatus : IDisposable
{
    /// <summary>
    /// The number of device words: the failure count, the code of the last failure, the domain error count and the code
    /// of the last domain error.
    /// </summary>
    public const int DeviceWords = 4;

    private static readonly ConcurrentDictionary<IntPtr, GpuCorrectionStatus> s_byStream = new();
    private static int s_discardedSlots;

    private readonly IGpuExecutionProvider _provider;
    private readonly IntPtr _stream;
    private readonly IntPtr _context;
    private readonly IntPtr _slot;
    private readonly AsyncCheck _asyncCheck;
    private int _pending;
    private long _reportedFailures;
    private int _reportedDomainErrors;
    private int _hostFailures;
    private uint _hostFailureCode;
    private int _readsInFlight;
    private int _slotAbandoned;
    private int _slotReleased;
    private int _disposed;

    /// <summary>
    /// Allocates and clears the device words on <paramref name="stream"/> and registers them for the stream.
    /// </summary>
    /// <param name="provider">The provider that allocates and frees the device words.</param>
    /// <param name="stream">The workspace stream; it must not be the null stream.</param>
    /// <param name="context">The workspace's isolated context, or <see cref="IntPtr.Zero"/> for the shared one.</param>
    public GpuCorrectionStatus(IGpuExecutionProvider provider, IntPtr stream, IntPtr context)
    {
        _provider = provider;
        _stream = stream;
        _context = context;
        _asyncCheck = new AsyncCheck(this);
        _slot = PinnedSlots.Rent();
        DevicePointer = provider.AllocateMemory(DeviceWords);
        provider.ClearMemoryAsync(DevicePointer, DeviceWords, stream);
        s_byStream[stream] = this;
    }

    /// <summary>Gets the device address of the status words passed to the correction kernels.</summary>
    public IntPtr DevicePointer { get; }

    /// <summary>Gets the largest failure count reported so far (for tests).</summary>
    internal int ReportedFailures
    {
        get
        {
            var reported = Volatile.Read(ref _reportedFailures);
            return (int)(reported >> 32) + (int)reported;
        }
    }

    /// <summary>Gets the largest domain error count reported so far (for tests).</summary>
    internal int ReportedDomainErrors => Volatile.Read(ref _reportedDomainErrors);

    /// <summary>Gets a value indicating whether the slot has been returned or discarded (for tests).</summary>
    internal bool SlotReleased => Volatile.Read(ref _slotReleased) == 1;

    /// <summary>Gets the number of slots never returned because a read abandoned them (for tests).</summary>
    internal static int DiscardedSlots => Volatile.Read(ref s_discardedSlots);

    /// <summary>Finds the status registered for a workspace stream.</summary>
    /// <param name="stream">The stream of a read or a launch.</param>
    /// <returns>The status, or <see langword="null"/> for the null stream or a stream without a workspace.</returns>
    public static GpuCorrectionStatus? Find(IntPtr stream) =>
        stream != IntPtr.Zero && s_byStream.TryGetValue(stream, out var status) ? status : null;

    /// <summary>Begins a check on the status of a workspace stream; see <see cref="BeginRead()"/>.</summary>
    /// <param name="stream">The stream of a read.</param>
    /// <returns>The read to end after its wait, or <see langword="null"/> when there is nothing to check.</returns>
    public static PendingRead? BeginRead(IntPtr stream) => Find(stream)?.BeginRead();

    /// <summary>
    /// Records that a correction kernel or a graph was launched on the stream; the next read checks the words. Called
    /// after the launch.
    /// </summary>
    public void MarkPending() => Volatile.Write(ref _pending, 1);

    /// <summary>
    /// Records a failure that the host found itself, as a kernel that adds to the device count does: the next read of
    /// the stream that begins after this call throws it with the description of <paramref name="code"/>. A read that
    /// began before the call does not report it. The host count is kept beside the device count, so that every
    /// failure is reported once.
    /// </summary>
    /// <param name="code">The code of the failing operation, one of the codes of
    /// <see cref="GpuBigIntDivRemKernels"/>.</param>
    public void ReportHostFailure(uint code)
    {
        Volatile.Write(ref _hostFailureCode, code);
        Interlocked.Increment(ref _hostFailures);
        MarkPending();
    }

    /// <summary>
    /// When a correction may have run since the previous check, enqueues the asynchronous copy of the device words into
    /// the page-locked slot, and takes the host failures reported so far. The caller must wait for the stream (its own
    /// read does) and then call <see cref="PendingRead.EndRead"/>, or <see cref="PendingRead.AbandonRead"/> when it
    /// ends without that wait.
    /// </summary>
    /// <returns>The read to end when there is a copy to check, or <see langword="null"/> when there is nothing to
    /// check.</returns>
    public PendingRead? BeginRead()
    {
        if (Volatile.Read(ref _pending) == 0)
        {
            return null;
        }

        using var scope = new GpuKernelLoader.CudaContextScope(_context);
        if (!CaptureGate.RunsDirectly(_stream))
        {
            // A copy enqueued now could become a node of the caller's graph; the request stays for a later read.
            return null;
        }

        // Cleared before the copy: a kernel launched after this point marks the status again, and one launched before
        // it is ahead of the copy on the stream. An exchange, not a volatile write: the read of the host count below
        // may not move ahead of the clear, or a failure reported in between is missed here and its mark is cleared.
        Interlocked.Exchange(ref _pending, 0);

        // The host failures this read reports, taken after the clear: a failure reported from here on marks the status
        // again, so a later read has it; one reported before is counted here, and the largest-count claim keeps it
        // from being reported twice. The count is read before the code, which ReportHostFailure writes before the
        // count.
        var hostFailures = Volatile.Read(ref _hostFailures);
        var hostCode = Volatile.Read(ref _hostFailureCode);
        Interlocked.Increment(ref _readsInFlight);
        try
        {
            CudaException.ThrowIfError(
#pragma warning disable RS0030 // Banned API: part of a read of the workspace stream that the gate has allowed
                CudaDriverApi.cuMemcpyDtoHAsync_v2(_slot, DevicePointer, DeviceWords * sizeof(uint), _stream));
#pragma warning restore RS0030
        }
        catch
        {
            // Nothing was enqueued, so the request goes back for the next read.
            MarkPending();
            FinishRead();
            throw;
        }

        return new PendingRead(this, hostFailures, hostCode);
    }

    /// <summary>
    /// Records that a read begun with <see cref="BeginRead()"/> ended without waiting for the stream. The next read copies
    /// the words again; the slot is not reused, because this copy may still land in it.
    /// </summary>
    public void AbandonRead()
    {
        Volatile.Write(ref _slotAbandoned, 1);
        MarkPending();
        FinishRead();
    }

    // Ends a read after its wait: throws when a count it took is above the largest count of its kind reported so far.
    // The host failures are the ones that the read took when it began; the device words are the slot's.
    private unsafe void EndRead(int hostFailures, uint hostCode)
    {
        var words = (uint*)_slot;
        var deviceFailures = (int)Volatile.Read(ref words[0]);
        var deviceCode = Volatile.Read(ref words[1]);
        var domainCount = (int)Volatile.Read(ref words[GpuDomainErrors.CountWord]);
        var domainCode = Volatile.Read(ref words[GpuDomainErrors.CodeWord]);
        FinishRead();

        // The read that wins the claim names the failure: the host's when its count grew, else the device's
        var correctionError = ClaimFailures(deviceFailures, hostFailures, out var hostGrew, out var count)
            ? new InvalidOperationException(
                $"The on-device correction of {Describe(hostGrew ? hostCode : deviceCode)} did not converge within " +
                $"its step limit, so the result of that call is wrong ({count} failure(s) on this workspace so far). " +
                "The failure is reported at the first read of the workspace stream after the call.")
            : null;
        var domainError = Claim(ref _reportedDomainErrors, domainCount)
            ? new OverflowException(
                $"{DescribeDomainError(domainCode)} ({domainCount} domain error(s) on this workspace so far). The " +
                "error is reported at the first read of the workspace stream after the call; the contents of that " +
                "call's result buffer are unspecified.")
            : null;

        if (correctionError is not null && domainError is not null)
        {
            throw new AggregateException("A GPU operation failed on this workspace.", correctionError, domainError);
        }

        if (correctionError is not null)
        {
            throw correctionError;
        }

        if (domainError is not null)
        {
            throw domainError;
        }
    }

    // Raises the largest reported device count and host count, held in one word so that the pair changes at once; true
    // when this call raised either, so that exactly one read reports each increase. total is the two counts after it.
    private bool ClaimFailures(int deviceFailures, int hostFailures, out bool hostGrew, out int total)
    {
        while (true)
        {
            var current = Volatile.Read(ref _reportedFailures);
            var reportedDevice = (int)(current >> 32);
            var reportedHost = (int)current;
            var newDevice = Math.Max(reportedDevice, deviceFailures);
            var newHost = Math.Max(reportedHost, hostFailures);
            hostGrew = newHost > reportedHost;
            total = newDevice + newHost;
            if (newDevice == reportedDevice && !hostGrew)
            {
                return false;
            }

            var next = ((long)newDevice << 32) | (uint)newHost;
            if (Interlocked.CompareExchange(ref _reportedFailures, next, current) == current)
            {
                return true;
            }
        }
    }

    // Raises the largest reported count of one kind to count; true when this call did, so that exactly one read reports
    // each increase
    private static bool Claim(ref int reported, int count)
    {
        while (true)
        {
            var current = Volatile.Read(ref reported);
            if (count <= current)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref reported, count, current) == current)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// A read begun with <see cref="BeginRead()"/>: the status and the host failures that the read took when it began.
    /// Each read holds its own, because reads of one stream can overlap.
    /// </summary>
    internal readonly struct PendingRead
    {
        private readonly GpuCorrectionStatus _owner;
        private readonly int _hostFailures;
        private readonly uint _hostFailureCode;

        internal PendingRead(GpuCorrectionStatus owner, int hostFailures, uint hostFailureCode)
        {
            _owner = owner;
            _hostFailures = hostFailures;
            _hostFailureCode = hostFailureCode;
        }

        /// <summary>
        /// Ends the read after its wait, and throws when a copied count, or a host failure that the read took, is
        /// above the largest count of its kind reported so far.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// A correction did not converge since the previous report.
        /// </exception>
        /// <exception cref="OverflowException">A kernel reported a domain error since the previous report.</exception>
        /// <exception cref="AggregateException">Both happened since the previous report.</exception>
        public void EndRead() => _owner.EndRead(_hostFailures, _hostFailureCode);

        /// <summary>
        /// Records that the read ended without waiting for the stream. The next read copies the words again; the slot
        /// is not reused, because this copy may still land in it.
        /// </summary>
        public void AbandonRead() => _owner.AbandonRead();

        /// <summary>
        /// Returns a task that completes when <paramref name="read"/> does, with the failure of a correction if the
        /// copied count is new. One read at a time uses a reusable source, so awaiting repeatedly does not allocate.
        /// </summary>
        /// <param name="read">The asynchronous read that waits for the copy enqueued by
        /// <see cref="GpuCorrectionStatus.BeginRead()"/>.</param>
        /// <returns>The read followed by the check.</returns>
        public ValueTask EndReadAfter(ValueTask read) =>
            _owner._asyncCheck.TryStart(read, this, out var checkedRead) ? checkedRead : EndReadAfterSlow(read, this);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        s_byStream.TryRemove(new KeyValuePair<IntPtr, GpuCorrectionStatus>(_stream, this));
        _provider.FreeMemory(DevicePointer, _stream);
        TryReleaseSlot();
    }

    // Used while another asynchronous read of the same workspace holds the reusable source.
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask EndReadAfterSlow(ValueTask read, PendingRead pending)
    {
        try
        {
            await read.ConfigureAwait(false);
        }
        catch
        {
            pending.AbandonRead();
            throw;
        }

        pending.EndRead();
    }

    private static string Describe(uint code) => code switch
    {
        GpuBigIntDivRemKernels.ReduceZeroSyncCorrectionFailed => "GpuBigIntDivRem.ReduceZeroSync (BarrettCorrectionKernel)",
        GpuBigIntDivRemKernels.ReciprocalCorrectionFailed => "GpuBigIntDivRem.Reciprocal (ReciprocalMega)",
        GpuBigIntDivRemKernels.InverseSqrtCorrectionFailed => "GpuBigIntDivRem.InverseSqrt (InverseSqrtMega)",
        GpuBigIntDivRemKernels.SqrtCorrectionFailed => "GpuBigIntDivRem.SqrtFloor (SqrtFloorCorrectionKernel)",
        GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange =>
            "GpuBigIntDivRem.ApproximateInverseSqrt (InverseSqrtLadderMegaKernel): a residual out of range",
        GpuBigIntDivRemKernels.NWordBarrettCorrectionFailed =>
            "the n-word Barrett reduction (NWordBarrettCorrectionKernel)",
        _ => $"an unknown operation (status {code})"
    };

    private static string DescribeDomainError(uint code) => code switch
    {
        GpuDomainErrors.ScalarAddOverflow =>
            "GpuBigIntMath.Add(a, uint, r): the sum does not fit in a result buffer as wide as the operand; pass a " +
            "wider buffer to get the exact value",
        GpuDomainErrors.ScalarSubtractBelowZero => "GpuBigIntMath.Sub(a, uint, r): the difference is below zero",
        GpuDomainErrors.ScalarMultiplyOverflow =>
            "GpuBigIntMath.Mul(a, uint, r): the product does not fit in a result buffer as wide as the operand; " +
            "pass a wider buffer to get the exact value",
        GpuDomainErrors.AddOverflow => "A sum does not fit in its result buffer",
        GpuDomainErrors.SubtractBelowZero => "An unsigned difference is below zero",
        GpuDomainErrors.SubtractOverflow => "A difference does not fit in its result buffer",
        GpuDomainErrors.FitOverflow => "A value does not fit in the word count it is fitted to",
        _ => $"An operation reported the unknown domain error {code}"
    };

    private void FinishRead()
    {
        if (Interlocked.Decrement(ref _readsInFlight) == 0)
        {
            TryReleaseSlot();
        }
    }

    // Returns the slot once the workspace is disposed and no copy into it is in flight; an abandoned slot is discarded.
    private void TryReleaseSlot()
    {
        if (Volatile.Read(ref _disposed) == 0 || Volatile.Read(ref _readsInFlight) != 0 ||
            Interlocked.Exchange(ref _slotReleased, 1) == 1)
        {
            return;
        }

        if (Volatile.Read(ref _slotAbandoned) == 0)
        {
            PinnedSlots.Return(_slot);
        }
        else
        {
            Interlocked.Increment(ref s_discardedSlots);
        }
    }

    /// <summary>
    /// A reusable <see cref="IValueTaskSource"/> that awaits one read and then checks the slot. It is held from
    /// <see cref="TryStart"/> until the caller consumes the result of the completed operation.
    /// </summary>
    private sealed class AsyncCheck(GpuCorrectionStatus owner) : IValueTaskSource
    {
        private ManualResetValueTaskSourceCore<bool> _core;
        private ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter _read;
        private PendingRead _pending;
        private Action? _onReadCompleted;
        private int _busy;

        public bool TryStart(ValueTask read, PendingRead pending, out ValueTask checkedRead)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1)
            {
                checkedRead = default;
                return false;
            }

            _core.Reset();
            _pending = pending;
            _read = read.ConfigureAwait(false).GetAwaiter();
            checkedRead = new ValueTask(this, _core.Version);
            if (_read.IsCompleted)
            {
                OnReadCompleted();
            }
            else
            {
                _read.UnsafeOnCompleted(_onReadCompleted ??= OnReadCompleted);
            }

            return true;
        }

        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token,
            ValueTaskSourceOnCompletedFlags flags) => _core.OnCompleted(continuation, state, token, flags);

        public void GetResult(short token)
        {
            // Only the consumer of the current, completed operation frees the source; a stale or early call does not.
            var release = token == _core.Version && _core.GetStatus(token) != ValueTaskSourceStatus.Pending;
            try
            {
                _core.GetResult(token);
            }
            finally
            {
                if (release)
                {
                    Volatile.Write(ref _busy, 0);
                }
            }
        }

        private void OnReadCompleted()
        {
            var read = _read;
            var pending = _pending;
            _read = default;
            _pending = default;
            try
            {
                read.GetResult();
            }
            catch (Exception ex)
            {
                owner.AbandonRead();
                _core.SetException(ex);
                return;
            }

            try
            {
                pending.EndRead();
                _core.SetResult(true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or OverflowException or AggregateException)
            {
                _core.SetException(ex);
            }
        }
    }

    /// <summary>
    /// Page-locked slots of <see cref="DeviceWords"/> words carved from pages that live for the whole process.
    /// </summary>
    private static unsafe class PinnedSlots
    {
        private const int SlotsPerPage = 512;
        private const int SlotBytes = DeviceWords * sizeof(uint);

        // CU_MEMHOSTALLOC_PORTABLE: page-locked for every context, so copies on isolated-context streams stay asynchronous.
        private const uint PortableFlag = 0x01;

        private static readonly Lock s_lock = new();
        private static readonly Stack<IntPtr> s_free = new();

        public static IntPtr Rent()
        {
            lock (s_lock)
            {
                if (s_free.Count == 0)
                {
                    AllocatePage();
                }

                var slot = s_free.Pop();
                new Span<uint>((void*)slot, DeviceWords).Clear();
                return slot;
            }
        }

        public static void Return(IntPtr slot)
        {
            lock (s_lock)
            {
                s_free.Push(slot);
            }
        }

        private static void AllocatePage()
        {
            using var scope = new GpuKernelLoader.CudaContextScope(GpuKernelLoader.GlobalContext);
            CudaException.ThrowIfError(
#pragma warning disable RS0030 // Banned API: host memory, no stream
                RelaxedDriverCalls.MemHostAlloc(out var page, SlotsPerPage * SlotBytes, PortableFlag));
#pragma warning restore RS0030
            for (var i = SlotsPerPage - 1; i >= 0; i--)
            {
                s_free.Push(IntPtr.Add(page, i * SlotBytes));
            }
        }
    }
}

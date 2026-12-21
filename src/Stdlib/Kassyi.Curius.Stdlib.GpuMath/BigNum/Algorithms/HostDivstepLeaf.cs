using System.Runtime.ExceptionServices;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// One leaf of the divstep gcd on host threads: <c>t</c> divsteps of Bernstein and Yang ("Fast constant-time gcd
/// computation and modular inversion", TCHES 2019(3) 340-398) from <c>(delta, f mod 2^t, g mod 2^t)</c>, returning the
/// new <c>delta</c> and the transition matrix <c>M</c> with <c>(f_t; g_t) = 2^-t M (f; g)</c>.
/// </summary>
/// <remarks>
/// <para>
/// One divstep maps <c>(delta, f, g)</c>, <c>f</c> odd, to <c>(1 - delta, g, (g - f) / 2)</c> when
/// <c>delta &gt; 0</c> and <c>g</c> is odd, to <c>(1 + delta, f, (g + f) / 2)</c> when only <c>g</c> is odd, and to
/// <c>(1 + delta, f, g / 2)</c> otherwise. <c>t</c> steps depend only on <c>delta</c> and the low <c>t</c> bits of
/// <c>f</c> and <c>g</c>; <c>det M = 2^t</c>, and an entry of <c>M</c> lies in <c>(-2^t, 2^t]</c>, so it takes
/// <c>t + 1</c> bits of magnitude.
/// </para>
/// <para>
/// The steps run in chunks of at most 62. A chunk takes its 2 x 2 micro-matrix from the low 62-bit limb of <c>f</c> and
/// <c>g</c> (the variable-time inner loop of libsecp256k1's <c>secp256k1_modinv64_divsteps_62_var</c>), then updates
/// the <c>f, g</c> window, which loses one limb per chunk, and multiplies the accumulated matrix, which gains one. With
/// worker threads the chunks run as a wavefront: chunk <c>c</c> runs on worker <c>c mod T</c>, and each limb it reads
/// of the previous chunk's output waits for that chunk's published progress, so the chunks overlap limb by limb. With
/// no worker the caller runs the chunks one after another, through the same code.
/// </para>
/// <para>
/// An instance owns its worker threads, which spin while it lives: create one for a run of many leaves and dispose of
/// it after. Give it a free processor per worker and one for the caller: with fewer, the results stay right but each
/// hand-over waits for a thread switch. <see cref="Run"/> is not thread-safe; <see cref="Dispose"/> may come from
/// another thread and ends a run in progress with <see cref="ObjectDisposedException"/>.
/// </para>
/// </remarks>
internal sealed class HostDivstepLeaf : IDisposable
{
    /// <summary>The steps of one chunk, one 62-bit limb.</summary>
    public const int ChunkSteps = DivstepMatrix.MaxSteps;

    // Progress counters sit one per 128 bytes, so that two workers never write the same cache line
    private const int Stride = 16;

    private readonly int _maxSteps;
    private readonly int _slots;
    private readonly long[][] _f;
    private readonly long[][] _g;
    private readonly long[][][] _m;
    private readonly long[][] _identity = [[1L], [0L], [0L], [1L]];
    private readonly long[] _deltas;
    private readonly long[] _windowProgress;
    private readonly long[] _matrixProgress;
    // Per worker: the last generation it finished, then 1 when it is pinned
    private readonly long[] _done;
    private readonly Thread[] _workers;
    private ExceptionDispatchInfo? _failure;
    private long _generation;
    private int _chunks;
    private int _steps;
    private bool _hasMatrix;
    private volatile bool _stop;

    /// <summary>
    /// Creates a leaf for up to <paramref name="maxSteps"/> steps, with one worker thread per entry of
    /// <paramref name="workerProcessors"/>, each pinned to that logical processor (a negative entry leaves the worker
    /// unpinned). With no entry the caller of <see cref="Run"/> runs the chunks itself.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxSteps"/> is not positive.</exception>
    public HostDivstepLeaf(int maxSteps, ReadOnlySpan<int> workerProcessors)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSteps);
        _maxSteps = maxSteps;
        _workers = new Thread[workerProcessors.Length];
        // One slot more than workers, so that no chunk writes a buffer another worker may still read
        _slots = Math.Max(_workers.Length, 1) + 1;
        var maxChunks = SignedLimbs62.CountFor(maxSteps);
        _f = new long[_slots][];
        _g = new long[_slots][];
        _m = new long[_slots][][];
        for (var s = 0; s < _slots; s++)
        {
            _f[s] = new long[maxChunks];
            _g[s] = new long[maxChunks];
            _m[s] =
            [
                new long[maxChunks + 1], new long[maxChunks + 1], new long[maxChunks + 1], new long[maxChunks + 1]
            ];
        }

        _deltas = new long[maxChunks + 1];
        _windowProgress = new long[maxChunks * Stride];
        _matrixProgress = new long[maxChunks * Stride];
        _done = new long[Math.Max(_workers.Length, 1) * Stride];
        for (var j = 0; j < _workers.Length; j++)
        {
            var index = j;
            var processor = workerProcessors[j];
            try
            {
                _workers[j] = new Thread(() => Work(index, processor))
                {
                    IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "HostDivstepLeaf worker"
                };
                _workers[j].Start();
            }
            catch
            {
                // Without this the started workers would spin for the life of the process
                StopWorkers(j);
                throw;
            }
        }
    }

    /// <summary>
    /// Gets the number of workers pinned to their processor, known once the first <see cref="Run"/> has returned. A
    /// worker that could not be pinned gives the same results, but may run up to twice as slow.
    /// </summary>
    public int PinnedWorkers
    {
        get
        {
            var pinned = 0;
            for (var j = 0; j < _workers.Length; j++)
            {
                pinned += (int)Volatile.Read(ref _done[j * Stride + 1]);
            }

            return pinned;
        }
    }

    /// <summary>
    /// Gets the 32-bit words a matrix entry of the last <see cref="Run"/> takes: <c>floor(t / 32) + 1</c>.
    /// </summary>
    public int EntryWords => _steps / 32 + 1;

    /// <summary>
    /// Runs <paramref name="steps"/> divsteps from <paramref name="delta"/> and the low <paramref name="steps"/> bits
    /// of <paramref name="f"/> and <paramref name="g"/> (little-endian 32-bit words; bits above
    /// <paramref name="steps"/> are ignored, and a span shorter than <paramref name="steps"/> bits reads as zero
    /// above its words, never sign-extended), and keeps the matrix for <see cref="CopyEntry"/>.
    /// </summary>
    /// <returns>The <c>delta</c> after the steps.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is not in <c>[1, maxSteps]</c>, or
    /// <paramref name="delta"/> is not in <c>[-2^62, 2^62]</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="f"/> is even.</exception>
    /// <exception cref="InvalidOperationException">A chunk left <c>f</c> even (an internal error), or an earlier
    /// run failed on a worker thread.</exception>
    /// <exception cref="ObjectDisposedException">The leaf is disposed, before or during the run.</exception>
    public long Run(long delta, ReadOnlySpan<uint> f, ReadOnlySpan<uint> g, int steps)
    {
        ObjectDisposedException.ThrowIf(_stop, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(steps, _maxSteps);
        if (delta is < -(1L << 62) or > 1L << 62)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "delta must lie in [-2^62, 2^62].");
        }

        if (f.IsEmpty || (f[0] & 1) == 0)
        {
            throw new ArgumentException("A divstep needs f odd.", nameof(f));
        }

        if (_failure is { } earlier)
        {
            throw new InvalidOperationException("An earlier leaf failed on a worker thread.", earlier.SourceException);
        }

        _hasMatrix = false;
        _steps = steps;
        _chunks = SignedLimbs62.CountFor(steps);
        _deltas[0] = delta;
        SignedLimbs62.Read(f, _f[0], _chunks);
        SignedLimbs62.Read(g, _g[0], _chunks);
        var generation = _generation + 1;
        if ((uint)generation == 0)
        {
            // A progress tag holds the low 32 bits of its generation, so from here a tag of an earlier run could pass
            // for one of this run. Every worker is idle (the last Run waited for all of them), so the records of the
            // runs before this one are dropped instead.
            Array.Clear(_windowProgress);
            Array.Clear(_matrixProgress);
        }

        if (_workers.Length == 0)
        {
            _generation = generation;
            for (var c = 0; c < _chunks; c++)
            {
                // Dispose comes from another thread and ends the run, as it does in the wait of the worker path
                ObjectDisposedException.ThrowIf(_stop, this);
                Chunk(c, generation);
            }
        }
        else
        {
            Volatile.Write(ref _generation, generation);
            for (var j = 0; j < _workers.Length; j++)
            {
                var spinner = new YieldingSpinner();
                while (Volatile.Read(ref _done[j * Stride]) != generation)
                {
                    // A worker that stops before it takes this run never reports it done
                    ObjectDisposedException.ThrowIf(_stop, this);
                    spinner.SpinOnce();
                }
            }

            // Before the failure: a Dispose during the run makes the waiting workers record a cancellation, which is
            // not the cause the caller should see
            ObjectDisposedException.ThrowIf(_stop, this);
            _failure?.Throw();
        }

        // Without workers, a Dispose during the last chunk is seen here
        ObjectDisposedException.ThrowIf(_stop, this);
        _hasMatrix = true;
        return _deltas[_chunks];
    }

    /// <summary>
    /// Writes the entry at (<paramref name="row"/>, <paramref name="column"/>) of the matrix of the last
    /// <see cref="Run"/> as a magnitude of <see cref="EntryWords"/> little-endian 32-bit words and a sign.
    /// </summary>
    /// <returns><see langword="true"/> when the entry is negative.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> or <paramref name="column"/> is not 0 or
    /// 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="magnitude"/> is shorter than
    /// <see cref="EntryWords"/>.</exception>
    /// <exception cref="InvalidOperationException">No <see cref="Run"/> came before, or the last one did not
    /// finish.</exception>
    public bool CopyEntry(int row, int column, Span<uint> magnitude)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)row, 1u, nameof(row));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)column, 1u, nameof(column));
        if (!_hasMatrix)
        {
            // A run that threw leaves the limbs of its chunks half written, which are neither this run's nor the one
            // before it
            throw new InvalidOperationException("The leaf has no matrix: no run came before, or the last one failed.");
        }

        var words = EntryWords;
        if (magnitude.Length < words)
        {
            throw new ArgumentException($"An entry takes {words} words.", nameof(magnitude));
        }

        // The entry has _chunks + 1 limbs: _chunks of 62 bits and a signed top limb
        var limbs = _m[(_chunks - 1) % _slots][2 * row + column];
        var top = _chunks;
        var negative = limbs[top] < 0;
        ulong borrow = negative ? 1UL : 0UL;
        for (var w = 0; w < words; w++)
        {
            var word = SignedLimbs62.WordAt(limbs, top, 32 * w);
            if (negative)
            {
                var flipped = (ulong)~word + borrow;
                borrow = flipped >> 32;
                word = (uint)flipped;
            }

            magnitude[w] = word;
        }

        magnitude[words..].Clear();
        return negative;
    }

    /// <inheritdoc />
    public void Dispose() => StopWorkers(_workers.Length);

    private void StopWorkers(int started)
    {
        _stop = true;
        for (var j = 0; j < started; j++)
        {
            _workers[j].Join();
        }
    }

    private void Work(int index, int processor)
    {
        Volatile.Write(ref _done[index * Stride + 1], HostThreadAffinity.PinCurrentThread(processor) ? 1L : 0L);
        long seen = 0;
        var spinner = new YieldingSpinner();
        while (!_stop)
        {
            var generation = Volatile.Read(ref _generation);
            if (generation == seen)
            {
                spinner.SpinOnce();
                continue;
            }

            seen = generation;
            spinner = new YieldingSpinner();
            try
            {
                for (var c = index; c < _chunks; c += _workers.Length)
                {
                    // A worker that waits for no other one never reaches the check in WaitAtLeast, and Dispose would
                    // wait for the rest of its run
                    if (_stop)
                    {
                        throw new OperationCanceledException("The leaf was disposed.");
                    }

                    Chunk(c, generation);
                }
            }
            catch (Exception exception)
            {
                // The first failure is kept; the others are the cancellations it caused
                Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(exception), null);
            }

            Volatile.Write(ref _done[index * Stride], generation);
        }
    }

    private int WaitAtLeast(long[] progress, int chunk, long generation, int need)
    {
        var spinner = new YieldingSpinner();
        while (true)
        {
            var value = Volatile.Read(ref progress[chunk * Stride]);
            // The tag holds the low 32 bits of the generation, so only those are compared
            if ((int)(value >> 32) == (int)generation && (int)value >= need)
            {
                return (int)value;
            }

            if (_stop || Volatile.Read(ref _failure) is not null)
            {
                // The chunk waited for will not come
                throw new OperationCanceledException("The leaf failed on another worker or was disposed.");
            }

            spinner.SpinOnce();
        }
    }

    private void Chunk(int c, long generation)
    {
        var last = c == _chunks - 1;
        if (c > 0)
        {
            // The first window limb is published after the delta, so it covers both
            WaitAtLeast(_windowProgress, c - 1, generation, 1);
        }

        var fin = _f[c % _slots];
        var gin = _g[c % _slots];
        var steps = last ? _steps - ChunkSteps * c : ChunkSteps;
        _deltas[c + 1] = DivstepMatrix.Run(_deltas[c], (ulong)fin[0], (ulong)gin[0], steps, out var step);
        if (!last)
        {
            SweepWindow(c, generation, step);
        }

        SweepMatrix(c, generation, step);
    }

    // f, g <- (u f + v g, q f + r g) / 2^62 on limbs [0, width) of the previous chunk's output; limbs [0, width - 1)
    // out
    private void SweepWindow(int c, long generation, in DivstepMatrix step)
    {
        var (u, v, q, r) = step;
        var tag = generation << 32;
        var fin = _f[c % _slots];
        var gin = _g[c % _slots];
        var fout = _f[(c + 1) % _slots];
        var gout = _g[(c + 1) % _slots];
        var width = _chunks - c;
        var have = c == 0 ? width : WaitAtLeast(_windowProgress, c - 1, generation, 1);
        Int128 cf = 0, cg = 0;
        for (var i = 0; i < width; i++)
        {
            if (i >= have)
            {
                have = WaitAtLeast(_windowProgress, c - 1, generation, i + 1);
            }

            long fi = fin[i], gi = gin[i];
            cf += Math.BigMul(u, fi) + Math.BigMul(v, gi);
            cg += Math.BigMul(q, fi) + Math.BigMul(r, gi);
            if (i > 0)
            {
                fout[i - 1] = (long)cf & SignedLimbs62.Mask;
                gout[i - 1] = (long)cg & SignedLimbs62.Mask;
                if ((i & 3) == 0)
                {
                    Volatile.Write(ref _windowProgress[c * Stride], tag | (uint)i);
                }
            }

            cf >>= 62;
            cg >>= 62;
        }

        Volatile.Write(ref _windowProgress[c * Stride], tag | (uint)(width - 1));
    }

    // M_c = m_c M_(c-1): input limbs [0, c + 1), output limbs [0, c + 2), the top limb signed
    private void SweepMatrix(int c, long generation, in DivstepMatrix step)
    {
        var (u, v, q, r) = step;
        var tag = generation << 32;
        var min = c == 0 ? _identity : _m[(c - 1) % _slots];
        var mout = _m[c % _slots];
        var n = c + 1;
        var have = c == 0 ? n : WaitAtLeast(_matrixProgress, c - 1, generation, 1);
        Int128 a00 = 0, a01 = 0, a10 = 0, a11 = 0;
        for (var i = 0; i < n; i++)
        {
            if (i >= have)
            {
                have = WaitAtLeast(_matrixProgress, c - 1, generation, i + 1);
            }

            long m00 = min[0][i], m01 = min[1][i], m10 = min[2][i], m11 = min[3][i];
            a00 += Math.BigMul(u, m00) + Math.BigMul(v, m10);
            a01 += Math.BigMul(u, m01) + Math.BigMul(v, m11);
            a10 += Math.BigMul(q, m00) + Math.BigMul(r, m10);
            a11 += Math.BigMul(q, m01) + Math.BigMul(r, m11);
            mout[0][i] = (long)a00 & SignedLimbs62.Mask;
            mout[1][i] = (long)a01 & SignedLimbs62.Mask;
            mout[2][i] = (long)a10 & SignedLimbs62.Mask;
            mout[3][i] = (long)a11 & SignedLimbs62.Mask;
            a00 >>= 62;
            a01 >>= 62;
            a10 >>= 62;
            a11 >>= 62;
            if ((i & 3) == 3)
            {
                Volatile.Write(ref _matrixProgress[c * Stride], tag | (uint)(i + 1));
            }
        }

        mout[0][n] = (long)a00;
        mout[1][n] = (long)a01;
        mout[2][n] = (long)a10;
        mout[3][n] = (long)a11;
        Volatile.Write(ref _matrixProgress[c * Stride], tag | (uint)(n + 1));
    }
}

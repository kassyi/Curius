using System.Numerics;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// A subtree of the divstep gcd on host threads: <c>S</c> divsteps from <c>(delta, f mod 2^S, g mod 2^S)</c>,
/// returning the new <c>delta</c> and the transition matrix <c>M</c> with <c>(f_S; g_S) = 2^-S M (f; g)</c>, as the
/// sequence of <see cref="HostDivstepLeaf"/> runs of <c>L</c> steps and the products that join them.
/// </summary>
/// <remarks>
/// <para>
/// A node of <c>n</c> steps (<c>n</c> above <c>L</c>) runs its left child on the low <c>n / 2</c> bits, gets the
/// window of its right child by applying the matrix <c>M1</c> of the left child
/// (<c>2^-h M1 (f; g) mod 2^h</c>, <c>h = n / 2</c>), runs the right child on it and multiplies the two matrices,
/// <c>M = M2 M1</c>. The apply is four products of a matrix entry by a window, truncated to <c>n</c> bits; the compose
/// is eight full products of two entries.
/// </para>
/// <para>
/// The products of one phase run on the caller and on a pool of pinned threads that spin between phases. Every
/// product writes into a buffer of its own; the second of the two products that make one output adds them. The caller
/// takes products too, so a phase ends even when every pool thread has stopped.
/// </para>
/// <para>
/// Numbers are little-endian 64-bit words. A window holds exactly <c>n / 64</c> words in two's complement. A matrix
/// entry is a sign and a magnitude of <c>n / 64 + 1</c> words (an entry can be exactly <c>2^n</c>); a zero entry has
/// the sign of a positive one. <c>S</c> and <c>L</c> are powers of two with <c>L</c> at least 64.
/// </para>
/// <para>
/// An instance owns its threads and its native buffers. <see cref="Run"/> is not thread-safe;
/// <see cref="Dispose()"/> may come from another thread, ends a run in progress with
/// <see cref="ObjectDisposedException"/> and frees the buffers only after the run has left them.
/// </para>
/// </remarks>
internal sealed unsafe class HostDivstepSubtree : IDisposable
{
    // The claim word: bits 0..23 count the claims made, bits 24..31 hold the number of tasks of the phase
    private const int CountShift = 24;
    private const long ClaimedMask = (1L << CountShift) - 1;
    private const long CountMask = 0xff;

    private const int MaxApplyTasks = 4;
    private const int MaxComposeTasks = 8;
    private const int Alignment = 64;
    private const int WordsPerLine = 8;

    private readonly int _subtreeSteps;
    private readonly int _leafSteps;
    private readonly HostProductRoute _route;
    private readonly HostDivstepLeaf _leaf;
    private readonly Thread[] _pool;
    private readonly int[] _pairs = new int[4];
    private readonly ProductTask[] _tasks = new ProductTask[MaxComposeTasks];
    private readonly Slot[] _firstChild;
    private readonly Slot[] _secondChild;
    private readonly ulong*[] _windowF;
    private readonly ulong*[] _windowG;
    private readonly Slot _root;
    private readonly ulong* _products;
    private readonly ulong*[] _scratch;
    private readonly int _scratchWords;
    private int _pinnedPool;
    private void* _memory;

    // The phase the caller published; written before the claim word, read by the threads after they claim
    private bool _phaseCompose;
    private int _phaseWords;
    private int _phaseHighWords;
    private Slot? _phaseOutput;
    private ulong* _phaseDestinationF;
    private ulong* _phaseDestinationG;

    private long _claim;
    private int _finished;
    private int _stop;
    private int _busy;
    private int _disposed;
    private int _freed;
    private Exception? _failure;
    private int _leafIndex;
    private bool _hasMatrix;

    /// <summary>
    /// Creates a subtree of <paramref name="subtreeSteps"/> steps with leaves of <paramref name="leafSteps"/> steps,
    /// the threads placed by <paramref name="layout"/> and the products on <paramref name="route"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A step count is not a power of two, <paramref name="leafSteps"/>
    /// is below 64, or <paramref name="subtreeSteps"/> is below <paramref name="leafSteps"/> or above
    /// 2^24.</exception>
    /// <exception cref="PlatformNotSupportedException">This machine does not have <paramref name="route"/>.</exception>
    public HostDivstepSubtree(int subtreeSteps, int leafSteps, HostCoreLayout layout, HostProductRoute route)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (leafSteps < 64 || !BitOperations.IsPow2(leafSteps))
        {
            throw new ArgumentOutOfRangeException(
                nameof(leafSteps),
                leafSteps,
                "The leaf steps must be a power of two of at least 64.");
        }

        if (subtreeSteps < leafSteps || subtreeSteps > 1 << 24 || !BitOperations.IsPow2(subtreeSteps))
        {
            throw new ArgumentOutOfRangeException(
                nameof(subtreeSteps),
                subtreeSteps,
                "The subtree steps must be a power of two from the leaf steps to 2^24.");
        }

        _route = route == HostProductRoute.Auto ? HostProducts.Available : route;
        if (!HostProducts.IsSupported(_route))
        {
            throw new PlatformNotSupportedException($"The product route {_route} is not available on this machine.");
        }

        _subtreeSteps = subtreeSteps;
        _leafSteps = leafSteps;
        Layout = layout;
        var depths = BitOperations.Log2((uint)(subtreeSteps / leafSteps));
        var poolSize = layout.PoolProcessors.Length;
        var rootWords = subtreeSteps / 64 + 1;
        _scratchWords = subtreeSteps > leafSteps
            ? HostProducts.ScratchWords(subtreeSteps / 128 + 1, subtreeSteps / 64)
            : 0;

        // One block: the root slot, then per level the two child slots and the two windows of the right child, the
        // products and one scratch per thread. Depth first, so one set per level is enough. The count is the lines of
        // the Take calls below, one for one.
        var total = Lines(4 * rootWords) + Lines(8 * rootWords) + ((poolSize + 1) * Lines(_scratchWords));
        for (var d = 0; d < depths; d++)
        {
            var half = subtreeSteps >> (d + 1);
            total += (2 * Lines(4 * ((half / 64) + 1))) + (2 * Lines(half / 64));
        }

        _memory = NativeMemory.AlignedAlloc((nuint)(total * WordsPerLine * sizeof(ulong)), Alignment);
        NativeMemory.Clear(_memory, (nuint)(total * WordsPerLine * sizeof(ulong)));
        var next = (ulong*)_memory;
        _root = new Slot(Take(ref next, 4 * rootWords), rootWords);
        _firstChild = new Slot[depths];
        _secondChild = new Slot[depths];
        _windowF = new ulong*[depths];
        _windowG = new ulong*[depths];
        for (var d = 0; d < depths; d++)
        {
            var half = subtreeSteps >> (d + 1);
            var stride = half / 64 + 1;
            _firstChild[d] = new Slot(Take(ref next, 4 * stride), stride);
            _secondChild[d] = new Slot(Take(ref next, 4 * stride), stride);
            _windowF[d] = Take(ref next, half / 64);
            _windowG[d] = Take(ref next, half / 64);
        }

        _products = Take(ref next, 8 * rootWords);
        _scratch = new ulong*[poolSize + 1];
        for (var t = 0; t <= poolSize; t++)
        {
            _scratch[t] = Take(ref next, _scratchWords);
        }

        try
        {
            _leaf = new HostDivstepLeaf(leafSteps, layout.LeafWorkerProcessors);
        }
        catch
        {
            NativeMemory.AlignedFree(_memory);
            throw;
        }

        _pool = new Thread[poolSize];
        for (var j = 0; j < poolSize; j++)
        {
            var index = j;
            var processor = layout.PoolProcessors[j];
            try
            {
                _pool[j] = new Thread(() => PoolWork(index, processor))
                {
                    IsBackground = true, Name = "HostDivstepSubtree worker"
                };
                _pool[j].Start();
            }
            catch
            {
                // Without this the started threads would spin for the life of the process
                Dispose(j);
                throw;
            }
        }
    }

    /// <summary>A hook of the tests that sees each leaf entry after it was copied, and may change it.</summary>
    /// <param name="leaf">The leaf of the run, counted from 0 in the order they run.</param>
    /// <param name="entry">The entry, <c>2 * row + column</c>.</param>
    /// <param name="magnitude">The magnitude of the entry, in place.</param>
    internal delegate void LeafEntryHook(int leaf, int entry, Span<ulong> magnitude);

    /// <summary>A hook of the tests that runs at the start of each product task, on the thread that took it.</summary>
    /// <param name="task">The task, counted from 0 in its phase.</param>
    /// <param name="thread">The managed thread id.</param>
    internal delegate void TaskHook(int task, int thread);

    /// <summary>Gets or sets the hook of the tests on leaf entries.</summary>
    internal LeafEntryHook? LeafEntryChanged { get; set; }

    /// <summary>Gets or sets the hook of the tests on product tasks.</summary>
    internal TaskHook? TaskStarted { get; set; }

    /// <summary>Gets whether the native buffers have been freed.</summary>
    internal bool BuffersAreFreed => Volatile.Read(ref _freed) != 0;

    /// <summary>Gets whether <see cref="Dispose()"/> has begun to stop the subtree, for the tests.</summary>
    internal bool IsStopping => Volatile.Read(ref _stop) != 0;

    /// <summary>Gets the route the products run on.</summary>
    public HostProductRoute Route => _route;

    /// <summary>
    /// Gets the number of pool threads and leaf workers pinned to their processor. A pool thread pins when it
    /// starts, so the count right after the constructor or the first <see cref="Run"/> can be lower than the pool.
    /// </summary>
    public int PinnedThreads => Volatile.Read(ref _pinnedPool) + _leaf.PinnedWorkers;

    /// <summary>Gets the 64-bit words a matrix entry takes: <c>S / 64 + 1</c>.</summary>
    public int EntryWords => _subtreeSteps / 64 + 1;

    /// <summary>Gets the steps <c>S</c> of one run.</summary>
    internal int SubtreeSteps => _subtreeSteps;

    /// <summary>Gets the steps <c>L</c> of one leaf.</summary>
    internal int LeafSteps => _leafSteps;

    /// <summary>Gets the layout the threads were placed by; a block driver pins its own thread to its caller
    /// processor, so that two layouts never put two threads on one processor.</summary>
    internal HostCoreLayout Layout { get; }

    /// <summary>
    /// Runs the divsteps from <paramref name="delta"/> and the windows <paramref name="f"/> and
    /// <paramref name="g"/>, and keeps the matrix for <see cref="CopyEntry"/>.
    /// </summary>
    /// <param name="delta">The start value, in <c>[-2^62, 2^62 - (S - L)]</c>.</param>
    /// <param name="f">The window of <c>f</c>, <c>S / 64</c> words, odd.</param>
    /// <param name="g">The window of <c>g</c>, <c>S / 64</c> words.</param>
    /// <returns>The <c>delta</c> after the steps.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is out of range.</exception>
    /// <exception cref="ArgumentException">A window has the wrong length, or <paramref name="f"/> is even.</exception>
    /// <exception cref="InvalidOperationException">A task failed, now or in an earlier run, or an apply left a window
    /// whose low half is not zero (an internal error).</exception>
    /// <exception cref="ObjectDisposedException">The subtree is disposed, before or during the run.</exception>
    public long Run(long delta, ReadOnlySpan<ulong> f, ReadOnlySpan<ulong> g)
    {
        var words = _subtreeSteps / 64;
        if (delta < -(1L << 62) || delta > (1L << 62) - (_subtreeSteps - _leafSteps))
        {
            throw new ArgumentOutOfRangeException(
                nameof(delta),
                delta,
                "delta must lie in [-2^62, 2^62 - (subtree steps - leaf steps)].");
        }

        if (f.Length != words)
        {
            throw new ArgumentException($"A window takes {words} words.", nameof(f));
        }

        if (g.Length != words)
        {
            throw new ArgumentException($"A window takes {words} words.", nameof(g));
        }

        // An even f is refused by the first leaf, before any other work
        Enter();
        try
        {
            if (Volatile.Read(ref _failure) is { } earlier)
            {
                throw new InvalidOperationException("A product task failed in an earlier run.", earlier);
            }

            _hasMatrix = false;
            _leafIndex = 0;
            long result;
            fixed (ulong* pf = f, pg = g)
            {
                result = Node(0, delta, pf, pg, _root);
            }

            _hasMatrix = true;
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
        }
    }

    /// <summary>
    /// Writes the entry at (<paramref name="row"/>, <paramref name="column"/>) of the matrix of the last
    /// <see cref="Run"/> as a magnitude of <see cref="EntryWords"/> words, and clears the rest of
    /// <paramref name="destination"/>.
    /// </summary>
    /// <returns><see langword="true"/> when the entry is negative.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> or <paramref name="column"/> is not 0 or
    /// 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than
    /// <see cref="EntryWords"/>.</exception>
    /// <exception cref="InvalidOperationException">No <see cref="Run"/> came before, or the last one did not
    /// finish.</exception>
    /// <exception cref="ObjectDisposedException">The subtree is disposed.</exception>
    public bool CopyEntry(int row, int column, Span<ulong> destination)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)row, 1u, nameof(row));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)column, 1u, nameof(column));
        var words = EntryWords;
        if (destination.Length < words)
        {
            throw new ArgumentException($"An entry takes {words} words.", nameof(destination));
        }

        Enter();
        try
        {
            if (!_hasMatrix)
            {
                throw new InvalidOperationException(
                    "The subtree has no matrix: no run came before, or the last one failed.");
            }

            new ReadOnlySpan<ulong>(_root.Entry(2 * row + column), words).CopyTo(destination);
            destination[words..].Clear();
            return _root.Negative[2 * row + column];
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
        }
    }

    /// <summary>
    /// Stops the threads, ends a run in progress with <see cref="ObjectDisposedException"/> and frees the native
    /// buffers once that run has left them. A second call does nothing.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Dispose(_pool.Length);
    }

    // Joins the first started pool threads, then waits for the caller of Run or CopyEntry and frees the buffers
    private void Dispose(int started)
    {
        Interlocked.Exchange(ref _stop, 1);
        _leaf.Dispose();
        for (var j = 0; j < started; j++)
        {
            _pool[j].Join();
        }

        // Run sets _busy before it reads _stop, and this sets _stop before it reads _busy, so one of the two sees the
        // other: a run that began before the stop is waited for here, and one after it throws
        var spinner = default(YieldingSpinner);
        while (Volatile.Read(ref _busy) != 0)
        {
            spinner.SpinOnce();
        }

        NativeMemory.AlignedFree(_memory);
        _memory = null;
        Volatile.Write(ref _freed, 1);
    }

    private void Enter()
    {
        Interlocked.Increment(ref _busy);
        if (Volatile.Read(ref _stop) != 0)
        {
            Interlocked.Decrement(ref _busy);
            throw new ObjectDisposedException(nameof(HostDivstepSubtree));
        }
    }

    private void ThrowIfStopped() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _stop) != 0, this);

    private static long Lines(int words) => (words + WordsPerLine - 1) / WordsPerLine;

    private static ulong* Take(ref ulong* next, int words)
    {
        var start = next;
        next += Lines(words) * WordsPerLine;
        return start;
    }

    private long Node(int depth, long delta, ulong* f, ulong* g, Slot output)
    {
        ThrowIfStopped();
        var steps = _subtreeSteps >> depth;
        if (steps == _leafSteps)
        {
            return Leaf(delta, f, g, output);
        }

        var firstSlot = _firstChild[depth];
        var secondSlot = _secondChild[depth];
        var windowF = _windowF[depth];
        var windowG = _windowG[depth];
        var firstDelta = Node(depth + 1, delta, f, g, firstSlot);
        Apply(steps, firstSlot, f, g, windowF, windowG);
        var secondDelta = Node(depth + 1, firstDelta, windowF, windowG, secondSlot);
        Compose(steps, firstSlot, secondSlot, output);
        return secondDelta;
    }

    private long Leaf(long delta, ulong* f, ulong* g, Slot output)
    {
        var words = _leafSteps / 64;
        var result = _leaf.Run(
            delta,
            MemoryMarshal.Cast<ulong, uint>(new ReadOnlySpan<ulong>(f, words)),
            MemoryMarshal.Cast<ulong, uint>(new ReadOnlySpan<ulong>(g, words)),
            _leafSteps);
        var leafIndex = _leafIndex++;
        for (var entry = 0; entry < 4; entry++)
        {
            var magnitude = new Span<ulong>(output.Entry(entry), output.Stride);
            output.Negative[entry] = _leaf.CopyEntry(entry >> 1, entry & 1, MemoryMarshal.Cast<ulong, uint>(magnitude));
            LeafEntryChanged?.Invoke(leafIndex, entry, magnitude);
        }

        return result;
    }

    // The window of the right child: (2^-h (M1 (f; g))) mod 2^h, as four truncated products and two sums
    private void Apply(int steps, Slot matrix, ulong* f, ulong* g, ulong* destinationF, ulong* destinationG)
    {
        var words = steps / 64;
        for (var row = 0; row < 2; row++)
        {
            for (var column = 0; column < 2; column++)
            {
                var entry = 2 * row + column;
                var window = column == 0 ? f : g;
                _tasks[entry] = new ProductTask
                {
                    A = matrix.Entry(entry),
                    An = Trim(matrix.Entry(entry), matrix.Stride),
                    B = window,
                    Bn = Trim(window, words),
                    R = _products + entry * words,
                    Rn = words,
                    Output = row,
                    Negative = matrix.Negative[entry]
                };
            }
        }

        _phaseCompose = false;
        _phaseWords = words;
        _phaseHighWords = words / 2;
        _phaseDestinationF = destinationF;
        _phaseDestinationG = destinationG;
        RunPhase(MaxApplyTasks);
    }

    // M = M2 M1 into the output slot: eight full products, each output the signed sum of two
    private void Compose(int steps, Slot first, Slot second, Slot output)
    {
        var words = steps / 64 + 1;
        for (var row = 0; row < 2; row++)
        {
            for (var column = 0; column < 2; column++)
            {
                for (var k = 0; k < 2; k++)
                {
                    var left = 2 * row + k;
                    var right = 2 * k + column;
                    var task = 2 * (2 * row + column) + k;
                    _tasks[task] = new ProductTask
                    {
                        A = second.Entry(left),
                        An = Trim(second.Entry(left), second.Stride),
                        B = first.Entry(right),
                        Bn = Trim(first.Entry(right), first.Stride),
                        R = _products + task * words,
                        Rn = words,
                        Output = 2 * row + column,
                        Negative = second.Negative[left] != first.Negative[right]
                    };
                }
            }
        }

        _phaseCompose = true;
        _phaseWords = words;
        _phaseOutput = output;
        RunPhase(MaxComposeTasks);
    }

    private static int Trim(ulong* words, int count)
    {
        while (count > 0 && words[count - 1] == 0)
        {
            count--;
        }

        return count;
    }

    // Publishes the tasks, takes its share, and waits until every task has ended (a failed one included)
    private void RunPhase(int taskCount)
    {
        _pairs[0] = 0;
        _pairs[1] = 0;
        _pairs[2] = 0;
        _pairs[3] = 0;
        Volatile.Write(ref _finished, 0);
        // The tasks and the phase fields above are visible to whoever claims a task of this word
        Volatile.Write(ref _claim, (long)taskCount << CountShift);
        ClaimTasks(_pool.Length);
        var spinner = default(YieldingSpinner);
        // No stop check in this wait: the windows pinned by the caller of Run and the buffers must stay valid until
        // every claimed task has finished. The wait ends without the pool, because the caller claims until none is
        // left and a claimed task always finishes (a failed one included)
        while (Volatile.Read(ref _finished) != taskCount)
        {
            spinner.SpinOnce();
        }

        if (Volatile.Read(ref _failure) is { } failure)
        {
            throw new InvalidOperationException("A product task failed.", failure);
        }

        ThrowIfStopped();
    }

    // Takes tasks until none is left; a claimed task is always run, so a phase ends without the pool
    private void ClaimTasks(int scratchIndex)
    {
        while (true)
        {
            var word = Volatile.Read(ref _claim);
            var count = (int)((word >> CountShift) & CountMask);
            if ((int)(word & ClaimedMask) >= count)
            {
                return;
            }

            // A thread that read the word of an earlier phase gets a claim of the new one: it runs that task, whose
            // table was written before the word was
            var claimed = Interlocked.Increment(ref _claim);
            var index = (int)(claimed & ClaimedMask) - 1;
            if (index >= (int)((claimed >> CountShift) & CountMask))
            {
                return;
            }

            RunTask(index, scratchIndex);
        }
    }

    private void RunTask(int index, int scratchIndex)
    {
        try
        {
            TaskStarted?.Invoke(index, Environment.CurrentManagedThreadId);
            ref var task = ref _tasks[index];
            HostProducts.Multiply(
                task.R,
                task.Rn,
                task.A,
                task.An,
                task.B,
                task.Bn,
                _scratch[scratchIndex],
                _route);
            // Both increments are full fences on one location: the second finisher sees the product of the first
            if (Interlocked.Increment(ref _pairs[task.Output]) == 2 && Volatile.Read(ref _failure) is null)
            {
                Combine(task.Output);
            }
        }
        catch (Exception exception)
        {
            // The first failure is kept and thrown by the caller at the end of the phase
            Interlocked.CompareExchange(ref _failure, exception, null);
        }
        finally
        {
            Interlocked.Increment(ref _finished);
        }
    }

    private void Combine(int output)
    {
        ref var first = ref _tasks[2 * output];
        ref var second = ref _tasks[2 * output + 1];
        if (_phaseCompose)
        {
            var slot = _phaseOutput ?? throw new InvalidOperationException("A compose phase has no output slot.");
            slot.Negative[output] = AddSigned(
                first.R,
                first.Negative,
                second.R,
                second.Negative,
                slot.Entry(output),
                _phaseWords);
            return;
        }

        var destination = output == 0 ? _phaseDestinationF : _phaseDestinationG;
        SumLowAndShift(first.R, first.Negative, second.R, second.Negative, _phaseWords, _phaseHighWords, destination);
    }

    // dest = (-1)^na a + (-1)^nb b as a magnitude and a sign; no carry leaves the words, and zero has the sign +
    private static bool AddSigned(ulong* a, bool negativeA, ulong* b, bool negativeB, ulong* destination, int words)
    {
        if (negativeA == negativeB)
        {
            ulong carry = 0;
            ulong any = 0;
            for (var w = 0; w < words; w++)
            {
                var sum = a[w] + b[w];
                var carryOut = sum < a[w] ? 1UL : 0UL;
                var total = sum + carry;
                carryOut += total < sum ? 1UL : 0UL;
                carry = carryOut;
                destination[w] = total;
                any |= total;
            }

            return negativeA && any != 0;
        }

        var order = 0;
        for (var w = words - 1; w >= 0 && order == 0; w--)
        {
            order = a[w] == b[w] ? 0 : a[w] > b[w] ? 1 : -1;
        }

        if (order == 0)
        {
            new Span<ulong>(destination, words).Clear();
            return false;
        }

        var larger = order > 0 ? a : b;
        var smaller = order > 0 ? b : a;
        ulong borrow = 0;
        for (var w = 0; w < words; w++)
        {
            var difference = larger[w] - smaller[w];
            var borrowOut = larger[w] < smaller[w] ? 1UL : 0UL;
            var result = difference - borrow;
            borrowOut += difference < borrow ? 1UL : 0UL;
            borrow = borrowOut;
            destination[w] = result;
        }

        return order > 0 ? negativeA : negativeB;
    }

    /// <summary>
    /// Adds two signed magnitudes of <c>destination.Length</c> words into <paramref name="destination"/>; the sum must
    /// fit the words. A zero sum has the sign +.
    /// </summary>
    /// <returns><see langword="true"/> when the sum is negative.</returns>
    internal static bool AddSigned(
        ReadOnlySpan<ulong> a,
        bool negativeA,
        ReadOnlySpan<ulong> b,
        bool negativeB,
        Span<ulong> destination)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(a.Length, destination.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(b.Length, destination.Length);
        fixed (ulong* pa = a, pb = b, pd = destination)
        {
            return AddSigned(pa, negativeA, pb, negativeB, pd, destination.Length);
        }
    }

    // y = (-1)^na a + (-1)^nb b mod 2^(64 words); the low highWords words must be zero, the rest goes to destination
    private static void SumLowAndShift(
        ulong* a,
        bool negativeA,
        ulong* b,
        bool negativeB,
        int words,
        int highWords,
        ulong* destination)
    {
        ulong carryA = negativeA ? 1UL : 0UL;
        ulong carryB = negativeB ? 1UL : 0UL;
        ulong carry = 0;
        ulong low = 0;
        for (var w = 0; w < words; w++)
        {
            var x = negativeA ? ~a[w] : a[w];
            var xs = x + carryA;
            carryA = xs < x ? 1UL : 0UL;
            var y = negativeB ? ~b[w] : b[w];
            var ys = y + carryB;
            carryB = ys < y ? 1UL : 0UL;
            var sum = xs + ys;
            var carryOut = sum < xs ? 1UL : 0UL;
            var total = sum + carry;
            carryOut += total < sum ? 1UL : 0UL;
            carry = carryOut;
            if (w < highWords)
            {
                low |= total;
            }
            else
            {
                destination[w - highWords] = total;
            }
        }

        if (low != 0)
        {
            throw new InvalidOperationException(
                "The low half of a window is not zero after the apply: a leaf matrix is wrong.");
        }
    }

    private void PoolWork(int index, int processor)
    {
        if (HostThreadAffinity.PinWorker(processor))
        {
            Interlocked.Increment(ref _pinnedPool);
        }

        var spinner = default(YieldingSpinner);
        while (Volatile.Read(ref _stop) == 0)
        {
            var word = Volatile.Read(ref _claim);
            if ((int)(word & ClaimedMask) < (int)((word >> CountShift) & CountMask))
            {
                spinner = default;
                ClaimTasks(index);
            }
            else
            {
                spinner.SpinOnce();
            }
        }
    }

    private struct ProductTask
    {
        public ulong* A;
        public int An;
        public ulong* B;
        public int Bn;
        public ulong* R;
        public int Rn;
        public int Output;
        public bool Negative;
    }

    // Four matrix entries of Stride words each, and their signs
    private sealed class Slot(ulong* words, int stride)
    {
        public int Stride { get; } = stride;

        public bool[] Negative { get; } = new bool[4];

        public ulong* Entry(int index) => words + (index * Stride);
    }
}

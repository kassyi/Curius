#nullable enable

using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HostDivstepSubtree"/>, the subtree of the divstep gcd on host threads.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-subtree</b>: the new <c>delta</c> and all four entries equal plain divsteps, for subtrees
/// of 2^7 to 2^16 steps over leaves of 2^6 to 2^12 steps, with 0, 1 and 6 pool threads and 0 and 5 leaf workers, on
/// random windows, <c>g = 0</c>, <c>f = g</c>, all-ones windows, a single high bit, <c>g = -f</c>, windows with the
/// sign bit set and <c>delta</c> from <c>-2^62</c> to <c>2^62 - (S - L)</c>. The reference is the plain divsteps up to
/// 2^13 steps and one run at 2^16; the single leaf of the same length (itself checked against the plain divsteps)
/// above that.</description></item>
/// <item><description><b>P-routes</b>: the same on every product route the machine has.</description></item>
/// <item><description><b>P-reuse</b>: one instance gives the right result after runs of other kinds, which catches
/// stale words and counters that were not reset.</description></item>
/// <item><description><b>P-many-runs</b>: 1,000 runs on one instance with six pool threads end in
/// time.</description></item>
/// <item><description><b>P-entry-bound</b>: every entry lies in <c>(-2^S, 2^S]</c>, a zero entry has the sign +, and
/// <c>det M = 2^S</c>.</description></item>
/// <item><description><b>P-entry-checks</b>: a <c>delta</c> out of range, an even <c>f</c> and a window of the wrong
/// length throw before any work.</description></item>
/// <item><description><b>P-zero-check</b>: a corrupted leaf entry that an apply reads ends the run with
/// <see cref="InvalidOperationException"/>, with and without a pool; one on the rightmost spine is read by no apply,
/// and the determinant of the matrix shows it.</description></item>
/// <item><description><b>P-task-failure</b>: a product task that throws reaches the caller, the run ends, and every
/// later run throws.</description></item>
/// <item><description><b>P-abort</b>: <c>Dispose</c> while the caller is inside a product ends its run with
/// <see cref="ObjectDisposedException"/> and frees the buffers only after the caller left them.</description></item>
/// </list>
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HostDivstepSubtreeTests
{
    private static readonly TimeSpan s_watchdog = TimeSpan.FromSeconds(60);

    private static HostCoreLayout Layout(int poolThreads, int leafWorkers) =>
        HostCoreLayout.Unpinned(leafWorkers, poolThreads);

    private static ulong[] ToWords(BigInteger value, int words)
    {
        var bytes = (value & ((BigInteger.One << (64 * words)) - 1)).ToByteArray(isUnsigned: true);
        var result = new ulong[words];
        bytes.AsSpan(0, Math.Min(bytes.Length, 8 * words)).CopyTo(MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    private static BigInteger ToBig(ReadOnlySpan<ulong> words) =>
        new(MemoryMarshal.AsBytes(words), isUnsigned: true);

    private static ulong[] RandomWords(Random random, int words)
    {
        var result = new ulong[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (ulong)random.NextInt64() ^ ((ulong)random.NextInt64() << 1);
        }

        return result;
    }

    private static ulong[] OddWords(Random random, int words)
    {
        var f = RandomWords(random, words);
        f[0] |= 1;
        return f;
    }

    // The divsteps of the low `steps` bits: the plain definition up to 2^13 steps, the single leaf above (the leaf is
    // checked against the plain definition in its own tests)
    private static (long Delta, BigInteger[] M) Expected(long delta, ulong[] f, ulong[] g, int steps)
    {
        if (steps <= 1 << 13)
        {
            return HostDivstepLeafTests.Reference(delta, ToBig(f), ToBig(g), steps);
        }

        using var leaf = new HostDivstepLeaf(steps, []);
        var result = leaf.Run(
            delta,
            MemoryMarshal.Cast<ulong, uint>(f.AsSpan()),
            MemoryMarshal.Cast<ulong, uint>(g.AsSpan()),
            steps);
        var entries = new BigInteger[4];
        var magnitude = new uint[leaf.EntryWords];
        for (var e = 0; e < 4; e++)
        {
            var negative = leaf.CopyEntry(e / 2, e % 2, magnitude);
            var value = new BigInteger(MemoryMarshal.AsBytes(magnitude.AsSpan()), isUnsigned: true);
            entries[e] = negative ? -value : value;
        }

        return (result, entries);
    }

    private static BigInteger[] ReadEntries(HostDivstepSubtree subtree, int steps)
    {
        var entries = new BigInteger[4];
        var magnitude = new ulong[subtree.EntryWords + 1];
        for (var e = 0; e < 4; e++)
        {
            Array.Fill(magnitude, 0xA5A5A5A5A5A5A5A5UL);
            var negative = subtree.CopyEntry(e / 2, e % 2, magnitude);
            Assert.Equal(0UL, magnitude[^1]);
            var value = ToBig(magnitude);
            entries[e] = negative ? -value : value;
            // P-entry-bound: |entry| <= 2^S, and zero is never negative
            Assert.True(value <= BigInteger.One << steps);
            Assert.False(negative && value.IsZero);
        }

        return entries;
    }

    // Runs the subtree and compares with the reference; also the bound and the determinant
    private static void AssertSubtree(HostDivstepSubtree subtree, int steps, long delta, ulong[] f, ulong[] g)
    {
        var expected = Expected(delta, f, g, steps);

        var actual = subtree.Run(delta, f, g);

        Assert.Equal(expected.Delta, actual);
        var entries = ReadEntries(subtree, steps);
        Assert.Equal(expected.M, entries);
        var limit = BigInteger.One << steps;
        Assert.All(entries, entry => Assert.True(BigInteger.Abs(entry) <= limit));
        Assert.Equal(limit, entries[0] * entries[3] - entries[1] * entries[2]);
    }

    private static long[] Deltas(int steps, int leafSteps) =>
        [1, 0, -(1L << 62), (1L << 62) - (steps - leafSteps), -7];

    // The windows of one kind, as (name-free) pairs of words
    private static IEnumerable<(ulong[] F, ulong[] G)> Windows(Random random, int steps)
    {
        var words = steps / 64;
        yield return (OddWords(random, words), RandomWords(random, words));
        yield return (OddWords(random, words), RandomWords(random, words));
        // g = 0: every step halves g, and M = diag(2^S, 1), whose entry takes the extra word
        yield return (OddWords(random, words), new ulong[words]);
        var same = OddWords(random, words);
        yield return (same, (ulong[])same.Clone());
        var ones = new ulong[words];
        Array.Fill(ones, ulong.MaxValue);
        yield return (ones, (ulong[])ones.Clone());
        var one = new ulong[words];
        one[0] = 1;
        var high = new ulong[words];
        high[^1] = 1UL << 63;
        yield return (one, high);
        var f = OddWords(random, words);
        yield return (f, ToWords(-ToBig(f), words));
        var signed = OddWords(random, words);
        signed[^1] |= 1UL << 63;
        var signedG = RandomWords(random, words);
        signedG[^1] |= 1UL << 63;
        yield return (signed, signedG);
        yield return (one, RandomWords(random, words));
    }

    public static TheoryData<int, int, int, int> SubtreeCases() => new()
    {
        { 1 << 7, 1 << 6, 0, 0 },
        { 1 << 7, 1 << 6, 1, 0 },
        { 1 << 7, 1 << 6, 6, 0 },
        { 1 << 8, 1 << 6, 0, 0 },
        { 1 << 8, 1 << 6, 6, 0 },
        { 1 << 10, 1 << 6, 0, 0 },
        { 1 << 10, 1 << 6, 1, 0 },
        { 1 << 10, 1 << 6, 6, 0 },
        { 1 << 12, 1 << 6, 0, 0 },
        { 1 << 12, 1 << 6, 6, 0 },
        { 1 << 13, 1 << 12, 0, 0 },
        { 1 << 13, 1 << 12, 6, 5 },
        { 1 << 16, 1 << 12, 0, 0 },
        { 1 << 16, 1 << 12, 1, 0 },
        { 1 << 16, 1 << 12, 6, 5 },
        { 1 << 6, 1 << 6, 0, 0 },
        { 1 << 12, 1 << 12, 0, 3 }
    };

    [Theory]
    [MemberData(nameof(SubtreeCases))]
    [Scenario(TestScenario.HappyPath)]
    public void Run_RandomAndEdgeWindows_EqualsPlainDivsteps(int steps, int leafSteps, int poolThreads, int leafWorkers)
    {
        var random = new Random(steps ^ (leafSteps << 3) ^ (poolThreads << 20) ^ (leafWorkers << 24));
        using var subtree = new HostDivstepSubtree(
            steps,
            leafSteps,
            Layout(poolThreads, leafWorkers),
            HostProductRoute.Auto);
        foreach (var delta in Deltas(steps, leafSteps))
        {
            foreach (var (f, g) in Windows(random, steps))
            {
                AssertSubtree(subtree, steps, delta, f, g);
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_SixtyFiveThousandStepsAgainstThePlainDefinition_Equals()
    {
        var random = new Random(65536);
        var steps = 1 << 16;
        var f = OddWords(random, steps / 64);
        var g = RandomWords(random, steps / 64);
        var expected = HostDivstepLeafTests.Reference(1, ToBig(f), ToBig(g), steps);
        using var subtree = new HostDivstepSubtree(steps, 1 << 12, Layout(6, 0), HostProductRoute.Auto);

        var actual = subtree.Run(1, f, g);

        Assert.Equal(expected.Delta, actual);
        Assert.Equal(expected.M, ReadEntries(subtree, steps));
    }

    [SkippableTheory]
    [InlineData("Ifma", 1 << 10, 1 << 6)]
    [InlineData("DoubleFma", 1 << 10, 1 << 6)]
    [InlineData("Scalar", 1 << 10, 1 << 6)]
    [InlineData("Ifma", 1 << 13, 1 << 12)]
    [InlineData("DoubleFma", 1 << 13, 1 << 12)]
    [InlineData("Scalar", 1 << 13, 1 << 12)]
    [Scenario(TestScenario.HappyPath)]
    public void Run_EveryProductRoute_EqualsPlainDivsteps(string routeName, int steps, int leafSteps)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        Skip.IfNot(HostProducts.IsSupported(route), $"The {routeName} route needs a CPU feature this machine lacks.");
        var random = new Random(steps + routeName.Length);
        using var subtree = new HostDivstepSubtree(steps, leafSteps, Layout(3, 0), route);
        Assert.Equal(route, subtree.Route);

        foreach (var (f, g) in Windows(random, steps))
        {
            AssertSubtree(subtree, steps, 1, f, g);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [Scenario(TestScenario.Boundary)]
    public void Run_ReusedInstance_EqualsPlainDivstepsAfterEveryKindOfInput(int poolThreads)
    {
        var random = new Random(0x5EED + poolThreads);
        var steps = 1 << 10;
        var words = steps / 64;
        using var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(poolThreads, 0), HostProductRoute.Auto);
        var ones = new ulong[words];
        Array.Fill(ones, ulong.MaxValue);
        var kinds = new List<(ulong[] F, ulong[] G)>();
        for (var round = 0; round < 4; round++)
        {
            kinds.Add((OddWords(random, words), RandomWords(random, words)));
            kinds.Add((OddWords(random, words), new ulong[words]));
            kinds.Add((ones, (ulong[])ones.Clone()));
            kinds.Add((OddWords(random, words), RandomWords(random, words)));
        }

        foreach (var (f, g) in kinds)
        {
            AssertSubtree(subtree, steps, 1, f, g);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_ThousandRunsWithSixPoolThreads_FinishWithinTheWatchdog()
    {
        var random = new Random(1000);
        var steps = 1 << 8;
        var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(6, 0), HostProductRoute.Auto);
        try
        {
            // Neighbouring runs differ, so that a stale product or a missed reset cannot give the right matrix
            var inputs = Windows(random, steps)
                .Select(window => (window.F, window.G, Expected: Expected(1, window.F, window.G, steps)))
                .ToList();
            var work = Task.Run(() =>
            {
                for (var run = 0; run < 1000; run++)
                {
                    var (f, g, expected) = inputs[run % inputs.Count];
                    Assert.Equal(expected.Delta, subtree.Run(1, f, g));
                    Assert.Equal(expected.M, ReadEntries(subtree, steps));
                }
            });

            // A hang ends here instead of with the test run; Dispose in the finally ends the run that hangs
            Assert.True(work.Wait(s_watchdog), "1,000 runs did not end in time.");
        }
        finally
        {
            subtree.Dispose();
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddSigned_EverySignPairOfEdgeMagnitudes_EqualsBigInteger()
    {
        // Three words; every sum below stays under 2^192, so that no carry leaves them
        const int Words = 3;
        var random = new Random(0xADD);
        var magnitudes = new List<BigInteger>
        {
            0, 1, 2, ulong.MaxValue, BigInteger.One << 63, BigInteger.One << 64, (BigInteger.One << 64) + 1,
            (BigInteger.One << 128) - 1, BigInteger.One << 128, (BigInteger.One << 190) + 12345,
            (BigInteger.One << 190) - 1
        };
        for (var i = 0; i < 12; i++)
        {
            magnitudes.Add(ToBig(RandomWords(random, Words)) >> 2);
        }

        var destination = new ulong[Words];
        foreach (var a in magnitudes)
        {
            foreach (var b in magnitudes)
            {
                foreach (var negativeA in new[] { false, true })
                {
                    foreach (var negativeB in new[] { false, true })
                    {
                        var negative = HostDivstepSubtree.AddSigned(
                            ToWords(a, Words),
                            negativeA,
                            ToWords(b, Words),
                            negativeB,
                            destination);

                        var expected = (negativeA ? -a : a) + (negativeB ? -b : b);
                        var magnitude = ToBig(destination);
                        Assert.Equal(expected, negative ? -magnitude : magnitude);
                        Assert.False(negative && magnitude.IsZero);
                    }
                }
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_SubtreeOfTheLeafLength_IsOneLeaf()
    {
        var random = new Random(64);
        using var subtree = new HostDivstepSubtree(1 << 6, 1 << 6, Layout(0, 0), HostProductRoute.Auto);

        AssertSubtree(subtree, 1 << 6, 1, OddWords(random, 1), RandomWords(random, 1));
    }

    [Theory]
    [InlineData(-(1L << 62) - 1)]
    [InlineData((1L << 62) - (1 << 10) + (1 << 6) + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    [Scenario(TestScenario.SadPath)]
    public void Run_DeltaOutOfRange_ThrowsBeforeAnyWork(long delta)
    {
        var (subtree, work) = NewCountingSubtree();
        using (subtree)
        {
            var random = new Random(1);
            Assert.Throws<ArgumentOutOfRangeException>(
                () => subtree.Run(delta, OddWords(random, 16), RandomWords(random, 16)));
            Assert.Equal(0, work.Count);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Run_EvenF_ThrowsBeforeAnyWork()
    {
        var (subtree, work) = NewCountingSubtree();
        using (subtree)
        {
            var random = new Random(2);
            var f = OddWords(random, 16);
            f[0] &= ~1UL;

            Assert.Throws<ArgumentException>(() => subtree.Run(1, f, RandomWords(random, 16)));
            Assert.Equal(0, work.Count);
        }
    }

    [Theory]
    [InlineData(15, 16)]
    [InlineData(16, 15)]
    [InlineData(17, 16)]
    [InlineData(16, 0)]
    [Scenario(TestScenario.SadPath)]
    public void Run_WindowOfTheWrongLength_ThrowsBeforeAnyWork(int fWords, int gWords)
    {
        var (subtree, work) = NewCountingSubtree();
        using (subtree)
        {
            var random = new Random(3);

            Assert.Throws<ArgumentException>(
                () => subtree.Run(1, OddWords(random, fWords), RandomWords(random, gWords)));
            Assert.Equal(0, work.Count);
        }
    }

    [Theory]
    [InlineData(1 << 6, 1 << 7)]
    [InlineData(1 << 5, 1 << 5)]
    [InlineData(1 << 7, 48)]
    [InlineData(1 << 7, 100)]
    [InlineData(1 << 7, 0)]
    [InlineData(96, 64)]
    [InlineData(1 << 25, 1 << 12)]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_StepsThatAreNotPowersOfTwoOrOutOfOrder_Throws(int steps, int leafSteps)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new HostDivstepSubtree(steps, leafSteps, Layout(0, 0), HostProductRoute.Auto));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CopyEntry_BeforeAnyRun_Throws()
    {
        using var subtree = new HostDivstepSubtree(1 << 8, 1 << 6, Layout(0, 0), HostProductRoute.Auto);

        Assert.Throws<InvalidOperationException>(() => subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords]));
        // The size of the destination is checked before the state of the subtree
        Assert.Throws<ArgumentException>(() => subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords - 1]));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CopyEntry_BadArguments_Throw()
    {
        var random = new Random(4);
        using var subtree = new HostDivstepSubtree(1 << 8, 1 << 6, Layout(0, 0), HostProductRoute.Auto);
        subtree.Run(1, OddWords(random, 4), RandomWords(random, 4));

        Assert.Throws<ArgumentOutOfRangeException>(() => subtree.CopyEntry(2, 0, new ulong[subtree.EntryWords]));
        Assert.Throws<ArgumentOutOfRangeException>(() => subtree.CopyEntry(0, 2, new ulong[subtree.EntryWords]));
        Assert.Throws<ArgumentException>(() => subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords - 1]));
    }

    // A subtree of 2^10 steps over leaves of 2^6, whose tasks and leaf entries are counted
    private static (HostDivstepSubtree Subtree, Counter Work) NewCountingSubtree()
    {
        var counter = new Counter();
        var subtree = new HostDivstepSubtree(1 << 10, 1 << 6, Layout(2, 0), HostProductRoute.Auto)
        {
            TaskStarted = (_, _) => counter.Increment(),
            LeafEntryChanged = (_, _, _) => counter.Increment()
        };
        return (subtree, counter);
    }

    private sealed class Counter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0)]
    [InlineData(0, 5)]
    [InlineData(6, 5)]
    [InlineData(0, 1)]
    [InlineData(6, 1)]
    [InlineData(0, 7)]
    [InlineData(0, 8)]
    [InlineData(6, 14)]
    [Scenario(TestScenario.SadPath)]
    public void Run_CorruptedLeafEntry_ThrowsInvalidOperation(int poolThreads, int leaf)
    {
        var random = new Random(0xBAD + leaf);
        var steps = 1 << 10;
        var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(poolThreads, 0), HostProductRoute.Auto)
        {
            // Flip the lowest bit of entry (0, 1) of one leaf: y = m00 f + m01 g then changes by a multiple of g
            LeafEntryChanged = (index, entry, magnitude) =>
            {
                if (index == leaf && entry == 1)
                {
                    magnitude[0] ^= 1;
                }
            }
        };
        try
        {
            var f = OddWords(random, steps / 64);
            var g = RandomWords(random, steps / 64);
            g[0] |= 1;
            Exception? thrown = null;
            var work = Task.Run(() =>
            {
                thrown = Record.Exception(() => subtree.Run(1, f, g));
            });

            Assert.True(work.Wait(s_watchdog), "The corrupted run did not end in time.");
            Assert.IsType<InvalidOperationException>(thrown);
        }
        finally
        {
            subtree.Dispose();
        }
    }

    // The last leaf and the composes above it feed no apply, so no zero check reads them: only the determinant of the
    // matrix shows the fault, which is what a caller that needs the matrix certified checks
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_CorruptedEntryOfTheLastLeaf_BreaksTheDeterminantAndNothingElse()
    {
        var random = new Random(0x5B1);
        var steps = 1 << 10;
        var lastLeaf = (steps / (1 << 6)) - 1;
        using var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(2, 0), HostProductRoute.Auto)
        {
            LeafEntryChanged = (index, entry, magnitude) =>
            {
                if (index == lastLeaf && entry == 1)
                {
                    magnitude[0] ^= 1;
                }
            }
        };
        var f = OddWords(random, steps / 64);
        var g = RandomWords(random, steps / 64);

        subtree.Run(1, f, g);

        var entries = ReadEntries(subtree, steps);
        Assert.NotEqual(BigInteger.One << steps, (entries[0] * entries[3]) - (entries[1] * entries[2]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [Scenario(TestScenario.SadPath)]
    public void Run_TaskThatThrows_ReachesTheCallerAndEveryLaterRun(int poolThreads)
    {
        var random = new Random(77);
        var steps = 1 << 10;
        var callerId = 0;
        var poolTookATask = 0;
        var thrown = 0;
        var armed = 0;
        var started = 0;
        var startedAfterFirst = 0;
        var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(poolThreads, 0), HostProductRoute.Auto)
        {
            TaskStarted = (task, thread) =>
            {
                if (Volatile.Read(ref armed) == 0)
                {
                    return;
                }

                Interlocked.Increment(ref started);
                if (thread == Volatile.Read(ref callerId))
                {
                    if (poolThreads == 0)
                    {
                        if (task == 2 && Interlocked.Exchange(ref thrown, 1) == 0)
                        {
                            throw new IOException("planted failure of a task");
                        }

                        return;
                    }

                    // Let a pool thread take a task before the caller starts its own, so that the failure comes from a
                    // pool thread
                    var deadline = Environment.TickCount64 + 5000;
                    while (Volatile.Read(ref poolTookATask) == 0 && Environment.TickCount64 < deadline)
                    {
                        Thread.Yield();
                    }

                    return;
                }

                Volatile.Write(ref poolTookATask, 1);
                if (Interlocked.Exchange(ref thrown, 1) == 0)
                {
                    throw new IOException("planted failure of a task");
                }
            }
        };
        try
        {
            var f = OddWords(random, steps / 64);
            var g = RandomWords(random, steps / 64);

            // A run that succeeds first, so that its matrix is there to be mistaken for the matrix of the failed one
            subtree.Run(1, f, g);
            _ = subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords]);
            Volatile.Write(ref armed, 1);
            Exception? first = null;
            Exception? second = null;
            var work = Task.Run(() =>
            {
                Volatile.Write(ref callerId, Environment.CurrentManagedThreadId);
                first = Record.Exception(() => subtree.Run(1, f, g));
                Volatile.Write(ref startedAfterFirst, Volatile.Read(ref started));
                second = Record.Exception(() => subtree.Run(1, f, g));
            });

            Assert.True(work.Wait(s_watchdog), "The failed run did not end in time.");
            var firstFailure = Assert.IsType<InvalidOperationException>(first);
            Assert.IsType<IOException>(firstFailure.InnerException);
            Assert.IsType<InvalidOperationException>(second);

            // The later run is refused at once: no product task starts
            Assert.Equal(Volatile.Read(ref startedAfterFirst), Volatile.Read(ref started));
            Assert.Throws<InvalidOperationException>(() => subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords]));
        }
        finally
        {
            subtree.Dispose();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_WhileTheCallerIsInAProduct_EndsTheRunAndFreesAfterTheCallerLeft(int poolThreads)
    {
        var random = new Random(0xAB027);
        var steps = 1 << 10;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var callerId = 0;
        var holds = 0;
        var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(poolThreads, 0), HostProductRoute.Auto)
        {
            TaskStarted = (_, thread) =>
            {
                // The second product of the caller
                if (thread == Volatile.Read(ref callerId) && Interlocked.Increment(ref holds) == 2)
                {
                    entered.Set();
                    release.Wait();
                }
            }
        };
        try
        {
            var f = OddWords(random, steps / 64);
            var g = RandomWords(random, steps / 64);
            Exception? runFailure = null;
            var run = Task.Run(() =>
            {
                Volatile.Write(ref callerId, Environment.CurrentManagedThreadId);
                runFailure = Record.Exception(() => subtree.Run(1, f, g));
            });
            Assert.True(entered.Wait(s_watchdog), "The caller never reached the product.");

            var dispose = Task.Run(subtree.Dispose);

            // The caller is still inside its product: Dispose has set the stop and waits for it
            Assert.False(
                dispose.Wait(TimeSpan.FromMilliseconds(500)),
                "Dispose returned while the caller was in a product.");
            Assert.False(subtree.BuffersAreFreed);
            // A run released before the stop would end normally: the release waits until Dispose has begun
            Assert.True(SpinWait.SpinUntil(() => subtree.IsStopping, s_watchdog), "Dispose never began.");
            release.Set();
            Assert.True(run.Wait(s_watchdog), "The run did not end after Dispose.");
            Assert.True(dispose.Wait(s_watchdog), "Dispose did not end after the caller left.");
            Assert.IsType<ObjectDisposedException>(runFailure);
            Assert.True(subtree.BuffersAreFreed);

            // A second Dispose does nothing, and nothing runs or copies after the first
            subtree.Dispose();
            Assert.Throws<ObjectDisposedException>(() => subtree.CopyEntry(0, 0, new ulong[subtree.EntryWords]));
            Assert.Throws<ObjectDisposedException>(() => subtree.Run(1, f, g));
        }
        finally
        {
            release.Set();
            subtree.Dispose();
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_WhileAPoolThreadIsInAProduct_RunWaitsForItAndTheBuffersAreFreedAfterIt()
    {
        var random = new Random(0xAB028);
        var steps = 1 << 10;
        using var poolHeld = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var callerId = 0;
        var poolHolds = 0;
        var callerHolds = 0;
        var subtree = new HostDivstepSubtree(steps, 1 << 6, Layout(1, 0), HostProductRoute.Auto)
        {
            TaskStarted = (_, thread) =>
            {
                if (thread != Volatile.Read(ref callerId))
                {
                    // The first product of the pool thread stays open: it reads the windows the caller pinned
                    if (Interlocked.Increment(ref poolHolds) == 1)
                    {
                        poolHeld.Set();
                        release.Wait();
                    }
                }
                else if (Interlocked.Increment(ref callerHolds) == 1)
                {
                    // The caller holds its first product until the pool thread has taken another one
                    poolHeld.Wait(s_watchdog);
                }
            }
        };
        try
        {
            var f = OddWords(random, steps / 64);
            var g = RandomWords(random, steps / 64);
            Exception? runFailure = null;
            var run = Task.Run(() =>
            {
                Volatile.Write(ref callerId, Environment.CurrentManagedThreadId);
                runFailure = Record.Exception(() => subtree.Run(1, f, g));
            });
            Assert.True(poolHeld.Wait(s_watchdog), "No pool thread reached a product.");

            var dispose = Task.Run(subtree.Dispose);

            // The pool thread is still inside its product: Run must not return and unpin the windows, nor free anything
            Assert.False(
                run.Wait(TimeSpan.FromMilliseconds(500)),
                "Run returned while a pool thread was in a product.");
            Assert.False(dispose.IsCompleted);
            Assert.False(subtree.BuffersAreFreed);
            // A run released before the stop would end normally: the release waits until Dispose has begun
            Assert.True(SpinWait.SpinUntil(() => subtree.IsStopping, s_watchdog), "Dispose never began.");
            release.Set();
            Assert.True(run.Wait(s_watchdog), "The run did not end after the pool thread left.");
            Assert.True(dispose.Wait(s_watchdog), "Dispose did not end after the pool thread left.");
            Assert.IsType<ObjectDisposedException>(runFailure);
            Assert.True(subtree.BuffersAreFreed);
        }
        finally
        {
            release.Set();
            subtree.Dispose();
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_AfterARun_FreesTheBuffersOnce()
    {
        var random = new Random(5);
        var subtree = new HostDivstepSubtree(1 << 8, 1 << 6, Layout(2, 0), HostProductRoute.Auto);
        subtree.Run(1, OddWords(random, 4), RandomWords(random, 4));

        subtree.Dispose();
        subtree.Dispose();

        Assert.True(subtree.BuffersAreFreed);
    }
}

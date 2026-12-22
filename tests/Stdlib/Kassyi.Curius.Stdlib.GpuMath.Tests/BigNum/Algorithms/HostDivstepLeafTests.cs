#nullable enable

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HostDivstepLeaf"/>, the host leaf of the divstep gcd.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-definition</b>: the new <c>delta</c> and all four matrix entries equal plain divsteps on
/// <see cref="BigInteger"/>, the definition of Bernstein and Yang written in this file, for every chunk boundary
/// (1, 61, 62, 63, 123, 124, 125 steps), a leaf of <c>2^13</c> steps, and <c>delta</c> up to its
/// limits <c>-2^62</c> and <c>2^62</c>.</description></item>
/// <item><description><b>P-threads</b>: the same with 1, 3 and 5 worker threads, on one instance across leaves of
/// different lengths (the progress counters carry the leaf's generation).</description></item>
/// <item><description><b>P-low-bits</b>: bits of <c>f</c> and <c>g</c> at or above the step count do not change the
/// result.</description></item>
/// <item><description><b>P-edges</b>: <c>g = 0</c> gives <c>[[2^t, 0], [0, 1]]</c>, whose entry <c>2^t</c> takes the
/// extra word; all-ones inputs; <c>g = -f</c>.</description></item>
/// <item><description><b>P-failure</b>: a failed chunk reaches the caller as its own exception, and disposing during a
/// run ends it, with and without workers; neither hangs. A run that threw leaves no matrix to
/// copy.</description></item>
/// <item><description><b>P-generation</b>: the results stay right when the run counter passes the low 32 bits a
/// progress tag holds, and a step count outside <c>[1, 62]</c> is refused instead of looping
/// forever.</description></item>
/// <item><description><b>P-pinning</b>: a worker given a processor runs on it and is counted.</description></item>
/// </list>
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HostDivstepLeafTests
{
    private static readonly int[] s_stepCounts = [1, 2, 31, 61, 62, 63, 123, 124, 125, 992, 1000, 1 << 13];

    private static readonly long[] s_deltas =
    [
        1, -5, 7, 1_000_000, -1_000_000, 1L << 31, 1L << 32, -(1L << 32), 1L << 62, -(1L << 62)
    ];

    // Plain divsteps: (delta, f, g) and M with 2^k (f_k; g_k) = M (f; g)
    internal static (long Delta, BigInteger[] M) Reference(long delta, BigInteger f, BigInteger g, int steps)
    {
        BigInteger m00 = 1, m01 = 0, m10 = 0, m11 = 1;
        for (var s = 0; s < steps; s++)
        {
            if (delta > 0 && !g.IsEven)
            {
                (delta, f, g) = (1 - delta, g, (g - f) >> 1);
                (m00, m01, m10, m11) = (2 * m10, 2 * m11, m10 - m00, m11 - m01);
            }
            else if (!g.IsEven)
            {
                (delta, g) = (1 + delta, (g + f) >> 1);
                (m00, m01, m10, m11) = (2 * m00, 2 * m01, m10 + m00, m11 + m01);
            }
            else
            {
                (delta, g) = (1 + delta, g >> 1);
                (m00, m01) = (2 * m00, 2 * m01);
            }
        }

        return (delta, [m00, m01, m10, m11]);
    }

    private static BigInteger ToBig(ReadOnlySpan<uint> words) =>
        new(MemoryMarshal.AsBytes(words), isUnsigned: true);

    private static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        var bytes = (value & ((BigInteger.One << (32 * words)) - 1)).ToByteArray(isUnsigned: true);
        Buffer.BlockCopy(bytes, 0, result, 0, Math.Min(bytes.Length, 4 * words));
        return result;
    }

    private static uint[] RandomWords(Random random, int words)
    {
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)random.NextInt64();
        }

        return result;
    }

    // Runs the leaf and compares delta and the matrix with the reference on the low `steps` bits
    private static void AssertLeaf(HostDivstepLeaf leaf, long delta, uint[] f, uint[] g, int steps)
    {
        var low = (BigInteger.One << steps) - 1;
        var expected = Reference(delta, ToBig(f) & low, ToBig(g) & low, steps);
        var actual = leaf.Run(delta, f, g, steps);
        Assert.Equal(expected.Delta, actual);
        Assert.Equal(steps / 32 + 1, leaf.EntryWords);
        var magnitude = new uint[leaf.EntryWords + 1];
        Array.Fill(magnitude, 0xA5A5A5A5u);
        var entries = new BigInteger[4];
        for (var e = 0; e < 4; e++)
        {
            var negative = leaf.CopyEntry(e / 2, e % 2, magnitude);
            var value = ToBig(magnitude);
            entries[e] = negative ? -value : value;
            Assert.Equal(0u, magnitude[^1]);
            Assert.Equal(expected.M[e], entries[e]);
        }

        Assert.Equal(BigInteger.One << steps, entries[0] * entries[3] - entries[1] * entries[2]);
    }

    private static uint[] OddWords(Random random, int words)
    {
        var f = RandomWords(random, words);
        f[0] |= 1;
        return f;
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_EveryChunkBoundaryAndDelta_EqualsPlainDivsteps()
    {
        // 992 = 31 * 32 = 16 * 62 steps: the last word of an entry starts at bit 992, in the signed top limb, which
        // no smaller count reaches
        // mutant: SignedLimbs62.cs:WordAt `return (uint)(limbs[top] >> Math.Min(62 * (limb - top) + offset, 63));`
        //   -> `return 0;`
        var random = new Random(2846);
        using var leaf = new HostDivstepLeaf(1 << 13, []);
        foreach (var steps in s_stepCounts)
        {
            var words = steps / 32 + 2;
            foreach (var delta in s_deltas)
            {
                for (var trial = 0; trial < 3; trial++)
                {
                    AssertLeaf(leaf, delta, OddWords(random, words), RandomWords(random, words), steps);
                }
            }
        }
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void Run_OnWorkerThreads_EqualsPlainDivstepsAcrossLeaves(int workers)
    {
        var random = new Random(4242 + workers);
        var processors = new int[workers];
        Array.Fill(processors, -1);
        using var leaf = new HostDivstepLeaf(1 << 13, processors);
        foreach (var steps in new[] { 1 << 13, 63, 1000, 1, 1 << 13, 124, 4097 })
        {
            var words = steps / 32 + 2;
            foreach (var delta in s_deltas)
            {
                AssertLeaf(leaf, delta, OddWords(random, words), RandomWords(random, words), steps);
            }
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(3)]
    public void Run_BitsAboveTheStepCount_DoNotChangeTheResult(int workers)
    {
        var random = new Random(7);
        var processors = new int[workers];
        Array.Fill(processors, -1);
        using var leaf = new HostDivstepLeaf(4096, processors);
        foreach (var steps in new[] { 61, 62, 100, 4096 })
        {
            var words = steps / 32 + 3;
            var f = OddWords(random, words);
            var g = RandomWords(random, words);
            leaf.Run(1, f, g, steps);
            var first = Entries(leaf);
            var low = (BigInteger.One << steps) - 1;
            var f2 = ToWords((ToBig(f) & low) | (ToBig(RandomWords(random, words)) & ~low), words);
            var g2 = ToWords((ToBig(g) & low) | (ToBig(RandomWords(random, words)) & ~low), words);
            leaf.Run(1, f2, g2, steps);
            Assert.Equal(first, Entries(leaf));
        }
    }

    private static BigInteger[] Entries(HostDivstepLeaf leaf)
    {
        var magnitude = new uint[leaf.EntryWords];
        var entries = new BigInteger[4];
        for (var e = 0; e < 4; e++)
        {
            var negative = leaf.CopyEntry(e / 2, e % 2, magnitude);
            entries[e] = negative ? -ToBig(magnitude) : ToBig(magnitude);
        }

        return entries;
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(2)]
    public void Run_EdgeInputs_EqualsPlainDivsteps(int workers)
    {
        var processors = new int[workers];
        Array.Fill(processors, -1);
        using var leaf = new HostDivstepLeaf(1 << 13, processors);
        foreach (var steps in new[] { 1, 62, 63, 1 << 13 })
        {
            var words = steps / 32 + 2;
            var ones = Enumerable.Repeat(uint.MaxValue, words).ToArray();
            var zero = new uint[words];
            var f = OddWords(new Random(steps), words);
            var minusF = ToWords(-ToBig(f), words);
            AssertLeaf(leaf, 1, f, zero, steps);
            AssertLeaf(leaf, -3, ones, ones, steps);
            AssertLeaf(leaf, 1, f, minusF, steps);
            AssertLeaf(leaf, 1, [1u], zero, steps);

            // g = 0: the top-left entry is exactly 2^t, one word above t bits
            leaf.Run(1, f, zero, steps);
            Assert.Equal(new[] { BigInteger.One << steps, 0, 0, 1 }, Entries(leaf));
        }
    }

    // delta = 1 and g odd: without the check this input swaps f and g and returns, so a missing check fails the test
    // instead of hanging it
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DivstepMatrixRun_EvenF_Throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            DivstepMatrix.Run(1, 2, 1, HostDivstepLeaf.ChunkSteps, out _));

    // Near 2^63 the negation of delta wraps, and the step would return a wrong matrix without an error
    // mutant: DivstepMatrix.cs:Run `if (delta is < -MaxDelta or > MaxDelta)` -> `if (false)`
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(long.MinValue)]
    [InlineData(long.MinValue + 1)]
    [InlineData(-DivstepMatrix.MaxDelta - 1)]
    [InlineData(DivstepMatrix.MaxDelta + 1)]
    [InlineData(long.MaxValue)]
    public void DivstepMatrixRun_DeltaOutsideItsRange_Throws(long delta) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DivstepMatrix.Run(delta, 1, 1, 1, out _));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(-DivstepMatrix.MaxDelta)]
    [InlineData(DivstepMatrix.MaxDelta)]
    public void DivstepMatrixRun_DeltaAtItsLimit_EqualsOneDivstep(long delta)
    {
        // f = g = 1: delta > 0 swaps to (g, (g - f) / 2) = (1, 0); delta <= 0 keeps f and gives (1, 1)
        var after = DivstepMatrix.Run(delta, 1, 1, 1, out var matrix);
        Assert.Equal(delta > 0 ? 1 - delta : 1 + delta, after);
        Assert.Equal(delta > 0 ? new DivstepMatrix(0, 2, -1, 1) : new DivstepMatrix(2, 0, 1, 1), matrix);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Run_InvalidArguments_Throws()
    {
        using var leaf = new HostDivstepLeaf(100, []);
        uint[] odd = [3u, 0u, 0u, 0u];
        uint[] even = [2u, 0u, 0u, 0u];
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.Run(1, odd, odd, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.Run(1, odd, odd, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.Run((1L << 62) + 1, odd, odd, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.Run(-(1L << 62) - 1, odd, odd, 10));
        Assert.Throws<ArgumentException>(() => leaf.Run(1, even, odd, 10));
        Assert.Throws<ArgumentException>(() => leaf.Run(1, [], odd, 10));
        Assert.Throws<InvalidOperationException>(() => leaf.CopyEntry(0, 0, new uint[4]));
        leaf.Run(1, odd, odd, 100);
        Assert.Throws<ArgumentException>(() => leaf.CopyEntry(0, 0, new uint[leaf.EntryWords - 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.CopyEntry(2, 0, new uint[leaf.EntryWords]));
        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.CopyEntry(0, 2, new uint[leaf.EntryWords]));
        leaf.Dispose();
        Assert.Throws<ObjectDisposedException>(() => leaf.Run(1, odd, odd, 10));
    }

    // 63 steps can overflow a matrix entry; from 64 on the inner loop would never return
    // mutant: DivstepMatrix.cs:Run `ArgumentOutOfRangeException.ThrowIfGreaterThan(steps, MaxSteps);` removed
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(HostDivstepLeaf.ChunkSteps + 1)]
    [InlineData(64)]
    [InlineData(126)]
    public void DivstepMatrixRun_StepsOutsideItsRange_Throws(int steps) =>
        AssertEnds(() =>
            Assert.Throws<ArgumentOutOfRangeException>(() => DivstepMatrix.Run(1, 1, 0, steps, out _)));

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_f")]
    private static extern ref long[][] WindowBuffers(HostDivstepLeaf leaf);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_generation")]
    private static extern ref long RunGeneration(HostDivstepLeaf leaf);

    // One counter per chunk, 16 elements apart
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_windowProgress")]
    private static extern ref long[] WindowProgress(HostDivstepLeaf leaf);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_matrixProgress")]
    private static extern ref long[] MatrixProgress(HostDivstepLeaf leaf);

    // Runs the action on its own thread, so that a hang fails the test instead of stopping the test run
    private static void AssertEnds(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => failure = Record.Exception(action)) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The call did not return.");
        Assert.Null(failure);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1)]
    [InlineData(3)]
    public void Run_ChunkFailsOnWorker_ThrowsItsExceptionAndRefusesFurtherRuns(int workers) =>
        AssertEnds(() =>
        {
            var processors = new int[workers];
            Array.Fill(processors, -1);
            using var leaf = new HostDivstepLeaf(1000, processors);
            uint[] odd = [3u];

            // Chunk 0 writes its window into buffer 1; with no room there it throws
            WindowBuffers(leaf)[1] = [];
            Assert.Throws<IndexOutOfRangeException>(() => leaf.Run(1, odd, odd, 1000));
            var refused = Assert.Throws<InvalidOperationException>(() => leaf.Run(1, odd, odd, 1000));
            Assert.IsType<IndexOutOfRangeException>(refused.InnerException);
        });

    // A run that threw leaves the limbs of its chunks half written: they belong to neither run
    // mutant: HostDivstepLeaf.cs:CopyEntry `if (!_hasMatrix)` -> `if (_chunks == 0)`
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void CopyEntry_AfterAFailedRun_Throws(int workers) =>
        AssertEnds(() =>
        {
            var processors = new int[workers];
            Array.Fill(processors, -1);
            using var leaf = new HostDivstepLeaf(1000, processors);
            uint[] odd = [3u];

            leaf.Run(1, odd, odd, 1000);
            Assert.False(leaf.CopyEntry(0, 0, new uint[leaf.EntryWords]));

            WindowBuffers(leaf)[1] = [];
            Assert.Throws<IndexOutOfRangeException>(() => leaf.Run(1, odd, odd, 1000));
            Assert.Throws<InvalidOperationException>(() => leaf.CopyEntry(0, 0, new uint[leaf.EntryWords]));
        });

    // A progress tag holds the low 32 bits of its generation, so the run that takes the counter over 2^32 drops the
    // records of the runs before it. Without that, this run's waits pass on the tags of the first run below.
    // mutant: HostDivstepLeaf.cs:Run `if ((uint)generation == 0)` -> `if (false)`
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Run_GenerationOverTheLowWord_EqualsPlainDivsteps(int workers) =>
        AssertEnds(() =>
        {
            const int steps = 4000;
            var words = steps / 32 + 1;
            var processors = new int[workers];
            Array.Fill(processors, -1);
            using var leaf = new HostDivstepLeaf(steps, processors);
            var random = new Random(31);
            var f = OddWords(random, words);
            var g = RandomWords(random, words);

            // Generation 1 publishes a tag for every chunk of a long leaf
            AssertLeaf(leaf, 1, f, g, steps);

            // A short leaf leaves the tags of the chunks above its own untouched, and takes the counter to 2^32 - 1.
            // The workers run the written generation at once, with the one chunk of this leaf.
            AssertLeaf(leaf, 1, f, g, HostDivstepLeaf.ChunkSteps);
            RunGeneration(leaf) = (1L << 32) - 1;
            AssertLeaf(leaf, 1, f, g, HostDivstepLeaf.ChunkSteps);

            // Generation 2^32 + 1 holds the low 32 bits of generation 1
            AssertLeaf(leaf, 1, OddWords(random, words), RandomWords(random, words), steps);
        });

    // With no worker the caller runs the chunks; with one, the worker never waits for another and so never meets the
    // check inside WaitAtLeast
    // mutant: HostDivstepLeaf.cs:Run `ObjectDisposedException.ThrowIf(_stop, this); Chunk(c, generation);`
    //   -> `Chunk(c, generation);` (workers: 0)
    // mutant: HostDivstepLeaf.cs:Work `if (_stop)` -> `if (false)` (workers: 1)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void Dispose_DuringLongRun_StopsAtTheNextChunk(int workers) =>
        AssertEnds(() =>
        {
            const int steps = 1_000_000;
            var words = steps / 32 + 1;
            var random = new Random(11);
            var f = OddWords(random, words);
            var g = RandomWords(random, words);
            var processors = new int[workers];
            Array.Fill(processors, -1);
            var leaf = new HostDivstepLeaf(steps, processors);
            Exception? failure = null;
            var runner = new Thread(() => failure = Record.Exception(() => leaf.Run(1, f, g, steps)))
            {
                IsBackground = true
            };
            runner.Start();

            // The first chunk has published its window, so the run is inside its chunk loop
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref WindowProgress(leaf)[0]) != 0,
                TimeSpan.FromSeconds(30)));
            leaf.Dispose();
            Assert.True(runner.Join(TimeSpan.FromSeconds(30)), "The run did not return.");
            Assert.IsType<ObjectDisposedException>(failure);

            // The last chunk never ran: the run stopped between two chunks, not after all of them
            Assert.Equal(0, MatrixProgress(leaf)[^16]);
        });

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_DuringRun_EndsTheRun()
    {
        for (var trial = 0; trial < 50; trial++)
        {
            using var started = new ManualResetEventSlim();
            var leaf = new HostDivstepLeaf(1000, [-1, -1]);
            var disposer = new Thread(() =>
            {
                started.Wait();
                leaf.Dispose();
            })
            { IsBackground = true };
            disposer.Start();
            AssertEnds(() =>
            {
                uint[] odd = [3u];
                Action runUntilDisposed = () =>
                {
                    while (true)
                    {
                        leaf.Run(1, odd, odd, 1000);
                        started.Set();
                    }
                };
                Assert.Throws<ObjectDisposedException>(runUntilDisposed);
            });
            Assert.True(disposer.Join(TimeSpan.FromSeconds(60)), "Dispose did not return.");
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void PinCurrentThread_AllowedProcessor_RunsThereAndIsCounted() =>
        AssertEnds(() =>
        {
            Assert.False(HostThreadAffinity.PinCurrentThread(-1));
            Assert.False(HostThreadAffinity.PinCurrentThread(64));
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                // Pinning is not supported here: no processor is pinned, and a leaf still runs
                Assert.False(HostThreadAffinity.PinCurrentThread(0));
                using var unpinned = new HostDivstepLeaf(100, [0, -1]);
                AssertLeaf(unpinned, 1, [3u, 5u, 7u, 9u], [2u, 4u, 6u, 8u], 100);
                Assert.Equal(0, unpinned.PinnedWorkers);
                return;
            }

            // The highest processor this process may use; the thread is this test's own
            var processor = 63;
            while (processor >= 0 && !HostThreadAffinity.PinCurrentThread(processor))
            {
                processor--;
            }

            Assert.True(processor >= 0, "No processor could be pinned.");
            Assert.Equal(processor, Thread.GetCurrentProcessorId() % 64);

            using var leaf = new HostDivstepLeaf(100, [processor, -1]);
            AssertLeaf(leaf, 1, [3u, 5u, 7u, 9u], [2u, 4u, 6u, 8u], 100);
            Assert.Equal(1, leaf.PinnedWorkers);
        });

    // A worker waits with Thread.Yield, which never lets a lower priority run: an unpinned worker above normal could
    // starve the normal thread it waits for on a machine with fewer processors than threads
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PinWorker_PinHeldOrNot_RaisesThePriorityOnlyOfAPinnedWorker() =>
        AssertEnds(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
            Assert.False(HostThreadAffinity.PinWorker(-1));
            Assert.Equal(ThreadPriority.Normal, Thread.CurrentThread.Priority);
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                return;
            }

            var processor = 63;
            while (processor >= 0 && !HostThreadAffinity.PinCurrentThread(processor))
            {
                processor--;
            }

            Assert.True(processor >= 0, "No processor could be pinned.");
            Assert.True(HostThreadAffinity.PinWorker(processor));
            Assert.Equal(ThreadPriority.AboveNormal, Thread.CurrentThread.Priority);
        });
}

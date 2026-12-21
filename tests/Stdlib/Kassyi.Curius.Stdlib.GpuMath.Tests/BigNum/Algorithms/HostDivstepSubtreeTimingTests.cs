#nullable enable

using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Timing of <see cref="HostDivstepSubtree"/> against a stand-in that runs the same leaves and spins the pool for twice
/// the time of the product of each phase, as an upper bound for what the products should cost.
/// </summary>
/// <remarks>
/// <para>
/// The two variants run in alternating blocks on the same processors (the leaf workers and pool threads of one layout),
/// so that a change of the machine's load reaches both. Every timed run starts after a gap during which the caller
/// spins, as the host side of a turn does while the device works. The test prints the median time of a run of each
/// variant, the median of the pair ratios (the k-th run of the subtree block over the k-th run of the stand-in block of
/// the same round), the median ratio per round and the ratio by the order of the blocks. It asserts the route and that
/// the runs happened, not a time: the figure belongs to a measurement on a quiet machine.
/// </para>
/// <para>
/// The counts come from <c>HOST_SUBTREE_TIMING_ROUNDS</c>, <c>HOST_SUBTREE_TIMING_RUNS</c> (rounds of blocks, runs per
/// block) and <c>HOST_SUBTREE_TIMING_GAP_US</c>, with defaults for the measurement (256 pairs, a gap of 400 us).
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HostDivstepSubtreeTimingTests(ITestOutputHelper output)
{
    private const int SubtreeSteps = 1 << 16;
    private const int LeafSteps = 1 << 12;
    private const int DefaultRounds = 16;
    private const int DefaultRuns = 16;
    private const int DefaultGapMicroseconds = 400;
    private const int InputSets = 8;

    // Tiered compilation needs about a second of calls before the hot paths are optimized
    private const int WarmUpMilliseconds = 1200;

    // The time of an IFMA product of 64, 128, 256 and 512 words, in microseconds, from the measurement of the kernel
    private static readonly double[] s_productMicroseconds = [0.77, 1.76, 4.86, 16.07];

    private static int Setting(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value > 0 ? value : fallback;

    private static ulong[] RandomWords(Random random, int words)
    {
        var result = new ulong[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (ulong)random.NextInt64() ^ ((ulong)random.NextInt64() << 1);
        }

        return result;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    [Fact]
    [Category(TestCategory.Benchmark)]
    [Scenario(TestScenario.HappyPath)]
    public void Run_AutoRouteAgainstTheSpinPoolStandIn_ReportsThePairRatio()
    {
        var cpu = HostCpuRecord.Read();
        if (HostProductsTests.LibraryWasBuilt() && cpu.Avx512F && cpu.Avx512Vl && cpu.Avx512Ifma)
        {
            // Where the build made the library and the CPU has IFMA, a silent fall back would time the wrong thing
            Assert.Equal(HostProductRoute.Ifma, HostProducts.Available);
        }

        OnOwnThread(() => Measure(HostProductRoute.Auto));
    }

    [SkippableFact]
    [Category(TestCategory.Benchmark)]
    [Scenario(TestScenario.HappyPath)]
    public void Run_DoubleFmaRouteAgainstTheSpinPoolStandIn_ReportsThePairRatio()
    {
        Skip.IfNot(HostProducts.IsSupported(HostProductRoute.DoubleFma), "The double FMA route needs AVX-512 F.");

        OnOwnThread(() => Measure(HostProductRoute.DoubleFma));
    }

    // The measurement pins its thread to the caller processor; a thread of its own keeps that off the test runner
    private static void OnOwnThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private void Measure(HostProductRoute route)
    {
        var rounds = Setting("HOST_SUBTREE_TIMING_ROUNDS", DefaultRounds);
        var runs = Setting("HOST_SUBTREE_TIMING_RUNS", DefaultRuns);
        var gapTicks = Setting("HOST_SUBTREE_TIMING_GAP_US", DefaultGapMicroseconds) * Stopwatch.Frequency / 1_000_000;
        var layout = HostCoreLayout.Detect();
        var random = new Random(2846);
        var inputs = new (ulong[] F, ulong[] G)[InputSets];
        for (var i = 0; i < inputs.Length; i++)
        {
            var f = RandomWords(random, SubtreeSteps / 64);
            f[0] |= 1;
            inputs[i] = (f, RandomWords(random, SubtreeSteps / 64));
        }

        var windows = new (uint[] F, uint[] G)[64];
        for (var i = 0; i < windows.Length; i++)
        {
            var fw = new uint[LeafSteps / 32];
            var gw = new uint[fw.Length];
            for (var w = 0; w < fw.Length; w++)
            {
                fw[w] = (uint)random.NextInt64();
                gw[w] = (uint)random.NextInt64();
            }

            fw[0] |= 1;
            windows[i] = (fw, gw);
        }

        // The first blocks warm the code up and are not counted
        RunReal(layout, route, inputs, 0, gapTicks, [], WarmUpMilliseconds);
        RunStandIn(layout, windows, 0, gapTicks, [], WarmUpMilliseconds);
        List<long> realTimes = [];
        List<long> standInTimes = [];
        List<double> pairRatios = [];
        List<double> pairRatiosRealFirst = [];
        List<double> pairRatiosStandInFirst = [];
        List<double> roundRatios = [];
        var pinned = 0;
        for (var round = 0; round < rounds; round++)
        {
            var realFirst = round % 2 == 0;
            List<long> real = [];
            List<long> standIn = [];
            for (var block = 0; block < 2; block++)
            {
                if (block == 0 == realFirst)
                {
                    pinned = RunReal(layout, route, inputs, runs, gapTicks, real, 0);
                }
                else
                {
                    RunStandIn(layout, windows, runs, gapTicks, standIn, 0);
                }
            }

            realTimes.AddRange(real);
            standInTimes.AddRange(standIn);
            for (var k = 0; k < runs; k++)
            {
                var ratio = (double)real[k] / standIn[k];
                pairRatios.Add(ratio);
                (realFirst ? pairRatiosRealFirst : pairRatiosStandInFirst).Add(ratio);
            }

            roundRatios.Add(Median(real.ConvertAll(static t => (double)t)) /
                            Median(standIn.ConvertAll(static t => (double)t)));
        }

        var toMicroseconds = 1e6 / Stopwatch.Frequency;
        var realMedian = Median(realTimes.ConvertAll(static t => (double)t)) * toMicroseconds;
        var standInMedian = Median(standInTimes.ConvertAll(static t => (double)t)) * toMicroseconds;
        output.WriteLine(
            $"route {route} (available {HostProducts.Available}), pool {layout.PoolProcessors.Length}, " +
            $"leaf workers {layout.LeafWorkerProcessors.Length}, caller processor {layout.CallerProcessor}, " +
            $"pinned threads of the last subtree block {pinned}");
        output.WriteLine($"rounds {rounds}, runs per block {runs}, gap {gapTicks * toMicroseconds:F0} us");
        output.WriteLine($"subtree median {realMedian:F1} us, stand-in median {standInMedian:F1} us");
        output.WriteLine(
            $"pair ratio subtree / stand-in: median {Median(pairRatios):F3} over {pairRatios.Count} pairs");
        output.WriteLine($"  median of the ratios of the rounds {Median(roundRatios):F3}");
        if (pairRatiosRealFirst.Count > 0 && pairRatiosStandInFirst.Count > 0)
        {
            output.WriteLine(
                $"  subtree block first {Median(pairRatiosRealFirst):F3} ({pairRatiosRealFirst.Count} pairs), " +
                $"stand-in block first {Median(pairRatiosStandInFirst):F3} ({pairRatiosStandInFirst.Count} pairs)");
        }

        Assert.Equal(rounds * runs, realTimes.Count);
        Assert.Equal(rounds * runs, standInTimes.Count);
        Assert.True(realMedian > 0);
    }

    // One block of the real subtree: the thread of the caller is pinned for the block
    private static int RunReal(
        HostCoreLayout layout,
        HostProductRoute route,
        (ulong[] F, ulong[] G)[] inputs,
        int runs,
        long gapTicks,
        List<long> times,
        int warmUpMilliseconds)
    {
        using var subtree = new HostDivstepSubtree(SubtreeSteps, LeafSteps, layout, route);
        PinCaller(layout);
        var warmEnd = Stopwatch.GetTimestamp() + (warmUpMilliseconds * Stopwatch.Frequency / 1000);
        subtree.Run(1, inputs[0].F, inputs[0].G);
        while (Stopwatch.GetTimestamp() < warmEnd)
        {
            subtree.Run(1, inputs[0].F, inputs[0].G);
        }

        for (var run = 0; run < runs; run++)
        {
            var (f, g) = inputs[run % inputs.Length];
            SpinFor(gapTicks);
            var start = Stopwatch.GetTimestamp();
            subtree.Run(1, f, g);
            times.Add(Stopwatch.GetTimestamp() - start);
        }

        return subtree.PinnedThreads;
    }

    // One block of the stand-in: the real leaf, and a pool that spins twice the product time of the level after each
    // child
    private static void RunStandIn(
        HostCoreLayout layout,
        (uint[] F, uint[] G)[] windows,
        int runs,
        long gapTicks,
        List<long> times,
        int warmUpMilliseconds)
    {
        using var leaf = new HostDivstepLeaf(LeafSteps, layout.LeafWorkerProcessors);
        using var pool = new SpinPool(layout.PoolProcessors);
        PinCaller(layout);
        var phaseTicks = new long[s_productMicroseconds.Length];
        for (var k = 0; k < phaseTicks.Length; k++)
        {
            phaseTicks[k] = (long)Math.Round(2 * s_productMicroseconds[k] * Stopwatch.Frequency / 1e6);
        }

        var entry = new uint[(LeafSteps / 32) + 1];
        var leafIndex = 0;
        long delta = 1;

        void Subtree(int log)
        {
            if (log == 12)
            {
                var (f, g) = windows[leafIndex++ & (windows.Length - 1)];
                delta = leaf.Run(delta, f, g, LeafSteps);
                for (var e = 0; e < 4; e++)
                {
                    leaf.CopyEntry(e >> 1, e & 1, entry);
                }

                return;
            }

            Subtree(log - 1);
            pool.Phase(phaseTicks[log - 13]);
            Subtree(log - 1);
            pool.Phase(phaseTicks[log - 13]);
        }

        var warmEnd = Stopwatch.GetTimestamp() + (warmUpMilliseconds * Stopwatch.Frequency / 1000);
        Subtree(16);
        while (Stopwatch.GetTimestamp() < warmEnd)
        {
            delta = 1;
            Subtree(16);
        }

        for (var run = 0; run < runs; run++)
        {
            delta = 1;
            SpinFor(gapTicks);
            var start = Stopwatch.GetTimestamp();
            Subtree(16);
            times.Add(Stopwatch.GetTimestamp() - start);
        }
    }

    private static void SpinFor(long ticks)
    {
        var end = Stopwatch.GetTimestamp() + ticks;
        while (Stopwatch.GetTimestamp() < end)
        {
            Thread.SpinWait(1);
        }
    }

    private static void PinCaller(HostCoreLayout layout)
    {
        if (layout.CallerProcessor >= 0)
        {
            // The block driver owns the caller thread; the test thread stands in for it and keeps its affinity after
            // the block
            _ = HostThreadAffinity.PinCurrentThread(layout.CallerProcessor);
        }
    }

    // Pinned threads that spin for the given time per phase; the caller waits until all of them are done
    private sealed class SpinPool : IDisposable
    {
        private const int Stride = 16;
        private readonly long[] _done;
        private readonly Thread[] _threads;
        private long _generation;
        private long _ticks;
        private volatile bool _stop;

        public SpinPool(int[] processors)
        {
            _done = new long[Math.Max(processors.Length, 1) * Stride];
            _threads = new Thread[processors.Length];
            for (var j = 0; j < processors.Length; j++)
            {
                var index = j;
                var processor = processors[j];
                _threads[j] = new Thread(() => Work(index, processor))
                {
                    IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "SpinPool worker"
                };
                _threads[j].Start();
            }
        }

        public void Phase(long ticks)
        {
            Volatile.Write(ref _ticks, ticks);
            var generation = _generation + 1;
            Volatile.Write(ref _generation, generation);
            for (var j = 0; j < _threads.Length; j++)
            {
                var spinner = new YieldingSpinner();
                while (Volatile.Read(ref _done[j * Stride]) != generation)
                {
                    spinner.SpinOnce();
                }
            }
        }

        public void Dispose()
        {
            _stop = true;
            foreach (var thread in _threads)
            {
                thread.Join();
            }
        }

        private void Work(int index, int processor)
        {
            _ = HostThreadAffinity.PinCurrentThread(processor);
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

                var end = Stopwatch.GetTimestamp() + Volatile.Read(ref _ticks);
                while (Stopwatch.GetTimestamp() < end)
                {
                }

                seen = generation;
                spinner = new YieldingSpinner();
                Volatile.Write(ref _done[index * Stride], generation);
            }
        }
    }
}

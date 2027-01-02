#nullable enable

using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Xunit.Abstractions;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms.DivstepTestData;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The block driver (<see cref="DivstepBlockDriver"/>) in <c>Direct</c> mode: whole blocks of host subtrees and device
/// segments against plain divsteps, the background slot, failures, abort and the threads.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>P-block</b>: <c>M(0, T)</c> and <c>delta_T</c> equal plain divsteps, <c>det = 2^T</c>, every
/// downloaded window equals <c>X(uS, S)</c>.</description></item>
/// <item><description><b>P-range</b>: <c>delta</c> one past each end is rejected without an enqueue and without
/// poisoning; the ends themselves run correctly.</description></item>
/// <item><description><b>P-capture</b>: while the user captures the workspace stream, <c>RunBlock</c> and the
/// constructor are refused without a node in the graph of the user; the driver runs the next block
/// correctly.</description></item>
/// <item><description><b>P-two-blocks</b>: two blocks from different windows in one driver.</description></item>
/// <item><description><b>P-background</b>: a piece behind each turn but the last sees the window of that turn; the event
/// record, the call and the end of each turn come in that order.</description></item>
/// <item><description><b>P-fault</b>: a device fault names the turn and poisons the driver; the next block runs no
/// subtree and enqueues nothing.</description></item>
/// <item><description><b>P-abort</b>: a host failure, a <c>Dispose</c> from another thread and a <c>Dispose</c> from the
/// callback; no pinned buffer is freed while a copy or a subtree runs.</description></item>
/// <item><description><b>P-stuck</b>: a piece that outlasts the abort bound abandons the stream and leaks the pinned
/// buffers.</description></item>
/// <item><description><b>P-slow</b>: work of the caller before the block or a background piece may hold the stream for
/// any time; the block waits and is correct, and a <c>Dispose</c> ends the wait.</description></item>
/// <item><description><b>P-caller</b>, <b>P-context</b>: the calling thread keeps its affinity and priority; the driver
/// thread has the workspace's context current.</description></item>
/// </list>
/// P-fault, P-abort and P-stuck use <c>S = 256 &gt; L = 64</c>: only then does the subtree start tasks and call the
/// <c>TaskStarted</c> hook.
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class DivstepBlockDriverTests(ITestOutputHelper output)
{
    private const int Seed = 3146;
    private const int LeafSteps = 64;
    private static readonly TimeSpan s_watchdog = TimeSpan.FromSeconds(120);
    private static readonly DivstepTreeShape s_small = new(64, 1 << 14, 1 << 7);
    private static readonly DivstepTreeShape s_wide = new(256, 1 << 16, 1 << 9);

    /// <summary>The plain divsteps of one block, subtree by subtree, on <see cref="BigInteger"/>.</summary>
    /// <param name="LowF">The low <c>S</c> bits of <c>f</c> of <c>X(uS, S)</c>, for <c>u</c> from 0 to
    /// <c>T/S - 1</c>.</param>
    /// <param name="LowG">The same for <c>g</c>.</param>
    /// <param name="Block">The entries of <c>M(0, T)</c>.</param>
    /// <param name="Delta">The <c>delta</c> after the block.</param>
    /// <param name="GZeroBeforeTheLastSubtree">Whether <c>g</c> became zero before the last subtree started.</param>
    private sealed record Chain(
        BigInteger[] LowF, BigInteger[] LowG, BigInteger[] Block, long Delta, bool GZeroBeforeTheLastSubtree);

    private static Chain ReferenceChain(DivstepTreeShape shape, long delta, BigInteger f, BigInteger g)
    {
        var s = shape.SubtreeSteps;
        var turns = shape.BlockSteps / s;
        var lowF = new BigInteger[turns];
        var lowG = new BigInteger[turns];
        var block = new[] { BigInteger.One, BigInteger.Zero, BigInteger.Zero, BigInteger.One };
        var gZero = false;
        for (var t = 0; t < turns; t++)
        {
            gZero |= g.IsZero;
            lowF[t] = Mod(f, s);
            lowG[t] = Mod(g, s);
            (delta, var n) = HostDivstepLeafTests.Reference(delta, lowF[t], lowG[t], s);
            (f, g) = (((n[0] * f) + (n[1] * g)) >> s, ((n[2] * f) + (n[3] * g)) >> s);
            block =
            [
                (n[0] * block[0]) + (n[1] * block[2]), (n[0] * block[1]) + (n[1] * block[3]),
                (n[2] * block[0]) + (n[3] * block[2]), (n[2] * block[1]) + (n[3] * block[3]),
            ];
        }

        return new Chain(lowF, lowG, block, delta, gZero);
    }

    /// <summary>The largest <c>delta</c> that <see cref="DivstepBlockDriver.RunBlock"/> accepts.</summary>
    private static long MaxDelta(DivstepTreeShape shape) =>
        (1L << 62) - (shape.SubtreeSteps - LeafSteps) - (shape.BlockSteps - shape.SubtreeSteps);

    /// <summary>A workspace, a tree, a subtree and the driver over them, disposed in reverse order.</summary>
    private sealed class Rig : IDisposable
    {
        public Rig(DivstepTreeShape shape, HostCoreLayout? layout = null, bool isolated = false)
        {
            Workspace = new GpuWorkspace(1 << 24, useIsolatedContext: isolated);
            using var context = Workspace.ActivateContext();
            Tree = new DivstepDeviceTree(Workspace, shape);
            Subtree = new HostDivstepSubtree(
                shape.SubtreeSteps, LeafSteps, layout ?? HostCoreLayout.Unpinned(0, 2), HostProductRoute.Auto)
            {
                TaskStarted = (_, _) => Interlocked.Increment(ref _tasks)
            };
            Driver = new DivstepBlockDriver(Workspace, Tree, Subtree)
            {
                PointReached = (point, _) =>
                {
                    if (point == DivstepDriverPoint.EndSeen)
                    {
                        Interlocked.Increment(ref _ended);
                    }
                }
            };
        }

        private int _tasks;
        private int _ended;

        public GpuWorkspace Workspace { get; }

        public DivstepDeviceTree Tree { get; }

        public HostDivstepSubtree Subtree { get; }

        public DivstepBlockDriver Driver { get; }

        /// <summary>Gets the number of subtree tasks started so far.</summary>
        public int Tasks => Volatile.Read(ref _tasks);

        /// <summary>Gets the number of turns whose end the driver saw so far.</summary>
        public int Ended => Volatile.Read(ref _ended);

        /// <summary>Makes the <c>TaskStarted</c> hook count the task and then run <paramref name="also"/>.</summary>
        public void OnTask(Action also) => Subtree.TaskStarted = (_, _) =>
        {
            Interlocked.Increment(ref _tasks);
            also();
        };

        public void UploadStart(BigInteger f, BigInteger g)
        {
            var levels = Tree.Levels;
            var words = Tree.WindowWords(levels);
            Upload(Tree.Window(levels), [.. ToWords(f, words), .. ToWords(g, words)]);
        }

        public void Dispose()
        {
            Driver.Dispose();
            Subtree.Dispose();
            using (Workspace.ActivateContext())
            {
                Tree.Dispose();
            }

            Workspace.Dispose();
        }
    }

    /// <summary>Runs one block and checks it against plain divsteps; returns the reference chain.</summary>
    private static Chain RunChecked(
        Rig rig, long delta, BigInteger f, BigInteger g, string what, IDivstepBackground? background = null,
        Action? beforeBlock = null)
    {
        var shape = rig.Tree.Shape;
        var s = shape.SubtreeSteps;
        rig.UploadStart(f, g);
        var windows = new List<(int U, BigInteger F, BigInteger G)>();
        rig.Driver.WindowDownloaded = (u, wf, wg) =>
            windows.Add((u, Unsigned(wf.ToArray(), 0, wf.Length), Unsigned(wg.ToArray(), 0, wg.Length)));
        beforeBlock?.Invoke();
        var got = rig.Driver.RunBlock(delta, background);
        rig.Driver.WindowDownloaded = null;
        var chain = ReferenceChain(shape, delta, f, g);

        var turns = shape.BlockSteps / s;
        Assert.True(windows.Count == turns, $"{what}: {windows.Count} windows downloaded, {turns} expected");
        for (var u = 0; u < turns; u++)
        {
            Assert.True(windows[u].U == u, $"{what}: window {u} came as {windows[u].U}");
            Assert.True(windows[u].F == chain.LowF[u] && windows[u].G == chain.LowG[u], $"{what}: X({u}S, S) differs");
        }

        Assert.True(got == chain.Delta, $"{what}: delta {got}, expected {chain.Delta}");
        var matrix = rig.Tree.Matrix(rig.Tree.Levels).ToHostArray();
        var entryWords = rig.Tree.EntryWords(rig.Tree.Levels);
        var entries = new BigInteger[4];
        for (var e = 0; e < 4; e++)
        {
            entries[e] = Signed(matrix, e * entryWords, entryWords);
            Assert.True(chain.Block[e] == entries[e], $"{what}: block matrix entry {e} differs");
        }

        Assert.True(
            (entries[0] * entries[3]) - (entries[1] * entries[2]) == BigInteger.One << shape.BlockSteps,
            $"{what}: det M(0, T) is not 2^T");
        return chain;
    }

    /// <summary>Asserts that both pinned buffers were freed, each while no copy or subtree ran.</summary>
    private static void AssertFreedWhileIdle(List<(string Name, bool Busy)> frees) =>
        Assert.Equal(new List<(string Name, bool Busy)> { ("upload", false), ("download", false) }, frees);

    private static void AssertEnds(Action body)
    {
        Exception? thrown = null;
        var thread = new Thread(() => thrown = Record.Exception(body));
        thread.Start();

        // Longer than a wait inside the body, so that the message of the inner wait is the one reported
        Assert.True(thread.Join(2 * s_watchdog), "The test body did not end in time.");
        if (thrown is not null)
        {
            // Rethrown as it is, so that a skip stays a skip and an assertion keeps its message
            ExceptionDispatchInfo.Capture(thrown).Throw();
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:EnqueueTurn `var destination = t % 2 == 0 ? _tree.Matrix(0) : _tree.RightSubtreeMatrix;` -> `var destination = _tree.Matrix(0);` (upload into Matrix(0) for odd t)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunTurns `WriteTwosComplement(_entry, negative, ...)` -> `WriteTwosComplement(_entry, false, ...)` (the sign dropped)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:WriteTwosComplement `carry = sum >> 32;` -> `carry = 0;` (the carry stops at the low word)
    // input: (64, 2^14, 2^7), all 9 segment shapes; random, negative f, g = 0 from the start and in mid-block, all-ones, delta at both ends, and g = odd * 2^40, whose 40 halvings give the first entry q = -2^40 (low word zero, so the negation carries into the next word)
    [SkippableTheory]
    [InlineData(64, 1 << 14, 1 << 7)]
    [InlineData(256, 1 << 16, 1 << 9)]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_StartStates_EqualPlainDivsteps(int subtreeSteps, int blockSteps, int tiledTopBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var shape = new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits);
        var t = shape.BlockSteps;
        var random = new Random(Seed + subtreeSteps);
        var half = RandomBits(random, (t / 2) - 2) | 1;
        (long Delta, BigInteger F, BigInteger G, string Name)[] states =
        [
            (1, RandomTwosComplement(random, t) | 1, RandomTwosComplement(random, t), "random"),
            (-3, -(RandomBits(random, t - 1) | 1), RandomTwosComplement(random, t), "negative f"),
            (1, RandomTwosComplement(random, t) | 1, BigInteger.Zero, "g = 0"),
            (1, half, half << (t / 2), "g = 0 in mid-block"),
            (1, BigInteger.MinusOne, BigInteger.MinusOne, "all-ones"),
            (-(1L << 62), RandomTwosComplement(random, t) | 1, RandomTwosComplement(random, t), "delta = -2^62"),
            (MaxDelta(shape), RandomTwosComplement(random, t) | 1, RandomTwosComplement(random, t) | 1,
                "delta at the upper end"),
            (1, RandomTwosComplement(random, t) | 1, (RandomBits(random, t - 42) | 1) << 40, "carry across a word"),
        ];

        using var rig = new Rig(shape);
        foreach (var (delta, f, g, name) in states)
        {
            var chain = RunChecked(rig, delta, f, g, $"{shape} {name}");
            if (name == "g = 0 in mid-block")
            {
                Assert.True(chain.GZeroBeforeTheLastSubtree && !g.IsZero, "g does not become zero inside the block");
            }

            output.WriteLine($"P-block {shape} {name}: ok");
        }
    }

    // The chain of subtree matrices is the matrix of plain divsteps over the whole block
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_BlockMatrix_EqualsPlainDivstepsOverTheBlock()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed);
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        using var rig = new Rig(s_small);
        var chain = RunChecked(rig, 1, f, g, "plain block");
        var (delta, expected) = HostDivstepLeafTests.Reference(1, f, g, s_small.BlockSteps);
        Assert.Equal(delta, chain.Delta);
        Assert.Equal(expected, chain.Block);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:DivstepBlockDriver `_maxDelta = (1L << 62) - (shape.SubtreeSteps - subtree.LeafSteps) - (shape.BlockSteps - shape.SubtreeSteps);` -> `_maxDelta = (1L << 62) - (shape.SubtreeSteps - subtree.LeafSteps);` (upper bound without T - S)
    // input: (256, 2^16, 2^9), L = 64; one past each end, then each end
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RunBlock_DeltaOnePastEachEnd_IsRejectedAndTheEndsRun()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 1);
        using var rig = new Rig(s_wide);
        var f = RandomTwosComplement(random, s_wide.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_wide.BlockSteps);
        rig.UploadStart(f, g);
        var max = MaxDelta(s_wide);
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Driver.RunBlock(-(1L << 62) - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Driver.RunBlock(max + 1));
        Assert.Equal(0, rig.Driver.TurnsEnqueued);
        Assert.Equal(0, rig.Tasks);

        RunChecked(rig, -(1L << 62), f, g, "delta = -2^62");
        RunChecked(rig, max, f, g | 1, "delta at the upper end");
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock `ThrowIfCapturing();` removed (refused on the driver thread instead, which poisons the driver)
    // input: (64, 2^14, 2^7); a relaxed capture of the user on the workspace stream around RunBlock and a new driver
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_UserCapturesTheStream_IsRefusedAndTheDriverStaysUsable()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 11);
        using var rig = new Rig(s_small);
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        rig.UploadStart(f, g);

        var nodes = -1;
        using (UserCapture.Record(rig.Workspace, () =>
        {
            Assert.Throws<NotSupportedException>(() => rig.Driver.RunBlock(1));
            Assert.Throws<NotSupportedException>(() => new DivstepBlockDriver(rig.Workspace, rig.Tree, rig.Subtree));
            nodes = UserCapture.State(rig.Workspace.Stream).Nodes;
        }))
        {
            Assert.Equal(0, nodes);
        }

        Assert.Equal(0, rig.Driver.TurnsEnqueued);
        Assert.Equal(0, rig.Tasks);
        RunChecked(rig, 1, f, g, "after the refused capture");
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:DivstepBlockDriver `if (!ReferenceEquals(tree.Workspace, workspace))` -> `if (tree.Workspace is null)` (the graphs capture the other stream and stay empty)
    // input: s_small; a driver over the rig's tree and subtree, given a second workspace
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_TreeOfAnotherWorkspace_IsRefusedAndTheRigStillRuns()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 23);
        using var rig = new Rig(s_small);
        using var other = new GpuWorkspace(1 << 24);

        var refused = Assert.Throws<ArgumentException>(() => new DivstepBlockDriver(other, rig.Tree, rig.Subtree));

        Assert.Equal("tree", refused.ParamName);
        Assert.Equal(0, rig.Tasks);
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        rig.UploadStart(f, g);
        RunChecked(rig, 1, f, g, "after the refused driver");
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock `if (Volatile.Read(ref _waiting) != 0)` -> `if (Volatile.Read(ref _waiting) < 0)` (the second call overwrites the request and the first caller waits forever)
    // input: (256, 2^16, 2^9); a second RunBlock from the test thread while the first product task of a block runs
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_FromASecondThreadDuringABlock_IsRefusedAndTheFirstEnds() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 12);
        using var rig = new Rig(s_wide);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var once = 0;
        rig.OnTask(() =>
        {
            if (Interlocked.Exchange(ref once, 1) == 0)
            {
                started.Set();

                // Keep the first product task running until the test thread made its second call
                release.Wait(s_watchdog);
            }
        });
        var f = RandomTwosComplement(random, s_wide.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_wide.BlockSteps);
        var block = Task.Run(() => RunChecked(rig, 1, f, g, "the first block"));
        Assert.True(started.Wait(s_watchdog), "The first product task did not start.");
        Assert.Throws<InvalidOperationException>(() => rig.Driver.RunBlock(1));
        release.Set();
        Assert.True(block.Wait(s_watchdog), "The first block did not end.");
        RunChecked(rig, -1, f, g, "after the refused call");
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:WaitThroughInterrupts `interrupted = true;` -> `throw;` (the interrupt leaves the wait before the block ended)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock `Thread.CurrentThread.Interrupt();` removed (the interrupt is lost)
    // input: (64, 2^14, 2^7); the caller interrupts itself before RunBlock, so its first wait for the block's end throws at once
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_InterruptPendingAtTheCall_ReturnsTheBlockAndKeepsTheInterrupt() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 25);
        using var rig = new Rig(s_small);
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        rig.UploadStart(f, g);
        Exception? thrown = null;
        var got = 0L;
        var endedAtReturn = -1;
        var kept = false;
        var caller = new Thread(() =>
        {
            thrown = Record.Exception(() =>
            {
                Thread.CurrentThread.Interrupt();
                got = rig.Driver.RunBlock(1);
                endedAtReturn = rig.Ended;
                kept = NextWaitIsInterrupted();
            });
        });
        caller.Start();
        Assert.True(caller.Join(s_watchdog), "The interrupted caller did not end.");

        Assert.Null(thrown);
        Assert.Equal(s_small.BlockSteps / s_small.SubtreeSteps, endedAtReturn);
        Assert.Equal(ReferenceChain(rig.Tree.Shape, 1, f, g).Delta, got);
        Assert.True(kept, "The interrupt was lost.");
        RunChecked(rig, -1, f, g, "after the interrupted call");
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:WaitThroughInterrupts `interrupted = true;` -> `throw;` (the interrupt leaves the wait: the caller leaves before its block ended)
    // input: (256, 2^16, 2^9); Thread.Interrupt of the caller while it waits and the first product task of its block is held
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_CallerInterruptedDuringABlock_ReturnsAfterTheBlockAndKeepsTheInterrupt() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 24);
        using var rig = new Rig(s_wide);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var once = 0;
        rig.OnTask(() =>
        {
            if (Interlocked.Exchange(ref once, 1) == 0)
            {
                started.Set();

                // Keep the block running until the caller was interrupted in its wait
                release.Wait(s_watchdog);
            }
        });
        var f = RandomTwosComplement(random, s_wide.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_wide.BlockSteps);
        rig.UploadStart(f, g);
        Exception? thrown = null;
        var got = 0L;
        var endedAtReturn = -1;
        var kept = false;
        var caller = new Thread(() =>
        {
            thrown = Record.Exception(() =>
            {
                got = rig.Driver.RunBlock(1);
                endedAtReturn = rig.Ended;
                kept = NextWaitIsInterrupted();
            });
        });
        caller.Start();
        try
        {
            Assert.True(started.Wait(s_watchdog), "The first product task did not start.");

            // The block was handed over, so the only wait left in RunBlock is the one for its end
            Assert.True(
                SpinWait.SpinUntil(() => (caller.ThreadState & ThreadState.WaitSleepJoin) != 0, s_watchdog),
                "The caller did not wait for its block.");
            caller.Interrupt();
        }
        finally
        {
            // Also after a failed assertion, so that the held task does not keep the block running
            release.Set();
        }

        Assert.True(caller.Join(s_watchdog), "The interrupted caller did not end.");

        Assert.Null(thrown);
        Assert.Equal(s_wide.BlockSteps / s_wide.SubtreeSteps, endedAtReturn);
        Assert.Equal(ReferenceChain(rig.Tree.Shape, 1, f, g).Delta, got);
        Assert.True(kept, "The interrupt was lost.");
        RunChecked(rig, -1, f, g, "after the interrupted block");
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock `interrupted = EnterThroughInterrupts(_handOver);` -> `Monitor.Enter(_handOver); interrupted = false;` (the interrupt leaves RunBlock while it waits for the hand-over)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:EnterThroughInterrupts(object) `interrupted = true;` -> `throw;` (the same, through the helper)
    // input: (64, 2^14, 2^7); the test holds the hand-over monitor, and the caller interrupts itself before RunBlock, so
    // its wait for the monitor throws at once
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_InterruptPendingWhileTheHandOverIsHeld_RunsTheBlockAndKeepsTheInterrupt() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 27);
        using var rig = new Rig(s_small);
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        rig.UploadStart(f, g);
        Exception? thrown = null;
        var got = 0L;
        var endedAtReturn = -1;
        var kept = false;
        var caller = new Thread(() =>
        {
            thrown = Record.Exception(() =>
            {
                Thread.CurrentThread.Interrupt();
                got = rig.Driver.RunBlock(1);
                endedAtReturn = rig.Ended;
                kept = NextWaitIsInterrupted();
            });
        });
        Monitor.Enter(rig.Driver.HandOverMonitor);
        try
        {
            caller.Start();

            // Nothing else in RunBlock waits before the hand-over: a wait seen now is the one for the monitor, taken again
            // after the pending interrupt threw
            Assert.True(
                SpinWait.SpinUntil(
                    () => (caller.ThreadState & ThreadState.WaitSleepJoin) != 0 || !caller.IsAlive, s_watchdog),
                "The caller neither waited for the hand-over nor ended.");
        }
        finally
        {
            Monitor.Exit(rig.Driver.HandOverMonitor);
        }

        Assert.True(caller.Join(s_watchdog), "The interrupted caller did not end.");

        Assert.Null(thrown);
        Assert.Equal(s_small.BlockSteps / s_small.SubtreeSteps, endedAtReturn);
        Assert.Equal(ReferenceChain(rig.Tree.Shape, 1, f, g).Delta, got);
        Assert.True(kept, "The interrupt was lost.");
        RunChecked(rig, -1, f, g, "after the interrupted hand-over");
    });

    /// <summary>Gets whether a blocking wait of the calling thread throws at once: an interrupt was set on it.</summary>
    private static bool NextWaitIsInterrupted()
    {
        try
        {
            Thread.Sleep(s_watchdog);
            return false;
        }
        catch (ThreadInterruptedException)
        {
            return true;
        }
    }

    // input: (64, 2^14, 2^7); the second window's low S bits differ from the first's
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_TwoBlocksFromDifferentWindows_AreBothCorrect()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 2);
        using var rig = new Rig(s_small);
        var f1 = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g1 = RandomTwosComplement(random, s_small.BlockSteps);
        var f2 = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g2 = RandomTwosComplement(random, s_small.BlockSteps);
        Assert.NotEqual(Mod(f1, s_small.SubtreeSteps), Mod(f2, s_small.SubtreeSteps));
        var first = RunChecked(rig, 1, f1, g1, "first block");
        RunChecked(rig, first.Delta, f2, g2, "second block");
    }

    private enum Step
    {
        EventRecorded,
        EnqueueAfter,
        EndSeen,
    }

    /// <summary>A piece that copies the low 64-bit word of <c>f</c> in <c>Window(nu_t)</c> into slot <c>t</c>.</summary>
    private sealed class CopyLowWordBackground(Rig rig, GpuBigUInt slots, List<(Step Step, int Turn)> sequence)
        : IDivstepBackground
    {
        public void EnqueueAfter(int turn)
        {
            sequence.Add((Step.EnqueueAfter, turn));
            var nu = TrailingZeros(turn + 1);
            DivstepBlockDriverTestKernels.LaunchCopyLowWordKernelPtr(
                rig.Tree.Window(nu).ToProxy(), slots.ToProxy(), turn, gridDimX: 1, blockDimX: 32,
                hStream: rig.Workspace.Stream);
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunTurns `if (background is not null && t < _turns - 1)` -> `if (background is not null && t > 0 && t < _turns - 1)` (skipped at turn 0)
    // mutant: same line -> `if (background is not null)` (called at turn 255)
    // mutant: the call moved before EnqueueTurn (the slots hold the previous values)
    // mutant: the call moved into EnqueueTurn after the graph, before the download and the event record (the order)
    // mutant: the call moved after the wait (the order)
    // input: (64, 2^14, 2^7), windows zeroed first; the low word of every turn differs from the one its window held before
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_BackgroundBehindEachTurn_SeesTheWindowOfThatTurn()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 3);
        var shape = s_small;
        var turns = shape.BlockSteps / shape.SubtreeSteps;
        using var rig = new Rig(shape);
        for (var level = 0; level < rig.Tree.Levels; level++)
        {
            Upload(rig.Tree.Window(level), new uint[rig.Tree.Window(level).NumWords]);
        }

        using var slots = new GpuBigUInt(rig.Workspace, 2 * turns);
        Upload(slots, Enumerable.Repeat(0xA5A5A5A5u, 2 * turns).ToArray());
        var sequence = new List<(Step Step, int Turn)>();
        rig.Driver.PointReached = (point, turn) =>
            sequence.Add((point == DivstepDriverPoint.EventRecorded ? Step.EventRecorded : Step.EndSeen, turn));
        var f = RandomTwosComplement(random, shape.BlockSteps) | 1;
        var g = RandomTwosComplement(random, shape.BlockSteps);
        var chain = RunChecked(rig, 1, f, g, "background", new CopyLowWordBackground(rig, slots, sequence));

        var low = slots.ToHostArray();
        var word = BigInteger.One << 64;
        for (var t = 0; t < turns - 1; t++)
        {
            var u = t + 1;
            var nu = TrailingZeros(u);
            var expected = chain.LowF[u] % word;
            var before = u - (2 << nu) > 0 ? chain.LowF[u - (2 << nu)] % word : BigInteger.Zero;
            Assert.True(expected != before, $"turn {t}: the reference word equals the one its window held before");
            Assert.True(Unsigned(low, 2 * t, 2) == expected, $"turn {t}: the piece saw another window");
        }

        Assert.True(low[2 * (turns - 1)] == 0xA5A5A5A5u && low[(2 * turns) - 1] == 0xA5A5A5A5u, "slot 255 was written");

        var order = new List<(Step Step, int Turn)>();
        for (var t = 0; t < turns; t++)
        {
            order.Add((Step.EventRecorded, t));
            if (t < turns - 1)
            {
                order.Add((Step.EnqueueAfter, t));
            }

            order.Add((Step.EndSeen, t));
        }

        Assert.Equal(order, sequence);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunTurns `if (download[2 * _windowWords] != 0)` -> `if (false)` (fault word not read)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock the poison check removed
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock the poison check moved after the range check
    // input: (256, 2^16, 2^9); top word 2 in the upload of turn 5; SourceLevel = Levels + 1 at turn 3 (nu = 2)
    [SkippableTheory]
    [InlineData(5, false)]
    [InlineData(3, true)]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_DeviceFault_NamesTheTurnAndPoisonsTheDriver(int turn, bool descriptor)
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 4);
        using var rig = new Rig(s_wide);
        var entryWords = rig.Tree.EntryWords(0);
        var levels = rig.Tree.Levels;
        rig.Driver.UploadWritten = (t, upload) =>
        {
            if (t != turn)
            {
                return;
            }

            if (descriptor)
            {
                upload[0] = (uint)(levels + 1);
            }
            else
            {
                upload[entryWords] = 2;
            }
        };
        rig.UploadStart(
            RandomTwosComplement(random, s_wide.BlockSteps) | 1, RandomTwosComplement(random, s_wide.BlockSteps));
        var fault = Assert.Throws<InvalidOperationException>(() => rig.Driver.RunBlock(1));
        Assert.Contains($"turn {turn} (", fault.Message);
        Assert.True(rig.Tasks > 0, "The first block called no TaskStarted hook.");

        var tasks = rig.Tasks;
        var enqueued = rig.Driver.TurnsEnqueued;
        foreach (var delta in new[] { 1L, long.MaxValue })
        {
            var poisoned = Assert.Throws<InvalidOperationException>(() => rig.Driver.RunBlock(delta));
            Assert.Contains("poisoned", poisoned.Message);
            Assert.Same(fault, poisoned.InnerException);
        }

        Assert.Equal(tasks, rig.Tasks);
        Assert.Equal(enqueued, rig.Driver.TurnsEnqueued);
    }

    // input: (256, 2^16, 2^9); a task of the subtree fails at turn 3
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_SubtreeFailsAtTurn3_ThrowsAndFreesNothingWhileBusy() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 5);
        using var rig = new Rig(s_wide);
        var frees = new List<(string Name, bool Busy)>();
        rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
        rig.OnTask(() =>
        {
            if (rig.Ended == 3)
            {
                throw new IOException("Injected task failure.");
            }
        });
        rig.UploadStart(
            RandomTwosComplement(random, s_wide.BlockSteps) | 1, RandomTwosComplement(random, s_wide.BlockSteps));
        var thrown = Assert.Throws<InvalidOperationException>(() => rig.Driver.RunBlock(1));
        Assert.Equal(3, rig.Ended);
        Assert.Equal(3, rig.Driver.TurnsEnqueued);
        output.WriteLine($"P-abort task failure: {thrown.Message}");

        rig.Driver.Dispose();
        AssertFreedWhileIdle(frees);
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:StopAndRelease `thread.Join();` removed (the loop breaks at once: Dispose returns while the driver thread still runs)
    // input: (256, 2^16, 2^9); Dispose from the test thread while the subtree of turn 7 runs
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_FromAnotherThreadDuringABlock_EndsTheBlockWithObjectDisposed() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 6);
        using var rig = new Rig(s_wide);
        var frees = new List<(string Name, bool Busy)>();
        rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
        using var signalled = new ManualResetEventSlim();
        var once = 0;
        rig.OnTask(() =>
        {
            if (rig.Ended == 7 && Interlocked.Exchange(ref once, 1) == 0)
            {
                signalled.Set();

                // Keep the subtree running while the test thread disposes
                Thread.Sleep(200);
            }
        });
        rig.UploadStart(
            RandomTwosComplement(random, s_wide.BlockSteps) | 1, RandomTwosComplement(random, s_wide.BlockSteps));
        // The driver thread stays alive a while after it released the caller, so a Dispose that does not join it
        // returns while it still runs
        rig.Driver.BlockEnded = () => Thread.Sleep(200);
        var block = Task.Run(() => rig.Driver.RunBlock(1));
        Assert.True(signalled.Wait(s_watchdog), "The subtree of turn 7 did not start.");
        rig.Driver.Dispose();
        Assert.True(rig.Driver.ThreadEnded, "Dispose returned before the driver thread ended.");
        var thrown = Assert.ThrowsAny<Exception>(() => block.Wait(s_watchdog));
        Assert.IsType<ObjectDisposedException>(Assert.IsType<AggregateException>(thrown).InnerException);
        AssertFreedWhileIdle(frees);
        Assert.Throws<ObjectDisposedException>(() => rig.Driver.RunBlock(1));
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:StopAndRelease `interrupted = true;` -> `throw;` (the interrupt leaves the join: nothing is freed, and a second Dispose returns at once)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Dispose `Thread.CurrentThread.Interrupt();` removed (the interrupt is lost)
    // input: (256, 2^16, 2^9); the disposing thread interrupts itself first, while the first product task of the block is held
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_InterruptPendingDuringABlock_FreesAfterTheThreadEndedAndKeepsTheInterrupt() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 26);
        using var rig = new Rig(s_wide);
        var frees = new List<(string Name, bool Busy)>();
        rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var once = 0;
        rig.OnTask(() =>
        {
            if (Interlocked.Exchange(ref once, 1) == 0)
            {
                started.Set();

                // Keep the block running until the disposing thread waits in its join
                release.Wait(s_watchdog);
            }
        });
        rig.UploadStart(
            RandomTwosComplement(random, s_wide.BlockSteps) | 1, RandomTwosComplement(random, s_wide.BlockSteps));
        var block = Task.Run(() => rig.Driver.RunBlock(1));
        Exception? thrown = null;
        var kept = false;
        var threadEnded = false;
        var disposer = new Thread(() =>
        {
            thrown = Record.Exception(() =>
            {
                Thread.CurrentThread.Interrupt();
                rig.Driver.Dispose();
                threadEnded = rig.Driver.ThreadEnded;
                kept = NextWaitIsInterrupted();
            });
        });
        try
        {
            Assert.True(started.Wait(s_watchdog), "The first product task did not start.");
            disposer.Start();

            // The pending interrupt throws at the first wait, the join; a wait seen now is the join taken again
            Assert.True(
                SpinWait.SpinUntil(
                    () => (disposer.ThreadState & ThreadState.WaitSleepJoin) != 0 || !disposer.IsAlive, s_watchdog),
                "The disposing thread neither waited nor ended.");
        }
        finally
        {
            // Also after a failed assertion, so that the held task does not keep the block running
            release.Set();
        }

        Assert.True(disposer.Join(s_watchdog), "The disposing thread did not end.");
        var blockFailure = Assert.ThrowsAny<Exception>(() => block.Wait(s_watchdog));

        Assert.Null(thrown);
        Assert.True(threadEnded, "Dispose returned before the driver thread ended.");
        Assert.True(kept, "The interrupt was lost.");
        AssertFreedWhileIdle(frees);
        Assert.IsType<ObjectDisposedException>(Assert.IsType<AggregateException>(blockFailure).InnerException);
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:StopAndRelease `interrupted |= EnterThroughInterrupts(_handOver);` -> `Monitor.Enter(_handOver);` (the interrupt leaves Dispose after it marked the driver disposed: nothing is freed, and a second Dispose returns at once)
    // input: (64, 2^14, 2^7), between blocks; the test holds the hand-over monitor, and the disposing thread interrupts
    // itself first
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_InterruptPendingWhileTheHandOverIsHeld_FreesAfterTheThreadEndedAndKeepsTheInterrupt() =>
        AssertEnds(() =>
        {
            CudaCapability.EnsureGpuAvailable();
            using var rig = new Rig(s_small);
            var frees = new List<(string Name, bool Busy)>();
            rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
            Exception? thrown = null;
            var kept = false;
            var threadEnded = false;
            var disposer = new Thread(() =>
            {
                thrown = Record.Exception(() =>
                {
                    Thread.CurrentThread.Interrupt();
                    rig.Driver.Dispose();
                    threadEnded = rig.Driver.ThreadEnded;
                    kept = NextWaitIsInterrupted();
                });
            });
            Monitor.Enter(rig.Driver.HandOverMonitor);
            try
            {
                disposer.Start();

                // Both gates are free, so a wait seen now is the one for the monitor, taken again after the pending
                // interrupt threw
                Assert.True(
                    SpinWait.SpinUntil(
                        () => (disposer.ThreadState & ThreadState.WaitSleepJoin) != 0 || !disposer.IsAlive, s_watchdog),
                    "The disposing thread neither waited for the hand-over nor ended.");
            }
            finally
            {
                Monitor.Exit(rig.Driver.HandOverMonitor);
            }

            Assert.True(disposer.Join(s_watchdog), "The disposing thread did not end.");

            Assert.Null(thrown);
            Assert.True(threadEnded, "Dispose returned before the driver thread ended.");
            Assert.True(kept, "The interrupt was lost.");
            Assert.NotEmpty(frees);
            AssertFreedWhileIdle(frees);
            Assert.Throws<ObjectDisposedException>(() => rig.Driver.RunBlock(1));
        });

    /// <summary>A piece that disposes the driver from its own thread at one turn and keeps what it threw.</summary>
    private sealed class DisposingBackground(int turn) : IDivstepBackground
    {
        public DivstepBlockDriver? Driver { get; set; }

        public Exception? Thrown { get; private set; }

        public void EnqueueAfter(int t)
        {
            if (t == turn && Driver is { } driver)
            {
                Thrown = Record.Exception(driver.Dispose);
            }
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Dispose the thread check moved after `_disposed = 1;` (the later Dispose frees nothing)
    // input: (64, 2^14, 2^7); Dispose from the callback of turn 10, then from the test thread
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_FromTheCallback_ThrowsAndTheLaterDisposeFrees() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 7);
        using var rig = new Rig(s_small);
        var frees = new List<(string Name, bool Busy)>();
        rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
        var background = new DisposingBackground(10) { Driver = rig.Driver };
        RunChecked(
            rig,
            1,
            RandomTwosComplement(random, s_small.BlockSteps) | 1,
            RandomTwosComplement(random, s_small.BlockSteps),
            "callback dispose", background);
        Assert.IsType<InvalidOperationException>(background.Thrown);
        Assert.Empty(frees);

        rig.Driver.Dispose();
        AssertFreedWhileIdle(frees);
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:ReleaseResources `Attempt(ref first, () => FreePinned(ref _upload, "upload"));` -> `FreePinned(ref _upload, "upload");` (its failure stops the download free)
    // input: s_small; no block, a free hook that throws for the upload buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_FirstFreeFails_TriesTheRestAndThrowsThatFailure()
    {
        CudaCapability.EnsureGpuAvailable();
        using var rig = new Rig(s_small);
        var frees = new List<string>();
        var failure = new InvalidOperationException("upload free failed");
        rig.Driver.PinnedFreeTaken = (name, _) =>
        {
            frees.Add(name);
            if (name == "upload")
            {
                throw failure;
            }
        };

        var thrown = Assert.Throws<InvalidOperationException>(rig.Driver.Dispose);

        Assert.Same(failure, thrown);
        Assert.Equal(["upload", "download"], frees);
        using (rig.Workspace.ActivateContext())
        {
            // The upload buffer the hook refused is still the driver's; free it for real
            rig.Driver.FreeAbandonedBuffers();
        }
    }

    /// <summary>A piece behind one turn that spins on a mapped flag.</summary>
    private sealed class SpinBackground(Rig rig, IntPtr signal, int turn) : IDivstepBackground
    {
        public void EnqueueAfter(int t)
        {
            if (t == turn)
            {
                // About 0.5 s at 2 GHz: above the 50 ms abort bound, far below the 2 s TDR
                DivstepBlockDriverTestKernels.LaunchSpinKernelPtr(
                    new CuriusArrayProxy { Data = signal, Length = 2 }, 1_000_000_000UL, gridDimX: 1, blockDimX: 32,
                    hStream: rig.Workspace.Stream);
            }
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Abandon `Volatile.Write(ref _abandoned, 1);` removed (StreamAbandoned not set)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:AbortPath `var recorded = CudaDriverApi.cuEventRecord(_abortEvent, stream);` -> `var recorded = CUresult.CudaSuccess;` together with `var result = RelaxedDriverCalls.EventQuery(_abortEvent);` -> `var result = RelaxedDriverCalls.EventQuery(_turnEvent);` (polls the event of the last turn)
    // input: (256, 2^16, 2^9); H_5 fails while the piece behind turn 4 spins; abort bound 50 ms
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void RunBlock_PieceOutlastsTheAbortBound_AbandonsTheStreamAndLeaks() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 8);
        using var rig = new Rig(s_wide);
        IntPtr host;
        IntPtr device;
        using (rig.Workspace.ActivateContext())
        {
            CudaException.ThrowIfError(CudaDriverApi.cuMemHostAlloc(
                out host, 8, CudaDriverApi.MemHostAllocPortable | CudaDriverApi.MemHostAllocDeviceMap));
            CudaException.ThrowIfError(CudaDriverApi.cuMemHostGetDevicePointer(out device, host, 0));
        }

        Marshal.WriteInt32(host, 0, 0);
        Marshal.WriteInt32(host, 4, 0);
        try
        {
            var frees = new List<(string Name, bool Busy)>();
            rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
            rig.Driver.AbortBound = TimeSpan.FromMilliseconds(50);
            rig.OnTask(() =>
            {
                if (rig.Ended == 5)
                {
                    throw new IOException("Injected task failure.");
                }
            });
            rig.UploadStart(
            RandomTwosComplement(random, s_wide.BlockSteps) | 1, RandomTwosComplement(random, s_wide.BlockSteps));
            var thrown = Assert.Throws<InvalidOperationException>(
                () => rig.Driver.RunBlock(1, new SpinBackground(rig, device, 4)));
            Assert.True(Marshal.ReadInt32(host, 4) == 1, "The piece was not running when the block threw.");
            Assert.Contains("abandoned", thrown.Message);
            Assert.True(rig.Driver.StreamAbandoned);
            Assert.Empty(frees);
            rig.Driver.Dispose();
            Assert.Empty(frees);
        }
        finally
        {
            Marshal.WriteInt32(host, 0, 1);
            using (rig.Workspace.ActivateContext())
            {
                CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(rig.Workspace.Stream));
                rig.Driver.FreeAbandonedBuffers();
                CudaException.ThrowIfError(CudaDriverApi.cuMemFreeHost(host));
            }
        }
    });

    /// <summary>A piece behind one turn that holds the stream until the test opens the gate.</summary>
    private sealed class GateBackground(Rig rig, CudaStreamGate gate, int turn) : IDivstepBackground
    {
        public void EnqueueAfter(int t)
        {
            if (t == turn)
            {
                gate.Enqueue(rig.Workspace.Stream);
            }
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Wait throws a TimeoutException 3 s after the call
    // input: (64, 2^14, 2^7); a closed gate on the stream before the block (-1) or behind turn 4, held for 4 s from just before the wait behind it
    [SkippableTheory]
    [InlineData(-1)]
    [InlineData(4)]
    [Scenario(TestScenario.Boundary)]
    public void RunBlock_StreamHeldByOtherWork_WaitsAndIsCorrect(int heldTurn) => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 13);
        using var rig = new Rig(s_small);
        using var gate = new CudaStreamGate();
        using var waiting = new ManualResetEventSlim();

        // A failed block is reported while the gate is still closed, and not after the default bound of 3 s
        rig.Driver.AbortBound = TimeSpan.FromMilliseconds(50);
        Action? beforeBlock = null;
        IDivstepBackground? background = null;
        if (heldTurn < 0)
        {
            beforeBlock = () => gate.Enqueue(rig.Workspace.Stream);
            rig.Driver.ContextAtFirstEnqueue = _ => waiting.Set();
        }
        else
        {
            background = new GateBackground(rig, gate, heldTurn);
            rig.Driver.PointReached = (point, turn) =>
            {
                if (point == DivstepDriverPoint.EventRecorded && turn == heldTurn + 1)
                {
                    waiting.Set();
                }
            };
        }

        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        var block = Task.Run(() => RunChecked(rig, 1, f, g, "held stream", background, beforeBlock));
        Assert.True(waiting.Wait(s_watchdog), "The driver did not reach the wait behind the gate.");

        // The block cannot end while the gate is closed, however slow the machine is; a time limit in the driver would
        // make this wait throw
        Assert.False(block.Wait(TimeSpan.FromSeconds(4)), "The block ended while the gate was closed.");
        gate.Open();
        Assert.True(block.Wait(s_watchdog), "The block did not end after the gate opened.");
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Wait `ThrowIfAborting();` removed (Dispose waits for the held stream)
    // input: (64, 2^14, 2^7); a closed gate on the stream before the block, Dispose while the driver waits behind it; abort bound 50 ms
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_WhileTheStreamIsHeld_EndsTheWait() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 14);
        using var rig = new Rig(s_small);
        using var gate = new CudaStreamGate();
        using var waiting = new ManualResetEventSlim();
        var frees = new List<(string Name, bool Busy)>();
        rig.Driver.PinnedFreeTaken = (name, busy) => frees.Add((name, busy));
        rig.Driver.AbortBound = TimeSpan.FromMilliseconds(50);
        rig.Driver.ContextAtFirstEnqueue = _ => waiting.Set();
        rig.UploadStart(
            RandomTwosComplement(random, s_small.BlockSteps) | 1, RandomTwosComplement(random, s_small.BlockSteps));
        gate.Enqueue(rig.Workspace.Stream);
        var block = Task.Run(() => rig.Driver.RunBlock(1));
        Assert.True(waiting.Wait(s_watchdog), "The driver did not reach the wait behind the gate.");
        var dispose = Task.Run(rig.Driver.Dispose);
        try
        {
            Assert.True(dispose.Wait(s_watchdog), "Dispose waited for the held stream.");
            var thrown = Assert.ThrowsAny<Exception>(() => block.Wait(s_watchdog));
            Assert.IsType<ObjectDisposedException>(Assert.IsType<AggregateException>(thrown).InnerException);
            Assert.True(rig.Driver.StreamAbandoned);
            Assert.Empty(frees);
        }
        finally
        {
            gate.Open();
            if (dispose.Wait(s_watchdog))
            {
                using (rig.Workspace.ActivateContext())
                {
                    CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(rig.Workspace.Stream));
                    rig.Driver.FreeAbandonedBuffers();
                }
            }
        }
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Serve returns after `BlockEnded?.Invoke();` when the abort flag is set (the accepted block is never taken)
    // input: (64, 2^14, 2^7); the driver thread held right after the first block, then a second RunBlock, then a Dispose
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_AfterABlockWasHandedOver_ReleasesItsCaller() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 15);
        using var rig = new Rig(s_small);
        using var release = new ManualResetEventSlim();
        rig.Driver.BlockEnded = () => release.Wait(s_watchdog);
        rig.UploadStart(
            RandomTwosComplement(random, s_small.BlockSteps) | 1, RandomTwosComplement(random, s_small.BlockSteps));
        rig.Driver.RunBlock(1);
        var enqueued = rig.Driver.TurnsEnqueued;
        var block = Task.Run(() => rig.Driver.RunBlock(1));
        Assert.True(
            SpinWait.SpinUntil(() => rig.Driver.HasRequest, s_watchdog), "The second block was not handed over.");
        var dispose = Task.Run(rig.Driver.Dispose);
        Assert.True(SpinWait.SpinUntil(() => rig.Driver.IsAborting, s_watchdog), "Dispose did not start.");
        release.Set();
        var thrown = Assert.ThrowsAny<Exception>(
            () => Assert.True(block.Wait(s_watchdog), "The second block did not end."));
        Assert.IsType<ObjectDisposedException>(Assert.IsType<AggregateException>(thrown).InnerException);
        Assert.True(dispose.Wait(s_watchdog), "Dispose did not end.");
        Assert.Equal(enqueued, rig.Driver.TurnsEnqueued);
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:Dispose `lock (_disposeGate)` -> `lock (new Lock())` (the second Dispose returns before the first freed anything)
    // input: (64, 2^14, 2^7); a second Dispose from another thread while the first frees its first pinned buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_DuringAnotherDispose_ReturnsAfterTheFirstEnded() => AssertEnds(() =>
    {
        CudaCapability.EnsureGpuAvailable();
        using var rig = new Rig(s_small);
        Task? second = null;
        var returnedEarly = false;
        rig.Driver.PinnedFreeTaken = (_, _) =>
        {
            if (second is null)
            {
                // The first Dispose waits in here, so the second cannot return in this time, however slow the machine is
                second = Task.Run(rig.Driver.Dispose);
                returnedEarly = second.Wait(TimeSpan.FromSeconds(1));
            }
        };
        rig.Driver.Dispose();
        Assert.NotNull(second);
        Assert.False(returnedEarly, "The second Dispose returned while the first was still freeing.");
        Assert.True(second.Wait(s_watchdog), "The second Dispose did not end.");
    });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:EnterThroughInterrupts(Lock) `interrupted = true;` -> `throw;` (the interrupt leaves the second Dispose before the first ended)
    // input: (64, 2^14, 2^7); a second Dispose, on a thread that interrupted itself, while the first frees its first
    // pinned buffer
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Dispose_InterruptPendingDuringAnotherDispose_ReturnsAfterTheFirstEndedAndKeepsTheInterrupt() =>
        AssertEnds(() =>
        {
            CudaCapability.EnsureGpuAvailable();
            using var rig = new Rig(s_small);
            Thread? second = null;
            Exception? thrown = null;
            var kept = false;
            var firstEnded = 0;
            var endedBeforeSecond = false;
            rig.Driver.PinnedFreeTaken = (_, _) =>
            {
                if (second is not null)
                {
                    return;
                }

                second = new Thread(() =>
                {
                    thrown = Record.Exception(() =>
                    {
                        Thread.CurrentThread.Interrupt();
                        rig.Driver.Dispose();
                        endedBeforeSecond = Volatile.Read(ref firstEnded) != 0;
                        kept = NextWaitIsInterrupted();
                    });
                });
                second.Start();

                // The first Dispose waits in here until the second waits for the gate, after its pending interrupt threw
                Assert.True(
                    SpinWait.SpinUntil(
                        () => (second.ThreadState & ThreadState.WaitSleepJoin) != 0 || !second.IsAlive, s_watchdog),
                    "The second Dispose neither waited nor ended.");
            };
            rig.Driver.Dispose();
            Volatile.Write(ref firstEnded, 1);
            Assert.NotNull(second);
            Assert.True(second.Join(s_watchdog), "The second Dispose did not end.");

            Assert.Null(thrown);
            Assert.True(endedBeforeSecond, "The second Dispose returned before the first ended.");
            Assert.True(kept, "The interrupt was lost.");
        });

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:RunBlock the turns run on the calling thread (RunTurns called directly)
    // input: a layout with a caller processor; the calling thread pinned to another processor at BelowNormal
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_PinnedCallerAtBelowNormal_KeepsItsAffinityAndPriority()
    {
        CudaCapability.EnsureGpuAvailable();
        Skip.IfNot(HostThreadAffinity.TryGetProcessMask(out var mask) && BitOperations.PopCount(mask) >= 2,
            "Two processors are needed.");
        var callerProcessor = BitOperations.TrailingZeroCount(mask);
        var own = 63 - BitOperations.LeadingZeroCount(mask);
        var random = new Random(Seed + 9);
        AssertEnds(() =>
        {
            Assert.True(HostThreadAffinity.PinCurrentThread(own));
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            using var rig = new Rig(s_small, new HostCoreLayout(callerProcessor, [], [-1, -1]));
            RunChecked(
                rig, 1, RandomTwosComplement(random, s_small.BlockSteps) | 1,
                RandomTwosComplement(random, s_small.BlockSteps), "pinned caller");
            Assert.Equal(ThreadPriority.BelowNormal, Thread.CurrentThread.Priority);
            for (var i = 0; i < 100; i++)
            {
                Assert.Equal(own, Thread.GetCurrentProcessorId() % 64);
                Thread.Yield();
            }
        });
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockDriver.cs:DriverMain `context = _workspace.ActivateContext();` -> `context = null;`
    // input: an isolated workspace; RunBlock from a thread that never activated the context
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RunBlock_IsolatedWorkspace_RunsWithItsContextCurrent()
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(Seed + 10);
        using var rig = new Rig(s_small, isolated: true);
        var observed = IntPtr.Zero;
        rig.Driver.ContextAtFirstEnqueue = context => observed = context;
        var f = RandomTwosComplement(random, s_small.BlockSteps) | 1;
        var g = RandomTwosComplement(random, s_small.BlockSteps);
        using (rig.Workspace.ActivateContext())
        {
            rig.UploadStart(f, g);
        }

        AssertEnds(() =>
        {
            var chain = ReferenceChain(s_small, 1, f, g);
            Assert.Equal(chain.Delta, rig.Driver.RunBlock(1));
        });
        Assert.Equal(rig.Workspace.IsolatedContext.Handle, observed);
        using (rig.Workspace.ActivateContext())
        {
            var matrix = rig.Tree.Matrix(rig.Tree.Levels).ToHostArray();
            var entryWords = rig.Tree.EntryWords(rig.Tree.Levels);
            var expected = ReferenceChain(s_small, 1, f, g).Block;
            for (var e = 0; e < 4; e++)
            {
                Assert.Equal(expected[e], Signed(matrix, e * entryWords, entryWords));
            }
        }

        output.WriteLine("P-context: ok");
    }
}

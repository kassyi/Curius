#nullable enable

using System.Diagnostics;
using System.Globalization;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Timing of the device divstep tree, the multiplication arithmetic (number-theoretic transforms, carries) between the
/// host subtrees of a gcd block: the device part of a block in CUDA graphs per segment shape with the host waiting at
/// each subtree, per node operation against 8 library multiplies of the same size, the tiled levels against the unsigned
/// kernels of the earlier measurement, the apply at the block width, and the cost of splitting a transform pass into
/// row ranges.
/// </summary>
/// <remarks>
/// <para>
/// The sizes come from environment variables, with the production values as defaults:
/// <c>DIVSTEP_TIMING_BLOCK_LOG</c> (24), <c>DIVSTEP_TIMING_SUBTREE_LOG</c> (16), <c>DIVSTEP_TIMING_TILED_TOP_LOG</c>
/// (17), <c>DIVSTEP_TIMING_SAMPLES</c> (10, interleaved), <c>DIVSTEP_TIMING_NODE_REPS</c> (8 operations per graph),
/// <c>DIVSTEP_TIMING_ROW_RANGE_LOGS</c> (<c>23,24</c>), <c>DIVSTEP_TIMING_LOG</c> (a file the lines are also appended
/// to). The tests assert that the runs happened, not a time: the figures belong to a measurement on a quiet machine,
/// and absolute values from another measurement window are printed for reading, never compared.
/// </para>
/// <para>
/// The baseline is the unsigned node of the earlier measurement whose batched transforms share one row pass and one
/// transpose (<c>old_batched_wrong</c>, timing only: its values are wrong), with the unsigned tiled products below it.
/// With the median <c>B</c> of the block and <c>C</c> of the apply at the block width:
/// <c>D = 104.86 ms * B(tree) / B(old_batched_wrong)</c> and
/// <c>dA = 5.81 ms * (C(block node) - C(old_batched_wrong)) / C(old_batched_wrong)</c>; the rule is
/// <c>D + dA &lt;= 110.69 ms</c>.
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[Category(TestCategory.Benchmark)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.HappyPath)]
public class DivstepDeviceTreeTimingTests(ITestOutputHelper output)
{
    private const int Seed = 4245;

    // The block of the old batched node in segment graphs, host waiting at each subtree, at the production shape
    private const double BaselineBlockMs = 104.86;

    // The apply at the block width of the old batched node (the larger of the measured 5.64-5.81 ms)
    private const double BaselineCriticalMs = 5.81;

    // 104.86 ms plus the margin per block of the 4.3 s target
    private const double StopRuleMs = 110.69;

    private const string OldBatched = "old_batched_wrong";
    private const string Tree = "library_tree";

    private static readonly int[] s_parts = [1, 2, 4, 8, 16, 32];

    private static int Setting(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            && value > 0
            ? value
            : fallback;

    // A comma-separated list of numbers
    private static int[] ListSetting(string name, int[] fallback)
    {
        if (Environment.GetEnvironmentVariable(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        var values = new List<int>();
        var rest = text.AsSpan();
        while (rest.Length > 0)
        {
            var comma = rest.IndexOf(',');
            var item = comma < 0 ? rest : rest[..comma];
            values.Add(int.Parse(item, CultureInfo.InvariantCulture));
            rest = comma < 0 ? ReadOnlySpan<char>.Empty : rest[(comma + 1)..];
        }

        return [.. values];
    }

    private void Print(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("DIVSTEP_TIMING_LOG") is { Length: > 0 } path)
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    private static string Format(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static void Sync(IntPtr stream) => CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));

    private static void FillRandom(GpuBigUInt buffer, Random random)
    {
        var host = new uint[buffer.NumWords];
        for (var i = 0; i < host.Length; i++)
        {
            host[i] = (uint)random.NextInt64();
        }

        using var upload = new GpuBigUInt(buffer.Workspace, host);
        buffer.CopyFrom(upload);
    }

    /// <summary>Graphs captured by a test, destroyed together.</summary>
    private sealed class Graphs : IDisposable
    {
        private readonly List<(IntPtr Graph, IntPtr Exec)> _captured = [];

        public KernelGraphHandler Handler { get; } = new();

        /// <summary>Runs <paramref name="issue"/> once outside a capture (module loads), then captures it.</summary>
        public IntPtr Capture(IntPtr stream, Action issue)
        {
            issue();
            Sync(stream);
            Handler.BeginCapture(stream);
            issue();
            var graph = Handler.EndCapture(stream);
            var exec = Handler.InstantiateGraph(graph);
            _captured.Add((graph, exec));
            return exec;
        }

        public double Time(IntPtr stream, IntPtr exec)
        {
            Sync(stream);
            var start = Stopwatch.GetTimestamp();
            Handler.LaunchGraph(exec, stream);
            Sync(stream);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        public void Dispose()
        {
            foreach (var (graph, exec) in _captured)
            {
                Handler.DestroyGraph(graph, exec);
            }
        }
    }

    /// <summary>The operations of the old baseline in one block: after each subtree, the levels it completes.</summary>
    private static List<List<(int Log, bool Apply)>> OldSegments(int blockLog, int subtreeLog)
    {
        var segments = new List<List<(int Log, bool Apply)>>();
        var current = new List<(int Log, bool Apply)>();

        void Walk(int stepLog)
        {
            if (stepLog <= subtreeLog)
            {
                if (segments.Count > 0 || current.Count > 0)
                {
                    segments.Add(current);
                }

                current = [];
                return;
            }

            Walk(stepLog - 1);
            current.Add((stepLog - 1, true));
            Walk(stepLog - 1);
            current.Add((stepLog - 1, false));
        }

        Walk(blockLog);
        segments.Add(current);
        return segments;
    }

    private static string Key(List<(int Log, bool Apply)> segment) =>
        string.Join(' ', segment.Select(static g => (g.Apply ? "a" : "c") + g.Log.ToString(CultureInfo.InvariantCulture)));

    [SkippableFact]
    public void DeviceBlock_TreeAgainstTheOldBatchedNode_PrintsBlockNodeAndCriticalTimes()
    {
        CudaCapability.EnsureGpuAvailable();
        var blockLog = Setting("DIVSTEP_TIMING_BLOCK_LOG", 24);
        var subtreeLog = Setting("DIVSTEP_TIMING_SUBTREE_LOG", 16);
        var tiledTop = Setting("DIVSTEP_TIMING_TILED_TOP_LOG", 17);
        var samples = Setting("DIVSTEP_TIMING_SAMPLES", 10);
        var nodeReps = Setting("DIVSTEP_TIMING_NODE_REPS", 8);
        Print(Format($"config,block_log={blockLog},subtree_log={subtreeLog},tiled_top_log={tiledTop},samples={samples},node_reps={nodeReps},seed={Seed}"));

        var blocks = MeasureBlocks(blockLog, subtreeLog, tiledTop, samples);
        var nodes = MeasureNodes(blockLog, subtreeLog, tiledTop, samples, nodeReps);
        var critical = MeasureCritical(blockLog, samples);

        var d = BaselineBlockMs * Median(blocks[Tree]) / Median(blocks[OldBatched]);
        var rawDA = Median(critical["block_node_sign_magnitude"]) - Median(critical[OldBatched]);
        var dA = BaselineCriticalMs * rawDA / Median(critical[OldBatched]);
        Print(Format($"rule: D = {BaselineBlockMs} ms * B({Tree}) / B({OldBatched}); dA = {BaselineCriticalMs} ms * (C(block_node_sign_magnitude) - C({OldBatched})) / C({OldBatched}); medians"));
        Print(Format($"D {d:F2} ms (block {Median(blocks[Tree]):F2} / {Median(blocks[OldBatched]):F2} ms), dA {dA:+0.000;-0.000} ms (raw {rawDA:+0.000;-0.000} ms)"));
        Print(Format($"rule D+dA <= {StopRuleMs:F2} ms: {d + dA:F2} {(d + dA <= StopRuleMs ? "PASS" : "FAIL")}"));

        Assert.All(blocks.Values, list => Assert.Equal(samples, list.Count));
        Assert.All(critical.Values, list => Assert.Equal(samples, list.Count));
        Assert.NotEmpty(nodes);
    }

    // The block as the host waits at each subtree: the old baseline and the library tree, interleaved
    private Dictionary<string, List<double>> MeasureBlocks(int blockLog, int subtreeLog, int tiledTop, int samples)
    {
        using var workspace = new GpuWorkspace(1 << 24);
        var stream = workspace.Stream;
        var random = new Random(Seed);
        using var graphs = new Graphs();
        var small = new Dictionary<int, HalfGcdOldNodeProbe.SmallLevel>();
        var old = new Dictionary<int, HalfGcdOldNodeProbe.TransformNode>();
        using var tree = new DivstepDeviceTree(
            workspace, new DivstepTreeShape(1 << subtreeLog, 1 << blockLog, 1 << tiledTop));
        try
        {
            for (var log = subtreeLog; log <= tiledTop; log++)
            {
                small[log] = new HalfGcdOldNodeProbe.SmallLevel(workspace, random, log);
            }

            for (var log = tiledTop + 1; log < blockLog; log++)
            {
                old[log] = new HalfGcdOldNodeProbe.TransformNode(workspace, random, log, batched: true);
            }

            var oldExecs = new List<IntPtr>();
            foreach (var segment in OldSegments(blockLog, subtreeLog))
            {
                oldExecs.Add(graphs.Capture(stream, () =>
                {
                    foreach (var (log, apply) in segment)
                    {
                        if (log <= tiledTop)
                        {
                            small[log].Issue();
                        }
                        else if (apply)
                        {
                            old[log].Apply();
                        }
                        else
                        {
                            old[log].Compose();
                        }
                    }
                }));
            }

            // Any two's complement pattern: an invalid top word only sets the fault word, the work stays the same
            tree.WarmUp();
            foreach (var buffer in tree.WorkBuffers())
            {
                FillRandom(buffer, random);
            }

            DivstepTestData.Upload(tree.Descriptor, [(uint)tree.Levels]);
            var treeExecs = new IntPtr[tree.Levels + 1];
            for (var nu = 0; nu <= tree.Levels; nu++)
            {
                var shape = nu;
                treeExecs[nu] = graphs.Capture(stream, () => tree.IssueSegment(shape));
            }

            var subtrees = 1 << tree.Levels;
            Assert.Equal(subtrees, oldExecs.Count);
            double RunBlock(string variant)
            {
                Sync(stream);
                var start = Stopwatch.GetTimestamp();
                for (var t = 0; t < subtrees; t++)
                {
                    Sync(stream);
                    var exec = variant == Tree ? treeExecs[DivstepTestData.TrailingZeros(t + 1)] : oldExecs[t];
                    graphs.Handler.LaunchGraph(exec, stream);
                }

                Sync(stream);
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            string[] variants = [OldBatched, Tree];
            var times = variants.ToDictionary(static v => v, static _ => new List<double>());
            foreach (var variant in variants)
            {
                RunBlock(variant);
            }

            for (var sample = 0; sample < samples; sample++)
            {
                for (var i = 0; i < variants.Length; i++)
                {
                    var variant = variants[(i + sample) % variants.Length];
                    times[variant].Add(RunBlock(variant));
                }
            }

            Print(Format($"block_ms (host waits at each of the {subtrees} subtree boundaries; graphs per segment shape; {samples} samples; median, min, max, ns per step at the median)"));
            foreach (var variant in variants)
            {
                var list = times[variant];
                Print(Format($"block,{variant},median_ms,{Median(list):F2},min_ms,{list.Min():F2},max_ms,{list.Max():F2},ns_per_step,{Median(list) * 1e6 / (1L << blockLog):F3}"));
            }

            return times;
        }
        finally
        {
            foreach (var level in small.Values)
            {
                level.Dispose();
            }

            foreach (var node in old.Values)
            {
                node.Dispose();
            }
        }
    }

    // Per level: apply and compose of the library and of the baseline, and 8 library multiplies of the same size
    private List<string> MeasureNodes(int blockLog, int subtreeLog, int tiledTop, int samples, int nodeReps)
    {
        using var workspace = new GpuWorkspace(1 << 24);
        var stream = workspace.Stream;
        var random = new Random(Seed + 1);
        using var graphs = new Graphs();
        var disposables = new List<IDisposable>();
        var items = new List<(string Label, int Log, string Kind, IntPtr Exec)>();
        try
        {
            T Keep<T>(T value)
                where T : IDisposable
            {
                disposables.Add(value);
                return value;
            }

            IntPtr Repeat(Action operation, int count) => graphs.Capture(stream, () =>
            {
                for (var r = 0; r < count; r++)
                {
                    operation();
                }
            });

            for (var log = subtreeLog; log < blockLog; log++)
            {
                var words = (1 << log) / 32;
                var a = Keep(new GpuBigUInt(workspace, HalfGcdOldNodeProbe.RandomWords(random, words)));
                var b = Keep(new GpuBigUInt(workspace, HalfGcdOldNodeProbe.RandomWords(random, words)));
                var product = Keep(new GpuBigUInt(workspace, 2 * words));
                var scratch = Keep(Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * words));
                items.Add(("ref_8_multiplies_per_op", log, "ref",
                    Repeat(() => Ntt35ConvolutionLauncher.Multiply(workspace, a, b, product, scratch), 8 * nodeReps)));
                if (log <= tiledTop)
                {
                    var smallLevel = Keep(new HalfGcdOldNodeProbe.SmallLevel(workspace, random, log));
                    items.Add(("unsigned_tiled", log, "apply_or_compose", Repeat(smallLevel.Issue, nodeReps)));
                    var entryWords = words + 1;
                    var matrices = Keep(new GpuBigUInt(workspace, 8 * entryWords));
                    var windows = Keep(new GpuBigUInt(workspace, 4 * words));
                    var partials = Keep(new GpuBigUInt(workspace, DivstepTiledLevel.PartialWords(words)));
                    var columns = Keep(new GpuBigUInt(workspace, DivstepTiledLevel.ColumnWords(words)));
                    var fault = Keep(new GpuBigUInt(workspace, 1));
                    var applied = Keep(new GpuBigUInt(workspace, 2 * words));
                    var composed = Keep(new GpuBigUInt(workspace, 4 * ((2 * words) + 1)));
                    FillRandom(matrices, random);
                    FillRandom(windows, random);
                    var tiled = new DivstepTiledLevel(workspace, words, partials, columns, fault);
                    items.Add(("signed_tiled", log, "apply",
                        Repeat(() => tiled.Apply(matrices, 0, windows, 0, 2 * words, fault, 0, applied, 0), nodeReps)));
                    items.Add(("signed_tiled", log, "compose",
                        Repeat(() => tiled.Compose(matrices, 4 * entryWords, 0, composed, 0), nodeReps)));
                    continue;
                }

                var oldNode = Keep(new HalfGcdOldNodeProbe.TransformNode(workspace, random, log, batched: true));
                items.Add((OldBatched, log, "apply", Repeat(oldNode.Apply, nodeReps)));
                items.Add((OldBatched, log, "compose", Repeat(oldNode.Compose, nodeReps)));
                var harness = Keep(new DivstepNodeHarness(workspace, 1 << log));
                FillRandom(harness.Left, random);
                FillRandom(harness.Right, random);
                FillRandom(harness.Window, random);
                items.Add(("library_node", log, "apply", Repeat(harness.Apply, nodeReps)));
                items.Add(("library_node", log, "compose", Repeat(harness.Compose, nodeReps)));
            }

            var nodeSamples = items.Select(static _ => new List<double>()).ToArray();
            for (var sample = 0; sample < samples; sample++)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var index = (i + (sample * 7)) % items.Count;
                    nodeSamples[index].Add(graphs.Time(stream, items[index].Exec) * 1000 / nodeReps);
                }
            }

            Print("node_us (per operation, graph of the repetitions, median; ref_8_multiplies_per_op = the time of 8 library multiplies of the same size; ratio_to_ref = operation / 8 multiplies)");
            var lines = new List<string>();
            for (var i = 0; i < items.Count; i++)
            {
                var reference = items.FindIndex(x => x.Log == items[i].Log && x.Kind == "ref");
                var median = Median(nodeSamples[i]);
                var line = Format($"node,{items[i].Label},2^{items[i].Log},{items[i].Kind},us,{median:F1},ratio_to_ref,{median / Median(nodeSamples[reference]):F3}");
                Print(line);
                lines.Add(line);
            }

            return lines;
        }
        finally
        {
            foreach (var disposable in disposables)
            {
                disposable.Dispose();
            }
        }
    }

    // The apply A(0, T, 2T) at the block width: the old batched node against the block node in both operand forms
    private Dictionary<string, List<double>> MeasureCritical(int blockLog, int samples)
    {
        const int Reps = 3;
        using var workspace = new GpuWorkspace(1 << 25);
        var stream = workspace.Stream;
        var random = new Random(Seed + 2);
        using var graphs = new Graphs();
        var t = 1 << blockLog;
        using var oldNode = new HalfGcdOldNodeProbe.TransformNode(workspace, random, blockLog, batched: true);
        using var block = new DivstepBlockNode(workspace, t);
        using var matrix = new GpuBigUInt(workspace, 4 * block.EntryWords);
        using var f = new GpuBigUInt(workspace, 2 * block.WindowWords);
        using var g = new GpuBigUInt(workspace, 2 * block.WindowWords);
        using var signs = new GpuBigUInt(workspace, [1u, 0u]);
        using var window = new GpuBigUInt(workspace, 2 * block.WindowWords);
        FillRandom(matrix, random);
        FillRandom(f, random);
        FillRandom(g, random);
        block.WarmUp();
        block.ForwardMatrix(matrix);

        IntPtr Repeat(Action operation) => graphs.Capture(stream, () =>
        {
            for (var r = 0; r < Reps; r++)
            {
                operation();
            }
        });

        var variants = new (string Name, IntPtr Exec)[]
        {
            (OldBatched, Repeat(oldNode.Apply)),
            ("block_node_sign_magnitude", Repeat(() => block.ApplyWindow(f, g, signs, DivstepOperandForm.SignMagnitude, window))),
            ("block_node_twos_complement", Repeat(() => block.ApplyWindow(f, g, signs, DivstepOperandForm.TwosComplement, window))),
        };
        var result = variants.ToDictionary(static v => v.Name, static _ => new List<double>());
        for (var sample = 0; sample < samples; sample++)
        {
            for (var i = 0; i < variants.Length; i++)
            {
                var (name, exec) = variants[(i + sample) % variants.Length];
                result[name].Add(graphs.Time(stream, exec) / Reps);
            }
        }

        Print(Format($"critical_apply_ms_at_2^{blockLog} ({samples} samples, {Reps} applies per graph; median, min)"));
        foreach (var (name, _) in variants)
        {
            Print(Format($"critical,{name},median_ms,{Median(result[name]):F3},min_ms,{result[name].Min():F3}"));
        }

        return result;
    }

    private static List<(int Start, int End)> RowRanges(int rows, int parts)
    {
        var ranges = new List<(int Start, int End)>();
        for (var p = 0; p < parts; p++)
        {
            var start = (int)((long)rows * p / parts);
            var end = (int)((long)rows * (p + 1) / parts);
            if (end > start)
            {
                ranges.Add((start, end));
            }
        }

        return ranges;
    }

    // The forward transform of the 8 slots of an apply and the inverse of 4, each pass split into equal row ranges
    [SkippableFact]
    public void RowRanges_TransformPassesSplitIntoParts_PrintsTheCostTable()
    {
        CudaCapability.EnsureGpuAvailable();
        var samples = Setting("DIVSTEP_TIMING_SAMPLES", 10);
        var logs = ListSetting("DIVSTEP_TIMING_ROW_RANGE_LOGS", [23, 24]);
        Print(Format($"config,row_range_logs={string.Join(' ', logs)},parts={string.Join(' ', s_parts)},samples={samples},seed={Seed}"));
        var count = 0;
        foreach (var log in logs)
        {
            using var workspace = new GpuWorkspace(1 << 25);
            var stream = workspace.Stream;
            using var graphs = new Graphs();
            using var harness = new DivstepNodeHarness(workspace, 1 << log);
            var node = harness.Node;
            DivstepTestData.FillRandomResidues(new Random(Seed + log), node);
            var items = new List<(string Transform, int Parts, int Launches, IntPtr Exec)>();
            foreach (var (name, first, slots, inverse) in new[] { ("forward_8", 0, 8, false), ("inverse_4", 4, 4, true) })
            {
                foreach (var parts in s_parts)
                {
                    var launches = 0;
                    void Split()
                    {
                        launches = 0;
                        foreach (var (start, end) in RowRanges(node.PassRows(slots, inverse, 0), parts))
                        {
                            node.RowPass(first, slots, inverse, 0, start, end);
                            launches++;
                        }

                        if (node.PassRows(slots, inverse, 1) == 0)
                        {
                            return;
                        }

                        node.Transpose(first, slots, inverse);
                        foreach (var (start, end) in RowRanges(node.PassRows(slots, inverse, 1), parts))
                        {
                            node.RowPass(first, slots, inverse, 1, start, end);
                            launches++;
                        }
                    }

                    var exec = graphs.Capture(stream, Split);
                    items.Add((name, parts, launches, exec));
                }
            }

            var times = items.Select(static _ => new List<double>()).ToArray();
            for (var sample = 0; sample < samples; sample++)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var index = (i + (sample * 5)) % items.Count;
                    times[index].Add(graphs.Time(stream, items[index].Exec));
                }
            }

            Print(Format($"row_ranges W=2^{log}, m=2^{int.Log2(node.M)} (median of {samples}; ratio to 1 part of the same transform)"));
            for (var i = 0; i < items.Count; i++)
            {
                var whole = items.FindIndex(x => x.Transform == items[i].Transform && x.Parts == 1);
                Print(Format($"rows,2^{log},{items[i].Transform},parts,{items[i].Parts},launches,{items[i].Launches},median_ms,{Median(times[i]):F3},ratio,{Median(times[i]) / Median(times[whole]):F3}"));
                count++;
            }
        }

        Assert.Equal(logs.Length * 2 * s_parts.Length, count);
    }
}

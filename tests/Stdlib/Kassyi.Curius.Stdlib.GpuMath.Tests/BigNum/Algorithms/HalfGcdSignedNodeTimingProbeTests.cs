#nullable enable

using System.Diagnostics;
using System.Globalization;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Throwaway timing probe for #2846 lane L2 step 1b (never committed): the device part of one divstep block with the
/// host subtrees of <c>2^16</c> steps, in CUDA graphs per segment shape and with the host waiting for the device at each
/// subtree boundary (cost-model section 52), for four variants of the transform-domain node, interleaved in rounds:
/// unbatched unsigned (the library transform, the old probe node), the old batched node (timing only, wrong values),
/// and the correct signed node with batches of 4 and of 8. It also prints the apply and compose time of each node level
/// (section 55) against 8 library multiplies of the same size, and the critical apply at the block size.
/// </summary>
/// <remarks>
/// <para>
/// The counts come from environment variables, with the production values as defaults:
/// <c>GCD_PROBE_BLOCK_LOG</c> (24), <c>GCD_PROBE_SUBTREE_LOG</c> (16), <c>GCD_PROBE_SMALL_TOP_LOG</c> (17),
/// <c>GCD_PROBE_REPS</c> (20 interleaved rounds of whole blocks; a multiple of 4, so each variant runs equally often
/// in each of the 4 positions of a round), <c>GCD_PROBE_NODE_TIMES</c> (20 rounds of node timings and of the
/// critical apply; also a multiple of 4), <c>GCD_PROBE_NODE_REPS</c> (8 operations per graph), <c>GCD_PROBE_LOG</c>
/// (a file the lines are also appended to). The test asserts that the runs happened, not a time: the figure belongs to
/// a measurement on a quiet machine.
/// </para>
/// <para>
/// The go/stop rule of design-l2 sections 1 and 8 (<c>D + dA &lt;= 110.69 ms</c>) is printed for the batches of 4 and
/// of 8, each time with one statistic on both sides of every ratio: <c>min_of_5</c> (the statistic of the section 52
/// baselines, the old segment probe's best of 5 runs: here the median, over the consecutive groups of 5 samples of a
/// variant, of each group's minimum) and <c>median</c>. With <c>s</c> the statistic, <c>B</c> the block time and
/// <c>C</c> the critical apply at <c>2^GCD_PROBE_BLOCK_LOG</c>:
/// <c>D = 104.86 ms * B_s(signed) / B_s(old_batched_wrong)</c> (the block normalized to this job's reproduction of
/// the 104.86 ms of section 52) and
/// <c>dA = 5.81 ms * (C_s(signed) - C_s(old_batched_wrong)) / C_s(old_batched_wrong)</c> (normalized to this job's
/// reproduction of the batched critical apply, 5.81 ms in cost-model sections 69-71, the larger of the 5.64-5.81 ms
/// design-l2 section 1 takes, so the rule errs towards stopping).
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[Category(TestCategory.Benchmark)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.HappyPath)]
public class HalfGcdSignedNodeTimingProbeTests(ITestOutputHelper output)
{
    private const int ProbeSeed = 4244;

    // Section 52: the block of the wrong batched node, graphs, host waiting at each subtree (min of 5 runs)
    private const double BaselineBlockMs = 104.86;

    // Cost-model sections 69-71: the critical apply of the wrong batched node in the chain (5.64-5.81 ms)
    private const double BaselineCriticalMs = 5.81;

    // Design-l2 section 1: 104.86 ms plus the margin per block of the 4.3 s target, 5.833 ms
    private const double StopRuleMs = 110.69;

    private const string OldBatched = "old_batched_wrong";

    private static int Setting(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value > 0 ? value : fallback;

    // A count of interleaved rounds: each round puts the 4 variants in a rotated order, so only a multiple of 4 gives
    // every variant every position equally often
    private static int RoundsSetting(string name, int fallback)
    {
        var text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(text))
        {
            return fallback;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0 || value % 4 != 0)
        {
            throw new ArgumentOutOfRangeException(
                name, text, $"{name} must be a positive multiple of 4 (the variants rotate through 4 positions); got '{text}'.");
        }

        return value;
    }

    private void Print(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("GCD_PROBE_LOG") is { Length: > 0 } path)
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

    // The best-of-5 statistic of section 52 over interleaved samples: the samples of a variant in the order they were
    // taken, cut into consecutive groups of 5 (one group of all of them when there are fewer), the minimum of each
    // group, and the median of those minima
    private static double MinOfFive(List<double> values)
    {
        if (values.Count == 0)
        {
            throw new ArgumentException("No samples to take the best of 5 of.", nameof(values));
        }

        var size = Math.Min(5, values.Count);
        var minima = new List<double>();
        for (var start = 0; start + size <= values.Count; start += size)
        {
            minima.Add(values.Skip(start).Take(size).Min());
        }

        return Median(minima);
    }

    private static string MinOfFiveLabel(int count) =>
        count >= 5
            ? Format($"min_of_5 (median of {count / 5} group minima)")
            : Format($"min_of_{count} (fewer than 5 samples)");

    private interface IProbeNode : IDisposable
    {
        void Apply();

        void Compose();
    }

    private sealed class OldNode(HalfGcdOldNodeProbe.TransformNode node) : IProbeNode
    {
        public void Apply() => node.Apply();

        public void Compose() => node.Compose();

        public void Dispose() => node.Dispose();
    }

    private sealed class SignedAdapter(HalfGcdSignedNode node) : IProbeNode
    {
        public void Apply() => node.Apply();

        public void Compose() => node.Compose();

        public void Dispose() => node.Dispose();
    }

    private sealed class Variant(string name, Func<GpuWorkspace, Random, int, IProbeNode> make)
    {
        public string Name { get; } = name;

        public Dictionary<int, IProbeNode> Nodes { get; } = [];

        public Dictionary<string, (IntPtr Graph, IntPtr Exec)> Execs { get; } = [];

        public IProbeNode Make(GpuWorkspace workspace, Random random, int log) => make(workspace, random, log);
    }

    private static IProbeNode NewSigned(GpuWorkspace workspace, Random random, int log, int batch)
    {
        var node = new HalfGcdSignedNode(workspace, 1 << log, batch);
        foreach (var buffer in new[] { node.Left, node.Right, node.Window })
        {
            var host = new uint[buffer.NumWords];
            for (var i = 0; i < host.Length; i++)
            {
                host[i] = (uint)random.NextInt64();
            }

            // Entries and windows are any two's complement pattern: the top word of a random entry is a fault the
            // finish does not read, so the timing sees the same work as for valid data
            using var upload = new GpuBigUInt(workspace, host);
            buffer.CopyFrom(upload);
        }

        return new SignedAdapter(node);
    }

    private static List<Variant> NewVariants() =>
    [
        new("unbatched_unsigned", static (w, r, log) => new OldNode(new HalfGcdOldNodeProbe.TransformNode(w, r, log, batched: false))),
        new("old_batched_wrong", static (w, r, log) => new OldNode(new HalfGcdOldNodeProbe.TransformNode(w, r, log, batched: true))),
        new("signed_batch4", static (w, r, log) => NewSigned(w, r, log, batch: 4)),
        new("signed_batch8", static (w, r, log) => NewSigned(w, r, log, batch: 8)),
    ];

    private static void Sync(IntPtr stream) => CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));

    // The segments of one block in order: the groups issued after each host subtree (as HalfGcdDeviceSegmentProbeTests)
    private static List<List<(int Log, bool Apply)>> Segments(int blockLog, int subtreeLog)
    {
        var segments = new List<List<(int Log, bool Apply)>>();
        var current = new List<(int Log, bool Apply)>();

        void Walk(int stepLog)
        {
            if (stepLog <= subtreeLog)
            {
                segments.Add(current);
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
    public void DeviceBlock_FourNodeVariantsInterleaved_PrintsTimesPerBlockAndPerNode()
    {
        CudaCapability.EnsureGpuAvailable();
        var blockLog = Setting("GCD_PROBE_BLOCK_LOG", 24);
        var subtreeLog = Setting("GCD_PROBE_SUBTREE_LOG", 16);
        var smallTop = Setting("GCD_PROBE_SMALL_TOP_LOG", 17);
        var reps = RoundsSetting("GCD_PROBE_REPS", 20);
        var nodeTimes = RoundsSetting("GCD_PROBE_NODE_TIMES", 20);
        var nodeReps = Setting("GCD_PROBE_NODE_REPS", 8);
        Print(Format($"config,block_log={blockLog},subtree_log={subtreeLog},small_top={smallTop},reps={reps},node_times={nodeTimes},node_reps={nodeReps},seed={ProbeSeed}"));

        var blocks = MeasureBlocks(blockLog, subtreeLog, smallTop, reps, nodeTimes, nodeReps);
        var critical = MeasureCritical(blockLog, nodeTimes);
        PrintStopRule(blocks, critical, blockLog);
        Assert.True(blocks.Count == 4 && critical.Count == 4);
        Assert.All(blocks.Values, list => Assert.Equal(reps, list.Count));
        Assert.All(critical.Values, list => Assert.Equal(nodeTimes, list.Count));
    }

    // The go/stop rule of design-l2 section 1 for the two signed variants, once per statistic (formula in the remarks)
    private void PrintStopRule(
        Dictionary<string, List<double>> blocks, Dictionary<string, List<double>> critical, int blockLog)
    {
        Print(Format($"rule: D = {BaselineBlockMs} ms * B_s(signed) / B_s({OldBatched}); dA = {BaselineCriticalMs} ms * (C_s(signed) - C_s({OldBatched})) / C_s({OldBatched}); B = block, C = critical apply at 2^{blockLog}; s = the statistic, the same on both sides of each ratio"));
        var statistics = new (string Name, Func<List<double>, double> Of)[] { ("min_of_5", MinOfFive), ("median", Median) };
        foreach (var variant in new[] { "signed_batch4", "signed_batch8" })
        {
            foreach (var (name, of) in statistics)
            {
                var blockOld = of(blocks[OldBatched]);
                var criticalOld = of(critical[OldBatched]);
                var d = BaselineBlockMs * of(blocks[variant]) / blockOld;
                var rawDA = of(critical[variant]) - criticalOld;
                var dA = BaselineCriticalMs * rawDA / criticalOld;
                var total = d + dA;
                Print(Format($"{variant} {name}: D {d:F2} ms (block {of(blocks[variant]):F2} / {blockOld:F2} ms), dA {dA:+0.000;-0.000} ms (critical {of(critical[variant]):F3} - {criticalOld:F3} = {rawDA:+0.000;-0.000} ms raw)"));
                Print(Format($"{variant} {name}: rule D+dA <= {StopRuleMs:F2} ms: {total:F2} {(total <= StopRuleMs ? "PASS" : "FAIL")}"));
            }
        }
    }

    private Dictionary<string, List<double>> MeasureBlocks(
        int blockLog, int subtreeLog, int smallTop, int reps, int nodeTimes, int nodeReps)
    {
        using var workspace = new GpuWorkspace(1 << 24);
        var stream = workspace.Stream;
        var random = new Random(ProbeSeed);
        var graphs = new KernelGraphHandler();
        var small = new Dictionary<int, HalfGcdOldNodeProbe.SmallLevel>();
        var variants = NewVariants();
        var references = new Dictionary<int, (GpuBigUInt[] Operands, Ntt35ConvolutionLauncher.NttMultiplyScratch Scratch)>();
        var captured = new List<(IntPtr Graph, IntPtr Exec)>();
        try
        {
            for (var log = subtreeLog; log <= smallTop; log++)
            {
                small[log] = new HalfGcdOldNodeProbe.SmallLevel(workspace, random, log);
            }

            foreach (var variant in variants)
            {
                for (var log = smallTop + 1; log < blockLog; log++)
                {
                    variant.Nodes[log] = variant.Make(workspace, random, log);
                }
            }

            var segments = Segments(blockLog, subtreeLog);

            void Issue(Variant variant, List<(int Log, bool Apply)> segment)
            {
                foreach (var (log, apply) in segment)
                {
                    if (log <= smallTop)
                    {
                        small[log].Issue();
                    }
                    else if (apply)
                    {
                        variant.Nodes[log].Apply();
                    }
                    else
                    {
                        variant.Nodes[log].Compose();
                    }
                }
            }

            // Every kernel runs once before a capture (a first launch loads its module, which a capture rejects)
            foreach (var variant in variants)
            {
                foreach (var segment in segments)
                {
                    Issue(variant, segment);
                }

                Sync(stream);
                foreach (var segment in segments)
                {
                    var key = Key(segment);
                    if (segment.Count == 0 || variant.Execs.ContainsKey(key))
                    {
                        continue;
                    }

                    graphs.BeginCapture(stream);
                    Issue(variant, segment);
                    var graph = graphs.EndCapture(stream);
                    variant.Execs[key] = (graph, graphs.InstantiateGraph(graph));
                }
            }

            var keys = segments.Select(Key).ToArray();
            Print(Format($"segments,{segments.Count},shapes,{variants[0].Execs.Count}"));

            // The block as the host waits at each subtree: stop, launch the graph of the segment, repeat
            double RunBlock(Variant variant)
            {
                Sync(stream);
                var start = Stopwatch.GetTimestamp();
                foreach (var key in keys)
                {
                    Sync(stream);
                    if (variant.Execs.TryGetValue(key, out var exec))
                    {
                        graphs.LaunchGraph(exec.Exec, stream);
                    }
                }

                Sync(stream);
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            foreach (var variant in variants)
            {
                RunBlock(variant);
            }

            var times = variants.ToDictionary(static v => v.Name, static _ => new List<double>());
            for (var rep = 0; rep < reps; rep++)
            {
                for (var i = 0; i < variants.Count; i++)
                {
                    var variant = variants[(i + rep) % variants.Count];
                    times[variant.Name].Add(RunBlock(variant));
                }
            }

            Print(Format($"block_ms (host waits at each of the subtree boundaries; graphs per segment shape; {reps} samples per variant; {MinOfFiveLabel(reps)}, median, min, max, ns per step at the median)"));
            foreach (var variant in variants)
            {
                var list = times[variant.Name];
                var median = Median(list);
                Print(Format($"block,{variant.Name},min_of_5_ms,{MinOfFive(list):F2},median_ms,{median:F2},min_ms,{list.Min():F2},max_ms,{list.Max():F2},ns_per_step,{median * 1e6 / (1L << blockLog):F3}"));
            }

            // Per node level: apply and compose of each variant, and 8 library multiplies of the same size
            var items = new List<(string Label, int Log, string Kind, IntPtr Exec)>();
            for (var log = smallTop + 1; log < blockLog; log++)
            {
                var words = (1 << log) / 32;
                var operands = new GpuBigUInt[3];
                var host = new uint[words];
                for (var o = 0; o < 2; o++)
                {
                    for (var i = 0; i < words; i++)
                    {
                        host[i] = (uint)random.NextInt64();
                    }

                    operands[o] = new GpuBigUInt(workspace, host);
                }

                operands[2] = new GpuBigUInt(workspace, 2 * words);
                var scratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * words);
                references[log] = (operands, scratch);
                // The reference of design-l2 section 1: 8 library multiplies of the same size per repetition, so the
                // time per repetition is the time of 8 multiplies, the unit the node ratios are taken in
                void Multiplies()
                {
                    for (var r = 0; r < nodeReps * 8; r++)
                    {
                        Ntt35ConvolutionLauncher.Multiply(workspace, operands[0], operands[1], operands[2], scratch);
                    }
                }

                Multiplies();
                Sync(stream);
                graphs.BeginCapture(stream);
                Multiplies();
                var referenceGraph = graphs.EndCapture(stream);
                var referenceExec = graphs.InstantiateGraph(referenceGraph);
                captured.Add((referenceGraph, referenceExec));
                items.Add(("ref_8_multiplies_per_op", log, "ref", referenceExec));
                foreach (var variant in variants)
                {
                    foreach (var apply in new[] { true, false })
                    {
                        var node = variant.Nodes[log];
                        void Operation()
                        {
                            for (var r = 0; r < nodeReps; r++)
                            {
                                if (apply)
                                {
                                    node.Apply();
                                }
                                else
                                {
                                    node.Compose();
                                }
                            }
                        }

                        graphs.BeginCapture(stream);
                        Operation();
                        var graph = graphs.EndCapture(stream);
                        var exec = graphs.InstantiateGraph(graph);
                        captured.Add((graph, exec));
                        items.Add((variant.Name, log, apply ? "apply" : "compose", exec));
                    }
                }
            }

            var nodeSamples = items.Select(static _ => new List<double>()).ToArray();
            for (var round = 0; round < nodeTimes; round++)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var index = (i + (round * 7)) % items.Count;
                    Sync(stream);
                    var start = Stopwatch.GetTimestamp();
                    graphs.LaunchGraph(items[index].Exec, stream);
                    Sync(stream);
                    nodeSamples[index].Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds / nodeReps);
                }
            }

            Print("node_us (per operation, graph of the repetitions, median; ref_8_multiplies_per_op = the time of 8 library multiplies of the same size; ratio_to_ref = operation / 8 multiplies)");
            for (var i = 0; i < items.Count; i++)
            {
                var reference = items.FindIndex(x => x.Log == items[i].Log && x.Kind == "ref");
                var median = Median(nodeSamples[i]);
                var ratio = median / Median(nodeSamples[reference]);
                Print(Format($"node,{items[i].Label},2^{items[i].Log},{items[i].Kind},us,{median:F1},ratio_to_ref,{ratio:F3}"));
            }

            return times;
        }
        finally
        {
            foreach (var (graph, exec) in captured)
            {
                graphs.DestroyGraph(graph, exec);
            }

            foreach (var variant in variants)
            {
                foreach (var (graph, exec) in variant.Execs.Values)
                {
                    graphs.DestroyGraph(graph, exec);
                }

                foreach (var node in variant.Nodes.Values)
                {
                    node.Dispose();
                }
            }

            foreach (var level in small.Values)
            {
                level.Dispose();
            }

            foreach (var (operands, scratch) in references.Values)
            {
                foreach (var operand in operands)
                {
                    operand.Dispose();
                }

                scratch.Dispose();
            }
        }
    }

    // The critical apply A(0, T, 2T) as one node of 2^blockLog-bit entries, per variant; dA is signed minus old batched
    private Dictionary<string, List<double>> MeasureCritical(int blockLog, int nodeTimes)
    {
        const int Reps = 3;
        using var workspace = new GpuWorkspace(1 << 25);
        var stream = workspace.Stream;
        var random = new Random(ProbeSeed + 1);
        var graphs = new KernelGraphHandler();
        var variants = NewVariants();
        var captured = new List<(IntPtr Graph, IntPtr Exec)>();
        var nodes = new List<IProbeNode>();
        try
        {
            var execs = new List<IntPtr>();
            foreach (var variant in variants)
            {
                var node = variant.Make(workspace, random, blockLog);
                nodes.Add(node);
                node.Apply();
                Sync(stream);
                graphs.BeginCapture(stream);
                for (var r = 0; r < Reps; r++)
                {
                    node.Apply();
                }

                var graph = graphs.EndCapture(stream);
                var exec = graphs.InstantiateGraph(graph);
                captured.Add((graph, exec));
                execs.Add(exec);
            }

            var samples = variants.Select(static _ => new List<double>()).ToArray();
            for (var round = 0; round < nodeTimes; round++)
            {
                for (var i = 0; i < variants.Count; i++)
                {
                    var index = (i + round) % variants.Count;
                    Sync(stream);
                    var start = Stopwatch.GetTimestamp();
                    graphs.LaunchGraph(execs[index], stream);
                    Sync(stream);
                    samples[index].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds / Reps);
                }
            }

            Print(Format($"critical_apply_ms_at_2^{blockLog} ({nodeTimes} samples per variant, {Reps} applies per graph; {MinOfFiveLabel(nodeTimes)}, median)"));
            var result = new Dictionary<string, List<double>>();
            for (var i = 0; i < variants.Count; i++)
            {
                result[variants[i].Name] = samples[i];
                Print(Format($"critical,{variants[i].Name},min_of_5_ms,{MinOfFive(samples[i]):F3},median_ms,{Median(samples[i]):F3}"));
            }

            return result;
        }
        finally
        {
            foreach (var (graph, exec) in captured)
            {
                graphs.DestroyGraph(graph, exec);
            }

            foreach (var node in nodes)
            {
                node.Dispose();
            }
        }
    }
}

#nullable enable
using System.Diagnostics;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The time of the approximate inverse square root of the ladder with its first levels on the host, against the
/// Newton-Raphson kernel and against the ladder on the device alone. A round runs the three in an order that rotates
/// from round to round, so that the pairs of one round (same operand, same machine state) give the ratios and their
/// <c>t</c>; the rows are printed for the analysis.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Benchmark)]
public class InverseSqrtLadderHostLevelsBenchmarkTests(ITestOutputHelper output)
{
    private const int Rounds = 41;
    private const int HostStepCalls = 3000;

    /// <summary>The operand words of the timing: the three sizes of the measurement and the sweep.</summary>
    public static TheoryData<int> Sizes()
    {
        var data = new TheoryData<int>();
        foreach (var words in new[]
                 {
                     1000, 3000, 5956, 2, 4, 8, 16, 32, 64, 128, 200, 256, 400, 500, 700, 1500, 2000, 4500, 8000, 12000,
                     20000,
                 })
        {
            data.Add(words);
        }

        return data;
    }

    private enum Config
    {
        Old,
        Current,
        New,
    }

    // Prints one row per call: the wall time of the call with the wait of the stream, in milliseconds
    // input: every size of Sizes, 41 rounds, the three configurations in a rotating order
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Sizes))]
    public void InverseSqrt_ThreeConfigurations_PrintsPairedTimes(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var marginWords = (operandWords + 1) / 2;
        using var workspace = new GpuWorkspace(Math.Max(4096, operandWords * 64), GpuExecutionEngine.GSharpAot);
        var operand = RandomOperand(operandWords);
        using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
        using var result = new GpuBigUInt(workspace, operandWords + marginWords);
        var configs = new[] { Config.Old, Config.Current, Config.New };

        double Time(Config config)
        {
            var stopwatch = Stopwatch.StartNew();
            Run(workspace, operandBuffer, result, marginWords, config);
            workspace.Provider.SynchronizeStream(workspace.Stream);
            return stopwatch.Elapsed.TotalMilliseconds;
        }

        // Warm-up, and the check that the new ladder equals the ladder of the device alone and stays within the
        // contract of the Newton kernel
        foreach (var config in configs)
        {
            Time(config);
            Time(config);
        }

        Run(workspace, operandBuffer, result, marginWords, Config.Current);
        var current = result.ToBigInteger();
        Run(workspace, operandBuffer, result, marginWords, Config.New);
        Assert.True(result.ToBigInteger() == current, $"h={operandWords}: the new ladder differs from the device's");
        Run(workspace, operandBuffer, result, marginWords, Config.Old);
        var difference = result.ToBigInteger() - current;
        Assert.True(difference >= -16 && difference <= 1, $"h={operandWords}: old - ladder = {difference}");

        for (var round = 0; round < Rounds; round++)
        {
            for (var position = 0; position < configs.Length; position++)
            {
                var config = configs[(position + round) % configs.Length];
                output.WriteLine($"WALL h={operandWords} cfg={config} r={round} pos={position} ms={Time(config):F4}");
            }
        }
    }

    // The time of the host step alone, and of the call that contains it: the host levels of the default split on the
    // operand, many calls in a row, with the collections of the garbage collector in the run. The percentiles are of
    // the host step; the call rows are the whole call without the wait of the stream, after a wait.
    // input: h = 1000, 3000 and 5956
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1000)]
    [InlineData(3000)]
    [InlineData(5956)]
    public void HostLevels_ManyCalls_PrintsTheDistributionOfTheStep(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var marginWords = (operandWords + 1) / 2;
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var hostLevels = CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule);
        var operand = RandomOperand(operandWords);
        var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
        var topCount = CooperativeMegaKernelLauncher.InverseSqrtLadderTopWordCount(operandWords, marginWords);
        var top = new uint[topCount];
        (operand >> (32 * (operandWords - topCount))).WriteLimbs(top);
        for (var i = 0; i < 200; i++)
        {
            InverseSqrtLadderHostLevels.Run(schedule, seed, top, hostLevels, false, []);
        }

        var collectionsBefore = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        var steps = new double[HostStepCalls];
        for (var i = 0; i < steps.Length; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            InverseSqrtLadderHostLevels.Run(schedule, seed, top, hostLevels, false, []);
            steps[i] = stopwatch.Elapsed.TotalMilliseconds;
        }

        var collectionsAfter = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        Array.Sort(steps);
        output.WriteLine(
            $"HOSTSTEP h={operandWords} levels={hostLevels} calls={steps.Length} p50={Percentile(steps, 0.50):F4} "
            + $"p95={Percentile(steps, 0.95):F4} p99={Percentile(steps, 0.99):F4} p999={Percentile(steps, 0.999):F4} "
            + $"max={steps[^1]:F4} gc0={collectionsAfter.Item1 - collectionsBefore.Item1} "
            + $"gc1={collectionsAfter.Item2 - collectionsBefore.Item2} "
            + $"gc2={collectionsAfter.Item3 - collectionsBefore.Item3}");

        using var workspace = new GpuWorkspace(Math.Max(4096, operandWords * 64), GpuExecutionEngine.GSharpAot);
        using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
        using var result = new GpuBigUInt(workspace, operandWords + marginWords);
        foreach (var config in new[] { Config.Old, Config.Current, Config.New })
        {
            for (var i = 0; i < 100; i++)
            {
                Run(workspace, operandBuffer, result, marginWords, config);
                workspace.Provider.SynchronizeStream(workspace.Stream);
            }

            var calls = new double[HostStepCalls];
            var before = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            for (var i = 0; i < calls.Length; i++)
            {
                var stopwatch = Stopwatch.StartNew();
                Run(workspace, operandBuffer, result, marginWords, config);
                calls[i] = stopwatch.Elapsed.TotalMilliseconds;
                workspace.Provider.SynchronizeStream(workspace.Stream);
            }

            var after = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            Array.Sort(calls);
            output.WriteLine(
                $"CALL h={operandWords} cfg={config} calls={calls.Length} p50={Percentile(calls, 0.50):F4} "
                + $"p95={Percentile(calls, 0.95):F4} p99={Percentile(calls, 0.99):F4} "
                + $"p999={Percentile(calls, 0.999):F4} "
                + $"max={calls[^1]:F4} gc0={after.Item1 - before.Item1} gc1={after.Item2 - before.Item2} "
                + $"gc2={after.Item3 - before.Item3}");
        }

        Assert.True(steps[0] > 0 || steps[^1] > 0, "the step took no time");
    }

    private static void Run(
        GpuWorkspace workspace, GpuBigUInt operand, GpuBigUInt result, int marginWords, Config config)
    {
        var previous = (
            CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride,
            CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride,
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride);
        try
        {
            CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = config == Config.Old ? int.MaxValue : 2;
            CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = config == Config.Current ? 0 : null;
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride =
                config == Config.Current ? 1024 : null;
            GpuBigIntDivRem.ApproximateInverseSqrt(operand, result, marginWords);
        }
        finally
        {
            CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = previous.Item1;
            CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = previous.Item2;
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride = previous.Item3;
        }
    }

    private static double Percentile(double[] sorted, double fraction) =>
        sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(fraction * sorted.Length) - 1)];

    // A seeded operand of operandWords words with the top bit set
    private static BigInteger RandomOperand(int operandWords)
    {
        var random = new Random(operandWords);
        var bytes = new byte[4 * operandWords + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes) | (BigInteger.One << (32 * operandWords - 1));
    }
}

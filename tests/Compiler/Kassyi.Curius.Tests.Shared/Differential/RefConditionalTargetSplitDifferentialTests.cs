#nullable enable
using System.Linq;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.RefConditionalTargetSplitDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Targets of the form <c>(c ? ref a : ref b)</c> that CURI0062 leaves alone although the assigned value holds a split,
/// on the CPU paths and CUDA. The reference is the C# of each lane with every split replaced by what it returns.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class RefConditionalTargetSplitDifferentialTests
{
    private const int Rows = 32;

    internal static readonly DifferentialCase s_targets =
        new($"{nameof(RefConditionalTargetSplitDifferentialKernels)}.{nameof(K.TargetsKernel)}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0, 1],
            Inputs = static (rng, shape) => new DiffBuffers()
                .In("a", Small(rng, shape.Rows, 1))
                .In("b", Small(rng, shape.Rows, 2))
                .In("c", Small(rng, shape.Rows, 3))
                .In("d", Small(rng, shape.Rows, 4))
                .In("log", Small(rng, shape.Rows, 5))
                .Out<int>("output", shape.Rows, K.Columns, OutputPolicy.Exact),
            Launch = static (b, s) => K.LaunchTargetsKernel(
                b.Get<int>("a"),
                b.Get<int>("b"),
                b.Get<int>("c"),
                b.Get<int>("d"),
                b.Get<int>("log"),
                b.Get<int>("output"),
                gridDimX: s.GridX,
                blockDimX: s.BlockX
            ),
            Reference = static (b, _) => Targets(b),
        };

    // mutant: storing into the other branch, or before the exchange, changes a column of every lane
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Targets_RefConditionalBeforeASplitInTheValue_StoresWhereCSharpSelects() =>
        DifferentialRunner.Run(s_targets);

    // Small values, so that no sum overflows
    private static int[] Small(DiffRandom rng, int rows, int salt) =>
        Enumerable.Range(0, rows).Select(i => (rng.Seed * 31 + i * 7 + salt) % 1000).ToArray();

    // The C# of TargetsKernel, lane by lane. A shuffle reads what the neighbor lane passes, which only depends on values
    // of that lane from before the statement: its input 'c', and the 'x' that the neighbor has after the barrier
    private static void Targets(DiffBuffers buffers)
    {
        var (a, b, c, d) = (buffers.Get<int>("a"), buffers.Get<int>("b"), buffers.Get<int>("c"), buffers.Get<int>("d"));
        var log = buffers.Get<int>("log");
        var output = buffers.Get<int>("output");
        var inputC = (int[])c.Clone();
        var inputLog = (int[])log.Clone();
        for (int l = 0; l < Rows; l++)
        {
            int o = l * K.Stride;
            int n = l ^ 1;
            bool odd = (l & 1) != 0;
            (odd ? ref a[l] : ref b[l]) = n * 3;
            (output[o + 0], output[o + 1]) = (a[l], b[l]);
            (output[o + 2], output[o + 3]) = odd ? (n * 5, -2) : (-1, n * 5);
            int y = output[o + 3];
            const int Sum = Rows * (Rows - 1) / 2;
            (output[o + 4], output[o + 5]) = l % 3 == 0 ? (Sum, 0) : (0, Sum);
            int x = n * 7;
            (output[o + 6], output[o + 7]) = (x, y);
            log[l] = inputLog[l] * 10 + 2;
            (odd ? ref x : ref y) = log[l] + 100;
            (output[o + 8], output[o + 9]) = (x, y);
            (odd ? ref c[l] : ref d[l]) += inputC[n];
            (output[o + 10], output[o + 11]) = (c[l], d[l]);
            // The x of the neighbor: what its barrier returned when it is odd, otherwise its last shuffle, which read l
            int neighborX = odd ? l * 7 : inputLog[n] * 10 + 102;
            (odd ? ref x : ref y) -= neighborX;
            (output[o + 12], output[o + 13]) = (x, y);
            a[l] = n + 41;
            output[o + 14] = a[l];
            output[o + 15] = log[l];
            // Odd lanes hold a value: the first shuffle goes to q, the second adds to p; even lanes the other way
            (output[o + 16], output[o + 17]) = odd ? (-3 + n * 13, n * 11) : (n * 11, -4 + n * 13);
            (odd ? ref x : ref y) = n * 17 + 1 + n + 2;
            (output[o + 18], output[o + 19]) = (x, y);
            (odd ? ref a[l] : ref b[l]) = n * 19;
            (output[o + 20], output[o + 21]) = (a[l], b[l]);
            (odd ? ref c[l] : ref d[l]) = inputLog[n] * 10 + 2;
            (output[o + 22], output[o + 23]) = (c[l], d[l]);
        }
    }
}

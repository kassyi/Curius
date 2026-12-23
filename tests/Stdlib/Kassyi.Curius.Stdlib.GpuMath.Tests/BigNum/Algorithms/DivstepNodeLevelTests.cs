#nullable enable

using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms.DivstepTestData;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The transform-domain level of the device divstep tree (<see cref="DivstepNodeLevel"/>): batched transforms, row
/// ranges, the lift and carry of the finish, and the apply and compose against <see cref="BigInteger"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>P-batch</b>: a batched transform of 1, 2, 4 and 8 slots at offsets 0 and 4 equals as many
/// library transforms word for word, forward and inverse, <c>m = 2^4 .. 2^14</c> (single-row and four-step); the inverse
/// of the forward transform is <c>m</c> times the input. Witness: the second to eighth transform of a batch.</description></item>
/// <item><description><b>P-rows</b>: each pass split into 1, 2, 3, 7 and 32 row ranges (uneven, starting inside a
/// transform) equals the library transform, batches of 1 and 3. Witnesses: a range starting mid-transform, and the
/// grid stride crossing into the next transform of a batch of 3.</description></item>
/// <item><description><b>P-lift</b>, <b>P-carry</b>: the finish of chosen coefficients equals
/// <c>sum c_k 2^(35 k) mod 2^R</c>, on both finish paths. Witnesses: <c>H + 1</c> (comes out as <c>-H</c>), all -1
/// (carries {-1, 0, 1}), a single -1 at the last digit of a tile, the bound <c>+-2^90</c>, all <c>2^71 - 1</c> (carry
/// state 2), random.</description></item>
/// <item><description><b>P-node</b>: apply and compose equal <see cref="BigInteger"/> at every node level
/// <c>2^6 .. 2^18</c> (<c>2^19 .. 2^24</c> Stress) for random signed data and the extremes (entries <c>+-(2^W - 1)</c>,
/// exactly <c>2^W</c>, 0, +-1; windows with the sign bit, <c>f_hi = -1</c>, all-ones).</description></item>
/// <item><description><b>P-apply</b>: a window that a real matrix zeroes below <c>W</c> leaves the fault word clear;
/// the matrix with <c>M01 + 1</c> sets it.</description></item>
/// </list>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class DivstepNodeLevelTests(ITestOutputHelper output)
{
    private const int Seed = 2846;

    private static readonly BigInteger s_centerBound =
        ((new BigInteger(4194304001u) * 2717908993u * 2113929217u) - 1) / 2;

    private static IEnumerable<(int Start, int End)> RowRanges(int rows, int parts)
    {
        // Uneven parts: the first rows % parts ranges take one row more
        var size = rows / parts;
        var extra = rows % parts;
        var start = 0;
        for (var i = 0; i < parts; i++)
        {
            var end = start + size + (i < extra ? 1 : 0);
            if (end > start)
            {
                yield return (start, end);
            }

            start = end;
        }
    }

    // The library transform, in place, of slots first .. first + count - 1 of the twin, one at a time
    private static void LibraryTransformInPlace(
        GpuWorkspace workspace, DivstepNodeLevel twin, GpuBigUInt[] tmp, int first, int count, bool inverse)
    {
        var shape = Ntt35ConvolutionLauncher.NttLaunchShape.For(twin.M);
        for (var i = 0; i < count; i++)
        {
            Ntt35ConvolutionLauncher.LaunchTablelessNttHost(workspace, twin.StackSlice(first + i, 1), tmp, shape, inverse);
        }
    }

    private static void AssertStacksEqual(DivstepNodeLevel twin, DivstepNodeLevel node, string what)
    {
        for (var s = 0; s < DivstepNodeLevel.Slots; s++)
        {
            var expected = ReadSlot(twin, s);
            var actual = ReadSlot(node, s);
            for (var q = 0; q < 3; q++)
            {
                for (var w = 0; w < node.M; w++)
                {
                    if (expected[q][w] != actual[q][w])
                    {
                        Assert.Fail($"{what}: slot {s}, prime {q}, word {w}: library {expected[q][w]}, batched {actual[q][w]}");
                    }
                }
            }
        }
    }

    private static GpuBigUInt[] Temporaries(GpuWorkspace workspace, int m) =>
        [new GpuBigUInt(workspace, m), new GpuBigUInt(workspace, m), new GpuBigUInt(workspace, m)];

    // Runs one transform as passes over row ranges (parts per pass), the transposes between them
    private static void SplitTransform(DivstepNodeLevel node, int first, int count, bool inverse, int parts)
    {
        foreach (var (start, end) in RowRanges(node.PassRows(count, inverse, 0), parts))
        {
            node.RowPass(first, count, inverse, 0, start, end);
        }

        if (node.PassRows(count, inverse, 1) == 0)
        {
            return;
        }

        node.Transpose(first, count, inverse);
        foreach (var (start, end) in RowRanges(node.PassRows(count, inverse, 1), parts))
        {
            node.RowPass(first, count, inverse, 1, start, end);
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:RowPass `_workspace, stack, stack, M, rowStart, rowEnd, firstL, inverse, applyTwiddleAfter: true, firstRows);` -> `_workspace, stack, stack, M, rowStart, rowEnd, firstL, inverse, applyTwiddleAfter: true, 0);` (twiddle from the global row index)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:Transpose `height: firstRows, matrixCount: count);` -> `height: firstRows * count, matrixCount: 1);` (one transpose over the stack)
    // input: count 2, 4, 8 at m >= 2^10
    [SkippableTheory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(14)]
    [Scenario(TestScenario.HappyPath)]
    public void Transform_BatchesOfOneTwoFourAndEight_EqualTheLibraryTransformWordForWord(int log2M)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        var m = 1 << log2M;
        var tmp = Temporaries(workspace, m);
        try
        {
            foreach (var (count, first) in new[] { (1, 0), (1, 4), (2, 0), (2, 4), (4, 0), (4, 4), (8, 0) })
            {
                foreach (var inverse in new[] { false, true })
                {
                    using var node = new DivstepNodeHarness(workspace, 32, m);
                    using var twin = new DivstepNodeHarness(workspace, 32, m);
                    FillRandomResidues(new Random(Seed + log2M), node.Node);
                    FillRandomResidues(new Random(Seed + log2M), twin.Node);
                    LibraryTransformInPlace(workspace, twin.Node, tmp, first, count, inverse);
                    node.Node.Transform(first, count, inverse);
                    AssertStacksEqual(twin.Node, node.Node, $"m=2^{log2M} count={count} first={first} inverse={inverse} (seed {Seed + log2M})");
                }
            }

            // The inverse of the forward transform is m times the input
            using var roundTrip = new DivstepNodeHarness(workspace, 32, m);
            using var original = new DivstepNodeHarness(workspace, 32, m);
            FillRandomResidues(new Random(Seed + (7 * log2M)), roundTrip.Node);
            FillRandomResidues(new Random(Seed + (7 * log2M)), original.Node);
            roundTrip.Node.Transform(4, 4, inverse: false);
            roundTrip.Node.Transform(4, 4, inverse: true);
            var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
            for (var s = 4; s < 8; s++)
            {
                var before = ReadSlot(original.Node, s);
                var after = ReadSlot(roundTrip.Node, s);
                for (var q = 0; q < 3; q++)
                {
                    for (var i = 0; i < m; i++)
                    {
                        Assert.Equal((uint)((ulong)before[q][i] * (ulong)m % primes[q].Prime), after[q][i]);
                    }
                }
            }
        }
        finally
        {
            foreach (var buffer in tmp)
            {
                buffer.Dispose();
            }
        }

        output.WriteLine($"P-batch m=2^{log2M}: ok (seed {Seed + log2M})");
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/Ntt35TablelessKernels.cu.cs:InitTwiddleAfterRows `int local = rowsPerTransform > 0 ? firstRow % rowsPerTransform : firstRow;` -> `int local = rowsPerTransform > 0 ? BlockIndex.X % rowsPerTransform : BlockIndex.X;` (rowStart ignored)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/Ntt35TablelessKernels.cu.cs:StepTwiddleAfter `step = twiddleAfter.WRowWrap;` -> `step = twiddleAfter.WRowStep;` (no boundary correction)
    // input: parts > 1 on the four-step path; count 3 at m = 2^14 (the grid stride crosses into the next transform)
    [SkippableTheory]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(9, 3)]
    [InlineData(10, 1)]
    [InlineData(10, 2)]
    [InlineData(11, 3)]
    [InlineData(11, 7)]
    [InlineData(14, 1)]
    [InlineData(14, 7)]
    [InlineData(14, 32)]
    [InlineData(16, 3)]
    [Scenario(TestScenario.Boundary)]
    public void RowPass_SplitIntoRowRanges_EqualsTheLibraryTransform(int log2M, int parts)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        var m = 1 << log2M;
        var tmp = Temporaries(workspace, m);
        try
        {
            foreach (var count in new[] { 1, 3 })
            {
                foreach (var inverse in new[] { false, true })
                {
                    var seed = Seed + log2M + parts;
                    using var split = new DivstepNodeHarness(workspace, 32, m);
                    using var twin = new DivstepNodeHarness(workspace, 32, m);
                    FillRandomResidues(new Random(seed), split.Node);
                    FillRandomResidues(new Random(seed), twin.Node);
                    LibraryTransformInPlace(workspace, twin.Node, tmp, 0, count, inverse);
                    SplitTransform(split.Node, 0, count, inverse, parts);
                    AssertStacksEqual(twin.Node, split.Node, $"m=2^{log2M} parts={parts} count={count} inverse={inverse} (seed {seed})");
                }
            }
        }
        finally
        {
            foreach (var buffer in tmp)
            {
                buffer.Dispose();
            }
        }
    }

    // The finish of one output from the coefficients in slot 4: sum c_k 2^(35 k) mod 2^(32 words); W = 2^16 runs the
    // four-step finish (m = 2^13), W = 2^11 the single-row one (m = 2^8)
    private static void CheckFinish(int entryBits, string what, Func<int, IReadOnlyList<BigInteger>> make,
        Func<BigInteger, BigInteger>? lift = null)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, entryBits);
        var node = harness.Node;
        var count = Math.Min(node.M, node.ComposeTiles * 32) - 2;
        var coefficients = make(count);
        Assert.True(coefficients.Count <= count);
        SetCoefficients(node, 4, coefficients);
        node.Finish(
            outputs: 1, loSlot: 4, loStride: 1, hiSlot: -1, hiStride: 0, shiftLimbs: 0, tiles: node.ComposeTiles,
            harness.ComposeOut, outBase: 0, outFirst: 0, outWords: node.ComposeWords, outStride: node.ComposeWords,
            checkWords: 0);
        var words = harness.ComposeOut.ToHostArray();
        var expected = DigitSum(coefficients, lift ?? (static c => c), 0, coefficients.Count);

        var got = Unsigned(words, 0, node.ComposeWords);
        var want = Mod(expected, 32 * node.ComposeWords);
        if (got != want)
        {
            var diff = got ^ want;
            Assert.Fail($"{what} (W = {entryBits}, m = {node.M}): the finish differs from sum c_k 2^(35k) from word {(int)(BigInteger.Log(diff & -diff, 2) / 32)} of {node.ComposeWords}");
        }
    }

    // sum c_k 2^(35 (k - first)) over [first, end), split in halves: a term-by-term loop shifts a number of up to
    // 35 * count bits for every term, which at W = 2^20 allocates gigabytes and breaches the test host's memory budget
    private static BigInteger DigitSum(
        IReadOnlyList<BigInteger> coefficients, Func<BigInteger, BigInteger> lift, int first, int end)
    {
        if (end - first <= 16)
        {
            var sum = BigInteger.Zero;
            for (var k = end - 1; k >= first; k--)
            {
                sum = (sum << 35) + lift(coefficients[k]);
            }

            return sum;
        }

        var middle = first + ((end - first) / 2);
        return DigitSum(coefficients, lift, first, middle)
            + (DigitSum(coefficients, lift, middle, end) << (35 * (middle - first)));
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:CenterLift `(mid == HMid && lo > HLo)` -> `(mid == HMid && lo > HLo + 1u)` (center threshold H + 1)
    // input: H + 1, which must come out as -H
    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_ResidueOfHPlusOne_IsLiftedAsMinusH(int entryBits)
    {
        var h = s_centerBound;
        var p = (2 * h) + 1;
        BigInteger[] witnesses = [h + 1, h, -h, h + 2, -h - 1, 0, h + 1, h - 1, -h + 1];
        CheckFinish(entryBits, "H + 1", _ => witnesses, c =>
        {
            var r = ((c % p) + p) % p;
            return r > h ? r - p : r;
        });
    }

    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_ChosenCoefficients_EqualTheirExactSum(int entryBits)
    {
        var h = s_centerBound;
        BigInteger[] chosen =
        [
            0, 1, -1, (BigInteger.One << 35) - 1, -((BigInteger.One << 35) - 1), BigInteger.One << 70,
            -(BigInteger.One << 70), h, -h, (BigInteger.One << 71) - 1, -((BigInteger.One << 71) - 1),
            BigInteger.One << 90, -(BigInteger.One << 90),
        ];
        CheckFinish(entryBits, "chosen", count => Enumerable.Range(0, count).Select(i => chosen[i % chosen.Length]).ToList());
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DigitOf `long part2 = (int)high2 >> 6;` -> `long part2 = (int)high2 / 64;` (truncating split)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DigitTable `table |= (uint)(q + 1L) << (2 * c);` -> `table |= (uint)(Math.Max(q, 0L) + 1L) << (2 * c);` (no state -1)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DivstepFinishCarriesKernel `carry = (ctx.Tables[(y * ctx.Tiles) + t] >> (int)(2u * carry)) & 3u;` -> `carry = 1u;` (a thread that scans more than one tile drops the carry between them; only W >= 2^20 has more than 1024 tiles per output)
    // input: all coefficients -1
    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [InlineData(1 << 20)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllMinusOne_EqualsTheExactSum(int entryBits) =>
        CheckFinish(entryBits, "all -1", count => Enumerable.Repeat(BigInteger.MinusOne, count).ToList());

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DivstepFinishWordsKernel `uint carryIn = ctx.CarryIns[tileBase];` -> `uint carryIn = Math.Max(ctx.CarryIns[tileBase], 1u);` (phase 3 skips a negative carry-in)
    // input: a single -1 at the last digit of a tile, whose carry -1 enters a zero tile
    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_SingleMinusOneAtTheLastDigitOfATile_BorrowsThroughAZeroTile(int entryBits)
    {
        foreach (var tile in new[] { 0, 1, 2, 40 })
        {
            CheckFinish(entryBits, $"single -1 in tile {tile}", count =>
            {
                var values = Enumerable.Repeat(BigInteger.Zero, count).ToList();
                if ((32 * tile) + 31 < count)
                {
                    values[(32 * tile) + 31] = BigInteger.MinusOne;
                }

                return values;
            });
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DigitTable `table |= (uint)(q + 1L) << (2 * c);` -> `table |= (uint)(Math.Min(q, 1L) + 1L) << (2 * c);` (no state 2)
    // input: all coefficients 2^71 - 1 (digit carries {0, 1, 2}, tile carry-in 2)
    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllCoefficientsTwoToThe71MinusOne_ReachCarryStateTwo(int entryBits) =>
        CheckFinish(entryBits, "all 2^71 - 1", count => Enumerable.Repeat((BigInteger.One << 71) - 1, count).ToList());

    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllCoefficientsAtTheBound_EqualTheExactSum(int entryBits)
    {
        var bound = BigInteger.One << 90;
        CheckFinish(entryBits, "all -2^90", count => Enumerable.Repeat(-bound, count).ToList());
        CheckFinish(entryBits, "all +2^90", count => Enumerable.Repeat(bound, count).ToList());
    }

    [SkippableTheory]
    [InlineData(1 << 16)]
    [InlineData(1 << 11)]
    [Scenario(TestScenario.HappyPath)]
    public void Finish_RandomCoefficientsInTheBound_EqualTheExactSum(int entryBits)
    {
        var random = new Random(Seed);
        for (var round = 0; round < 3; round++)
        {
            CheckFinish(entryBits, $"random round {round} (seed {Seed})", count =>
                Enumerable.Range(0, count).Select(_ => RandomSigned(random, 90)).ToList());
        }
    }

    internal static (BigInteger[] Left, BigInteger[] Right, BigInteger F, BigInteger G, string Name)[] NodeCases(
        Random random, int w)
    {
        var max = (BigInteger.One << w) - 1;
        var two = BigInteger.One << w;
        BigInteger[] Entries(Func<int, BigInteger> make) => [make(0), make(1), make(2), make(3)];
        var window = 2 * w;
        var minWindow = -(BigInteger.One << (window - 1));
        var maxWindow = (BigInteger.One << (window - 1)) - 1;
        var lowAllOnes = (BigInteger.One << w) - 1;
        return
        [
            (Entries(_ => RandomSigned(random, w)), Entries(_ => RandomSigned(random, w)),
                RandomTwosComplement(random, window), RandomTwosComplement(random, window), "random signed"),
            (Entries(i => i % 2 == 0 ? max : -max), Entries(i => i % 2 == 0 ? -max : max),
                RandomTwosComplement(random, window), RandomTwosComplement(random, window), "extreme entries"),
            (Entries(_ => max), Entries(_ => max), maxWindow, maxWindow, "all positive extreme"),
            (Entries(_ => -max), Entries(_ => -max), minWindow, minWindow, "all negative extreme"),
            (Entries(_ => max), Entries(_ => -max), BigInteger.MinusOne, minWindow, "same sign limbs, opposite signs"),
            (Entries(i => i == 0 ? two : (i == 3 ? BigInteger.Zero : BigInteger.One)),
                Entries(i => i == 0 ? BigInteger.Zero : two), BigInteger.MinusOne, BigInteger.One, "exactly 2^W, zero, one"),
            (Entries(i => i == 1 ? -BigInteger.One : BigInteger.Zero), Entries(i => i == 2 ? -two : BigInteger.One),
                maxWindow, minWindow, "small entries, extreme windows"),
            (Entries(_ => two), Entries(_ => -max), 12345 - two, lowAllOnes, "f_hi = -1, g all-ones low half"),
        ];
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:FieldLimb `if (signedField && j == limbs - 1)` -> `if (false && signedField && j == limbs - 1)` (top limb read unsigned)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:Compose `Pointwise(aSlot: 4, bSlot: 0, oSlot: 4);` -> `Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);` (L R instead of R L)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:FinishApply `outputs: 2, loSlot: 4, loStride: 2, hiSlot: 5, hiStride: 2, shiftLimbs: LowWords * 32 / 35, tiles: ApplyTiles,` -> `outputs: 2, loSlot: 4, loStride: 2, hiSlot: 5, hiStride: 2, shiftLimbs: (LowWords * 32 / 35) + 1, tiles: ApplyTiles,` (recombine offset s + 1)
    // input: negative entries ("all negative extreme"); random entries (R L differs from L R); W >= 2^11 (W' > 0)
    private void CheckNodes(int log2W)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 1 << log2W;
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, w);
        var node = harness.Node;
        var random = new Random(Seed + log2W);
        var cases = NodeCases(random, w);
        foreach (var (left, right, f, g, name) in cases)
        {
            Upload(harness.Left, Pack(left, node.EntryWords));
            Upload(harness.Right, Pack(right, node.EntryWords));
            Upload(harness.Window, [.. ToWords(f, node.WindowWords), .. ToWords(g, node.WindowWords)]);
            harness.Fault.Clear();
            harness.Apply();
            harness.Compose();
            var applied = harness.ApplyOut.ToHostArray();
            var composed = harness.ComposeOut.ToHostArray();
            var faulted = harness.Fault.ToHostArray()[0] != 0;

            var anyLowBits = false;
            for (var r = 0; r < 2; r++)
            {
                var y = (left[2 * r] * f) + (left[(2 * r) + 1] * g);
                var got = Unsigned(applied, r * node.OutWords, node.OutWords);
                Assert.True(Mod(y >> w, w) == got, $"W=2^{log2W} m={node.M} case '{name}' apply row {r} differs (seed {Seed + log2W})");
                anyLowBits |= Mod(y, w) != 0;
            }

            Assert.Equal(anyLowBits, faulted);
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var e = (right[2 * i] * left[j]) + (right[(2 * i) + 1] * left[2 + j]);
                    var got = Signed(composed, ((2 * i) + j) * node.ComposeWords, node.ComposeWords);
                    Assert.True(e == got, $"W=2^{log2W} m={node.M} case '{name}' compose entry {i}{j} (R L) differs (seed {Seed + log2W})");
                }
            }
        }

        output.WriteLine($"P-node W=2^{log2W}: {cases.Length} cases ok, m = {node.M}");
    }

    [SkippableTheory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [Scenario(TestScenario.HappyPath)]
    public void ApplyAndCompose_EveryNodeLevel_EqualBigInteger(int log2W) => CheckNodes(log2W);

    [SkippableTheory]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void ApplyAndCompose_LargeNodeLevels_EqualBigInteger(int log2W) => CheckNodes(log2W);

    // x^-1 mod 2^bits for odd x, by Newton iteration
    internal static BigInteger InverseMod2K(BigInteger x, int bits)
    {
        var inverse = BigInteger.One;
        for (var precision = 1; precision < bits; precision *= 2)
        {
            inverse = Mod(inverse * (2 - (x * inverse)), 2 * precision);
        }

        return Mod(inverse, bits);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:StoreWord `if (value != 0u)` -> `if (false && value != 0u)` (low-bit check skipped)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:FinishApply `output, outBase, outFirst: OutWords, outWords: OutWords, outStride: OutWords, checkWords: OutWords);` -> `output, outBase, outFirst: OutWords + 1, outWords: OutWords, outStride: OutWords, checkWords: OutWords);` (output word offset W/32 + 1)
    // input: the matrix with M01 + 1; the real matrix
    [SkippableTheory]
    [InlineData(11)]
    [InlineData(14)]
    [InlineData(16)]
    [Scenario(TestScenario.HappyPath)]
    public void Apply_MatrixThatZeroesTheLowBits_LeavesTheFaultClearAndM01PlusOneSetsIt(int log2W)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 1 << log2W;
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, w);
        var node = harness.Node;
        var random = new Random(Seed + log2W);
        var f = RandomTwosComplement(random, 2 * w) | 1;
        var g = RandomTwosComplement(random, 2 * w) | 1;
        var gInverse = InverseMod2K(Mod(g, w), w);
        var matrix = new BigInteger[4];
        for (var r = 0; r < 2; r++)
        {
            var u = RandomBits(random, w);
            matrix[2 * r] = u;
            matrix[(2 * r) + 1] = Mod(-(u * Mod(f, w) * gInverse), w);
        }

        foreach (var broken in new[] { false, true })
        {
            var entries = (BigInteger[])matrix.Clone();
            if (broken)
            {
                entries[1] += 1;
            }

            Upload(harness.Left, Pack(entries, node.EntryWords));
            Upload(harness.Window, [.. ToWords(f, node.WindowWords), .. ToWords(g, node.WindowWords)]);
            harness.Fault.Clear();
            harness.Apply();
            var faulted = harness.Fault.ToHostArray()[0] != 0;
            var applied = harness.ApplyOut.ToHostArray();
            for (var r = 0; r < 2; r++)
            {
                var y = (entries[2 * r] * f) + (entries[(2 * r) + 1] * g);
                Assert.Equal(Mod(y >> w, w), Unsigned(applied, r * node.OutWords, node.OutWords));
            }

            Assert.Equal(broken, faulted);
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:RowPass `ArgumentOutOfRangeException.ThrowIfGreaterThan(rowEnd, PassRows(count, inverse, pass));` -> `` (rows past the pass)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:RowPass `ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Slots - first);` -> `` (slots past the stack)
    // Removing the rowStart >= rowEnd check is an equivalent mutant: the row-range launcher repeats it before any launch
    [SkippableTheory]
    [InlineData(0, 4, 0, 0, 1)]
    [InlineData(4, 5, 0, 0, 0)]
    // Past the slice cache (key 7 * 8 + 9 - 1 = 64) with a non-empty range (rowEnd 1): without the slot check this is
    // an IndexOutOfRangeException
    [InlineData(7, 9, 0, 0, 1)]
    [InlineData(-1, 1, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 1, 2, 0, 0)]
    [InlineData(0, 1, 0, 2, -100_000)]
    [InlineData(0, 1, 0, -1, 0)]
    [Scenario(TestScenario.SadPath)]
    public void RowPass_SlotsOrRowsOutsideThePass_Throws(int first, int count, int pass, int rowStart, int rowEndPastPass)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, 32, 1 << 12);
        var node = harness.Node;
        var rowEnd = (count is > 0 and <= DivstepNodeLevel.Slots && pass is 0 or 1 ? node.PassRows(count, false, pass) : 0) + rowEndPastPass;
        Assert.Throws<ArgumentOutOfRangeException>(() => node.RowPass(first, count, false, pass, rowStart, rowEnd));
    }

    // An empty or reversed range is refused by RowPass itself, naming rowStart; the row-range launcher behind it names
    // rowEnd, so the parameter name tells the two checks apart
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:RowPass `ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowStart, rowEnd);` -> `` (both rows)
    // mutant: the same line -> `ArgumentOutOfRangeException.ThrowIfGreaterThan(rowStart, rowEnd);` (the empty row)
    [SkippableTheory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [Scenario(TestScenario.SadPath)]
    public void RowPass_EmptyOrReversedRange_ThrowsForRowStart(int rowStart, int rowEnd)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, 32, 1 << 12);
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => harness.Node.RowPass(0, 1, false, 0, rowStart, rowEnd));
        Assert.Equal("rowStart", exception.ParamName);
    }

    // A node operand (an entry the unpack reads) with a top word of 2 sets the fault word
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Apply_EntryTopWordOfTwo_SetsTheFault()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var harness = new DivstepNodeHarness(workspace, 1 << 14);
        var node = harness.Node;
        var host = new uint[4 * node.EntryWords];
        host[(2 * node.EntryWords) + node.EntryWords - 1] = 2;
        Upload(harness.Left, host);
        harness.Fault.Clear();
        harness.Apply();
        Assert.NotEqual(0u, harness.Fault.ToHostArray()[0]);
    }
}

#nullable enable

using System.Globalization;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Throwaway correctness probe for #2846 lane L2 step 1 (never committed): the signed, batched transform-domain node of
/// design-l2.md against the library transform and against <see cref="BigInteger"/>.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked (the design's names in brackets):
/// <list type="bullet">
/// <item><description><b>P-batch</b>: a batched transform of 1, 2, 4 and 8 slots, at slot offsets 0 and 4, equals the same
/// number of library transforms word for word, forward and inverse, for <c>m = 2^4 .. 2^14</c> (normal) and
/// <c>2^15 .. 2^20</c> (stress), single-row and four-step; the inverse of the forward transform is <c>m</c> times the
/// input. Witness: the second to eighth transform of a batch, whose rows a global row index twiddles wrongly.</description></item>
/// <item><description><b>P-rows</b>: a pass split into 1, 2, 3, 7 and 32 row ranges equals the library transform (so every split equals the unsplit pass), on the single-row and the four-step path.</description></item>
/// <item><description><b>P-lift</b> and <b>P-carry</b>: the finish of chosen coefficients equals
/// <c>sum c_k 2^(35 k) mod 2^R</c>. Witnesses: <c>H + 1</c> (comes out as <c>-H</c>), all <c>-1</c>, a single <c>-1</c>
/// at the last digit of a tile, the negative bound, all <c>2^71 - 1</c> (carry state 2), random.</description></item>
/// <item><description><b>P-node</b>: apply and compose equal <see cref="BigInteger"/> for signed random data and the
/// extreme data (entries <c>+-(2^W - 1)</c>, <c>2^W</c>, 0, <c>+-1</c>; all-ones windows, the extreme windows).</description></item>
/// <item><description><b>P-apply</b>: a window that a real matrix zeroes below bit <c>W</c> leaves <c>Fault</c> clear, a
/// matrix with <c>M01 + 1</c> sets it.</description></item>
/// </list>
/// A mutant is selected by the environment variable <c>GCD_PROBE_MUTANT</c> (see <see cref="HalfGcdSignedNode"/>); the
/// tests must fail with it and pass without.
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeProbeTests
{
    private const int Seed = 2846;

    private readonly ITestOutputHelper _output;

    public HalfGcdSignedNodeProbeTests(ITestOutputHelper output)
    {
        _output = output;

        // xUnit builds one instance per test, so this line starts the output of every test that runs a mutant
        if (Mutant != 0)
        {
            _output.WriteLine($"MUTANT {Mutant} ACTIVE: this run must fail");
        }
    }

    // The mutant comes from the environment variable GCD_PROBE_MUTANT only (or from a mutant class below), so a normal
    // run never picks one up from a file left behind
    protected virtual int Mutant =>
        int.TryParse(Environment.GetEnvironmentVariable("GCD_PROBE_MUTANT"), out var value) ? value : 0;

    private void Print(string line) => _output.WriteLine(line);

    private static BigInteger Mod(BigInteger value, int bits)
    {
        var modulus = BigInteger.One << bits;
        var r = value % modulus;
        return r.Sign < 0 ? r + modulus : r;
    }

    private static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        var bytes = Mod(value, 32 * words).ToByteArray(isUnsigned: true, isBigEndian: false);
        for (var i = 0; i < bytes.Length; i++)
        {
            result[i / 4] |= (uint)bytes[i] << (8 * (i % 4));
        }

        return result;
    }

    private static uint[] Pack(IReadOnlyList<BigInteger> values, int words)
    {
        var result = new uint[values.Count * words];
        for (var i = 0; i < values.Count; i++)
        {
            ToWords(values[i], words).CopyTo(result, i * words);
        }

        return result;
    }

    private static BigInteger Unsigned(uint[] words, int offset, int count)
    {
        var bytes = new byte[count * 4];
        for (var i = 0; i < count; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), words[offset + i]);
        }

        return new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
    }

    private static void Upload(GpuBigUInt destination, uint[] host)
    {
        using var temporary = new GpuBigUInt(destination.Workspace, host);
        destination.CopyFrom(temporary);
    }

    private static BigInteger RandomBits(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8];
        random.NextBytes(bytes);
        var value = new BigInteger(bytes, isUnsigned: true);
        return value & ((BigInteger.One << bits) - 1);
    }

    // Uniform in [-2^bits, 2^bits]-ish: a random magnitude of bits bits with a random sign
    private static BigInteger RandomSigned(Random random, int bits) =>
        random.Next(2) == 0 ? RandomBits(random, bits) : -RandomBits(random, bits);

    // A two's complement number of bits bits: any bit pattern
    private static BigInteger RandomTwosComplement(Random random, int bits)
    {
        var u = RandomBits(random, bits);
        return u >= (BigInteger.One << (bits - 1)) ? u - (BigInteger.One << bits) : u;
    }

    private HalfGcdSignedNode NewNode(GpuWorkspace workspace, int entryBits, int batch, int? transformLength = null)
    {
        var node = new HalfGcdSignedNode(workspace, entryBits, batch, sharedTmp: null, transformLength)
        {
            Mutant = Mutant,
        };
        return node;
    }

    // Random residues, one slot and one prime at a time (the host holds one slot), in the same order for every node
    // filled from the same seed, so a twin node holds the same stack
    private static void FillRandomResidues(Random random, HalfGcdSignedNode node)
    {
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        for (var q = 0; q < 3; q++)
        {
            for (var s = 0; s < 8; s++)
            {
                var host = new uint[node.M];
                for (var i = 0; i < host.Length; i++)
                {
                    host[i] = (uint)random.NextInt64(primes[q].Prime);
                }

                Upload(node.StackSlice(s, 1)[q], host);
            }
        }
    }

    // One slot of the stack on the host, three primes
    private static uint[][] ReadSlot(HalfGcdSignedNode node, int slot)
    {
        var s = node.StackSlice(slot, 1);
        return [s[0].ToHostArray(), s[1].ToHostArray(), s[2].ToHostArray()];
    }

    // The library transform, in place, of each slot first .. first + count - 1 of the twin (one transform at a time)
    private static void LibraryTransformInPlace(
        GpuWorkspace workspace, HalfGcdSignedNode twin, int first, int count, bool inverse)
    {
        var shape = Ntt35ConvolutionLauncher.NttLaunchShape.For(twin.M);
        for (var i = 0; i < count; i++)
        {
            Ntt35ConvolutionLauncher.LaunchTablelessNttHost(
                workspace, twin.StackSlice(first + i, 1), twin.TmpSlice(first + i, 1), shape, inverse);
        }
    }

    // Every slot of the node equals the same slot of the twin, word for word; the host holds two slots at a time
    private static void AssertStacksEqual(HalfGcdSignedNode twin, HalfGcdSignedNode node, string what)
    {
        for (var s = 0; s < 8; s++)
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

    private void CheckOneBatch(GpuWorkspace workspace, int log2M, int count, int first, bool inverse)
    {
        // The library transforms run in place on a twin node with the same data, and the two stacks are compared one
        // slot at a time: the slots of the batch hold the library transform, the slots outside it stay as they were
        var m = 1 << log2M;
        using var node = NewNode(workspace, 32, batch: 8, m);
        using var twin = NewNode(workspace, 32, batch: 8, m);
        FillRandomResidues(new Random(Seed + log2M), node);
        FillRandomResidues(new Random(Seed + log2M), twin);
        LibraryTransformInPlace(workspace, twin, first, count, inverse);
        node.Transform(first, count, inverse);
        AssertStacksEqual(twin, node, $"m=2^{log2M} count={count} first={first} inverse={inverse} (seed {Seed + log2M})");
    }

    private void CheckBatchedTransform(int log2M)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        var m = 1 << log2M;
        foreach (var (count, first) in new[] { (1, 0), (1, 4), (2, 0), (2, 4), (4, 0), (4, 4), (8, 0) })
        {
            foreach (var inverse in new[] { false, true })
            {
                CheckOneBatch(workspace, log2M, count, first, inverse);
            }
        }

        // The inverse of the forward transform is m times the input (4 slots, offset 4), against the twin's input
        {
            using var node = NewNode(workspace, 32, batch: 4, m);
            using var twin = NewNode(workspace, 32, batch: 4, m);
            FillRandomResidues(new Random(Seed + (7 * log2M)), node);
            FillRandomResidues(new Random(Seed + (7 * log2M)), twin);
            node.Transform(4, 4, inverse: false);
            node.Transform(4, 4, inverse: true);
            var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
            for (var s = 4; s < 8; s++)
            {
                var before = ReadSlot(twin, s);
                var after = ReadSlot(node, s);
                for (var q = 0; q < 3; q++)
                {
                    for (var i = 0; i < m; i++)
                    {
                        var expected = (uint)((ulong)before[q][i] * (ulong)m % primes[q].Prime);
                        Assert.Equal(expected, after[q][i]);
                    }
                }
            }
        }

        Print($"P-batch m=2^{log2M}: ok (seed {Seed + log2M}), process peak paged {System.Diagnostics.Process.GetCurrentProcess().PeakPagedMemorySize64 >> 20} MB");
    }

    [SkippableTheory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [Scenario(TestScenario.HappyPath)]
    public void BatchedTransform_OneTwoFourAndEightSlots_EqualsTheLibraryTransformWordForWord(int log2M) =>
        CheckBatchedTransform(log2M);

    [SkippableTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void BatchedTransform_LargeLengths_EqualsTheLibraryTransformWordForWord(int log2M) =>
        CheckBatchedTransform(log2M);

    // mutant 104: Ntt35TablelessKernels.cu.cs:InitTwiddleAfterRows `startRow = firstRow` -> `BlockIndex.X` (rowStart
    // ignored) fails the splits with parts > 1 on the four-step path; mutant 103: the same member, `wRowWrap` -> `wRowStep`
    // (no boundary correction) fails parts = 1 at m = 2^14 and P-batch at m = 2^11 .. 2^14
    // P-rows: each pass split into parts row ranges (uneven, starting inside a transform) equals the library transform
    // of every slot, so parts = 1 is the unsplit pass against the same reference and every split equals it. Batches of
    // 1 and 3 at offset 0, forward and inverse. m <= 512 is the single-row path, where a range is a run of transforms.
    // Witnesses: the twiddle state of a range that starts mid-transform (rowStart), and the grid stride crossing into
    // the next transform of a batch of 3 (the boundary correction of the step).
    [SkippableTheory]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(9, 3)]
    [InlineData(9, 7)]
    [InlineData(10, 1)]
    [InlineData(10, 2)]
    [InlineData(11, 3)]
    [InlineData(11, 7)]
    [InlineData(14, 1)]
    [InlineData(14, 32)]
    [InlineData(14, 7)]
    [InlineData(16, 3)]
    [Scenario(TestScenario.Boundary)]
    public void BatchedTransform_SplitIntoRowRanges_EqualsTheUnsplitPass(int log2M, int parts)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        var m = 1 << log2M;
        foreach (var count in new[] { 1, 3 })
        {
            foreach (var inverse in new[] { false, true })
            {
                var seed = Seed + log2M + parts;
                using var split = NewNode(workspace, 32, batch: 4, m);
                using var twin = NewNode(workspace, 32, batch: 4, m);
                FillRandomResidues(new Random(seed), split);
                FillRandomResidues(new Random(seed), twin);
                LibraryTransformInPlace(workspace, twin, 0, count, inverse);
                split.Transform(0, count, inverse, parts);
                AssertStacksEqual(twin, split, $"m=2^{log2M} parts={parts} count={count} inverse={inverse} (seed {seed})");
            }
        }
    }

    // L4 of the review: the unpack and the finish tile the stack in 32 x 32 tiles, so below m = 1024 (N1 < 32) they
    // would launch no block and write nothing; the node refuses such a length instead of running silently
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Node_TransformLengthBelow1024_ThrowsInsteadOfWritingNothing()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var node = NewNode(workspace, 1 << 13, batch: 8);
        Assert.Equal(512, node.M);
        Assert.Throws<NotSupportedException>(node.Apply);
        Assert.Throws<NotSupportedException>(node.Compose);
        using var supported = NewNode(workspace, 1 << 14, batch: 8);
        Assert.Equal(1024, supported.M);
    }

    // The coefficients of a finish check: the value sum c_k 2^(35 k) mod 2^(32 words) from the first output of the stack
    private void CheckFinish(string what, IReadOnlyList<BigInteger> coefficients, BigInteger[]? expectedCoefficients = null)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);

        // W = 2^16: 2 W / 32 + 1 words = 4097 words, 118 tiles, m = 2^13
        using var node = NewNode(workspace, 1 << 16, batch: 4);
        var digits = node.ComposeWords * 32 / 35;
        Assert.True(coefficients.Count <= node.M);
        node.SetCoefficients(4, coefficients);
        node.RunFinish(
            outputs: 1, loSlot: 4, loStride: 1, hiSlot: -1, hiStride: 0, shiftLimbs: 0, tiles: node.ComposeTiles,
            node.ComposeOut, outFirst: 0, outWords: node.ComposeWords, outStride: node.ComposeWords, checkWords: 0);
        var words = node.ComposeOut.ToHostArray();
        var expected = BigInteger.Zero;
        var used = expectedCoefficients ?? coefficients.ToArray();
        for (var k = 0; k < used.Length && k <= digits + 1; k++)
        {
            expected += used[k] << (35 * k);
        }

        var got = Unsigned(words, 0, node.ComposeWords);
        var want = Mod(expected, 32 * node.ComposeWords);
        if (got != want)
        {
            var diff = got ^ want;
            Assert.Fail($"{what}: finish differs from sum c_k 2^(35k); first differing word {(int)(BigInteger.Log(diff & -diff, 2) / 32)} of {node.ComposeWords}");
        }
    }

    private static BigInteger CenterBound => (new BigInteger(4194304001u) * 2717908993u * 2113929217u - 1) / 2;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_ChosenCoefficients_EqualTheirExactSum()
    {
        var h = CenterBound;
        BigInteger[] chosen =
        [
            0, 1, -1, (BigInteger.One << 35) - 1, -((BigInteger.One << 35) - 1), BigInteger.One << 70, -(BigInteger.One << 70),
            h, -h, (BigInteger.One << 71) - 1, -((BigInteger.One << 71) - 1), BigInteger.One << 90, -(BigInteger.One << 90),
        ];
        var values = new List<BigInteger>();
        for (var i = 0; i < 4000; i++)
        {
            values.Add(chosen[i % chosen.Length]);
        }

        CheckFinish("chosen", values);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_ResidueOfHPlusOne_IsLiftedAsMinusH()
    {
        var h = CenterBound;
        BigInteger[] witnesses = [h + 1, h, -h, h + 2, -h - 1, 0, h + 1, h - 1, -h + 1];
        var values = new List<BigInteger>();
        var expected = new List<BigInteger>();
        foreach (var w in witnesses)
        {
            values.Add(w);

            // The residue of c mod P is all the finish sees: c in (H, P) is centered to c - P
            var p = (2 * h) + 1;
            var r = ((w % p) + p) % p;
            expected.Add(r > h ? r - p : r);
        }

        CheckFinish("H+1", values, [.. expected]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllMinusOne_EqualsTheExactSum()
    {
        var values = Enumerable.Repeat(BigInteger.MinusOne, 3500).ToList();
        CheckFinish("all -1", values);
    }

    // mutant 6: HalfGcdSignedNodeProbeKernels.cu.cs:SignedFinishWordsKernel, a carry-in of -1 taken as 0 (phase 3 skips a
    // negative carry-in); input: the single -1 at the last digit of a tile, whose carry -1 enters a zero tile
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_SingleMinusOneAtTheLastDigitOfATile_BorrowsThroughAZeroTile()
    {
        foreach (var tile in new[] { 0, 1, 5, 40 })
        {
            var values = Enumerable.Repeat(BigInteger.Zero, 3500).ToList();
            values[(32 * tile) + 31] = BigInteger.MinusOne;
            CheckFinish($"single -1 at digit {(32 * tile) + 31}", values);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllCoefficientsTwoToThe71MinusOne_ReachCarryStateTwo()
    {
        var values = Enumerable.Repeat((BigInteger.One << 71) - 1, 3500).ToList();
        CheckFinish("all 2^71-1", values);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Finish_AllCoefficientsAtTheNegativeBound_EqualsTheExactSum()
    {
        var bound = BigInteger.One << 90;
        CheckFinish("all -2^90", Enumerable.Repeat(-bound, 3500).ToList());
        CheckFinish("all +2^90", Enumerable.Repeat(bound, 3500).ToList());
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Finish_RandomCoefficientsInTheBound_EqualTheExactSum()
    {
        var random = new Random(Seed);
        for (var round = 0; round < 3; round++)
        {
            var values = new List<BigInteger>();
            for (var i = 0; i < 4000; i++)
            {
                values.Add(RandomSigned(random, 90));
            }

            CheckFinish($"random round {round} (seed {Seed})", values);
        }
    }

    private static (BigInteger[] Left, BigInteger[] Right, BigInteger F, BigInteger G, string Name)[] NodeCases(
        Random random, int w)
    {
        var max = (BigInteger.One << w) - 1;
        var two = BigInteger.One << w;
        BigInteger[] Entries(Func<int, BigInteger> make) => [make(0), make(1), make(2), make(3)];
        var window = 2 * w;
        var minWindow = -(BigInteger.One << (window - 1));
        var maxWindow = (BigInteger.One << (window - 1)) - 1;
        var cases = new List<(BigInteger[], BigInteger[], BigInteger, BigInteger, string)>
        {
            (Entries(_ => RandomSigned(random, w)), Entries(_ => RandomSigned(random, w)),
                RandomTwosComplement(random, window), RandomTwosComplement(random, window), "random signed"),
            (Entries(i => i % 2 == 0 ? max : -max), Entries(i => i % 2 == 0 ? -max : max),
                RandomTwosComplement(random, window), RandomTwosComplement(random, window), "extreme entries"),
            (Entries(_ => max), Entries(_ => max), maxWindow, maxWindow, "all positive extreme"),
            (Entries(_ => -max), Entries(_ => -max), minWindow, minWindow, "all negative extreme"),
            (Entries(_ => max), Entries(_ => -max), BigInteger.MinusOne, minWindow, "same sign limbs, opposite signs"),
            (Entries(i => i == 0 ? two : (i == 3 ? BigInteger.Zero : BigInteger.One)), Entries(i => i == 0 ? BigInteger.Zero : two),
                BigInteger.MinusOne, BigInteger.One, "exactly 2^W, zero, one"),
            (Entries(i => i == 1 ? -BigInteger.One : BigInteger.Zero), Entries(i => i == 2 ? -two : BigInteger.One),
                maxWindow, minWindow, "small entries, extreme windows"),
        };
        return [.. cases];
    }

    private void CheckNodes(int log2W, int batch = 8)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 1 << log2W;
        using var workspace = new GpuWorkspace(1 << 24);
        using var node = NewNode(workspace, w, batch);
        var random = new Random(Seed + log2W);
        var cases = NodeCases(random, w);
        foreach (var (left, right, f, g, name) in cases)
        {
            Upload(node.Left, Pack(left, node.EntryWords));
            Upload(node.Right, Pack(right, node.EntryWords));
            Upload(node.Window, [.. ToWords(f, node.WindowWords), .. ToWords(g, node.WindowWords)]);
            node.Fault.Clear();
            node.Apply();
            node.Compose();
            var applied = node.ApplyOut.ToHostArray();
            var composed = node.ComposeOut.ToHostArray();
            var faulted = node.Fault.ToHostArray()[0] != 0;

            var anyLowBits = false;
            for (var r = 0; r < 2; r++)
            {
                var y = (left[2 * r] * f) + (left[(2 * r) + 1] * g);
                var expected = Mod(y >> w, w);
                var got = Unsigned(applied, r * node.OutWords, node.OutWords);
                Assert.True(expected == got, $"W=2^{log2W} case '{name}' apply row {r} differs (seed {Seed + log2W})");
                anyLowBits |= Mod(y, w) != 0;
            }

            Assert.Equal(anyLowBits, faulted);
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var e = (right[2 * i] * left[j]) + (right[(2 * i) + 1] * left[2 + j]);
                    var expected = Mod(e, 32 * node.ComposeWords);
                    var got = Unsigned(composed, ((2 * i) + j) * node.ComposeWords, node.ComposeWords);
                    Assert.True(expected == got, $"W=2^{log2W} case '{name}' compose entry {i}{j} (R L) differs (seed {Seed + log2W})");
                }
            }
        }

        Print($"P-node W=2^{log2W} batch {batch}: {cases.Length} cases ok, m={node.M}");
    }

    [SkippableTheory]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [Scenario(TestScenario.HappyPath)]
    public void Node_ApplyAndComposeAtLevel_EqualBigInteger(int log2W) => CheckNodes(log2W);

    [SkippableTheory]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void Node_ApplyAndComposeAtLargeLevel_EqualBigInteger(int log2W) => CheckNodes(log2W);

    // P-node in batches of 4 (the transforms of the 8-stack in two launches of 4 slots; the timing variant
    // signed_batch4): the same cases against BigInteger
    [SkippableTheory]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [Scenario(TestScenario.HappyPath)]
    public void Node_ApplyAndComposeInBatchesOfFour_EqualBigInteger(int log2W) => CheckNodes(log2W, batch: 4);

    [SkippableTheory]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void Node_ApplyAndComposeInBatchesOfFourAtLargeLevel_EqualBigInteger(int log2W) =>
        CheckNodes(log2W, batch: 4);

    // x^-1 mod 2^bits for odd x, by Newton iteration
    private static BigInteger InverseMod2k(BigInteger x, int bits)
    {
        var inverse = BigInteger.One;
        for (var precision = 1; precision < bits; precision *= 2)
        {
            inverse = Mod(inverse * (2 - (x * inverse)), 2 * precision);
        }

        return Mod(inverse, bits);
    }

    [SkippableTheory]
    [InlineData(16)]
    [InlineData(18)]
    [Scenario(TestScenario.HappyPath)]
    public void Apply_MatrixThatZeroesTheLowBits_LeavesFaultClear(int log2W)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 1 << log2W;
        using var workspace = new GpuWorkspace(1 << 24);
        using var node = NewNode(workspace, w, batch: 8);
        var random = new Random(Seed + log2W);
        var f = RandomTwosComplement(random, 2 * w) | 1;
        var g = RandomTwosComplement(random, 2 * w) | 1;
        var gInverse = InverseMod2k(Mod(g, w), w);
        BigInteger[] matrix = new BigInteger[4];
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

            Upload(node.Left, Pack(entries, node.EntryWords));
            Upload(node.Window, [.. ToWords(f, node.WindowWords), .. ToWords(g, node.WindowWords)]);
            node.Fault.Clear();
            node.Apply();
            var faulted = node.Fault.ToHostArray()[0] != 0;
            var applied = node.ApplyOut.ToHostArray();
            for (var r = 0; r < 2; r++)
            {
                var y = (entries[2 * r] * f) + (entries[(2 * r) + 1] * g);
                Assert.Equal(Mod(y >> w, w), Unsigned(applied, r * node.OutWords, node.OutWords));
            }

            // mutant 7: HalfGcdSignedNodeProbeKernels.cu.cs:StoreWord `value != 0u` never sets Fault (low-bit check
            // skipped); input: the matrix with M01 + 1
            Assert.Equal(broken, faulted);
        }
    }
}

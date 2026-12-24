#nullable enable

using System.Numerics;
using Xunit.Abstractions;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms.DivstepTestData;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The tiled level of the device divstep tree (<see cref="DivstepTiledLevel"/>) against <see cref="BigInteger"/>.
/// </summary>
/// <remarks>
/// <b>P-tiled</b>: the apply and the compose at <c>n</c> = 2, 31, 32, 33, 256, 2048 (<c>2^16</c>) and 4096 (<c>2^17</c>)
/// words equal <see cref="BigInteger"/>, with top words <c>t</c> of -1, 0 and 1 on both operands. Witnesses of the carry
/// states (more than one 32-word carry chunk from <c>n = 33</c> on): state 1 from the entries
/// <c>(2^W - 1, -(2^W - 1))</c> with windows <c>2^(2W-1) - 1</c>; state -1 from the compose of entries
/// <c>-(2^W - 1)</c>.
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class DivstepTiledLevelTests(ITestOutputHelper output)
{
    private const int Seed = 2847;

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.Tiled.cu.cs:DivstepTiledColumnKernel `AddSigned(ta * (long)ctx.Matrices[bBase + i], ref lo, ref hi);` -> `` (t_a U_b dropped)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.Tiled.cu.cs:TiledWordTable `table |= (uint)(q + 1L) << (2 * c);` -> `table |= (uint)(Math.Max(q, 0L) + 1L) << (2 * c);` (select over {0, 1})
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.Tiled.cu.cs:TiledWordTable `table |= (uint)(q + 1L) << (2 * c);` -> `table |= (uint)(Math.Min(q, 0L) + 1L) << (2 * c);` (select over {-1, 0})
    // input: negative entries (t = -1); the compose of entries -(2^W - 1) (state -1); the apply witness of state 1
    [SkippableTheory]
    [InlineData(2)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(256)]
    [InlineData(2048)]
    [InlineData(4096)]
    [Scenario(TestScenario.HappyPath)]
    public void ApplyAndCompose_SignedEntriesAndWindows_EqualBigInteger(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 32 * words;
        var entryWords = words + 1;
        using var workspace = new GpuWorkspace(1 << 24);
        using var matrices = new GpuBigUInt(workspace, 8 * entryWords);
        using var windows = new GpuBigUInt(workspace, 4 * words);
        using var applied = new GpuBigUInt(workspace, 2 * words);
        using var composed = new GpuBigUInt(workspace, 4 * ((2 * words) + 1));
        using var partials = new GpuBigUInt(workspace, DivstepTiledLevel.PartialWords(words));
        using var columns = new GpuBigUInt(workspace, DivstepTiledLevel.ColumnWords(words));
        using var fault = new GpuBigUInt(workspace, 1);
        var tiled = new DivstepTiledLevel(workspace, words, partials, columns, fault);
        var chunk = DivstepTiledLevel.CarryChunkWords((2 * words) + 1);
        output.WriteLine($"n = {words}: carry chunk {chunk} words, {(2 * words) + 1} words per entry, {DivstepTiledLevel.LaunchSize(words)} partial tile");
        if (words >= 33)
        {
            Assert.True((2 * words) > chunk, "a witness must cross a carry chunk boundary");
        }

        var random = new Random(Seed + words);
        var max = (BigInteger.One << w) - 1;
        var maxWindow = (BigInteger.One << ((2 * w) - 1)) - 1;
        var cases = DivstepNodeLevelTests.NodeCases(random, w).ToList();
        cases.Add(([max, -max, max, -max], [-max, -max, -max, -max], maxWindow, maxWindow, "carry state 1 witness"));
        foreach (var (left, right, f, g, name) in cases)
        {
            Upload(matrices, [.. Pack(left, entryWords), .. Pack(right, entryWords)]);
            Upload(windows, [.. ToWords(f, 2 * words), .. ToWords(g, 2 * words)]);
            fault.Clear();
            tiled.Apply(matrices, 0, windows, 0, 2 * words, fault, 0, applied, 0);
            tiled.Compose(matrices, 4 * entryWords, 0, composed, 0);
            var applyHost = applied.ToHostArray();
            var composeHost = composed.ToHostArray();
            var anyLowBits = false;
            for (var r = 0; r < 2; r++)
            {
                var y = (left[2 * r] * f) + (left[(2 * r) + 1] * g);
                Assert.True(Mod(y >> w, w) == Unsigned(applyHost, r * words, words), $"n={words} case '{name}' apply row {r} differs (seed {Seed + words})");
                anyLowBits |= Mod(y, w) != 0;
            }

            Assert.Equal(anyLowBits, fault.ToHostArray()[0] != 0);
            for (var i = 0; i < 2; i++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var e = (right[2 * i] * left[j]) + (right[(2 * i) + 1] * left[2 + j]);
                    var got = Signed(composeHost, ((2 * i) + j) * ((2 * words) + 1), (2 * words) + 1);
                    Assert.True(e == got, $"n={words} case '{name}' compose entry {i}{j} (R L) differs (seed {Seed + words})");
                }
            }
        }
    }

    // The low-bit check of the tiled apply: a real matrix that zeroes the low W bits leaves the fault clear, M01 + 1
    // sets it
    [SkippableTheory]
    [InlineData(2)]
    [InlineData(33)]
    [InlineData(2048)]
    [Scenario(TestScenario.HappyPath)]
    public void Apply_MatrixThatZeroesTheLowBits_LeavesTheFaultClearAndM01PlusOneSetsIt(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 32 * words;
        var entryWords = words + 1;
        using var workspace = new GpuWorkspace(1 << 24);
        using var matrices = new GpuBigUInt(workspace, 4 * entryWords);
        using var windows = new GpuBigUInt(workspace, 4 * words);
        using var applied = new GpuBigUInt(workspace, 2 * words);
        using var partials = new GpuBigUInt(workspace, DivstepTiledLevel.PartialWords(words));
        using var columns = new GpuBigUInt(workspace, DivstepTiledLevel.ColumnWords(words));
        using var fault = new GpuBigUInt(workspace, 1);
        var tiled = new DivstepTiledLevel(workspace, words, partials, columns, fault);
        var random = new Random(Seed + (3 * words));
        var f = RandomTwosComplement(random, 2 * w) | 1;
        var g = RandomTwosComplement(random, 2 * w) | 1;
        var gInverse = DivstepNodeLevelTests.InverseMod2K(Mod(g, w), w);
        var matrix = new BigInteger[4];
        for (var r = 0; r < 2; r++)
        {
            var u = RandomBits(random, w) - (BigInteger.One << (w - 1));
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

            Upload(matrices, Pack(entries, entryWords));
            Upload(windows, [.. ToWords(f, 2 * words), .. ToWords(g, 2 * words)]);
            fault.Clear();
            tiled.Apply(matrices, 0, windows, 0, 2 * words, fault, 0, applied, 0);
            var host = applied.ToHostArray();
            for (var r = 0; r < 2; r++)
            {
                var y = (entries[2 * r] * f) + (entries[(2 * r) + 1] * g);
                Assert.Equal(Mod(y >> w, w), Unsigned(host, r * words, words));
            }

            Assert.Equal(broken, fault.ToHostArray()[0] != 0);
        }
    }
}

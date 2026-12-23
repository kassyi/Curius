#nullable enable

using System.Numerics;
using Xunit.Abstractions;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms.DivstepTestData;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The block-width node (<see cref="DivstepBlockNode"/>) used between blocks, against <see cref="BigInteger"/>.
/// </summary>
/// <remarks>
/// <b>P-block-node</b>: after <see cref="DivstepBlockNode.ForwardMatrix"/> of the matrix <c>M</c> of <c>T</c> plain
/// divsteps, <see cref="DivstepBlockNode.ApplyWindow"/> in both operand forms gives the low <c>T</c> bits of
/// <c>2^-T M (f; g)</c> with the fault word clear, and the pieces of <see cref="DivstepBlockNode.ProductPiece"/> added
/// at word offset <c>p T / 32</c> give <c>M (f; g)</c> in full. Data: negative <c>f</c> and <c>g</c>, <c>g = 0</c>,
/// <c>f</c> wider than <c>2T</c>, a short top piece.
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class DivstepBlockNodeTests(ITestOutputHelper output)
{
    private const int Seed = 2849;

    private static (BigInteger F, BigInteger G, string Name)[] Operands(Random random, int t) =>
    [
        (RandomTwosComplement(random, 2 * t) | 1, RandomTwosComplement(random, 2 * t), "random, 2T bits"),
        (-(RandomBits(random, (3 * t) + 17) | 1), -RandomBits(random, (2 * t) + 5), "negative f and g, f wider than 2T"),
        (RandomBits(random, (2 * t) + 40) | 1, BigInteger.Zero, "g = 0, short top piece"),
        (-(RandomBits(random, t / 2) | 1), RandomBits(random, (4 * t) - 3), "f narrower than one row, g of four pieces"),
    ];

    /// <summary>The matrix of <c>T</c> plain divsteps of <paramref name="f"/> and <paramref name="g"/> from delta 1.</summary>
    private static BigInteger[] DivstepMatrix(BigInteger f, BigInteger g, int t) =>
        HostDivstepLeafTests.Reference(1, Mod(f, t), Mod(g, t), t).M;

    /// <summary>A matrix with entries below <c>2^T</c> whose rows send <c>(f; g)</c> to multiples of <c>2^T</c>.</summary>
    private static BigInteger[] ZeroingMatrix(Random random, BigInteger f, BigInteger g, int t)
    {
        var fInverse = DivstepNodeLevelTests.InverseMod2K(Mod(f, t), t);
        var matrix = new BigInteger[4];
        for (var r = 0; r < 2; r++)
        {
            var v = RandomTwosComplement(random, t);
            matrix[(2 * r) + 1] = v;
            matrix[2 * r] = Mod(-(v * Mod(g, t) * fInverse), t);
        }

        return matrix;
    }

    private static uint[] SignWords(BigInteger f, BigInteger g) => [f.Sign < 0 ? 1u : 0u, g.Sign < 0 ? 1u : 0u];

    private static int WordsOf(BigInteger value) =>
        Math.Max(1, (int)((BigInteger.Abs(value).GetBitLength() + 32) / 32));

    private void CheckBlock(DivstepBlockNode block, BigInteger[] matrix, BigInteger f, BigInteger g, string what, bool pieces)
    {
        var t = block.BlockSteps;
        var workspace = block.Fault.Workspace;
        using var entries = new GpuBigUInt(workspace, Pack(matrix, block.EntryWords));
        using var window = new GpuBigUInt(workspace, 2 * block.WindowWords);
        using var signs = new GpuBigUInt(workspace, SignWords(f, g));
        block.ClearFault();
        block.ForwardMatrix(entries);
        var rows = new[] { (matrix[0] * f) + (matrix[1] * g), (matrix[2] * f) + (matrix[3] * g) };
        Assert.True(Mod(rows[0], t).IsZero && Mod(rows[1], t).IsZero, $"{what}: the matrix leaves low bits");

        foreach (var form in new[] { DivstepOperandForm.TwosComplement, DivstepOperandForm.SignMagnitude })
        {
            var twos = form == DivstepOperandForm.TwosComplement;
            using var fWords = new GpuBigUInt(workspace, twos ? ToWords(f, WordsOf(f)) : ToWords(BigInteger.Abs(f), WordsOf(f)));
            using var gWords = new GpuBigUInt(workspace, twos ? ToWords(g, WordsOf(g)) : ToWords(BigInteger.Abs(g), WordsOf(g)));
            block.ApplyWindow(fWords, gWords, signs, form, window);
            var got = window.ToHostArray();
            for (var r = 0; r < 2; r++)
            {
                Assert.True(
                    Mod(rows[r] >> t, t) == Unsigned(got, r * block.WindowWords, block.WindowWords),
                    $"{what} {form}: apply row {r} differs");
            }

            Assert.True(block.Fault.ToHostArray()[0] == 0, $"{what} {form}: the fault word is set");
        }

        if (!pieces)
        {
            return;
        }

        using var fMagnitude = new GpuBigUInt(workspace, ToWords(BigInteger.Abs(f), WordsOf(f)));
        using var gMagnitude = new GpuBigUInt(workspace, ToWords(BigInteger.Abs(g), WordsOf(g)));
        using var piece = new GpuBigUInt(workspace, 2 * block.PieceWords);
        var count = (int)((Math.Max(BigInteger.Abs(f).GetBitLength(), BigInteger.Abs(g).GetBitLength()) + t - 1) / t);
        var sums = new[] { BigInteger.Zero, BigInteger.Zero };
        for (var p = 0; p < count; p++)
        {
            block.ProductPiece(p, fMagnitude, gMagnitude, signs, piece);
            var got = piece.ToHostArray();
            for (var r = 0; r < 2; r++)
            {
                sums[r] += Signed(got, r * block.PieceWords, block.PieceWords) << (p * t);
            }
        }

        Assert.True(sums[0] == rows[0] && sums[1] == rows[1], $"{what}: the sum of {count} pieces differs from M (f; g)");
        Assert.True(block.Fault.ToHostArray()[0] == 0, $"{what}: the pieces set the fault word");
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockNode.cs:ApplyWindow `node.Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);` -> `node.Pointwise(aSlot: 4, bSlot: 4, oSlot: 4);` (the window times itself)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockNode.cs:ProductPiece `node.UnpackRows(rows, piece * WindowWords, WindowWords, 0, 4);` -> `node.UnpackRows(rows, piece * WindowWords, WindowWords - 1, 0, 4);` (the top word of each piece dropped)
    // input: T = 2^12, the real divstep matrix; g of four pieces
    [SkippableTheory]
    [InlineData(12)]
    [InlineData(14)]
    [Scenario(TestScenario.HappyPath)]
    public void ApplyWindowAndProductPiece_DivstepMatrix_EqualBigInteger(int log2T)
    {
        CudaCapability.EnsureGpuAvailable();
        var t = 1 << log2T;
        using var workspace = new GpuWorkspace(1 << 24);
        using var block = new DivstepBlockNode(workspace, t);
        block.WarmUp();
        var random = new Random(Seed + log2T);
        foreach (var (f, g, name) in Operands(random, t))
        {
            CheckBlock(block, DivstepMatrix(f, g, t), f, g, $"T=2^{log2T} {name} (seed {Seed + log2T})", pieces: true);
            output.WriteLine($"P-block-node T=2^{log2T} {name}: ok");
        }
    }

    [SkippableFact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void ApplyWindowAndProductPiece_BlockOfTwoToThe24_EqualBigInteger()
    {
        CudaCapability.EnsureGpuAvailable();
        const int T = 1 << 24;
        using var workspace = new GpuWorkspace(1 << 24);
        using var block = new DivstepBlockNode(workspace, T);
        var random = new Random(Seed);
        var f = -(RandomBits(random, (2 * T) + 100) | 1);
        var g = RandomTwosComplement(random, 2 * T);
        CheckBlock(block, ZeroingMatrix(random, f, g, T), f, g, "T=2^24", pieces: true);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepBlockNode.cs:ProductPiece `if (((long)piece + 1) * WindowWords > int.MaxValue)` -> `if (false)`
    // input: the first piece whose last word passes int.MaxValue
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ProductPiece_LastWordPastIntMaxValue_Throws()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var block = new DivstepBlockNode(workspace, 1 << 14);
        using var operand = new GpuBigUInt(workspace, block.WindowWords);
        using var signs = new GpuBigUInt(workspace, 2);
        using var destination = new GpuBigUInt(workspace, 2 * block.PieceWords);
        var piece = int.MaxValue / block.WindowWords;
        Assert.Throws<ArgumentOutOfRangeException>(() => block.ProductPiece(piece, operand, operand, signs, destination));
    }

    [SkippableTheory]
    [InlineData(1 << 27)]
    [InlineData(32)]
    [InlineData(96)]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_BlockWithoutTransformLength_Throws(int blockSteps)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 20);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DivstepBlockNode(workspace, blockSteps));
    }
}

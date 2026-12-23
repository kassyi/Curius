#nullable enable

using System.Numerics;
using Xunit.Abstractions;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms.DivstepTestData;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The device divstep tree (<see cref="DivstepDeviceTree"/>) driven through whole blocks against plain divsteps.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>P-block-small</b>: a driver runs every segment through <see cref="DivstepDeviceTree.IssueSegment"/>
/// with plain divsteps for the subtrees on the host, fed from the windows the device writes; every window equals the
/// low bits of the divstep state, the block matrix equals the product of the subtree matrices (and plain divsteps over
/// the block at <c>T = 2^14</c>), the fault word stays zero. Shapes <c>(64, 2^14, 2^7)</c> (all 9 shapes of both kinds,
/// the single-row path) and <c>(2^8, 2^16, 2^13)</c> (four-step nodes). Data: random, negative <c>f</c>,
/// <c>g = 0</c> (entries exactly <c>2^W</c>, <b>P-power</b>, with <c>f = +-1</c>), all-ones.</description></item>
/// <item><description><b>P-order</b>: the compose of <c>M(a, b)</c> and <c>M(b, c)</c> equals <c>M(a, c)</c> of plain
/// divsteps and has determinant <c>2^(c - a)</c>, on the node and the tiled kind.</description></item>
/// <item><description><b>P-capture</b> (<see cref="DivstepDeviceTreeCaptureTests"/>): each shape captured once into a
/// graph and replayed with changed descriptors and inputs gives the results of the driver. <b>P-reuse</b>: every work buffer filled with <c>0xA5A5A5A5</c> first,
/// results unchanged.</description></item>
/// <item><description><b>P-fault</b>: a descriptor out of range at <c>nu</c> = 0, 1 (tiled) and 2 (node), an uploaded
/// top word of 2 at <c>nu</c> = 0 and 1, each set the fault word; after <see cref="DivstepDeviceTree.ClearFault"/> the
/// next block is correct.</description></item>
/// </list>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class DivstepDeviceTreeTests(ITestOutputHelper output)
{
    internal const int Seed = 2848;

    /// <summary>The start states of a block: delta, f (odd), g, as values of at most T bits.</summary>
    private static (long Delta, BigInteger F, BigInteger G, string Name)[] StartStates(Random random, int blockSteps) =>
    [
        (1, RandomTwosComplement(random, blockSteps) | 1, RandomTwosComplement(random, blockSteps), "random"),
        (-3, -(RandomBits(random, blockSteps - 1) | 1), RandomTwosComplement(random, blockSteps), "negative f"),
        (1, RandomTwosComplement(random, blockSteps) | 1, BigInteger.Zero, "g = 0"),
        (1, BigInteger.One, BigInteger.Zero, "f = 1, g = 0"),
        (1, BigInteger.MinusOne, BigInteger.Zero, "f = -1, g = 0"),
        (1, BigInteger.MinusOne, BigInteger.MinusOne, "all-ones"),
    ];

    /// <summary>The block matrix and the fault word after one block driven by <paramref name="issue"/>.</summary>
    /// <remarks>
    /// The host takes the low <c>S</c> bits of each subtree's start from the window the device wrote (from the start
    /// state for the first), runs plain divsteps on them, uploads <c>N_0</c> and the descriptor, issues the segment and
    /// checks the window it wrote against the host's own chain of states.
    /// </remarks>
    private static void RunBlock(
        DivstepDeviceTree tree, long delta, BigInteger f, BigInteger g, Action<int> issue, string what)
    {
        var shape = tree.Shape;
        var s = shape.SubtreeSteps;
        var levels = tree.Levels;
        var subtrees = 1 << levels;
        Upload(tree.Window(levels), [.. ToWords(f, tree.WindowWords(levels)), .. ToWords(g, tree.WindowWords(levels))]);
        var stateF = f;
        var stateG = g;
        var block = new[] { BigInteger.One, BigInteger.Zero, BigInteger.Zero, BigInteger.One };
        for (var t = 0; t < subtrees; t++)
        {
            BigInteger low;
            BigInteger lowG;
            if (t == 0)
            {
                low = Mod(f, s);
                lowG = Mod(g, s);
            }
            else
            {
                var level = TrailingZeros(t);
                var words = tree.Window(level).ToHostArray();
                low = Unsigned(words, 0, s / 32);
                lowG = Unsigned(words, tree.WindowWords(level), s / 32);
            }

            Assert.True(Mod(stateF, s) == low && Mod(stateG, s) == lowG, $"{what}: the low bits before subtree {t} differ");
            (delta, var n0) = HostDivstepLeafTests.Reference(delta, low, lowG, s);
            Upload(t % 2 == 0 ? tree.Matrix(0) : tree.RightSubtreeMatrix, Pack(n0, tree.EntryWords(0)));
            (stateF, stateG) = (((n0[0] * stateF) + (n0[1] * stateG)) >> s, ((n0[2] * stateF) + (n0[3] * stateG)) >> s);
            block =
            [
                (n0[0] * block[0]) + (n0[1] * block[2]), (n0[0] * block[1]) + (n0[1] * block[3]),
                (n0[2] * block[0]) + (n0[3] * block[2]), (n0[2] * block[1]) + (n0[3] * block[3]),
            ];

            var u = t + 1;
            var nu = TrailingZeros(u);
            if (nu < levels)
            {
                var source = u == 1 << nu ? levels : TrailingZeros(u - (1 << nu));
                Upload(tree.Descriptor, [(uint)source]);
            }

            issue(nu);
            if (nu < levels)
            {
                var words = tree.Window(nu).ToHostArray();
                var width = shape.EntryBits(nu);
                Assert.True(
                    Unsigned(words, 0, width / 32) == Mod(stateF, width)
                        && Unsigned(words, tree.WindowWords(nu), width / 32) == Mod(stateG, width),
                    $"{what}: Window({nu}) after subtree {t} differs");
            }
        }

        var matrix = tree.Matrix(levels).ToHostArray();
        var entryWords = tree.EntryWords(levels);
        for (var e = 0; e < 4; e++)
        {
            Assert.True(block[e] == Signed(matrix, e * entryWords, entryWords), $"{what}: block matrix entry {e} differs");
        }

        Assert.True(tree.Fault.ToHostArray()[0] == 0, $"{what}: the fault word is set");
    }

    internal static void RunStates(ITestOutputHelper output, DivstepDeviceTree tree, Action<int> issue, int seed)
    {
        var random = new Random(seed);
        foreach (var (delta, f, g, name) in StartStates(random, tree.Shape.BlockSteps))
        {
            RunBlock(tree, delta, f, g, issue, $"{tree.Shape} {name} (seed {seed})");
            output.WriteLine($"P-block-small {tree.Shape} {name}: ok");
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepTreeShape.cs:TransformLength `var needed = le + Math.Max(le, lhi) - 1;` -> `var needed = le + le - 1;` (m of a compose's product)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:DivstepNodeLevel `EntryWords = (entryBits / 32) + 1;` -> `EntryWords = entryBits / 32;` (entry of W/32 words)
    // input: (64, 2^14, 2^7), node levels 2^9 .. 2^11; g = 0 (entries exactly 2^W)
    [SkippableTheory]
    [InlineData(64, 1 << 14, 1 << 7)]
    [InlineData(1 << 8, 1 << 16, 1 << 13)]
    [InlineData(64, 1 << 8, 1 << 7)]
    [Scenario(TestScenario.HappyPath)]
    public void IssueSegment_WholeBlockOfSmallShape_EqualsPlainDivsteps(int subtreeSteps, int blockSteps, int tiledTopBits)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var tree = new DivstepDeviceTree(workspace, new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits));
        tree.ClearFault();
        RunStates(output, tree, tree.IssueSegment, Seed + subtreeSteps);
    }

    // The chain of subtree matrices that the driver multiplies is the matrix of plain divsteps over the whole block
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IssueSegment_BlockMatrix_EqualsPlainDivstepsOverTheBlock()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        var shape = new DivstepTreeShape(64, 1 << 14, 1 << 7);
        using var tree = new DivstepDeviceTree(workspace, shape);
        tree.ClearFault();
        var random = new Random(Seed);
        var f = RandomTwosComplement(random, shape.BlockSteps) | 1;
        var g = RandomTwosComplement(random, shape.BlockSteps);
        RunBlock(tree, 1, f, g, tree.IssueSegment, "plain block");
        var (_, expected) = HostDivstepLeafTests.Reference(1, f, g, shape.BlockSteps);
        var matrix = tree.Matrix(tree.Levels).ToHostArray();
        var entryWords = tree.EntryWords(tree.Levels);
        for (var e = 0; e < 4; e++)
        {
            Assert.Equal(expected[e], Signed(matrix, e * entryWords, entryWords));
        }
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepNodeLevel.cs:Compose `Pointwise(aSlot: 4, bSlot: 0, oSlot: 4);` -> `Pointwise(aSlot: 0, bSlot: 4, oSlot: 4);` (A and B swapped)
    // input: a random state with g != 0 (its two matrices do not commute)
    [SkippableTheory]
    [InlineData(14, true)]
    [InlineData(14, false)]
    [InlineData(16, true)]
    [InlineData(16, false)]
    [InlineData(18, true)]
    [Scenario(TestScenario.HappyPath)]
    public void Compose_TwoAdjacentDivstepMatrices_EqualsTheMatrixOfBothRuns(int log2W, bool node)
    {
        CudaCapability.EnsureGpuAvailable();
        var w = 1 << log2W;
        var random = new Random(Seed + log2W);
        var f = RandomTwosComplement(random, 2 * w) | 1;
        var g = RandomTwosComplement(random, 2 * w);
        var (delta, left) = HostDivstepLeafTests.Reference(1, Mod(f, w), Mod(g, w), w);
        var f1 = ((left[0] * f) + (left[1] * g)) >> w;
        var g1 = ((left[2] * f) + (left[3] * g)) >> w;
        Assert.False(g1.IsZero);
        var (_, right) = HostDivstepLeafTests.Reference(delta, Mod(f1, w), Mod(g1, w), w);
        BigInteger[] expected = log2W <= 14
            ? HostDivstepLeafTests.Reference(1, Mod(f, 2 * w), Mod(g, 2 * w), 2 * w).M
            :
            [
                (right[0] * left[0]) + (right[1] * left[2]), (right[0] * left[1]) + (right[1] * left[3]),
                (right[2] * left[0]) + (right[3] * left[2]), (right[2] * left[1]) + (right[3] * left[3]),
            ];
        Assert.NotEqual(expected[1], (left[0] * right[1]) + (left[1] * right[3]));

        using var workspace = new GpuWorkspace(1 << 24);
        var entryWords = (w / 32) + 1;
        var composeWords = (2 * w / 32) + 1;
        uint[] got;
        if (node)
        {
            using var harness = new DivstepNodeHarness(workspace, w);
            Upload(harness.Left, Pack(left, entryWords));
            Upload(harness.Right, Pack(right, entryWords));
            harness.Fault.Clear();
            harness.Node.LoadLeft(harness.Left, 0);
            harness.Compose();
            got = harness.ComposeOut.ToHostArray();
            Assert.Equal(0u, harness.Fault.ToHostArray()[0]);
        }
        else
        {
            var words = w / 32;
            using var matrices = new GpuBigUInt(workspace, 8 * entryWords);
            using var composed = new GpuBigUInt(workspace, 4 * composeWords);
            using var partials = new GpuBigUInt(workspace, DivstepTiledLevel.PartialWords(words));
            using var columns = new GpuBigUInt(workspace, DivstepTiledLevel.ColumnWords(words));
            using var fault = new GpuBigUInt(workspace, 1);
            Upload(matrices, [.. Pack(left, entryWords), .. Pack(right, entryWords)]);
            new DivstepTiledLevel(workspace, words, partials, columns, fault).Compose(matrices, 4 * entryWords, 0, composed, 0);
            got = composed.ToHostArray();
        }

        var entries = new BigInteger[4];
        for (var e = 0; e < 4; e++)
        {
            entries[e] = Signed(got, e * composeWords, composeWords);
            Assert.True(expected[e] == entries[e], $"W=2^{log2W} node={node}: entry {e} of the compose differs from M(a, c)");
        }

        Assert.Equal(BigInteger.One << (2 * w), (entries[0] * entries[3]) - (entries[1] * entries[2]));
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:StoreWord `else if (wordIndex >= ctx.OutFirst && wordIndex < ctx.OutFirst + ctx.OutWords)` -> `else if (wordIndex >= ctx.OutFirst && wordIndex < ctx.OutFirst + ctx.OutWords - 1)` (phase 3 does not write the top word)
    // input: every work buffer filled with 0xA5A5A5A5 first
    [SkippableTheory]
    [InlineData(64, 1 << 14, 1 << 7)]
    [InlineData(1 << 8, 1 << 16, 1 << 13)]
    [Scenario(TestScenario.Boundary)]
    public void IssueSegment_WorkBuffersFilledWithGarbageFirst_GivesTheSameResults(
        int subtreeSteps, int blockSteps, int tiledTopBits)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var tree = new DivstepDeviceTree(workspace, new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits));
        foreach (var buffer in tree.WorkBuffers())
        {
            Upload(buffer, Enumerable.Repeat(0xA5A5A5A5u, buffer.NumWords).ToArray());
        }

        tree.ClearFault();
        RunStates(output, tree, tree.IssueSegment, Seed + 2);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DivstepGuardKernel `if (ctx.Nu < ctx.Levels && !inRange)` -> `if (ctx.Nu < ctx.Levels && !inRange && ctx.Nu > 1)` (guard skipped at tiled shapes)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DivstepGuardKernel `bool inRange = source > ctx.Nu && source <= ctx.Levels;` -> `bool inRange = true;` (descriptor check removed; the clamp goes with it, so this one may fault the context instead)
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Kernels/DivstepTreeKernels.cu.cs:DivstepGuardKernel `int count = (4 * ctx.Nu) + 4;` -> `int count = ctx.Nu == 0 ? 4 : 8;` (top words of the upload at nu 2 and of Matrix(2) at nu 3 unchecked)
    // input: SourceLevel = nu, Levels + 1 and -1 at nu = 0, 1 and 2; an uploaded top word of 2 at nu = 0, 1 and 2; a top word of 2 in Matrix(2) at nu = 3
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void IssueSegment_DescriptorOutOfRangeOrBadTopWord_SetsTheFaultAndTheNextBlockIsCorrect()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var tree = new DivstepDeviceTree(workspace, new DivstepTreeShape(64, 1 << 14, 1 << 7));
        foreach (var nu in new[] { 0, 1, 2 })
        {
            foreach (var source in new[] { nu, tree.Levels + 1, -1 })
            {
                tree.ClearFault();
                Upload(tree.Descriptor, [(uint)source]);
                tree.IssueSegment(nu);
                Assert.True(tree.Fault.ToHostArray()[0] != 0, $"nu {nu}, SourceLevel {source}: no fault");
            }
        }

        // A segment may write the matrices it composes, so every case starts from zero matrices
        void ZeroMatrices()
        {
            Upload(tree.Matrix(0), new uint[tree.Matrix(0).NumWords]);
            Upload(tree.Matrix(1), new uint[tree.Matrix(1).NumWords]);
            Upload(tree.Matrix(2), new uint[tree.Matrix(2).NumWords]);
            Upload(tree.RightSubtreeMatrix, new uint[tree.RightSubtreeMatrix.NumWords]);
        }

        foreach (var nu in new[] { 0, 1, 2 })
        {
            ZeroMatrices();
            tree.ClearFault();
            Upload(tree.Descriptor, [(uint)tree.Levels]);
            tree.IssueSegment(nu);
            Assert.True(tree.Fault.ToHostArray()[0] == 0, $"nu {nu}: zero matrices and a valid descriptor set the fault");
            var upload = nu == 0 ? tree.Matrix(0) : tree.RightSubtreeMatrix;
            var host = new uint[upload.NumWords];
            host[tree.EntryWords(0) - 1] = 2;
            Upload(upload, host);
            tree.IssueSegment(nu);
            Assert.True(tree.Fault.ToHostArray()[0] != 0, $"nu {nu}: an uploaded top word of 2 sets no fault");
        }

        // nu = 3 checks the top words of Matrix(2), which the tiled compose of level 2 reads unchecked otherwise
        ZeroMatrices();
        tree.ClearFault();
        Upload(tree.Descriptor, [(uint)tree.Levels]);
        tree.IssueSegment(3);
        Assert.True(tree.Fault.ToHostArray()[0] == 0, "nu 3: zero matrices and a valid descriptor set the fault");
        var level2 = new uint[tree.Matrix(2).NumWords];
        level2[(4 * tree.EntryWords(2)) - 1] = 2;
        ZeroMatrices();
        Upload(tree.Matrix(2), level2);
        tree.IssueSegment(3);
        Assert.True(tree.Fault.ToHostArray()[0] != 0, "nu 3: a top word of 2 in Matrix(2) sets no fault");
        ZeroMatrices();

        tree.ClearFault();
        RunStates(output, tree, tree.IssueSegment, Seed + 3);
    }
}

#nullable enable
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1), for the switch between the full-precision inverse square root (the
// ladder, or the mega-kernel where the ladder does not apply) and the host-driven precision doubling:
// - Sqrt is the floor on both sides of the threshold, and a root takes the doubling exactly when it is wider than
//   GpuWorkspace.SqrtPrecisionDoublingThresholdWords, also at the default of a new workspace (262142 root words).
// - Only the operand of SqrtFloor (bit length 32w or 32w - 1, its margin) takes the doubling.
// - The threshold rejects a negative value and starts at 262142.
// The path is read from GpuWorkspace.InverseSqrtDoublingRuns; every expected value is computed on the host.
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class GpuBigIntSqrtDoublingThresholdTests
{
    private static readonly string[] s_rootOperandKinds =
    [
        "AllOnes", "Lowest", "OddLengthAllOnes", "SquareOfMax", "SquareOfMaxMinusOne", "NegativeResidualTop", "Random",
    ];

    /// <summary>
    /// Sqrt around the threshold: the threshold in root words, the root words <c>r</c> of an operand of <c>2r</c>
    /// words, and the kind of operand.
    /// </summary>
    public static TheoryData<int, int, string> ThresholdInputs()
    {
        (int Threshold, int RootWords)[] pairs =
        [
            (7, 6), (7, 7), (7, 8), (0, 1), (0, 2), (0, 3), (0, 33), (int.MaxValue, 1), (int.MaxValue, 33),
        ];
        var data = new TheoryData<int, int, string>();
        foreach (var (threshold, rootWords) in pairs)
        {
            foreach (var kind in new[] { "Random", "AllOnes", "Square", "SquareMinusOne" })
            {
                data.Add(threshold, rootWords, kind);
            }
        }

        return data;
    }

    // Sqrt is the floor on both sides of the threshold, and a root of r words takes the doubling exactly when r is
    // above the threshold (7: at 6 and 7 the mega-kernel, at 8 the doubling; 0: always; int.MaxValue: never).
    // mutant: GpuBigIntDivRem.Sqrt.cs:SqrtFloor `>` -> `>=` (threshold 7, root 7 counts a run)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThresholdInputs))]
    public void Sqrt_RootWordsAroundDoublingThreshold_IsFloorAndTakesThePathOfItsSize(int thresholdWords,
        int rootWords, string kind)
    {
        CudaCapability.EnsureGpuAvailable();
        var a = GpuBigIntSqrtTests.BuildSqrtOperand(kind, 2 * rootWords);
        using var ctx = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);
        ctx.SqrtPrecisionDoublingThresholdWords = thresholdWords;
        using var operand = GpuBigUInt.FromBigInteger(ctx, a, 2 * rootWords);
        using var result = new GpuBigUInt(ctx, 2 * rootWords);
        var runsBefore = ctx.InverseSqrtDoublingRuns;

        GpuBigIntDivRem.Sqrt(operand, result);

        GpuBigIntSqrtTests.AssertIsFloorSquareRoot(a, result.ToBigInteger(),
            $"{kind} r={rootWords} threshold={thresholdWords}");
        // The path follows the size of the root: one doubling run above the threshold, none at or below it.
        Assert.Equal(rootWords > thresholdWords ? 1 : 0, ctx.InverseSqrtDoublingRuns - runsBefore);
    }

    /// <summary>The roots of exactly 11914 words and one word more, with the kind of operand.</summary>
    public static TheoryData<int, string> WideThresholdInputs()
    {
        var data = new TheoryData<int, string>();
        foreach (var rootWords in new[] { 11914, 11915 })
        {
            foreach (var kind in s_rootOperandKinds)
            {
                data.Add(rootWords, kind);
            }
        }

        return data;
    }

    // With the threshold at 11914 root words, a root of 11914 words keeps the ladder and a root of 11915 words takes
    // the doubling, and both give the floor for the operands at the ends of the range: bit
    // length 64r and 64r - 1, all ones, the lowest value, the square of the largest root and one below it, and a
    // negative D in a wide stage.
    // mutant: GpuBigIntDivRem.Sqrt.cs:SqrtFloor `>` -> `>=` (11914 counts a doubling run)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(WideThresholdInputs))]
    public void Sqrt_ThresholdAt11914And11915RootWords_IsFloorAndSwitchesPath(int rootWords, string kind)
    {
        CudaCapability.EnsureGpuAvailable();
        var a = GpuBigIntInverseSqrtDoublingTests.BuildRootOperand(kind, rootWords);
        using var ctx = new GpuWorkspace(2 * rootWords * 8, GpuExecutionEngine.CuriusAot);
        ctx.SqrtPrecisionDoublingThresholdWords = 11914;
        using var operand = GpuBigUInt.FromBigInteger(ctx, a, 2 * rootWords);
        using var result = new GpuBigUInt(ctx, 2 * rootWords);
        var runsBefore = ctx.InverseSqrtDoublingRuns;

        GpuBigIntDivRem.Sqrt(operand, result);

        GpuBigIntSqrtTests.AssertIsFloorSquareRoot(a, result.ToBigInteger(), $"{kind} r={rootWords}");
        // The path follows the threshold: one doubling run above 11914 root words, none at 11914.
        Assert.Equal(rootWords > 11914 ? 1 : 0, ctx.InverseSqrtDoublingRuns - runsBefore);
        ctx.ThrowIfDeviceErrors();
    }

    // On a workspace nobody configured, a root of 262142 words takes the ladder and a root of 262143 words takes the
    // doubling, and both give the floor.
    // mutant: GpuWorkspace.cs:SqrtPrecisionDoublingThresholdWords `} = 262142;` -> `} = 262141;`
    // (262142 counts a doubling run)
    // mutant: GpuWorkspace.cs:SqrtPrecisionDoublingThresholdWords `} = 262142;` -> `} = 262143;`
    // (262143 counts no doubling run)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(262142, "AllOnes")]
    [InlineData(262142, "Random")]
    [InlineData(262143, "AllOnes")]
    [InlineData(262143, "Random")]
    public void Sqrt_DefaultThreshold_IsFloorAndSwitchesPath(int rootWords, string kind)
    {
        CudaCapability.EnsureGpuAvailable();
        var a = GpuBigIntInverseSqrtDoublingTests.BuildRootOperand(kind, rootWords);
        using var ctx = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);
        using var operand = GpuBigUInt.FromBigInteger(ctx, a, 2 * rootWords);
        using var result = new GpuBigUInt(ctx, rootWords);
        var doublingBefore = ctx.InverseSqrtDoublingRuns;
        var laddersBefore = ctx.InverseSqrtLadderRuns;

        GpuBigIntDivRem.Sqrt(operand, result);

        GpuBigIntSqrtTests.AssertIsFloorSquareRootByDefinition(a, result.ToBigInteger(), $"{kind} r={rootWords}");
        Assert.Equal(rootWords > 262142 ? 1 : 0, ctx.InverseSqrtDoublingRuns - doublingBefore);
        Assert.Equal(rootWords > 262142 ? 0 : 1, ctx.InverseSqrtLadderRuns - laddersBefore);
        ctx.ThrowIfDeviceErrors();
    }

    // The threshold is a word count: a negative value is rejected and the previous value stays.
    // mutant: GpuWorkspace.cs:SqrtPrecisionDoublingThresholdWords `ArgumentOutOfRangeException.ThrowIfNegative(value)` removed
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SqrtPrecisionDoublingThresholdWords_NegativeValue_ThrowsAndKeepsTheValue()
    {
        CudaCapability.EnsureGpuAvailable();
        using var ctx = new GpuWorkspace(16, GpuExecutionEngine.CuriusAot);
        var before = ctx.SqrtPrecisionDoublingThresholdWords;

        Assert.Throws<ArgumentOutOfRangeException>(() => { ctx.SqrtPrecisionDoublingThresholdWords = -1; });
        Assert.Equal(before, ctx.SqrtPrecisionDoublingThresholdWords);
    }

    // A root of 400000 words transforms 2^23 = 2048 x 4096 points (N1 != N2) in the mega-kernel, through the
    // transposes, with rows of 2048 and 4096 points (longer than twice any block). The mega-kernel and the precision
    // doubling (whose products use the 3-prime transform, another implementation) give the same words, and the root
    // is the floor.
    // mutant: GpuBigIntNttKernels.cu.cs ExecuteForwardNtt
    //         `TransposeTiles(buffer, temporaryBuffer, length2, length1)` -> `(..., length1, length2)`
    [SkippableFact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void Sqrt_RootOf400000Words_MegaKernelAndPrecisionDoublingAgree()
    {
        CudaCapability.EnsureGpuAvailable();
        const int RootWords = 400000;
        const int OperandWords = 2 * RootWords;
        var random = new Random(2225);
        var operandWords = new uint[OperandWords];
        for (var i = 0; i < OperandWords; i++)
        {
            operandWords[i] = (uint)random.NextInt64(0, 1L << 32);
        }

        operandWords[OperandWords - 1] |= 0x8000_0000u;

        var roots = new uint[2][];
        int[] thresholds = [int.MaxValue, 0];
        for (var path = 0; path < thresholds.Length; path++)
        {
            using var ctx = new GpuWorkspace(OperandWords * 8, GpuExecutionEngine.CuriusAot);
            ctx.SqrtPrecisionDoublingThresholdWords = thresholds[path];
            using var operand = new GpuBigUInt(ctx, operandWords);
            using var result = new GpuBigUInt(ctx, OperandWords);
            GpuBigIntDivRem.Sqrt(operand, result);
            roots[path] = result.ToHostArray();
        }

        // The two paths agree word for word.
        Assert.Equal(roots[1], roots[0]);

        // r^2 <= a < (r + 1)^2, with a built from the words the test holds.
        var a = new BigInteger(MemoryMarshal.AsBytes(operandWords.AsSpan()), isUnsigned: true, isBigEndian: false);
        var r = new BigInteger(MemoryMarshal.AsBytes(roots[0].AsSpan()), isUnsigned: true, isBigEndian: false);
        Assert.True(r * r <= a, "the root exceeds the square root");
        Assert.True(a < (r + 1) * (r + 1), "the root is below the floor");
    }

    // A new workspace starts at the documented default of 262142 root words, the largest root whose ladder
    // transforms fit 524288 points.
    // mutant: GpuWorkspace.cs:SqrtPrecisionDoublingThresholdWords `} = 262142;` -> `} = 262141;`
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SqrtPrecisionDoublingThresholdWords_NewWorkspace_Is262142()
    {
        CudaCapability.EnsureGpuAvailable();
        using var ctx = new GpuWorkspace(16, GpuExecutionEngine.CuriusAot);

        Assert.Equal(262142, ctx.SqrtPrecisionDoublingThresholdWords);
    }
}

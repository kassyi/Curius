using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The approximate inverse square root behind SqrtFloor: by the precision-doubling ladder (the default for an operand
/// of two words or more) and by the Newton-Raphson iterations of the cooperative mega-kernel (the ladder switched
/// off).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
public class GpuBigIntApproximateInverseSqrtTests(ITestOutputHelper output)
{
    /// <summary>
    /// Inputs of the approximate inverse square root: the kind of operand, its words <c>n</c>, the extra margin
    /// above <c>SqrtFloorMarginWords(n - 1)</c> (0 for SqrtFloor's margin; 1 for the wider-margin contract), and
    /// whether the ladder runs (the default) or is switched off, so that the Newton-Raphson kernel does.
    /// </summary>
    public static TheoryData<string, int, int, bool> ApproximateInverseSqrtInputs()
    {
        var data = new TheoryData<string, int, int, bool>();
        foreach (var ladder in new[] { true, false })
        {
            AddInputs(data, ladder);
        }

        return data;
    }

    private static void AddInputs(TheoryData<string, int, int, bool> data, bool ladder)
    {
        foreach (var kind in new[] { "Random", "PowerOfFour", "TopBitOnly", "AllOnes", "TopWordOnly" })
        {
            // 41 and 640: on the mega-kernel, 32(n + floor(n / 2)) bits lie just below 31 * 2^k, so its iterations
            // have no spare one.
            foreach (var n in new[] { 2, 3, 7, 31, 32, 33, 41, 127, 640, 1000, 5000 })
            {
                data.Add(kind, n, 0, ladder);
            }
        }

        foreach (var kind in new[] { "Random", "AllOnes", "PowerOfFour" })
        {
            foreach (var n in new[] { 2, 7, 32, 33, 41, 127 })
            {
                data.Add(kind, n, 1, ladder);
            }
        }
    }

    // The approximate inverse root x of a normalized operand (bit length 32n or 32n - 1) is never above
    // floor(2^B / sqrt(a)) and at most ApproximateInverseSqrtMaxError below it; the oracle is
    // floor(2^B / sqrt(a)) = isqrt(floor(2^(2B) / a)). The rows with the ladder on run the ladder once, as the
    // default does; the rows with it off (minWords int.MaxValue) run the Newton-Raphson kernel and no ladder.
    // mutant: GpuBigIntDivRem.Sqrt.cs:PrepareInverseSqrt
    //         `CalculateNewtonRaphsonIterationCount(CurrentBits, targetBits)` -> `... - 2`
    //         (38 of the 147 tests fail, all of them rows with the ladder off: the rows with the ladder on do not run
    //         that line)
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ApproximateInverseSqrtInputs))]
    public void ApproximateInverseSqrt_NormalizedOperand_IsAtMostMaxErrorBelowFloor(string kind, int n,
        int extraMargin, bool ladder)
    {
        CudaCapability.EnsureGpuAvailable();
        var a = BuildApproximateInverseSqrtOperand(kind, n);
        var marginWords = GpuBigIntDivRem.SqrtFloorMarginWords(n - 1) + extraMargin;
        using var ctx = new GpuWorkspace((n + marginWords) * 8, GpuExecutionEngine.CuriusAot);
        using var operand = GpuBigUInt.FromBigInteger(ctx, a, n);
        using var inverse = new GpuBigUInt(ctx, n + marginWords);

        var laddersBefore = ctx.InverseSqrtLadderRuns;
        using (ladder ? null : new LadderOverrides(minWords: int.MaxValue, check: null))
        {
            GpuBigIntDivRem.ApproximateInverseSqrt(operand, inverse, marginWords);
        }

        Assert.Equal(laddersBefore + (ladder ? 1 : 0), ctx.InverseSqrtLadderRuns);
        var b = 32 * (n + marginWords);
        var floor = GpuBigIntSqrtTests.FloorSqrt((BigInteger.One << (2 * b)) / a);
        var below = floor - inverse.ToBigInteger();
        output.WriteLine($"{kind} n={n} extraMargin={extraMargin}: floor - x = {below}");
        Assert.True(
            below >= 0 && below <= GpuBigIntDivRem.ApproximateInverseSqrtMaxError,
            $"{kind} n={n} extraMargin={extraMargin}: floor(2^B / sqrt(a)) - x = {below}");
    }

    // The approximate path skips the final correction: with zero Newton iterations a hand-built guess 5 below the
    // floor comes back unchanged (the exact InverseSqrtMega corrects the same guess to the floor, see
    // GpuBigIntDivRemTests.InverseSqrtMega_HandBuiltGuessWithoutIterations_IsCorrectedToExactFloor). Without this
    // test, running the correction on the approximate path would pass every other test.
    // mutant: KernelAdvancedMathHandler.cs:ApproximateInverseSqrtMega `correctsToFloor: false` -> `true` (the guess is corrected to the floor)
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    public void ApproximateInverseSqrtMega_HandBuiltGuessWithoutIterations_IsLeftUncorrected()
    {
        CudaCapability.EnsureGpuAvailable();
        const int NumWords = 16;
        const int MarginWords = 4;
        const int PrecisionBits = (NumWords + MarginWords) * 32;
        var a = BuildApproximateInverseSqrtOperand("Random", NumWords);
        var guess = GpuBigIntSqrtTests.FloorSqrt((BigInteger.One << (2 * PrecisionBits)) / a) - 5;
        using var ctx = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        using var operand = GpuBigUInt.FromBigInteger(ctx, a, NumWords);
        using var inverse = GpuBigUInt.FromBigInteger(ctx, guess, NumWords + MarginWords);

        IGpuAdvancedMathProvider handler = new KernelAdvancedMathHandler();
        handler.ApproximateInverseSqrtMega(ctx, operand, inverse, MarginWords, actualBits: NumWords * 32,
            iterations: 0);

        Assert.Equal(guess, inverse.ToBigInteger());
    }

    private static BigInteger BuildApproximateInverseSqrtOperand(string kind, int n)
    {
        var bits = 32 * n;
        var random = new Random(1301 + 41 * n);
        var bytes = new byte[4 * n + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var randomWords = new BigInteger(bytes) | (BigInteger.One << (bits - 1));
        return kind switch
        {
            "Random" => randomWords,
            "PowerOfFour" => BigInteger.One << (bits - 2),
            "TopBitOnly" => BigInteger.One << (bits - 1),
            "AllOnes" => (BigInteger.One << bits) - 1,
            "TopWordOnly" => (randomWords >> (bits - 32)) << (bits - 32),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown inverse square root input."),
        };
    }
}

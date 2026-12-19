using System.Linq;
using System.Numerics;

namespace Kassyi.Curius.Benchmarks.Tests;

[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GpuBigIntSqrtPathBenchmarkTests
{
    private const int ExpectedPairCount = 13;
    private const int InitialDoublingTransformLength = 256;

    // Closed-form NTT transform length for a 2r-word operand with its top bit set:
    // GpuBigIntDivRem.SqrtThroughSqrtFloor passes an (r + 1)-word top slice and marginWords = (r + 1) / 2
    // into the ladder, whose last level has p = r + 1 words for an even r and r + 2 for an odd one. Its product A * S
    // has (p + 1) + (r + 1) words: 2r + 3 or 2r + 4.
    // This closed form is written out on purpose; the benchmark's LadderTransformLength asks InverseSqrtLadderSchedule,
    // so a change of the widths of the ladder makes the two disagree here.
    private static int ClosedFormTransformLength(int rootWords)
    {
        var productWords = 2 * rootWords + 3 + rootWords % 2;
        return checked((int)BitOperations.RoundUpToPowerOf2((uint)productWords));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RootWordsValues_EveryBoundaryPair_DoublesLadderTransformLength()
    {
        // Pull directly from the benchmark's [ParamsSource] so any drift in the benchmark list fails this test.
        var rootWords = GpuBigIntSqrtPathBenchmark.RootWordsValues().ToArray();

        // Both the internal boundary list and BenchmarkDotNet's [ParamsSource] must expose the same 26 values.
        Assert.Equal(GpuBigIntSqrtPathBenchmark.BoundaryRootWords, rootWords);
        Assert.Equal(ExpectedPairCount * 2, rootWords.Length);

        for (var pairIndex = 0; pairIndex < ExpectedPairCount; pairIndex++)
        {
            var rLow = rootWords[pairIndex * 2];
            var rHigh = rootWords[pairIndex * 2 + 1];
            var expectedLowTransformLength = InitialDoublingTransformLength << pairIndex;
            var expectedHighTransformLength = expectedLowTransformLength * 2;

            // Every pair sits on adjacent root word counts (r, r + 1).
            // mutant: src/Apps/Kassyi.Curius.Benchmarks/GpuBigIntSqrtPathBenchmark.cs:s_boundaryRootWords `4094` -> `4093`
            Assert.Equal(rLow + 1, rHigh);

            // Live GpuMath ladder transform length matches the closed-form formula across r - 1, r, and r + 1.
            var closedBefore = ClosedFormTransformLength(rLow - 1);
            var closedLow = ClosedFormTransformLength(rLow);
            var closedAfter = ClosedFormTransformLength(rLow + 1);
            var liveBefore = GpuBigIntSqrtPathBenchmark.LadderTransformLength(rLow - 1);
            var liveLow = GpuBigIntSqrtPathBenchmark.LadderTransformLength(rLow);
            var liveAfter = GpuBigIntSqrtPathBenchmark.LadderTransformLength(rLow + 1);

            Assert.Equal(closedBefore, liveBefore);
            Assert.Equal(closedLow, liveLow);
            Assert.Equal(closedAfter, liveAfter);

            // rLow - 1 and rLow stay at M = 256 * 2^pairIndex; stepping to rLow + 1 (== rHigh) doubles M.
            Assert.Equal(expectedLowTransformLength, liveBefore);
            Assert.Equal(expectedLowTransformLength, liveLow);
            Assert.Equal(expectedHighTransformLength, liveAfter);
            Assert.NotEqual(liveLow, liveAfter);
        }
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(true, int.MaxValue)]
    [InlineData(false, 0)]
    public void ThresholdWordsFor_LadderFlag_SelectsExpectedThreshold(
        bool ladder,
        int expectedThresholdWords)
    {
        // Ladder=true forces every root width onto the ladder; false forces precision doubling.
        Assert.Equal(expectedThresholdWords, GpuBigIntSqrtPathBenchmark.ThresholdWordsFor(ladder));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(-1)]
    public void LadderTransformLength_NonPositiveRootWords_ThrowsArgumentOutOfRangeException(int rootWords)
    {
        // Non-positive root word counts are outside the valid Sqrt domain and must be rejected.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GpuBigIntSqrtPathBenchmark.LadderTransformLength(rootWords));
    }
}

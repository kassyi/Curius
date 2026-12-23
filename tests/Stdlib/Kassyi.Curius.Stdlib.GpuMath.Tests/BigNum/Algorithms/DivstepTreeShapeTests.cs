#nullable enable

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// The transform length rule and the shape checks of the device divstep tree, on the host.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>P-mlen</b>: <c>m(W)</c> is the least power of two that holds both the apply
/// (<c>Le + Lhi - 1</c> coefficients) and the compose (<c>2 Le - 1</c>), for <c>W = 2^6 .. 2^26</c> (values from an
/// independent oracle); <c>2^27</c> breaks the coefficient bound and throws. Witness: <c>2^9 .. 2^11</c>, where the
/// compose alone would give half the length.</description></item>
/// <item><description><b>P-shape</b>: every rule of the shape rejects its counterexample before anything is allocated;
/// the largest allowed shape passes. Every level tiled up to <c>2^21</c> bits passes; at <c>2^22</c> bits the partial
/// column sums pass <c>int.MaxValue</c> words and the shape throws.</description></item>
/// </list>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class DivstepTreeShapeTests
{
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepTreeShape.cs:TransformLength `var needed = le + Math.Max(le, lhi) - 1;` -> `var needed = le + le - 1;`
    // input: log2W 9, 10, 11 (the apply needs twice the compose's length there)
    [Theory]
    [InlineData(6, 3)]
    [InlineData(7, 4)]
    [InlineData(8, 5)]
    [InlineData(9, 6)]
    [InlineData(10, 7)]
    [InlineData(11, 8)]
    [InlineData(12, 8)]
    [InlineData(13, 9)]
    [InlineData(14, 10)]
    [InlineData(15, 11)]
    [InlineData(16, 12)]
    [InlineData(17, 13)]
    [InlineData(18, 14)]
    [InlineData(19, 15)]
    [InlineData(20, 16)]
    [InlineData(21, 17)]
    [InlineData(22, 18)]
    [InlineData(23, 19)]
    [InlineData(24, 20)]
    [InlineData(25, 21)]
    [InlineData(26, 22)]
    [Scenario(TestScenario.HappyPath)]
    public void TransformLength_WidthsTwoTo6ToTwoTo26_EqualTheOracleTable(int log2W, int log2M) =>
        Assert.Equal(1 << log2M, DivstepTreeShape.TransformLength(1 << log2W));

    [Theory]
    [InlineData(1 << 27)]
    [InlineData(0)]
    [InlineData(48)]
    [Scenario(TestScenario.SadPath)]
    public void TransformLength_BoundBrokenOrNotAMultipleOf32_Throws(int entryBits) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DivstepTreeShape.TransformLength(entryBits));

    [Theory]
    [InlineData(32, 1 << 14, 1 << 7)]
    [InlineData(96, 1 << 14, 1 << 7)]
    [InlineData(64, 96 * 64, 1 << 7)]
    [InlineData(1 << 16, 1 << 16, 1 << 16)]
    [InlineData(64, 64 << 9, 1 << 7)]
    [InlineData(1 << 8, 1 << 16, 1 << 7)]
    [InlineData(1 << 8, 1 << 16, 1 << 16)]
    [InlineData(1 << 8, 1 << 16, 3 << 8)]
    [InlineData(1 << 20, 1 << 28, 1 << 21)]
    [InlineData(1 << 16, 1 << 23, 1 << 22)]
    [Scenario(TestScenario.SadPath)]
    public void Validate_ShapeOutsideTheRules_Throws(int subtreeSteps, int blockSteps, int tiledTopBits) =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits).Validate());

    [Theory]
    [InlineData(1 << 18, 1 << 26, 1 << 19)]
    [InlineData(1 << 16, 1 << 24, 1 << 17)]
    [InlineData(64, 1 << 14, 1 << 7)]
    [InlineData(64, 128, 64)]
    [InlineData(1 << 16, 1 << 22, 1 << 21)]
    [Scenario(TestScenario.Boundary)]
    public void Validate_LargestAndProductionShapes_Pass(int subtreeSteps, int blockSteps, int tiledTopBits)
    {
        var shape = new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits);
        shape.Validate();
        Assert.Equal(System.Numerics.BitOperations.Log2((uint)(blockSteps / subtreeSteps)), shape.Levels);
    }

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DivstepTiledLevel.cs:PartialWords `if (partials > int.MaxValue)` -> `if (false)`
    // input: 2^17 words (2^22 bits), 3,221,213,184 words
    [Theory]
    [InlineData(1 << 16, 805_300_224)]
    [InlineData(1 << 12, 3_145_344)]
    [Scenario(TestScenario.Boundary)]
    public void PartialWords_LargestTiledWidthThatFits_EqualsTheCount(int words, int expected) =>
        Assert.Equal(expected, DivstepTiledLevel.PartialWords(words));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void PartialWords_CountPastIntMaxValue_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DivstepTiledLevel.PartialWords(1 << 17));
}

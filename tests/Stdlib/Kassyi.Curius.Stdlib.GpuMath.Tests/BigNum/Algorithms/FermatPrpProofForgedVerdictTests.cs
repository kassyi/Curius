#nullable enable

using System.Globalization;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests of the two checks of <see cref="FermatAlgorithm.VerifyProof"/> that refuse a forged probable-prime verdict for
/// a composite <c>N</c>: the unit check (the product of the final claims must be invertible modulo <c>N</c>) and the
/// direct check (the verifier computes <c>a^(N-1) mod N</c> itself; the vectors here are below <c>E = 32</c>, where it
/// uses <see cref="BigInteger.ModPow"/>, and <see cref="FermatPrpProofTests"/> counts the full run above it).
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-zero-divisor-rejected</b>: proofs whose values are <c>0</c> modulo a prime factor of
/// <c>N</c> and honest modulo the cofactor pass every final check and report a probable prime today; they are invalid
/// with a reason that names the shared divisor, also when both end points are units and only the witnesses share the
/// factor (so a check of the end points alone would not be enough).</description></item>
/// <item><description><b>P-small-order-rejected</b>: proofs whose every value is a unit, built by shifting
/// <c>u_E</c> or <c>u_K</c> by an element of order 2 or 3 and absorbing it in the witnesses, are invalid through the
/// direct check.</description></item>
/// <item><description><b>P-honest-kept</b>: honest proofs that report a probable prime stay valid, for a prime
/// <c>N</c> and for a Fermat pseudoprime (<c>E = 2</c>, base 14: <c>N = 39</c> is composite and
/// <c>14^38 = 1 (mod 39)</c>).</description></item>
/// </list>
/// </para>
/// <para>
/// Every forged vector comes from a Python model of proof format 1 (a line-by-line copy of the verifier), and the test
/// checks the property that makes it a forgery from its own data: <c>a^(N-1) != 1 (mod N)</c> and the gcd of its values
/// with <c>N</c>.
/// </para>
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class FermatPrpProofForgedVerdictTests
{
    // Each value is 0 modulo the prime factor p of N and honest modulo N / p, where a^(N-1) = +-1. The last row keeps
    // both end points units (u_E = 1, u_K chosen modulo p so that the verdict holds) and puts the factor in the
    // witnesses only.
    public static TheoryData<int, uint, int, string, string, string[], int, bool> ZeroDivisorForgeries =>
        new()
        {
            { 7, 114u, 2, "4120", "4120", ["4120", "4120", "4120", "4120", "4120"], 103, true },
            { 2, 5u, 1, "12", "12", ["12", "12"], 3, true },
            { 7, 114u, 2, "1", "9192", ["4120", "4120", "4120", "4120", "4120"], 103, false },
        };

    // Every value is a unit. The claimed end point is off by W = a^(N-1), which has order 2 (E = 2, E = 15 with
    // base 558363195, E = 4 with base 70) or 3 (E = 15 with base 48542643) modulo {+-1}; the witnesses carry powers of
    // W chosen until the challenges let all three copies pass. E = 15 base 558363195 has u_E != 1, and E = 4 shifts
    // both end points.
    public static TheoryData<int, uint, int, string, string, string[]> SmallOrderForgeries =>
        new()
        {
            { 2, 5u, 1, "14", "1", ["14", "14"] },
            {
                15, 558363195u, 2, "576145362", "1006971435",
                ["680899064", "1035725754", "680899064", "1006971435", "849840882"]
            },
            { 15, 48542643u, 1, "454943075", "374615014", ["926334734", "926334734"] },
            { 4, 70u, 2, "22", "191", ["1", "1", "1", "170", "170"] },
        };

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(ZeroDivisorForgeries))]
    public void VerifyProof_ForgedWithValuesSharingAFactorOfN_IsRejectedByTheUnitCheck(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses,
        int factor,
        bool endPointsShareFactor)
    {
        var n = ModulusOf(e);
        var proof = BuildProof(e, @base, proofPower, residueE, residueK, witnesses);
        Assert.False(BigInteger.ModPow(@base, n - 1, n).IsOne, "The vector is not for a composite verdict.");
        Assert.Equal(factor, (int)BigInteger.GreatestCommonDivisor(BigInteger.Parse(witnesses[0]), n));

        // With unit end points, a check of u_E and u_K alone would accept the proof; only the final claims carry p.
        Assert.Equal(endPointsShareFactor, !BigInteger.GreatestCommonDivisor(BigInteger.Parse(residueE), n).IsOne);
        Assert.Equal(endPointsShareFactor, !BigInteger.GreatestCommonDivisor(BigInteger.Parse(residueK), n).IsOne);

        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:ProbablePrimeError `if (!divisor.IsOne)` -> `if (false)`
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.False(verification.IsValid);
        Assert.False(verification.IsProbablePrime);
        Assert.NotNull(verification.FailureReason);
        Assert.Contains(DivisorText(factor), verification.FailureReason, StringComparison.Ordinal);
    }

    // For an even E, 3 divides N and 9 does not (2^k mod 9 has period 6). Every value m = N / 3 is 0 modulo m and
    // +-1 modulo 3, so every claim the fold forms is m in the signed form |x| (x is m or 2m), the final checks hold as
    // m == m, and |u_K * a^10| = m = u_E reports a probable prime. Unlike the host-stage vectors above, these run on
    // the device stage (E >= 32), where the verifier has no direct check, and the divisor is as large as N.
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(32, 5u, 1)]
    [InlineData(64, 5u, 2)]
    [InlineData(1000, 7u, 3)]
    public void VerifyProof_EvenExponentWithEveryValueOneThirdOfN_IsRejectedByTheUnitCheck(
        int e,
        uint @base,
        int proofPower)
    {
        var n = ModulusOf(e);
        Assert.True((n % 3).IsZero);
        Assert.False((n % 9).IsZero);
        var third = (n / 3).ToString(CultureInfo.InvariantCulture);
        Assert.False(BigInteger.ModPow(@base, n - 1, n).IsOne, "The vector is not for a composite verdict.");
        var witnesses = new string[2 + (3 * (proofPower - 1))];
        Array.Fill(witnesses, third);
        var proof = BuildProof(e, @base, proofPower, third, third, witnesses);

        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:ProbablePrimeError `if (!divisor.IsOne)` -> `if (false)`
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.False(verification.IsValid);
        Assert.False(verification.IsProbablePrime);
        Assert.NotNull(verification.FailureReason);
        Assert.Contains(DivisorText(n / 3), verification.FailureReason, StringComparison.Ordinal);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(SmallOrderForgeries))]
    public void VerifyProof_ForgedThroughUnitOfSmallOrder_IsRejectedByTheDirectCheck(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        var n = ModulusOf(e);
        var proof = BuildProof(e, @base, proofPower, residueE, residueK, witnesses);
        Assert.False(BigInteger.ModPow(@base, n - 1, n).IsOne, "The vector is not for a composite verdict.");
        Assert.True(BigInteger.GreatestCommonDivisor(BigInteger.Parse(residueE), n).IsOne);
        Assert.True(BigInteger.GreatestCommonDivisor(BigInteger.Parse(residueK), n).IsOne);
        foreach (var witness in witnesses)
        {
            Assert.True(BigInteger.GreatestCommonDivisor(BigInteger.Parse(witness), n).IsOne);
        }

        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsFermatProbablePrime `return BigInteger.ModPow(header.Base, n - 1, n).IsOne;` -> `return true;`
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.False(verification.IsValid);
        Assert.False(verification.IsProbablePrime);
        Assert.NotNull(verification.FailureReason);
        Assert.Contains("computed directly is not 1", verification.FailureReason, StringComparison.Ordinal);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2, 14u, 1)]
    [InlineData(3, 3u, 1)]
    [InlineData(5, 3u, 2)]
    [InlineData(11, 3u, 3)]
    [InlineData(31, 3u, 4)]
    public void VerifyProof_HonestProbablePrimeOnHostStage_StaysValid(int e, uint @base, int proofPower)
    {
        using var runner = new FermatAlgorithm(e, @base, new FermatPrpOptions { ProofPower = proofPower });
        runner.Run();
        var proof = runner.LastProof;
        Assert.NotNull(proof);
        Assert.True(PrpReference(e, @base).IsProbablePrime);

        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsFermatProbablePrime `return BigInteger.ModPow(header.Base, n - 1, n).IsOne;` -> `return !BigInteger.ModPow(header.Base, n - 1, n).IsOne;`
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:ProbablePrimeError `if (!divisor.IsOne)` -> `if (divisor.IsOne)`
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.Null(verification.FailureReason);
        Assert.True(verification.IsValid);
        Assert.True(verification.IsProbablePrime);
    }

    // The refusal names the divisor by its bit length and its low 64 bits; for a divisor below 2^64 the low bits are
    // the divisor itself, so the text still identifies it.
    private static string DivisorText(BigInteger divisor) =>
        $"share a divisor of {divisor.GetBitLength()} bits " +
        $"(low 64 bits 0x{(ulong)(divisor & ulong.MaxValue):X16}) with N";

    private static FermatPrpProof BuildProof(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        var words = (2 * e + 1 + 31) / 32;
        var witnessWords = new ReadOnlyMemory<uint>[witnesses.Length];
        for (var i = 0; i < witnesses.Length; i++)
        {
            witnessWords[i] = ToWords(BigInteger.Parse(witnesses[i]), words);
        }

        return new FermatPrpProof(
            new FermatPrpProofHeader(e, @base, proofPower, words),
            ToWords(BigInteger.Parse(residueE), words),
            ToWords(BigInteger.Parse(residueK), words),
            witnessWords);
    }
}

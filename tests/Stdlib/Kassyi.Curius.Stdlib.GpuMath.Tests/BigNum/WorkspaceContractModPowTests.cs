namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1), all through the public GpuBigIntDivRem.ModPow:
// - P-share: operands on one workspace give BigInteger.ModPow (the control; the check must not reject it).
// - P-reject: an operand on another workspace, whichever of base, exponent, modulus or result it is, throws
//   ArgumentException that says the operands must share a workspace, and writes nothing.
// Layouts name the workspace of base, exponent, modulus and result (the table of the issue): AABA, ABBA, AAAB, BBBA.
//
// mutant: GpuBigIntDivRem.ModPow.cs ModPowCore `WorkspaceChecks.ThrowIfDifferent(...)` -> removed
//   (red: every P-reject row: the call returns a value or fails with another error)
// mutant: WorkspaceChecks.cs `ReferenceEquals(first, second)` -> `true` (red: every P-reject row)
// mutant: WorkspaceChecks.cs `ReferenceEquals(first, second)` -> `false` (red: the P-share row)
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WorkspaceContractModPowTests
{
    // 64 words = 2048 bits: above the PolyAlgorithmThreshold of 1024 bits, so the ladder runs on the zero-sync path
    private const int Words = 64;

    public static TheoryData<string> OtherWorkspaceLayouts => ["AABA", "ABBA", "AAAB", "BBBA", "ABAA", "BAAA"];

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ModPow_AllOperandsOnOneWorkspace_MatchesBigInteger()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        var expected = ExpectedPower(out var baseValue, out var exponent, out var modulus);

        Assert.Equal(expected, RunModPow("AAAA", baseValue, exponent, modulus));
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(OtherWorkspaceLayouts))]
    public void ModPow_OperandOnAnotherWorkspace_ThrowsArgumentException(string layout)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        ExpectedPower(out var baseValue, out var exponent, out var modulus);

        var failure = Assert.Throws<ArgumentException>(() => RunModPow(layout, baseValue, exponent, modulus));
        Assert.Contains("GpuWorkspace", failure.Message);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ModPow_OperandOnAnotherWorkspaceUnderCpuFallback_ThrowsArgumentException()
    {
        // The check sits before the fallback branch: the CPU path rejects the layout as well.
        using var fallback = CpuFallbackScope.Enter();
        ExpectedPower(out var baseValue, out var exponent, out var modulus);

        Assert.Throws<ArgumentException>(() => RunModPow("AABA", baseValue, exponent, modulus));
    }

    private static BigInteger ExpectedPower(out BigInteger baseValue, out BigInteger exponent, out BigInteger modulus)
    {
        var random = new Random(9048);
        modulus = ZeroSyncOperands.GenerateFullWidthBigInteger(random, Words * 32) | BigInteger.One;
        baseValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, Words * 32) % modulus;
        exponent = new BigInteger(65537);
        return BigInteger.ModPow(baseValue, exponent, modulus);
    }

    // The letters of the layout name the workspace (A or B) of base, exponent, modulus and result
    private static BigInteger RunModPow(string layout, BigInteger baseValue, BigInteger exponent, BigInteger modulus)
    {
        using var a = new GpuWorkspace(4096);
        using var b = new GpuWorkspace(4096);
        GpuWorkspace Pick(int index) => layout[index] == 'A' ? a : b;

        using var gpuBase = GpuBigUInt.FromBigInteger(Pick(0), baseValue, Words);
        using var gpuExponent = GpuBigUInt.FromBigInteger(Pick(1), exponent, 1);
        using var gpuModulus = GpuBigUInt.FromBigInteger(Pick(2), modulus, Words);
        using var result = new GpuBigUInt(Pick(3), Words);
        GpuBigIntDivRem.ModPow(gpuBase, gpuExponent, gpuModulus, result);
        return result.ToBigInteger();
    }
}

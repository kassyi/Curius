#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Providers;

/// <summary>
/// The constants of the reciprocal and square root mega-kernels, which are a run of set bits: the buffer comes from the
/// pool with the words of its last user, and only the bits of the run may be set in it.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class BitRunConstantTests
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 0, 1)]
    [InlineData(5, 33, 1)]
    [InlineData(5, 63, 2)]
    [InlineData(5, 158, 2)]
    public void CreateBitRunConstant_InABufferUsedBefore_SetsOnlyTheRun(int words, int lowestBit, int bitCount)
    {
        // mutant: CooperativeMegaKernelLauncher.cs:CreateBitRunConstant `constant.Clear()` removed
        CudaCapability.EnsureGpuAvailable();
        using var testWorkspace = new GpuTestWorkspace(64, GpuExecutionEngine.CuriusAot);
        var workspace = testWorkspace.Workspace;
        var ones = (BigInteger.One << (words * 32)) - 1;
        var used = GpuBigUInt.FromBigInteger(workspace, ones, words);
        var pointer = used.DevicePointer;
        used.Dispose();

        using var constant =
            CooperativeMegaKernelLauncher.CreateBitRunConstant(workspace, words, lowestBit, bitCount);

        Assert.Equal(pointer, constant.DevicePointer);
        Assert.Equal(((BigInteger.One << bitCount) - 1) << lowestBit, constant.ToBigInteger());
    }
}

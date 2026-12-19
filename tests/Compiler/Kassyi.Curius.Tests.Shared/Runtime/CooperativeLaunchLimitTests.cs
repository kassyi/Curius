#nullable enable
using System;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// <see cref="CooperativeLaunchLimit"/>: the message of a cooperative grid that does not fit, and the results that
/// never need the GPU. The launch that the GPU rejects runs in <c>GridBarrierTests</c> of the CUDA tests.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class CooperativeLaunchLimitTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FormatTooLarge_FourThousandBlocks_NamesTheBlocksThatFit()
    {
        var message = CooperativeLaunchLimit.FormatTooLarge(4096, 4096, 1, 1, 1, 16, 32, "K.Coop");

        Assert.Equal(
            "Curius: the cooperative launch has 4096 blocks (gridDimX 4096, gridDimY 1, gridDimZ 1) of 1 threads, " +
            "but at most 512 fit on this GPU at once (16 per multiprocessor, 32 multiprocessors); every block of a " +
            "cooperative kernel is resident until the launch ends, so the GPU rejects the launch with " +
            "CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE (K.Coop).",
            message);
    }

    // The block count is the product of three dimensions and does not fit in an int
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FormatTooLarge_MoreBlocksThanAnInt_CountsInSixtyFourBits()
    {
        var message = CooperativeLaunchLimit.FormatTooLarge(int.MaxValue * 65535L, int.MaxValue, 65535, 1, 1024, 2,
            int.MaxValue, "K.Coop");

        Assert.Contains("has 140735340806145 blocks (gridDimX 2147483647, gridDimY 65535, gridDimZ 1) of 1024 threads",
            message);
        Assert.Contains("at most 4294967294 fit", message);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FormatNoBlockFits_BlockOf1024Threads_NamesTheBlockSizeAndTheSharedMemory()
    {
        var message = CooperativeLaunchLimit.FormatNoBlockFits(32, 8, 4, 40000, "K.Coop");

        Assert.Equal(
            "Curius: no block of 1024 threads (blockDimX 32, blockDimY 8, blockDimZ 4) with 40000 bytes of dynamic " +
            "shared memory fits on a multiprocessor of this GPU, so no grid of this cooperative kernel can launch; " +
            "lower the block size or sharedMemBytes; the GPU rejects the launch with " +
            "CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE (K.Coop).",
            message);
    }

    // [WHY] With no dynamic shared memory, sharedMemBytes cannot be what to lower: the message names the block size only
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FormatNoBlockFits_NoDynamicSharedMemory_AsksOnlyForASmallerBlock()
    {
        var message = CooperativeLaunchLimit.FormatNoBlockFits(1024, 1, 1, 0, "K.Coop");

        Assert.Equal(
            "Curius: no block of 1024 threads (blockDimX 1024, blockDimY 1, blockDimZ 1) with 0 bytes of dynamic " +
            "shared memory fits on a multiprocessor of this GPU, so no grid of this cooperative kernel can launch; " +
            "lower the block size; the GPU rejects the launch with " +
            "CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE (K.Coop).",
            message);
    }

    // [WHY] A successful launch queries nothing: no function, stream or driver is needed to return
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ThrowIfError_Success_DoesNothing()
    {
        var thrown = Record.Exception(() => CooperativeLaunchLimit.ThrowIfError(CUresult.CudaSuccess, IntPtr.Zero, 4096,
            1, 1, 1, 1, 1, 0, "K.Coop"));

        Assert.Null(thrown);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(CUresult.CudaErrorInvalidValue)]
    [InlineData(CUresult.CudaErrorLaunchOutOfResources)]
    public void ThrowIfError_OtherError_ThrowsCudaException(CUresult result)
    {
        var ex = Assert.Throws<CudaException>(() => CooperativeLaunchLimit.ThrowIfError(result, IntPtr.Zero, 4096, 1, 1,
            1, 1, 1, 0, "K.Coop"));

        Assert.Equal(result, ex.Result);
    }
}

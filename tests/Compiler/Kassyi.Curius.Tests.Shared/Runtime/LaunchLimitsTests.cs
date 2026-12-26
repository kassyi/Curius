#nullable enable
using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// <see cref="LaunchLimits"/>: the limits of every GPU (#799), the block count of a launch counted without wrapping
/// (#805), and the thread limit of the managed path's context array (#1443). No launch runs here.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class LaunchLimitsTests
{
    private const string Kernel = "Kernels.TestKernel";

    // The block counts of #805 (2^32 and 2^31 blocks, which wrapped to 0 and to a negative int) and the largest grid of
    // every GPU, far past 2^32
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1u << 20, 1u << 12, 1u, 1L << 32)]
    [InlineData(1u << 20, 2048u, 1u, 1L << 31)]
    [InlineData(1u << 20, 4097u, 1u, (1L << 32) + (1L << 20))]
    [InlineData(int.MaxValue, 65535u, 65535u, int.MaxValue * 65535L * 65535L)]
    [InlineData(int.MaxValue, 1u, 1u, int.MaxValue)]
    [InlineData(1u, 1u, 1u, 1L)]
    public void CheckLaunch_ReturnsTheBlockCountWithoutWrapping(uint gridX, uint gridY, uint gridZ, long expected)
    {
        Assert.Equal(expected, LaunchLimits.CheckLaunch(gridX, gridY, gridZ, 1024, 1, 1, Kernel));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1024u, 1u, 1u)]
    [InlineData(1u, 1024u, 1u)]
    [InlineData(1u, 1u, 64u)]
    [InlineData(16u, 1u, 64u)]
    [InlineData(32u, 32u, 1u)]
    [InlineData(8u, 8u, 16u)]
    public void CheckLaunch_BlockAtTheLimits_Passes(uint blockX, uint blockY, uint blockZ)
    {
        Assert.Equal(65535L * 65535L, LaunchLimits.CheckLaunch(1, 65535, 65535, blockX, blockY, blockZ, Kernel));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0u, 1u, 1u, 1u, 1u, 1u, "gridDimX")]
    [InlineData(1u, 0u, 1u, 1u, 1u, 1u, "gridDimY")]
    [InlineData(1u, 1u, 0u, 1u, 1u, 1u, "gridDimZ")]
    [InlineData(1u, 1u, 1u, 0u, 1u, 1u, "blockDimX")]
    [InlineData(1u, 1u, 1u, 1u, 0u, 1u, "blockDimY")]
    [InlineData(1u, 1u, 1u, 1u, 1u, 0u, "blockDimZ")]
    [InlineData(0x80000000u, 1u, 1u, 1u, 1u, 1u, "gridDimX")]
    [InlineData(uint.MaxValue, 1u, 1u, 1u, 1u, 1u, "gridDimX")]
    [InlineData(1u, 65536u, 1u, 1u, 1u, 1u, "gridDimY")]
    [InlineData(1u, 1u, 65536u, 1u, 1u, 1u, "gridDimZ")]
    [InlineData(1u, 1u, 1u, 1025u, 1u, 1u, "blockDimX")]
    [InlineData(1u, 1u, 1u, 1u, 1025u, 1u, "blockDimY")]
    [InlineData(1u, 1u, 1u, 1u, 1u, 65u, "blockDimZ")]
    [InlineData(1u, 1u, 1u, 32u, 33u, 1u, "blockDimX")]
    [InlineData(1u, 1u, 1u, 1024u, 1024u, 64u, "blockDimX")]
    [InlineData(1u, 1u, 1u, 1u, 32u, 33u, "blockDimX")]
    public void CheckLaunch_BeyondTheLimits_ThrowsWithTheDimension(uint gridX, uint gridY, uint gridZ, uint blockX,
        uint blockY, uint blockZ, string paramName)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckLaunch(gridX, gridY, gridZ, blockX, blockY, blockZ, Kernel));

        Assert.Equal(paramName, exception.ParamName);
        Assert.StartsWith("Curius: ", exception.Message);
        Assert.Contains(Kernel, exception.Message);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void LaunchDimension_MaxThreadsPerBlock_IsTheLimitOfEveryGpu()
    {
        Assert.Equal((int)LaunchLimits.MaxThreadsPerBlock, LaunchDimension.MaxThreadsPerBlock);
    }

    // A cooperative launch on the managed path holds the contexts of the whole grid in one array of at most
    // Array.MaxLength elements
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1u, 1u, 1u)]
    [InlineData(1024u, 1u, 1u)]
    [InlineData(32u, 32u, 1u)]
    [InlineData(7u, 3u, 1u)]
    public void GetManagedContextCount_AtTheArrayLimit_ReturnsTheThreadCount(uint blockX, uint blockY, uint blockZ)
    {
        long threadsPerBlock = blockX * blockY * blockZ;
        var blocks = Array.MaxLength / threadsPerBlock;

        Assert.Equal((int)(blocks * threadsPerBlock),
            LaunchLimits.GetManagedContextCount(blocks, blockX, blockY, blockZ, Kernel));
        Assert.Equal(12 * (int)threadsPerBlock,
            LaunchLimits.GetManagedContextCount(12, blockX, blockY, blockZ, Kernel));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1u, 1u, 1u)]
    [InlineData(1024u, 1u, 1u)]
    [InlineData(32u, 32u, 1u)]
    [InlineData(7u, 3u, 1u)]
    public void GetManagedContextCount_BeyondTheArrayLimit_ThrowsNotSupported(uint blockX, uint blockY, uint blockZ)
    {
        long threadsPerBlock = blockX * blockY * blockZ;
        var blocks = Array.MaxLength / threadsPerBlock + 1;

        var exception = Assert.Throws<NotSupportedException>(() =>
            LaunchLimits.GetManagedContextCount(blocks, blockX, blockY, blockZ, Kernel));

        Assert.StartsWith(
            $"Curius: the launch has {blocks} blocks of {threadsPerBlock} threads, more than the {Array.MaxLength} " +
            $"threads that the managed CPU path can hold contexts for at once ({Kernel}).",
            exception.Message);
        // The limit is the one of cooperative kernels alone
        Assert.Contains("every thread of the grid of a cooperative kernel", exception.Message);
        Assert.EndsWith("a kernel that is not cooperative has no such limit.", exception.Message);
    }

    // The block counts of #805, and the largest grid: every one is past the array, none wraps into it
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1L << 32)]
    [InlineData(1L << 31)]
    [InlineData(int.MaxValue * 65535L * 65535L)]
    public void GetManagedContextCount_GridsOfTwoToThe31BlocksAndMore_ThrowNotSupported(long blocks)
    {
        Assert.Throws<NotSupportedException>(() => LaunchLimits.GetManagedContextCount(blocks, 1, 1, 1, Kernel));
        Assert.Throws<NotSupportedException>(() => LaunchLimits.GetManagedContextCount(blocks, 1024, 1, 1, Kernel));
    }

    // The index of a block counted in 64 bits: the product of the grid dimensions as a uint wrapped to 0 at 2^32 blocks
    // (a DivideByZeroException) and to a negative int at 2^32 - 2 of a grid of (2^31 - 1) x 2 blocks
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0L, 1u, 1u, 0, 0, 0)]
    [InlineData(1L << 31, int.MaxValue, 2u, 1, 1, 0)]
    [InlineData((1L << 32) - 2, int.MaxValue, 2u, 0, 0, 1)]
    [InlineData((1L << 32) - 1, 1u << 20, 4096u, 1048575, 4095, 0)]
    [InlineData(1L << 32, 1u << 20, 4096u, 0, 0, 1)]
    [InlineData(int.MaxValue * 65535L * 65535L - 1, int.MaxValue, 65535u, 2147483646, 65534, 65534)]
    public void GetBlockIndex_LargeGrids_CountsIn64Bits(long block, uint gridDimX, uint gridDimY, int x, int y, int z)
    {
        Assert.Equal((x, y, z), LaunchLimits.GetBlockIndex(block, gridDimX, gridDimY));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(101376u, 0, 101376)]
    [InlineData(97280u, 4096, 101376)]
    public void CheckTargetSharedMemory_AtTheLimit_DoesNotThrow(uint sharedMemBytes, int staticBytes, int maxBytes)
    {
        Assert.Null(Record.Exception(() =>
            LaunchLimits.CheckTargetSharedMemory(sharedMemBytes, staticBytes, maxBytes, "sm_86", Kernel)));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckTargetSharedMemory_OneByteAboveTheLimit_ThrowsNamingTheTarget()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(101377u, 0, 101376, "sm_86", Kernel));

        Assert.Equal("sharedMemBytes", exception.ParamName);
        Assert.StartsWith(
            "Curius: sharedMemBytes 101377 plus 0 bytes of static shared memory exceeds the 101376 bytes of shared " +
            "memory per block of the target GPU sm_86 (CuriusTargetArchitectures); the GPU rejects the launch with " +
            "CUDA_ERROR_INVALID_VALUE (Kernels.TestKernel).",
            exception.Message);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckTargetSharedMemory_StaticPlusDynamicAboveTheLimit_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(97281u, 4096, 101376, "sm_86", Kernel));

        Assert.Equal("sharedMemBytes", exception.ParamName);
        Assert.Contains("sharedMemBytes 97281 plus 4096 bytes of static shared memory exceeds the 101376 bytes",
            exception.Message);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(uint.MaxValue, 1)]
    [InlineData(uint.MaxValue, 0)]
    public void CheckTargetSharedMemory_SumBeyond32Bits_ThrowsWithoutWrapping(uint sharedMemBytes, int staticBytes)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(sharedMemBytes, staticBytes, 101376, "sm_86", Kernel));

        Assert.Equal("sharedMemBytes", exception.ParamName);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CheckTargetSharedMemory_NoSharedMemory_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => LaunchLimits.CheckTargetSharedMemory(0u, 0, 101376, "sm_86", Kernel)));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(232448u, 0, 232448, 334848)]
    [InlineData(228352u, 4096, 232448, 334848)]
    public void CheckTargetSharedMemory_WithOversizedHint_AtTheLimit_DoesNotThrow(
        uint sharedMemBytes,
        int staticBytes,
        int maxBytes,
        int oversizedBytes)
    {
        Assert.Null(Record.Exception(() =>
            LaunchLimits.CheckTargetSharedMemory(sharedMemBytes, staticBytes, maxBytes, "sm_107", Kernel,
                oversizedBytes)));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckTargetSharedMemory_WithOversizedHint_OneByteAboveTheLimit_ThrowsWithHint()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(232449u, 0, 232448, "sm_107", Kernel, 334848));

        Assert.Equal("sharedMemBytes", exception.ParamName);
        Assert.Contains(
            "; this GPU holds up to 334848 bytes for a kernel with [GpuKernel(AllowOversizedSharedMemory = true)]",
            exception.Message);
        Assert.Contains("(Kernels.TestKernel)", exception.Message);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CheckTargetSharedMemory_WithoutHint_DoesNotContainHintPhrase()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(101377u, 0, 101376, "sm_86", Kernel));

        Assert.Equal("sharedMemBytes", exception.ParamName);
        Assert.DoesNotContain("AllowOversizedSharedMemory", exception.Message);
        Assert.Contains("CUDA_ERROR_INVALID_VALUE (Kernels.TestKernel).", exception.Message);
    }

    // The CPU launchers make both checks in one call: the block count of CheckLaunch, with the same messages
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CheckCpuLaunch_WithinTheLimits_ReturnsTheBlockCount()
    {
        var blocks = LaunchLimits.CheckCpuLaunch(1u << 20, 4096u, 1u, 64u, 1u, 1u, 101376u, Kernel, 101376, "sm_86");

        Assert.Equal(1L << 32, blocks);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckCpuLaunch_DimensionOutOfRange_ThrowsTheCheckLaunchException()
    {
        var expected = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckLaunch(1u, 1u, 1u, 0u, 1u, 1u, Kernel));
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckCpuLaunch(1u, 1u, 1u, 0u, 1u, 1u, 0u, Kernel, 101376, "sm_86"));

        Assert.Equal("blockDimX", actual.ParamName);
        Assert.Equal(expected.Message, actual.Message);
    }

    // The dimensions are checked first, as the two calls ran in this order
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CheckCpuLaunch_DimensionAndSharedMemoryBothOutOfRange_ThrowsTheDimension()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckCpuLaunch(0u, 1u, 1u, 1u, 1u, 1u, 101377u, Kernel, 101376, "sm_86"));

        Assert.Equal("gridDimX", exception.ParamName);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(334848)]
    public void CheckCpuLaunch_SharedMemoryAboveTheLimit_ThrowsTheCheckTargetSharedMemoryException(int hint)
    {
        var expected = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckTargetSharedMemory(232449u, 0, 232448, "sm_107", Kernel, hint));
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LaunchLimits.CheckCpuLaunch(1u, 1u, 1u, 1u, 1u, 1u, 232449u, Kernel, 232448, "sm_107", hint));

        Assert.Equal("sharedMemBytes", actual.ParamName);
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(hint > 0, actual.Message.Contains("AllowOversizedSharedMemory", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CheckCpuLaunch_SharedMemoryAtTheLimit_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() =>
            LaunchLimits.CheckCpuLaunch(1u, 1u, 1u, 1u, 1u, 1u, 101376u, Kernel, 101376, "sm_86")));
    }

    // sm_86 with 84 multiprocessors: 16 blocks, 48 warps, 1536 threads and 100 KB of shared memory each. Each row is
    // the largest grid of its block size, limited by the resource in the comment
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1u, 0u, 16)] // blocks
    [InlineData(96u, 0u, 16)] // blocks, warps and threads at once
    [InlineData(97u, 0u, 12)] // warps: 97 threads take four
    [InlineData(128u, 0u, 12)]
    [InlineData(129u, 0u, 9)]
    [InlineData(1024u, 0u, 1)] // threads
    [InlineData(1u, 6400u, 16)] // blocks and shared memory
    [InlineData(1u, 6401u, 15)] // shared memory
    [InlineData(1u, 101376u, 1)]
    public void CheckCooperativeLaunch_LargestGridOfTheBlock_PassesAndOneMoreBlockThrows(uint blockX, uint sharedBytes,
        int fits)
    {
        var largest = (uint)fits * 84;

        CheckSm86(largest, 1, 1, blockX, sharedBytes);
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            CheckSm86(largest + 1, 1, 1, blockX, sharedBytes));

        Assert.Equal("gridDimX", exception.ParamName);
        Assert.Contains($"at most {largest} fit at once", exception.Message);
        Assert.Contains($"({fits} per multiprocessor, 84 multiprocessors", exception.Message);
    }

    // The blocks of the three dimensions are counted together, in 64 bits: 2^32 blocks do not wrap to 0
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1u << 20, 1u << 12, 1u, 1L << 32)]
    [InlineData(1u, 1345u, 1u, 1345L)]
    [InlineData(2u, 1u, 673u, 1346L)]
    public void CheckCooperativeLaunch_GridInEveryDimension_CountsAllBlocks(uint gridX, uint gridY, uint gridZ,
        long blocks)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => CheckSm86(gridX, gridY, gridZ, 1, 0));

        Assert.Equal(
            $"Curius: the cooperative launch has {blocks} blocks (gridDimX {gridX}, gridDimY {gridY}, " +
            $"gridDimZ {gridZ}) " +
            "of 1 threads, but at most 1344 fit at once on the largest GPU of the target architecture sm_86 (16 per " +
            "multiprocessor, 84 multiprocessors; CuriusTargetArchitectures); every block of a cooperative kernel is " +
            "resident until the launch ends, so the GPU rejects the launch with " +
            $"CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE ({Kernel}). (Parameter 'gridDimX')",
            exception.Message);
    }

    private static void CheckSm86(uint gridX, uint gridY, uint gridZ, uint blockX, uint sharedBytes) =>
        LaunchLimits.CheckCooperativeLaunch(gridX, gridY, gridZ, blockX, 1, 1, sharedBytes, Kernel, "sm_86", 84, 16, 48,
            1536, 102400);
}

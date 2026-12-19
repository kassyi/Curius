#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The operands, the splits and the checks of the launch shapes that the tests of the inverse square root ladder share.
/// </summary>
internal static class InverseSqrtLadderTestSupport
{
    /// <summary>
    /// The splits of the levels between the host, the launch of one block and the launch of the grid that the checks
    /// run under, as the longest transform in points that the host and the block take: the two launches of the device
    /// alone (nothing on the host, the block up to 1024 points, or up to 8 so that most levels run on the grid), the
    /// host's first levels with a launch of the block after them or none, the default split, and a host that takes the
    /// levels of the 1024-point launch as well.
    /// </summary>
    internal static readonly (int HostMaxLength, int SingleBlockLength)[] SplitVariants =
    [
        (0, 1024),
        (0, 8),
        (8, 1024),
        (8, 8),
        (64, 512),
        (512, 512),
        (1024, 512),
    ];

    // The words of value from firstWord on, count words
    internal static BigInteger Words(BigInteger value, int firstWord, int count) =>
        (value >> (32 * firstWord)) & ((BigInteger.One << (32 * count)) - 1);

    internal static BigInteger AllOnes(int words) => (BigInteger.One << (32 * words)) - 1;

    // The index of the first level longer than maxLength, or the level count
    internal static int FirstLevelAbove(InverseSqrtLadderSchedule schedule, int maxLength)
    {
        var levels = schedule.Levels.ToArray();
        var index = Array.FindIndex(levels, level => level.Length > maxLength);
        return index < 0 ? levels.Length : index;
    }

    // The levels that run on the host: those of at most hostMaxLength points at the start of the ladder (0 runs none)
    internal static int HostLevelCount(InverseSqrtLadderSchedule schedule, int hostMaxLength) =>
        FirstLevelAbove(schedule, hostMaxLength);

    // The operands the model is run on: the extremes of the range, an exact square and random values
    internal static List<(string Name, BigInteger Value)> KernelOperands(int operandWords, Random random, bool wide)
    {
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        var root = GpuBigIntSqrtTests.FloorSqrt(BigInteger.One << (32 * operandWords - 1))
            + InverseSqrtLadderReference.RandomBelow(random, 0, BigInteger.One << (16 * operandWords - 8));
        var operands = new List<(string, BigInteger)>
        {
            ("all ones", high - 1),
            ("power of four", low),
            ("random", InverseSqrtLadderReference.RandomBelow(random, low, high)),
        };
        if (!wide)
        {
            operands.Add(("top bit only", high >> 1));
            operands.Add(("exact square", root * root));
        }

        return operands.Where(o => o.Item2 >= low && o.Item2 < high).ToList();
    }

    // The launches of the last ladder run: the levels of at most hostMaxLength points ran on the host; the launch of
    // one block follows over the levels up to singleBlockMaxLength points, the second launch has the shape of the
    // widest level over the rest. A launch with no level left for it is absent, and a ladder that ran on the host to
    // its end launched nothing.
    internal static void AssertLaunchShapes(GpuWorkspace workspace, InverseSqrtLadderSchedule schedule,
        int hostMaxLength, int singleBlockMaxLength, string where)
    {
        var levels = schedule.Levels.ToArray();
        var hostLevels = HostLevelCount(schedule, hostMaxLength);
        var firstFull = Math.Max(hostLevels, FirstLevelAbove(schedule, singleBlockMaxLength));
        var shapes = workspace.LastInverseSqrtLadderLaunchShapes;
        Assert.True(shapes.HostLevels == hostLevels,
            $"{where}: {shapes.HostLevels} levels ran on the host, not {hostLevels}");

        if (firstFull == hostLevels)
        {
            Assert.True(shapes.SingleBlock is null, $"{where}: a launch of one block although no level is left for it");
        }
        else
        {
            var singleBlock = shapes.SingleBlock
                ?? throw new InvalidOperationException($"{where}: no launch of one block");
            var singleBlockLength = levels[firstFull - 1].Length;
            Assert.True(singleBlock.GridDim == 1, $"{where}: the first launch has {singleBlock.GridDim} blocks");

            // Up to 1024 points a thread owns at most two points of a pass; the two-pass transforms above that length
            // loop over the rows of the block, and the result of the run is what shows they are right
            if (singleBlockLength <= 1024)
            {
                Assert.True(singleBlockLength <= 2 * singleBlock.BlockDim,
                    $"{where}: {singleBlockLength} points do not fit 2 x {singleBlock.BlockDim} threads");
            }

            Assert.Equal(CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(singleBlockLength),
                singleBlock.SharedMemBytes);
        }

        if (firstFull == levels.Length)
        {
            Assert.True(shapes.Full is null, $"{where}: a second launch although every level is before it");
            return;
        }

        var topLength = levels[^1].Length;
        var full = shapes.Full ?? throw new InvalidOperationException($"{where}: no second launch");
        Assert.Equal(CooperativeMegaKernelLauncher.ComputeClampedGridDim(3, topLength, full.BlockDim,
            workspace.DeviceSmCount), full.GridDim);
        Assert.Equal(CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(topLength),
            full.SharedMemBytes);
    }

    // Whether a row of length points runs in the packed layout (the rows of the three columns share a batch) in a block
    // of blockDim threads that holds one row per column: rows per batch is at least 2
    internal static bool IsPackedRow(int length, int blockDim) =>
        blockDim >> (int.Log2(length) - 1) >= 2;
}

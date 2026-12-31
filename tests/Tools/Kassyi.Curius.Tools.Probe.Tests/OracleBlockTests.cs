#nullable enable

using System.Linq;

using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Tests the run of a kernel as plain C#: the threads of a block take turns and meet at the barriers.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public sealed class OracleBlockTests : IDisposable
{
    public OracleBlockTests() => Reset(isReverse: false);

    public void Dispose() => Reset(isReverse: false);

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_BarrierBetweenWriteAndRead_ReadsTheValueOfTheOtherThread(bool isReverse)
    {
        Reset(isReverse);
        int[] r = new int[8];

        Launch(8, () =>
        {
            int t = ThreadIndex.X;
            r[t] = t;
            Gpu.SyncThreads();
            int next = r[(t + 1) % 8];
            Gpu.SyncThreads();
            r[t] = next * 10;
        });

        Assert.Equal([10, 20, 30, 40, 50, 60, 70, 0], r);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_ShuffleInTwoWarps_ReadsTheLaneOfItsOwnWarp()
    {
        int[] r = new int[64];

        Launch(64, () => r[ThreadIndex.X] = Warp.ShuffleSync(uint.MaxValue, ThreadIndex.X, 3));

        Assert.All(r[..32], static v => Assert.Equal(3, v));
        Assert.All(r[32..], static v => Assert.Equal(35, v));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_ThreeDimensions_GivesEveryThreadItsOwnIndex()
    {
        var seen = new List<string>();

        OracleBlock.Launch(
            () => seen.Add($"{BlockIndex.X}{BlockIndex.Y}{BlockIndex.Z}{ThreadIndex.X}{ThreadIndex.Y}{ThreadIndex.Z}"),
            (2, 3, 2),
            (2, 2, 3));

        Assert.Equal(2 * 3 * 2 * 2 * 2 * 3, seen.Distinct().Count());
        Assert.Equal("121112", seen[^1]);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_KernelThrowsWhileOthersWait_RethrowsItsException()
    {
        Assert.Throws<DivideByZeroException>(() => Launch(4, static () =>
        {
            int t = ThreadIndex.X;
            t = 1 / t;
            Gpu.SyncThreads();
        }));
        Assert.Null(OracleBlock.Reason);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_CaughtExceptionBeforeABarrier_LetsTheOtherThreadsGoOn()
    {
        int[] r = new int[4];

        Assert.Throws<DivideByZeroException>(() => Launch(4, () =>
        {
            int t = ThreadIndex.X;
            r[t] = 10 / t;
            Gpu.SyncThreads();
            r[t] += 100;
        }));

        Assert.Equal([0, 110, 105, 103], r);
        Assert.Null(OracleBlock.Reason);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_FirstBlockThrows_RunsTheOtherBlocks()
    {
        int[] r = new int[3];

        Assert.Throws<DivideByZeroException>(() => OracleBlock.Launch(
            () => r[BlockIndex.X] = 6 / BlockIndex.X, (3, 1, 1), (1, 1, 1)));

        Assert.Equal([0, 6, 3], r);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_ThreadThrowsAndAnotherReturnsBeforeTheBarrier_HasNoResult()
    {
        Assert.Throws<CSharpExecutionUnsupportedException>(() => Launch(4, static () =>
        {
            int t = ThreadIndex.X;
            t = 1 / t;
            if (ThreadIndex.X != 1)
            {
                Gpu.SyncThreads();
            }
        }));

        Assert.Equal("the threads do not all reach the same barrier", OracleBlock.Reason);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_LargestBlock_Runs()
    {
        int threads = 0;

        OracleBlock.Launch(() => threads++, (1, 1, 1), (8, 2, 64));

        Assert.Equal(1024, threads);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 0, 1, 1)]
    [InlineData(1, -1, 1, 1)]
    [InlineData(1, 1025, 1, 1)]
    [InlineData(1, 1, 1025, 1)]
    [InlineData(1, 1, 1, 65)]
    [InlineData(1, 513, 2, 1)]
    [InlineData(65536, 1, 1, 1)]
    public void Launch_DimensionOutOfRange_ThrowsAsTheRuntimeDoes(long gridDimY, long blockDimX, long blockDimY, long blockDimZ)
    {
        int before = OracleBlock.Launches;

        Assert.Throws<ArgumentOutOfRangeException>(
            () => OracleBlock.Launch(static () => { }, (1, gridDimY, 1), (blockDimX, blockDimY, blockDimZ)));

        Assert.Equal(before + 1, OracleBlock.Launches);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("the threads do not all reach the same barrier")]
    [InlineData("the lane 1 is not in the mask 0x00000005")]
    [InlineData("the calling lane is not in the mask 0x00000005")]
    [InlineData("the threads throw different exceptions")]
    [InlineData("Warp.ActiveMask has no value in C#")]
    public void Launch_ResultThatCSharpDoesNotGive_NamesTheReason(string reason)
    {
        Action kernel = reason switch
        {
            "the threads do not all reach the same barrier" => static () =>
            {
                if (ThreadIndex.X == 0)
                {
                    Gpu.SyncThreads();
                }
            },
            "the lane 1 is not in the mask 0x00000005" => static () =>
            {
                if (ThreadIndex.X % 2 == 0)
                {
                    Warp.ShuffleSync(5, ThreadIndex.X, 1);
                }
            },
            "the calling lane is not in the mask 0x00000005" => static () => Warp.ShuffleSync(5, ThreadIndex.X, 0),
            "the threads throw different exceptions" => static () =>
                throw (ThreadIndex.X == 0 ? new DivideByZeroException() : new IndexOutOfRangeException()),
            _ => static () => Warp.ActiveMask(),
        };

        Assert.Throws<CSharpExecutionUnsupportedException>(() => Launch(4, kernel));

        Assert.Equal(reason, OracleBlock.Reason);
    }

    private static void Launch(int threads, Action kernel) => OracleBlock.Launch(kernel, (1, 1, 1), (threads, 1, 1));

    private static void Reset(bool isReverse)
    {
        OracleBlock.Reverse = isReverse;
        OracleBlock.Reason = null;
    }
}

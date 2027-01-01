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

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(16, uint.MaxValue)]
    [InlineData(48, uint.MaxValue)]
    [InlineData(33, 9u)]
    public void Launch_MaskWithLanesThatTheBlockDoesNotHave_WaitsForTheOthers(int threads, uint mask)
    {
        int[] r = new int[threads];

        Launch(threads, () =>
        {
            int t = ThreadIndex.X;
            r[t] = (mask >> (t % 32) & 1) != 0 ? Warp.ShuffleSync(mask, t, 0) : -1;
        });

        Assert.Equal(Enumerable.Range(0, threads).Select(t => (mask >> (t % 32) & 1) != 0 ? t / 32 * 32 : -1), r);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_LaneOfTheMaskHasEnded_TheOthersShuffleWithoutIt(bool isReverse)
    {
        Reset(isReverse);
        int[] r = new int[32];

        Launch(32, () =>
        {
            int t = ThreadIndex.X;
            if (t != 5)
            {
                r[t] = Warp.ShuffleSync(uint.MaxValue, t + 100, 3);
            }
        });

        Assert.Equal(Enumerable.Range(0, 32).Select(static t => t == 5 ? 0 : 103), r);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(0x55555555u, 0xAAAAAAAAu)]
    [InlineData(uint.MaxValue, uint.MaxValue)]
    public void Launch_ShufflesInTheSameCallOfALoop_ExchangeEachTime(uint even, uint odd)
    {
        int[] r = new int[32];

        Launch(32, () =>
        {
            int t = ThreadIndex.X;
            for (int i = 0; i < 3; i++)
            {
                r[t] += Shuffled(t % 2 == 0 ? even : odd, t + i, t % 2 == 0 ? 2 : 3);
            }
        });

        Assert.Equal(Enumerable.Range(0, 32).Select(static t => t % 2 == 0 ? 9 : 12), r);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("branches")]
    [InlineData("one line")]
    [InlineData("callers")]
    public void Launch_LanesOfOneMaskInDifferentCalls_HasNoResult(string form)
    {
        Action kernel = form switch
        {
            "branches" => static () =>
            {
                if (ThreadIndex.X % 2 == 0)
                {
                    Warp.ShuffleSync(uint.MaxValue, 1, 1);
                }
                else
                {
                    Warp.ShuffleSync(uint.MaxValue, 2, 0);
                }
            },
            "one line" => static () =>
                _ = ThreadIndex.X % 2 == 0 ? Warp.ShuffleSync(uint.MaxValue, 1, 1) : Warp.ShuffleSync(uint.MaxValue, 2, 0),
            _ => static () => _ = ThreadIndex.X % 2 == 0 ? Shuffled(uint.MaxValue, 1, 1) : Shuffled(uint.MaxValue, 2, 0),
        };

        Assert.Throws<CSharpExecutionUnsupportedException>(() => Launch(32, kernel));

        Assert.Equal("the threads do not all reach the same barrier", OracleBlock.Reason);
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
    [InlineData("the lane 20 has ended or is not in the block")]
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
            "the lane 20 has ended or is not in the block" => static () =>
                Warp.ShuffleSync(uint.MaxValue, ThreadIndex.X, 20),
            "the calling lane is not in the mask 0x00000005" => static () => Warp.ShuffleSync(5, ThreadIndex.X, 0),
            "the threads throw different exceptions" => static () =>
                throw (ThreadIndex.X == 0 ? new DivideByZeroException() : new IndexOutOfRangeException()),
            _ => static () => Warp.ActiveMask(),
        };

        Assert.Throws<CSharpExecutionUnsupportedException>(() => Launch(4, kernel));

        Assert.Equal(reason, OracleBlock.Reason);
    }

    private static int Shuffled(uint mask, int value, int lane) => Warp.ShuffleSync(mask, value, lane);

    private static void Launch(int threads, Action kernel) => OracleBlock.Launch(kernel, (1, 1, 1), (threads, 1, 1));

    private static void Reset(bool isReverse)
    {
        OracleBlock.Reverse = isReverse;
        OracleBlock.Reason = null;
    }
}

#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The lanes of a warp meet at the same warp collective, through the same call stack, with the same mask (#2131), however often
/// each lane reached the call before. On the CPU paths, a lane of the mask that has exited is an error when it passed another
/// mask in the same pass of every loop around the call. The expected values follow the text of the PTX ISA for the
/// <c>.sync</c> instructions; the Tests.Cuda run checks those that do not depend on lanes in different passes.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WarpIterationRendezvousTests
{
    // Runs the launch on every path of this build and compares the output with the expected values
    private static void RunOnEveryPath(Action<int[]> launch, int[] expected)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new int[expected.Length];
            path.Run(() => launch(output));
            Assert.True(expected.SequenceEqual(output),
                $"{path.Name}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", output)}]");
        }
    }

    private const string KernelFile = "WarpIterationRendezvousKernels.cu.cs";

    // Runs the launch on the CPU paths of this build and expects the error that lane passes mask and otherLane, which has
    // exited, passed otherMask at the call
    private static void AssertMaskErrorOnCpuPaths(Action<int[]> launch, string call, int lane, uint mask, int otherLane,
        uint otherMask) =>
        WarpRendezvousDifferentialTests.AssertErrorOnCpuPaths(launch, 32, call, KernelFile,
            $"has mask 0x{mask:X8} in lane {lane} and mask 0x{otherMask:X8} in lane {otherLane} of warp 0 " +
            "(CUDA leaves the result undefined unless the lanes call it with the same mask)");

    // The CUDA documents do not name the pass of a loop, so the value of lanes in different passes is checked on the CPU only
    private static void RunOnCpuPaths(Action<int[]> launch, int[] expected)
    {
        var cpuPaths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Cuda).ToArray();
        Skip.If(cpuPaths.Length == 0, "The value of lanes in different passes is checked on the CPU paths");
        foreach (var path in cpuPaths)
        {
            path.Preflight?.Invoke();
            var output = new int[expected.Length];
            path.Run(() => launch(output));
            Assert.True(expected.SequenceEqual(output),
                $"{path.Name}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", output)}]");
        }
    }

    // The shuffle of the lanes whose bit i is set, for i = 0 and 1 (lane t reads lane t ^ (2 >> i))
    private static int[] CountedShuffles(int[] v)
    {
        for (int i = 0; i < 2; i++)
        {
            var before = v;
            v = v.Select((x, t) => ((t >> i) & 1) == 1 ? x + before[t ^ (2 >> i)] : x).ToArray();
        }

        return v;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReachTheShuffleADifferentNumberOfTimes_MeetInTheSamePass()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        // The values of #2131: lane 3 reaches the shuffle in both passes, lane 2 in the second only
        Assert.Equal(new[] { 0, 4, 6, 6, 4, 12, 18, 18 }, expected.Take(8));
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountInLoopKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_WhileLoop_MeetInTheSamePass()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountInWhileKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_DoLoop_MeetInTheSamePass()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountInDoKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ActiveMaskAsTheMaskOfTheShuffle_MeetInTheSamePass()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountActiveMaskKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WarpIterationRendezvous_UniformLoop_ReadsTheValuesOfTheSamePass()
    {
        // Each pass reads the value the other lane wrote in the same pass: (t ^ 1) + 300
        var expected = Enumerable.Range(0, 32).Select(static t => (t ^ 1) + 300).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchUniformLoopShuffleKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ShuffleInDeviceFunction_MeetInTheSamePass()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountInDeviceFunctionKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LoopInDeviceFunctionInLoop_MeetInTheSamePassOfBothLoops()
    {
        var expected = CountedShuffles(CountedShuffles(Enumerable.Range(0, 32).ToArray()));
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchDeviceFunctionLoopInLoopKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_InnerLoopRunsADifferentNumberOfTimes_RestartsInEveryOuterPass()
    {
        int[] expected =
        [
            120, 120, 120, 312, 376, 376, 376, 568, 632, 632, 632, 824, 888, 888, 888, 1080,
            1144, 1144, 1144, 1336, 1400, 1400, 1400, 1592, 1656, 1656, 1656, 1848, 2026, 2026, 2026, 1196
        ];
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchInnerLoopRestartsKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ShuffleAfterContinue_MeetsLanesOfDifferentPasses()
    {
        // The shuffle is past the gate of the loop: lane t reads lane t ^ 2, which reached it in the same pass count parity
        var expected = Enumerable.Range(0, 32).Select(static t => ((t ^ 2) * 10) + ((t & 1) == 0 ? 1 : 2)).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleAfterContinueKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_CollectiveInTheLoopCondition_MeetsInTheSameCheck()
    {
        var expected = Enumerable.Repeat(3, 32).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchCollectiveInLoopConditionKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ShuffleInSixteenLoops_RunsOnEveryPath()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t + (t ^ 1)).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInSixteenLoopsKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ShuffleInSeventeenLoops_RunsOnEveryPath()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t + (t ^ 1)).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInSeventeenLoopsKernel(output, blockDimX: 32), expected);
    }

    // v = Shuffle(v * 3 + k) of the lane t ^ 1, for k = 0, 1 and 2
    private static int[] ThreeShuffles()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int k = 0; k < 3; k++)
        {
            var before = v;
            v = Enumerable.Range(0, 32).Select(t => before[t ^ 1] * 3 + k).ToArray();
        }

        return v;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesWhile_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInLeavingBranchKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesFor_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInLeavingBranchOfForKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesDo_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInLeavingBranchOfDoKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ReturnLeavesLoop_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInReturnFromLoopKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesGotoLoop_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInLeavingBranchOfGotoKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesGotoCaseLoop_MeetsLanesOfDifferentPasses()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInLeavingBranchOfGotoCaseKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LoopInLeavingBranch_MeetsInTheSamePassOfItself()
    {
        var expected = ThreeShuffles();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLoopInLeavingBranchKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_BranchLeavesInnerLoop_MeetsInTheSamePassOfTheOuterLoop()
    {
        var expected = ThreeShuffles();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLeavingBranchInOuterLoopKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WarpIterationRendezvous_ForEach_MeetsInTheSamePass()
    {
        var expected = ThreeShuffles();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInForEachKernel([0, 1, 2], output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WarpIterationRendezvous_GotoLoop_MeetsInTheSamePass()
    {
        var expected = ThreeShuffles();
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleInGotoLoopKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_UnrolledLoop_MeetsInTheSamePassOfTheMacro()
    {
        var expected = CountedShuffles(Enumerable.Range(0, 32).ToArray());
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchShuffleCountInUnrolledLoopKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_UnrolledLoopInLoop_MeetsInTheSamePassOfBoth()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int p = 0; p < 3; p++)
        {
            for (int k = 0; k < 2; k++)
            {
                var before = v;
                v = before.Select((x, t) => p == 0 && t % 2 == 1 ? x : before[t ^ 2] * 3 + k).ToArray();
            }
        }

        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchUnrolledLoopInLoopKernel(output, blockDimX: 32), v);
    }

    // v = Shuffle(v * 3 + k) of the lane t ^ 1 for each k in turn; for k = evenOnly, of the lane t ^ 2 and by the even lanes only
    private static int[] Shuffles(int[] terms, int? evenOnly = null)
    {
        var v = Enumerable.Range(0, 32).ToArray();
        foreach (int k in terms)
        {
            var before = v;
            v = before.Select((x, t) =>
                k != evenOnly ? before[t ^ 1] * 3 + k : t % 2 == 0 ? before[t ^ 2] * 3 + k : x).ToArray();
        }

        return v;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoIntoTheMiddleOfASwitchSection_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchSwitchMidLabelKernel([0], output, blockDimX: 32), Shuffles([10, 11, 12]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoIntoTheMiddleOfASwitchSectionLanesSkip_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchSwitchMidLabelSkipKernel([0], output, blockDimX: 32), Shuffles([10, 11, 12], evenOnly: 11));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoIntoTheMiddleOfASwitchSectionDifferentPasses_MeetAtTheCall()
    {
        RunOnCpuPaths(
            output => WarpIterationRendezvousKernels.LaunchSwitchMidLabelDifferentPassesKernel([0], output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t ^ 1)]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_TwoLabelsInOneSwitchSection_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchSwitchTwoLabelsKernel([0], output, blockDimX: 32), Shuffles([0, 1, 7, 8]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_OverlappingGotoLoops_MeetsInTheSamePassOfBoth()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchRestartGotoKernel(output, blockDimX: 32), [.. Shuffles([1, 3, 5]).Select(static v => v + 3000000)]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_OverlappingGotoLoopsLanesSkip_MeetsInTheSamePassOfBoth()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchRestartGotoSkipKernel(output, blockDimX: 32), [.. Shuffles([1, 3, 5], evenOnly: 3).Select(static v => v + 3000000)]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_SwitchSectionStartsWithLoop_CountsBothLoops()
    {
        // The terms of the shuffles are 0, 1 (the even lanes only), 0 and 1
        var v = Shuffles([0, 1], evenOnly: 1);
        for (int i = 0; i < 2; i++)
        {
            var before = v;
            v = before.Select((_, t) => before[t ^ 1] * 3 + i).ToArray();
        }

        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchSwitchSectionStartsWithLoopKernel([0], output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoLoopEnteredInTheMiddle_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchGotoLoopEnteredInTheMiddleKernel([0], output, blockDimX: 32), Shuffles([0, 11, 22]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoLeavesLoopAndComesBack_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchGotoOutOfLoopAndBackKernel(output, blockDimX: 32), Shuffles([0, 1, 2]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnThroughLabelsAroundEmptyBlock_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLabelsAroundEmptyBlockKernel(output, blockDimX: 32), Shuffles([0, 1, 2, 3]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnThroughLabelInBlock_MeetsInTheSamePass()
    {
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLabelInBlockKernel(output, blockDimX: 32), Shuffles([0, 1, 2, 3]));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnBeforeTheEntryOfTheLoop_MeetsInTheSamePass()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int k = 0; k < 4; k++)
        {
            // From the second pass on, the lanes that went back to the first label added 1
            var before = v.Select((x, t) => k > 0 && ((t + k) & 1) == 0 ? x + 1 : x).ToArray();
            v = before.Select((_, t) => before[t ^ 1] * 3 + k).ToArray();
        }

        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLanesReturnBeforeTheEntryKernel(output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnToDifferentLoops_MeetsAfterTheSameNumberOfJumps()
    {
        var v = JumpBackAndShuffle(Enumerable.Range(0, 32).ToArray(), 2, static _ => true);
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLanesReturnToDifferentLoopsKernel(output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnToDifferentLoopsInLoop_CountsTheJumpsOfOnePass()
    {
        var v = JumpBackAndShuffle(Enumerable.Range(0, 32).ToArray(), 3, static t => (t & 2) == 0);
        v = JumpBackAndShuffle(v, 3, static _ => true);
        RunOnEveryPath(
            output => WarpIterationRendezvousKernels.LaunchLanesReturnToDifferentLoopsInLoopKernel(output, blockDimX: 32), v);
    }

    // count shuffles of v * 3 + k with the lane t ^ 1; before each one the even lanes add 1, and before the first one all do
    private static int[] JumpBackAndShuffle(int[] v, int count, Func<int, bool> takesPart)
    {
        for (int k = 0; k < count; k++)
        {
            var before = v.Select((x, t) => k == 0 || (t & 1) == 0 ? x + 1 : x).ToArray();
            v = v.Select((x, t) => takesPart(t) ? before[t ^ 1] * 3 + k : x).ToArray();
        }

        return v;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoInnerLoopUneven_MeetsInTheSamePassOfTheOuterLoop()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int o = 0; o < 3; o++)
        {
            v = Exchange(v, 0, 1);
            v = Exchange(v, 1, 2, 0xAAAAAAAAu);
            v = Exchange(v, o, 1);
        }

        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchGotoInnerLoopUnevenKernel(output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoThreeLevelsUneven_MeetsInTheSamePassOfEveryLoop()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int a = 0; a < 3; a++)
        {
            for (int b = 0; b < 2; b++)
            {
                v = Exchange(RepeatAlone(v, static t => 1 + (t & 3)), b, 1);
            }

            v = Exchange(v, a, 2);
        }

        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchGotoThreeLevelsUnevenKernel(output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoLoopsAfterEachOtherInGotoCase_MeetsInTheSamePass()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int o = 0; o < 3; o++)
        {
            v = Exchange(Exchange(RepeatAlone(v, static t => 1 + (t & 1)), 0, 1), 1, 1);
        }

        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchGotoSiblingsInGotoCaseKernel([0], output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoRetryUntilVote_VotesInTheSameRound()
    {
        var v = Enumerable.Range(0, 32).ToArray();
        do
        {
            v = v.Select(static (x, t) => x + Math.Max(1, t & 3)).ToArray();
        }
        while (v.Any(static x => x < 40));

        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchGotoRetryUntilVoteKernel(output, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnByLabelOfWhile_MeetsInTheSamePass()
    {
        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchLanesReturnByLabelOfWhileKernel(output, blockDimX: 32), ReturnByLabel(4));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesReturnByLabelOfDo_MeetsInTheSamePass()
    {
        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchLanesReturnByLabelOfDoKernel([0], output, blockDimX: 32), ReturnByLabel(3));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneExitsBeforeGridSync_TakesNoPartInLaterPhases()
    {
        var v = Enumerable.Range(0, 64).Select(static i => i % 32 == 5 ? 32 : 32 + 31 + 31).ToArray();
        RunOnEveryPath(output => WarpIterationRendezvousKernels.LaunchLaneExitsBeforeGridSyncKernel(output, gridDimX: 2, blockDimX: 32), v);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_GotoOuterLoopDifferentPasses_MeetAtTheCall()
    {
        // An even lane sends t + 1 in its first pass and adds 1 in the second; an odd lane sends t + 2 in its second pass
        RunOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchGotoOuterDifferentPassesKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => (t ^ 1) + ((t & 1) == 0 ? 3 : 1))]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesEnterLoopAtDifferentPoints_MeetAtTheCall()
    {
        var expected = Enumerable.Range(0, 32).ToArray();
        for (int k = 0; k < 3; k++)
        {
            // The odd lanes skip the first addition
            var sent = expected.Select((v, t) => (v + ((t & 1) == 1 && k == 0 ? 0 : 10)) * 3 + k).ToArray();
            expected = Enumerable.Range(0, 32).Select(t => sent[t ^ 1]).ToArray();
        }

        RunOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchLanesEnterLoopAtDifferentPointsKernel(output, blockDimX: 32), expected);
    }

    // Lane 1 reduces its own 2 alone and leaves; lane 0 reduces in a later pass, with lane 1 in its mask, and gets its own 1
    private static int[] LaneOneLeftFirst() => [1, 2, .. new int[30]];

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneOfTheMaskLeavesInAnEarlierPass_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchLaneOfTheMaskLeavesInAnEarlierPassKernel(output, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneLeavesInAnEarlierGotoPass_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchLaneLeavesInAnEarlierGotoPassKernel(output, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneLeavesInAnEarlierGotoCasePass_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchLaneLeavesInAnEarlierGotoCasePassKernel(output, 0, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneLeavesInAnEarlierPassOfTheCaller_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchLaneLeavesInAnEarlierPassOfTheCallerKernel(output, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneLeavesInAnEarlierOuterPass_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchLaneLeavesInAnEarlierOuterPassKernel(output, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMaskBeforeGridSync_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(static output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskBeforeGridSyncKernel(output, blockDimX: 32), LaneOneLeftFirst());

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_InnerPassesDifferBeforeAnotherMask_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchInnerPassesDifferBeforeAnotherMaskKernel(output, blockDimX: 32),
            "Warp.ReduceAddSync", 0, 3u, 1, 2u);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_AnotherMaskInTheSameGotoPass_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchAnotherMaskInTheSameGotoPassKernel(output, blockDimX: 32),
            "Warp.ReduceAddSync", 0, 3u, 1, 2u);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_LaneOfTheMaskExitsAfterAnotherMask_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchDifferentMasksKernel(output, blockDimX: 32),
            $"Warp.ReduceAddSync at {KernelFile}(1208,", 0, 3u, 1, 2u);

    // The lane with the wide mask waits for the other one, whichever has the lower index and whichever comes first
    [SkippableTheory]
    [InlineData(0, -1)]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, -1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMask_ThrowsInEveryOrderOnCpuPaths(int wideLane, int lateLane) =>
        AssertMaskErrorOnCpuPaths(
            output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskKernel(output, wideLane, lateLane, blockDimX: 32),
            "Warp.ReduceAddSync", wideLane, 3u, 1 - wideLane, 1u << (1 - wideLane));

    [SkippableTheory]
    [InlineData(0, "Warp.ShuffleXorSync")]
    [InlineData(1, "Warp.AllSync")]
    [InlineData(2, "Gpu.MatchAnySync")]
    [InlineData(3, "Gpu.SyncWarp")]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMaskAtOtherCollectives_ThrowsErrorOnCpuPaths(int kind, string name) =>
        AssertMaskErrorOnCpuPaths(
            output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskAtOtherCollectivesKernel(output, kind, blockDimX: 32),
            name, 0, 3u, 1, 2u);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMaskBetweenActiveMasks_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskBetweenActiveMasksKernel(output, blockDimX: 32),
            "Warp.ReduceAddSync", 0, 3u, 1, 2u);

    // The first block passes the same mask at the call, so the second block starts where the calls of the first one ended
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMaskInALaterBlock_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskInALaterBlockKernel(output, 1,
                gridDimX: 2, blockDimX: 32),
            "Warp.ReduceAddSync", 0, 3u, 1, 2u);

    // 16 loops are the most whose passes the CPU paths number
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_ExitedLanePassedAnotherMaskInSixteenLoops_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchExitedLanePassedAnotherMaskInSixteenLoopsKernel(output,
                blockDimX: 32),
            "Warp.ReduceAddSync", 0, 3u, 1, 2u);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LanesPassMasksInSeventeenLoops_GoesOnWithoutTheLane() =>
        RunOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchLanesPassMasksInSeventeenLoopsKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t < 2 ? t + 1 : 0)]);

    // The mask 0 of a shuffle is a mask to check, unlike the one that Warp.ActiveMask() publishes with
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WarpIterationRendezvous_ExitedLanePassedNoLanes_ThrowsErrorOnCpuPaths() =>
        AssertMaskErrorOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchExitedLanePassedNoLanesKernel(output, blockDimX: 32),
            "Warp.ShuffleDownSync", 0, 0x80000001u, 31, 0u);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneExitsBetweenActiveMasks_GoesOnWithoutTheLane() =>
        RunOnEveryPath(
            static output => WarpIterationRendezvousKernels.LaunchLaneExitsBetweenActiveMasksKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t == 1 ? 32 : 323131)]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneOfTheMaskExitsWithoutTheCall_GoesOnWithoutTheLane() =>
        RunOnEveryPath(
            static output => WarpIterationRendezvousKernels.LaunchLaneOfTheMaskExitsWithoutTheCallKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t == 1 ? 0 : 31)]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneExitsBetweenTwoVotes_GoesOnWithoutTheLane() =>
        RunOnEveryPath(
            static output => WarpIterationRendezvousKernels.LaunchLaneExitsBetweenTwoVotesKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t == 0 ? 1 : t < 4 ? 3 : 2)]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_LaneBringsTheMaskInALaterPass_MeetAtTheCall()
    {
        // Lane 1 adds its own 2 alone, then both add 1 + 2
        var expected = new int[32];
        expected[0] = 3;
        expected[1] = 5;
        RunOnCpuPaths(
            static output => WarpIterationRendezvousKernels.LaunchLaneBringsTheMaskInALaterPassKernel(output, blockDimX: 32), expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_HalfExitsAfterDisjointMasks_GoesOnWithoutTheLanes() =>
        RunOnEveryPath(
            static output => WarpIterationRendezvousKernels.LaunchHalfExitsAfterDisjointMasksKernel(output, blockDimX: 32),
            [.. Enumerable.Range(0, 32).Select(static t => t < 16 ? 16 : 32)]);

    // Two launches of two blocks of two warps, one after the other: the warp whose lane 1 passes another mask changes
    [SkippableTheory]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    [InlineData(1, 2)]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationRendezvous_AnotherWarpPassedAnotherMask_IsNotReported(int firstLaunch, int secondLaunch)
    {
        var expected = new int[128];
        for (int warp = 0; warp < 4; warp++)
        {
            expected[warp * 32 + (warp == secondLaunch ? 1 : 0)] = warp == secondLaunch ? 2 : 1;
        }

        RunOnEveryPath(
            output =>
            {
                WarpIterationRendezvousKernels.LaunchOneWarpPassesAnotherMaskKernel(output, firstLaunch, gridDimX: 2, blockDimX: 64);
                WarpIterationRendezvousKernels.LaunchOneWarpPassesAnotherMaskKernel(output, secondLaunch, gridDimX: 2, blockDimX: 64);
            }, expected);
    }

    // v = Shuffle(v * 3 + term) of the lane t ^ distance by the lanes of mask
    private static int[] Exchange(int[] v, int term, int distance, uint mask = 0xFFFFFFFFu) =>
        v.Select((x, t) => ((mask >> t) & 1u) != 0u ? v[t ^ distance] * 3 + term : x).ToArray();

    // v = v * 3 + i for i below count, by each lane alone
    private static int[] RepeatAlone(int[] v, Func<int, int> count) =>
        v.Select((x, t) => Enumerable.Range(0, count(t)).Aggregate(x, static (value, i) => value * 3 + i)).ToArray();

    // Four shuffles of v * 3 + k with the lane t ^ 1; after each one the lanes that do not go back by the goto add 1. The goto
    // is taken after the first gotoPasses shuffles only
    private static int[] ReturnByLabel(int gotoPasses)
    {
        var v = Enumerable.Range(0, 32).ToArray();
        for (int k = 0; k < 4; k++)
        {
            v = Exchange(v, k, 1);
            v = v.Select((x, t) => ((t + k + 1) & 1) == 0 && k < gotoPasses ? x : x + 1).ToArray();
        }

        return v;
    }
}

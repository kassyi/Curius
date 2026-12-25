#if CURIUS_BOTH_STACKS
#nullable enable
using System;
using System.Linq;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.WarpIterationOrderStackKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A warp shuffle in a loop reads what its statement wrote before it (#2131), on the CPU paths with both barrier models
/// on stacks and on CUDA. Lane t reads the argument that lane t ^ 1 passed in the same pass.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WarpIterationOrderStackTests
{
    // What lane t gets in pass k, whose argument is read after k became k + 1
    private static int Shuffled(int t, int k) => ((t ^ 1) * 5) + k + 1;

    private static int[] ForEachLane(Func<int, int> value) => Enumerable.Range(0, 32).Select(value).ToArray();

    // Four elements in one value: element k of lane t is element(t, k)
    private static int[] Packed(Func<int, int, int> element) => ForEachLane(t =>
        element(t, 0) + (element(t, 1) * 100) + (element(t, 2) * 10000) + (element(t, 3) * 1000000));

    // v = v * 3 + operand(t, k), for the four passes
    private static int[] Folded(Func<int, int, int> operand) =>
        ForEachLane(t => Enumerable.Range(0, 4).Aggregate(t, (v, k) => (v * 3) + operand(t, k)));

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

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_PointerCompoundTarget_SelectsTheElementFirst() =>
        RunOnEveryPath(output => K.LaunchPointerCompoundTargetKernel(output, blockDimX: 32),
            Packed(static (t, k) => (t + k) ^ Shuffled(t, k)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_SpanCompoundTarget_SelectsTheElementFirst() =>
        RunOnEveryPath(output => K.LaunchSpanCompoundTargetKernel(output, blockDimX: 32),
            Packed(static (t, k) => (t + k) ^ Shuffled(t, k)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_ArrayTarget_SelectsTheElementFirst() =>
        RunOnEveryPath(output => K.LaunchArrayTargetKernel(output, blockDimX: 32),
            Enumerable.Range(0, 128).Select(static i => Shuffled(i % 32, i / 32)).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_LeftOperand_RunsFirst() =>
        RunOnEveryPath(output => K.LaunchLeftOperandKernel(output, blockDimX: 32),
            Folded(static (t, k) => k ^ Shuffled(t, k)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_RefArgument_SelectsTheElementFirst() =>
        RunOnEveryPath(output => K.LaunchRefArgumentKernel(output, blockDimX: 32),
            Packed(static (t, k) => t + k + Shuffled(t, k)));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_SwitchArm_RunsAfterTheGoverningExpression() =>
        RunOnEveryPath(output => K.LaunchSwitchArmKernel(output, blockDimX: 32),
            Folded(static (t, k) => (k & 1) == 0 ? Shuffled(t, k) : k + 1));

    // The lanes of a call in a local function meet without the check of the lanes that have exited: lane 0 reduces alone
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WarpIterationOrder_LanesPassMasksInLocalFunctionInDifferentPasses_GoesOnWithoutTheLane()
    {
        var cpuPaths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Cuda).ToArray();
        Skip.If(cpuPaths.Length == 0, "The value of lanes in different passes is checked on the CPU paths");
        int[] expected = ForEachLane(static t => t < 2 ? t + 1 : 0);
        foreach (var path in cpuPaths)
        {
            path.Preflight?.Invoke();
            var output = new int[expected.Length];
            path.Run(() => K.LaunchLanesPassMasksInLocalFunctionInDifferentPassesKernel(output, blockDimX: 32));
            Assert.True(expected.SequenceEqual(output),
                $"{path.Name}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", output)}]");
        }
    }
}
#endif

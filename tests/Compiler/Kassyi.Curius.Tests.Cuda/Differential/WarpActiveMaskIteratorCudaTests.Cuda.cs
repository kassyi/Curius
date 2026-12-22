#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Cuda.Differential;

/// <summary>
/// <c>Warp.ActiveMask()</c> in the body of a <c>foreach</c> over a device iterator holds only the lanes of the same
/// element, as it does in any other loop (semantics 6.5). CUDA only: the managed CPU build breaks a barrier in a
/// <c>foreach</c> over a device iterator (#2197 (barrier in foreach over a device iterator breaks the managed CPU build)).
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WarpActiveMaskIteratorCudaTests
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInIteratorForeach_SeparatesTheIterations() =>
        WarpActiveMaskNestedCallableCudaTests.RunAgainstRule(256,
            static output => WarpActiveMaskIteratorCudaKernels.LaunchIteratorGotoLoopKernel(output, blockDimX: 32),
            WarpActiveMaskNestedCallableCudaTests.GotoLoopMasks(),
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleFrom,
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInTwoYieldForeach_SeparatesTheIterationsOfEachElement()
    {
        var one = WarpActiveMaskNestedCallableCudaTests.GotoLoopMasks();
        var classic = one.Concat(one).ToArray();
        WarpActiveMaskNestedCallableCudaTests.RunAgainstRule(512,
            static output => WarpActiveMaskIteratorCudaKernels.LaunchIteratorTwoYieldsGotoLoopKernel(output, blockDimX: 32),
            classic,
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleFrom,
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleTo,
            period: 256);
    }

    // Slot 0 holds the odd lanes of the first element and is zero for the even lanes; slot 1 is every lane of the second
    // element, where the hardware may run the even lanes ahead of the odd ones (the value holds the calling lane and lies within)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AfterAContinueInIteratorForeach_HoldsTheLanesOfOneElement() =>
        WarpActiveMaskNestedCallableCudaTests.RunAgainstRule(64,
            static output => WarpActiveMaskIteratorCudaKernels.LaunchIteratorContinueKernel(output, blockDimX: 32),
            WarpActiveMaskNestedCallableCudaTests.Classic(2, static (t, s) => s == 1 || (t & 1) == 1),
            ruleFrom: 0, ruleTo: 64);

    // The lanes pass 1 to 4 elements: element k holds the lanes with (t & 3) >= k, and the read must not merge them
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LanesPassingDifferentElementCounts_HoldsTheLanesOfOneElement() =>
        WarpActiveMaskNestedCallableCudaTests.RunAgainstRule(128,
            static output => WarpActiveMaskIteratorCudaKernels.LaunchIteratorLaneTripCountKernel(output, blockDimX: 32),
            WarpActiveMaskNestedCallableCudaTests.Classic(4, static (t, s) => (t & 3) >= s));

    // The same goto loop in the body of Gpu.SyncGrid with a return (cooperative launch)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInIteratorForeachOfSyncGridBody_SeparatesTheIterations() =>
        WarpActiveMaskNestedCallableCudaTests.RunAgainstRule(256,
            static output => WarpActiveMaskIteratorCudaKernels.LaunchIteratorInSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32),
            WarpActiveMaskNestedCallableCudaTests.GotoLoopMasks(),
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleFrom,
            WarpActiveMaskNestedCallableCudaTests.GotoLoopRuleTo);
}

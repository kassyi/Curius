#nullable enable
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// <c>Warp.ActiveMask()</c> after a <c>continue</c> that part of the warp takes holds the lanes that reach the statement
/// together: the lanes that left the loop in the first iteration and the lanes that continued (semantics 6.5). The
/// expected values are the classic ones, written down from the definition.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WarpActiveMaskContinueMergeDifferentialTests
{
    private const uint OddLanes = 0xAAAAAAAAu;
    private const uint EveryLane = 0xFFFFFFFFu;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AfterAContinueOfTheOddLanes_HoldsTheLanesThatMeet()
    {
        var expected = Enumerable.Range(0, 32).Select(static t => (t & 1) == 1 ? OddLanes : 0u)
            .Concat(Enumerable.Repeat(EveryLane, 32))
            .ToArray();
        var failures = new List<string>();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[64];
            path.Run(() => WarpActiveMaskContinueMergeDifferentialKernels.LaunchContinueMergeKernel(output, 0, blockDimX: 32));
            for (var i = 0; i < output.Length; i++)
            {
                if (output[i] != expected[i])
                {
                    failures.Add($"{path.Name}: entry {i} is 0x{output[i]:X8}, expected 0x{expected[i]:X8}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}

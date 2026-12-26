#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// The kernels of AutoCpuModelKernels on the native and managed paths, against the values of their C#. They compile only
// because they run on stacks: the state machine reports each of them
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class AutoCpuModelTests
{
    private const int Threads = 32;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReboundRefLocalKernel_EveryPath_GivesTheValuesOfTheCSharp() =>
        AssertEveryPath(
            static o => AutoCpuModelKernels.LaunchReboundRefLocalKernel(o, blockDimX: Threads),
            static t => (t * 100) + t + 2);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StackOnlyImportKernel_EveryPath_GivesTheValuesOfTheCSharp() =>
        AssertEveryPath(
            static o => AutoCpuModelKernels.LaunchStackOnlyImportKernel(o, blockDimX: Threads),
            static t => (t + 5) * 10);

    // mutant: without the form SuspendingCallWithRefStructValue the managed state machine of the kernel is CS1061
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RefStructValueArgumentKernel_EveryPath_GivesTheValuesOfTheCSharp() =>
        AssertEveryPath(
            static o => AutoCpuModelKernels.LaunchRefStructValueArgumentKernel(o, blockDimX: Threads),
            static t => ((t + 1) % Threads) + 1);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SpanValueArgumentKernel_EveryPath_GivesTheValuesOfTheCSharp() =>
        AssertEveryPath(
            static o => AutoCpuModelKernels.LaunchSpanValueArgumentKernel(o, blockDimX: Threads),
            static t => ((t + 1) % Threads) + 1);

    private static void AssertEveryPath(Action<int[]> launch, Func<int, int> expected)
    {
        var paths = DiffPaths.Available;
        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var output = new int[Threads];
            path.Run(() => launch(output));
            Assert.Equal(Enumerable.Range(0, Threads).Select(expected), output);
        }
    }
}
#endif

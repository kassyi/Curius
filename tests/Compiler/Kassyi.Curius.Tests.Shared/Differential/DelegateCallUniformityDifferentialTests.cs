#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// <c>AsParallel().Sum()</c> over a predicate whose captured local a call through a delegate writes, or whose own result
/// depends on where it is called (<see cref="DelegateCallUniformityDifferentialKernels"/>). Each thread of the block must
/// get the sum of the elements of 0..63 above its own value of the local.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class DelegateCallUniformityDifferentialTests
{
    private const int Threads = DelegateCallUniformityDifferentialKernels.BlockSize;
    private const int SourceLength = 64;
    private const int Count = 4;

    private static int[] Source() => Enumerable.Range(0, SourceLength).ToArray();

    private static int[] PerThread(Func<int, int> valueOfK) =>
        Enumerable.Range(0, Threads).Select(t => Source().Where(x => x > valueOfK(t)).Sum()).ToArray();

    // Every thread holds its own index: 2016 - t (t + 1) / 2
    private static int[] OwnValue() => PerThread(static t => t);

    // Runs the launch on every path of the run and reports every thread that differs, not only the first
    private static void AssertEveryPath(Action<int[], int[]> launch, int[] expected)
    {
        var failures = new List<string>();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new int[Threads];
            path.Run(() => launch(Source(), output));
            for (var t = 0; t < Threads; t++)
            {
                if (output[t] != expected[t])
                {
                    failures.Add($"{path.Name}: thread {t} is {output[t]}, expected {expected[t]}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledAfterUniformWrite_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledAfterUniformWriteKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledThroughCopy_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledThroughCopyKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LambdaCallsLocalFunction_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchLambdaCallsLocalFunctionKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalFunctionMethodGroup_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchLocalFunctionMethodGroupKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledInLoop_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledInLoopKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_PassedToDeviceFunction_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchPassedToDeviceFunctionKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ReadsVariantValueAtCall_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchReadsVariantValueAtCallKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_DelegateCallsDelegate_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchDelegateCallsDelegateKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledInBranch_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledInBranchKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledByPartOfBlock_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledByPartOfBlockKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_CalledPerIteration_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchCalledPerIterationKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t < Count ? 1 : 0));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ContextPerIteration_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchContextPerIterationKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t < 2 * Count ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalFunctionCalledTwice_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchLocalFunctionCalledTwiceKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_BranchInBody_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchBranchInBodyKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_PredicateReadsLaterWrite_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchPredicateReadsLaterWriteKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalFunctionPredicate_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchLocalFunctionPredicateKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_DeviceFunctionPredicate_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchDeviceFunctionPredicateKernel(s, o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ReceiverDecides_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchReceiverDecidesKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_WrappedInDeviceFunction_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchWrappedInDeviceFunctionKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_PredicateCallCount_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchPredicateCallCountKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t + 1));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_SelectorCallCount_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchSelectorCallCountKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => SourceLength - 1 - t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_UniformWriteAfterCall_IsSharedValue() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchUniformWriteAfterCallKernel(s, o, Count, blockDimX: Threads),
            PerThread(static _ => Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_UnrolledContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchUnrolledContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_NestedUnrolledContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchNestedUnrolledContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_UniformUnrolledContext_IsTheSameInEveryThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchUniformUnrolledContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static _ => Count + 6));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_RefLocalContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchRefLocalContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ConditionalContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchConditionalContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => t > 3 ? Count + 1 : Count));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_GetterContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchGetterContextKernel(s, Enumerable.Range(0, Threads).ToArray(), o, Count, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ReferenceParameterContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchReferenceParameterContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_VariableContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchVariableContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_RecursiveWrite_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchRecursiveWriteKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_RecursiveWriteContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchRecursiveWriteContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_Swap_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchSwapKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_SwapContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchSwapContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LaterArgumentContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchLaterArgumentContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_PointerReadContext_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => DelegateCallUniformityDifferentialKernels.LaunchPointerReadContextKernel(s, o, Count, blockDimX: Threads),
            PerThread(static t => 4 * t));
}

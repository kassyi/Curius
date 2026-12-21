#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// <c>AsParallel().Sum()</c> over a lambda that reads a local written in one form of the write table of the uniformity
/// analysis (<see cref="UniformityWriteFormsDifferentialKernels"/>). Each thread of the block must get the sum for its
/// own value of the local; a sum shared by the block gives every thread the value of one thread. The expected values
/// are computed from the definition: the sum of the elements of 0..63 above the value of the local.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class UniformityWriteFormsDifferentialTests
{
    private const int Threads = UniformityWriteFormsDifferentialKernels.BlockSize;
    private const int SourceLength = 64;
    private const int UniformCondition = 4;

    private static int[] Source() => Enumerable.Range(0, SourceLength).ToArray();

    // The sum of the elements of 0..63 that are above the value of the local
    private static int SumAbove(int k) => Source().Where(x => x > k).Sum();

    private static int[] PerThread(Func<int, int> valueOfK) =>
        Enumerable.Range(0, Threads).Select(t => SumAbove(valueOfK(t))).ToArray();

    // Every thread holds its own value: 2016 - t (t + 1) / 2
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
    public void AsParallelSum_LocalWrittenThroughConditional_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughConditionalCompound_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalCompoundKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughConditionalDeconstruction_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalDeconstructionKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughConditionalOutArgument_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalOutArgumentKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughCoalesceAssignment_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughCoalesceAssignmentKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    // The threads above 3 take the branch and read 5, the others keep 0
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ConditionalWrittenInBranch_SplitsAtTheBranch() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalInBranchKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : 0));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughRefLocal_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughRefLocalKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughRefLocalCompound_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughRefLocalCompoundKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_RefLocalWrittenInBranch_SplitsAtTheBranch() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughRefLocalInBranchKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static t => t > 3 ? 5 : 0));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalReadThroughRefLocal_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchReadThroughRefLocalKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughRefConditional_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughRefConditionalKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenThroughRefReturn_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughRefReturnKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_ParameterWrittenThroughConditional_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalParameterKernel(s, o, UniformCondition, 0, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_StructFieldWrittenThroughConditional_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughConditionalStructFieldKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    // The cost guard: the conditional gives the same value in every thread (4), so the block shares one sum
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AsParallelSum_UniformConditional_GivesEveryThreadTheSameSum() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchUniformConditionalKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static _ => UniformCondition));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AsParallelSum_UniformValueThroughRefLocal_GivesEveryThreadTheSameSum() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchUniformRefLocalKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static _ => UniformCondition));

    // A local that a pattern declares holds the value it tests, here the thread index
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalDeclaredByAPattern_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughPatternDeclarationKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalDeclaredByAPatternInTheLambda_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughPatternInLambdaKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    // The callee writes the thread index through the address of k
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AsParallelSum_LocalWrittenByACalleeThroughItsAddress_StaysPerThread() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchThroughPointerArgumentKernel(s, o, UniformCondition, blockDimX: Threads),
            OwnValue());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AsParallelSum_UniformPatternDeclaration_GivesEveryThreadTheSameSum() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchUniformPatternDeclarationKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static _ => UniformCondition));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AsParallelSum_UniformPatternInTheLambda_GivesEveryThreadTheSameSum() =>
        AssertEveryPath(
            static (s, o) => UniformityWriteFormsDifferentialKernels.LaunchUniformPatternInLambdaKernel(s, o, UniformCondition, blockDimX: Threads),
            PerThread(static _ => UniformCondition));
}

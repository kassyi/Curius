#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A call that takes a variable by reference without a keyword (<c>x.Inc()</c>, an <c>in</c> argument) gives the value
/// that C# gives, for the loop variable of a <c>Gpu.ForUnroll</c> (#3097 (a loop variable changed through a this ref
/// extension method skips iterations)) and for an element of a stack array (#3096 (returning an element of a stack
/// array by reference through a this ref extension method)).
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.HappyPath)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ReferenceWithoutKeywordDifferentialTests
{
    private const int Threads = 32;

    private static readonly DiffLaunch<int[]>[] s_wholeWarp =
    [
        UnrollReferenceDifferentialKernels.LaunchChangeAfterReadKernel,
        UnrollReferenceDifferentialKernels.LaunchChangeBeforeReadKernel,
        UnrollReferenceDifferentialKernels.LaunchReadsKernel,
        UnrollReferenceDifferentialKernels.LaunchInArgumentKernel,
        UnrollReferenceDifferentialKernels.LaunchRefLocalKernel,
        UnrollReferenceDifferentialKernels.LaunchNestedKernel,
        UnrollReferenceDifferentialKernels.LaunchCapturedKernel,
        UnrollReferenceDifferentialKernels.LaunchGridStrideKernel,
    ];

    // A kernel with a barrier or a shuffle has no sequential C# run: the value of each thread, written as plain C#
    private static readonly (DiffLaunch<int[]> Launch, Func<int, int> Expected)[] s_synchronized =
    [
        (UnrollReferenceDifferentialKernels.LaunchAcrossBarrierKernel, static t => 12233445 + t),
        (UnrollReferenceDifferentialKernels.LaunchNestedAcrossBarrierKernel, static _ => NestedValue()),
        (UnrollReferenceDifferentialKernels.LaunchChangedIndexKernel,
            static t => 4321 + (t ^ 1) + (t ^ 2) + (t ^ 3) + (t ^ 4)),
    ];

    private static readonly DiffLaunch<int[]>[] s_singleThread =
    [
        ReturnedReferenceDifferentialKernels.LaunchReturnKernel,
        ReturnedReferenceDifferentialKernels.LaunchInnerScopeKernel,
    ];

    internal static readonly DifferentialCase[] s_cases =
    [
        .. s_wholeWarp.Select(static launch => Create(launch, Warp())),
        .. s_synchronized.Select(static c => Create(c.Launch, Warp(), c.Expected)),
        .. s_singleThread.Select(static launch => Create(launch, LaunchShapes.SingleThread())),
    ];

    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void ReferenceWithoutKeyword_TakenByTheCall_MatchesCSharp(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => c.Name == caseName));

    private static LaunchShape Warp() => LaunchShape.ForRows(Threads, blockX: Threads);

    private static int NestedValue()
    {
        int s = 0;
        for (int i = 0; i < 3; i++)
        {
            int copy = i;
            for (int j = 0; j < 2; j++)
            {
                s = s * 3 + copy + j + 1;
                copy++;
            }

            s = s * 3 + copy;
        }

        return s;
    }

    private static DifferentialCase Create(
        DiffLaunch<int[]> launch, LaunchShape shape, Func<int, int>? expected = null) =>
        new($"{launch.Method.DeclaringType!.Name}.{launch.Method.Name["Launch".Length..]}")
        {
            Shape = shape,
            Seeds = [0],
            Inputs = static (_, _) => new DiffBuffers().In("o", new int[Threads], OutputPolicy.Exact),
            Launch = (b, s) => launch(
                b.Get<int>("o"), s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            OracleIsLaunch = expected is null,
            Reference = expected is null
                ? null
                : (b, _) =>
                {
                    int[] o = b.Get<int>("o");
                    for (int t = 0; t < o.Length; t++)
                    {
                        o[t] = expected(t);
                    }
                },
        };
}

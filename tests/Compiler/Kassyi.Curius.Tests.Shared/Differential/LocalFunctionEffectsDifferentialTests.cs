#nullable enable
using System;
using System.Linq;
using K = Kassyi.Curius.Tests.Shared.Differential.LocalFunctionEffectsDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A compound assignment reads its target before the call on its right side, also when the call reaches a local
/// function that writes the target through a sibling, a lambda, a ref argument or a recursive call, on the managed,
/// native and CUDA paths. Every value is also checked against the number the C# definition gives, written in the
/// comment of its case.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class LocalFunctionEffectsDifferentialTests
{
    // C#: v is x before the call, which returns 1: x + 1
    internal static readonly DifferentialCase[] s_cases =
    [
        Create(
            nameof(K.SiblingKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchSiblingKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        Create(
            nameof(K.LambdaKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchLambdaKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        Create(
            nameof(K.DirectKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchDirectKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        Create(
            nameof(K.SiblingRefKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchSiblingRefKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        // C#: the call returns 2: x + 2
        Create(
            nameof(K.MutualKernel),
            values: [(5, 7), (-4, -2)],
            launch: static (b, s) => K.LaunchMutualKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        Create(
            nameof(K.SelfRecursiveKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchSelfRecursiveKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        Create(
            nameof(K.SelfRecursiveWriteAfterKernel),
            values: [(5, 6), (-4, -3)],
            launch: static (b, s) => K.LaunchSelfRecursiveWriteAfterKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
    ];

    /// <summary>The names of <see cref="s_cases"/>.</summary>
    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void CapturedLocalWrites_ThroughSiblingAndLambda_MatchCSharp(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => c.Name == caseName));

    // One thread; seed n passes values[n].X, and o[0] must be values[n].Expected
    private static DifferentialCase Create(
        string kernel,
        (int X, int Expected)[] values,
        Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0, 1],
            Inputs = (rng, _) => new DiffBuffers()
                .Out<int>("o", 1, OutputPolicy.Exact)
                .In("expected", new[] { values[rng.Seed].Expected }, OutputPolicy.Exact, readOnly: true)
                .InScalar("x", values[rng.Seed].X),
            Launch = launch,
            OracleIsLaunch = true,
            Verify = static (b, _) => b.Get<int>("o")[0] == b.Get<int>("expected")[0]
                ? PropertyResult.Passed
                : PropertyResult.Failed($"o[0] is {b.Get<int>("o")[0]}, C# gives {b.Get<int>("expected")[0]}"),
        };
}

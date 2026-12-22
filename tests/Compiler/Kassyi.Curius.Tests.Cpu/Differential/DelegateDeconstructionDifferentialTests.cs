#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Tests.Shared.Differential;
using Xunit;
using K = Kassyi.Curius.Tests.Cpu.Differential.DelegateDeconstructionDifferentialKernels;

namespace Kassyi.Curius.Tests.Cpu.Differential;

/// <summary>
/// A delegate local that a deconstruction replaced calls the lambda it holds now, not the one it was initialized with:
/// the effects of the call (which writes the local that is read beside it) follow the new lambda on the managed and
/// native paths. Every value is also checked against the number the C# definition gives, written in the comment of its
/// case.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Scenario(TestScenario.Boundary)]
public sealed class DelegateDeconstructionDifferentialTests
{
    internal static readonly DifferentialCase[] s_cases =
    [
        // C#: g is 0 before the call, which writes g and returns 1
        Create(
            nameof(K.ReplacedByDeconstructionKernel),
            values: [(5, 1), (-3, 1)],
            launch: static (b, s) => K.LaunchReplacedByDeconstructionKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
        // C#: g is 1 and b(10) is 11
        Create(
            nameof(K.SwappedKernel),
            values: [(5, 12), (-3, 12)],
            launch: static (b, s) => K.LaunchSwappedKernel(
                b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX)),
    ];

    /// <summary>The names of <see cref="s_cases"/>.</summary>
    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void DelegateReplacedByDeconstruction_CallsTheNewTarget(string caseName) =>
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

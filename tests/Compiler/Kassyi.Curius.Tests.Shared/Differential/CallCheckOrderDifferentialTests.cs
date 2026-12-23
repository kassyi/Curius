#nullable enable
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// When several operands of one call check, the exception of the first one in the C# order is thrown on every path (#2783
/// (when two call arguments each check, the native CPU path can throw the later argument's exception first)). The
/// oracle is the kernel's own C#. The seeds are every combination of a null or a populated array and a zero or a
/// non-zero divisor, so each case also compares the value without an exception and the exception of each check alone.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.SadPath)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class CallCheckOrderDifferentialTests
{
    internal static readonly DifferentialCase[] s_cases =
    [
        Create(CallCheckOrderDifferentialKernels.LaunchNullThenDivisionKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchDivisionThenNullKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchCallThenCallKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchApartKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchNamedOutOfOrderKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchNestedKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchNineKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchInElementKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchRefElementKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchDivisionThenArrayKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchArrayThenDivisionKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchConstructorKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchReceiverThenArgumentKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchInstanceKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchMathMaxKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchDelegateKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchSpanSliceKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchArrayFillKernel),
    ];

    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => ShortName(c.Name))];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void CallCheckOrder_SeveralOperandsCheck_ThrowsTheFirstExceptionOfCSharp(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => ShortName(c.Name) == caseName));

    // CallCheckOrderDifferentialKernels.ApartKernel -> ApartKernel
    private static string ShortName(string name) => name[(nameof(CallCheckOrderDifferentialKernels).Length + 1)..];

    // (a, y): (null, 0), (null, 4), ([7, 1], 0), ([7, 1], 4)
    private static DifferentialCase Create(
        DiffLaunch<int[], int[]?, int> launch,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        new(DiffKernelNames.FromLaunchExpression(launchExpression, paramName: nameof(launch)))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0, 1, 2, 3],
            OracleExceptions = OracleExceptionMode.MatchOracle,
            Inputs = static (rng, _) => new DiffBuffers()
                .In("o", new[] { -1 }, OutputPolicy.Exact)
                .In("isNull", new[] { rng.Seed < 2 ? 1 : 0 }, OutputPolicy.Exact, readOnly: true)
                .InScalar("y", rng.Seed % 2 == 0 ? 0 : 4),
            Launch = (b, s) => launch(
                b.Get<int>("o"),
                b.Get<int>("isNull")[0] == 1 ? null : [7, 1],
                b.GetScalar<int>("y"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            OracleIsLaunch = true,
        };
}

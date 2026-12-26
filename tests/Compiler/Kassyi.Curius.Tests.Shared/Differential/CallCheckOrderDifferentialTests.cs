#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// When several operands of one call check, the exception of the first one in the C# order is thrown on every path
/// (#2783 (when two call arguments each check, the native CPU path can throw the later argument's exception first)).
/// The oracle is the kernel's own C#, and for an operator macro, which only the generated code expands, a model that
/// writes out the operator that C# would call. The seeds are every combination of a null or a populated array and a
/// zero or a non-zero divisor, so each case also compares the value without an exception and the exception of each check
/// alone.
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
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerOfElementKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerOfOutsideElementKernel, leavesArray: true),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerOfElementOneCheckKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerReceiverWrittenKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerReceiverWrittenLastKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerReceiverWrittenAndCheckedKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerReceiverWrittenByOneKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerAllWriteKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerOfValueWrittenKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchInstanceReceiverWrittenKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerStoreKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchIndexerStoreValueKernel),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroNullThenDivisionKernel, MacroNullThenDivisionModel),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroDivisionThenNullKernel, MacroDivisionThenNullModel),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroNestedKernel, MacroNestedModel),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroTargetIndexKernel, MacroTargetIndexModel),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroOutsideTargetKernel, MacroOutsideTargetModel,
            leavesArray: true),
        Create(CallCheckOrderDifferentialKernels.LaunchMacroOutsideTargetWriteKernel, MacroOutsideTargetWriteModel,
            leavesArray: true),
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
        Action<int[], int[]?, int>? model = null,
        bool leavesArray = false,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        new(DiffKernelNames.FromLaunchExpression(launchExpression, paramName: nameof(launch)))
        {
            // The release CUDA build does not check the bounds of an array
            SkippedPaths = leavesArray
                ? new Dictionary<DiffPath, string>
                {
                    [DiffPath.Cuda] = "#718 (an array element out of range is not checked on the release CUDA build)",
                }
                : null,
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0, 1, 2, 3],
            OracleExceptions = OracleExceptionMode.MatchOracle,
            Inputs = static (rng, _) => new DiffBuffers()
                .In("o", new[] { -1 }, OutputPolicy.Exact)
                .In("isNull", new[] { rng.Seed < 2 ? 1 : 0 }, OutputPolicy.Exact, readOnly: true)
                .InScalar("y", rng.Seed % 2 == 0 ? 0 : 4),
            Oracle = model is null ? null : (b, _) => model(b.Get<int>("o"), ArrayOf(b), b.GetScalar<int>("y")),
            Launch = (b, s) => launch(
                b.Get<int>("o"),
                ArrayOf(b),
                b.GetScalar<int>("y"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            OracleIsLaunch = model is null,
        };

    private static int[]? ArrayOf(DiffBuffers b) => b.Get<int>("isNull")[0] == 1 ? null : [7, 1];

#pragma warning disable CS8602 // C#: NullReferenceException on a null array
    // C# evaluates the left operand, then the right one
    private static void MacroNullThenDivisionModel(int[] o, int[]? a, int y)
    {
        var left = a[0];
        o[0] = left * 100 + 100 / y;
    }

    private static void MacroDivisionThenNullModel(int[] o, int[]? a, int y)
    {
        var left = 100 / y;
        o[0] = left * 100 + a[0];
    }

    private static void MacroNestedModel(int[] o, int[]? a, int y)
    {
        var left = a[0];
        o[0] = left * 100 + (100 + 100 / y);
    }

    // C# evaluates the index of the target first, and checks the element when it stores the value
    private static void MacroTargetIndexModel(int[] o, int[]? a, int y)
    {
        var sums = new int[26];
        sums[100 / y] = a[0] * 100 + a[0];
        o[0] = sums[25];
    }

    private static void MacroOutsideTargetModel(int[] o, int[]? a, int y)
    {
        var sums = new int[2];
        sums[y + 2] = a[0] * 100 + 100 / y;
        o[0] = sums[0];
    }

    private static void MacroOutsideTargetWriteModel(int[] o, int[]? a, int y)
    {
        var sums = new int[2];
        sums[y >> 1] = 100 + (o[0] = 5);
        o[0] = sums[0];
    }
#pragma warning restore CS8602
}

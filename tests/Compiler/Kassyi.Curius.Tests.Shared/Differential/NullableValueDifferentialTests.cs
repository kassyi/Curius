#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A read of the value of a <c>Nullable</c> without one throws <see cref="InvalidOperationException"/> where C# throws
/// it, in every form (<c>n.Value</c>, a conversion that reads it, both in a device function), and gives the value
/// otherwise (#718 (Nullable.Value is not checked as in C#)). The outputs are compared after the exception too.
/// </summary>
/// <remarks>
/// The release CUDA build does not check (semantics charter, section 3): the cases without a value run on the
/// CPU paths.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.SadPath)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class NullableValueDifferentialTests
{
    private const int K0 = 0;
    private const string WithoutValue = "WithoutValue";

    private static readonly DiffLaunch<int[], int[], int>[] s_launches =
    [
        NullableValueDifferentialKernels.LaunchValueKernel,
        NullableValueDifferentialKernels.LaunchCastKernel,
        NullableValueDifferentialKernels.LaunchWideningCastKernel,
        NullableValueDifferentialKernels.LaunchSaturatingCastKernel,
        NullableValueDifferentialKernels.LaunchCheckedCastKernel,
        NullableValueDifferentialKernels.LaunchUserConversionKernel,
        NullableValueDifferentialKernels.LaunchTupleCastKernel,
        NullableValueDifferentialKernels.LaunchTupleElementCastKernel,
        NullableValueDifferentialKernels.LaunchStructFieldKernel,
        NullableValueDifferentialKernels.LaunchMutatingCallKernel,
        NullableValueDifferentialKernels.LaunchDeviceFunctionKernel,
        NullableValueDifferentialKernels.LaunchReturnedNullableKernel,
        NullableValueDifferentialKernels.LaunchInArgumentKernel,
        NullableValueDifferentialKernels.LaunchWriteThenValueKernel,
        NullableValueDifferentialKernels.LaunchValueThenWriteKernel,
        NullableValueDifferentialKernels.LaunchCastThenWriteKernel,
        NullableValueDifferentialKernels.LaunchGuardedKernel,
        NullableValueDifferentialKernels.LaunchPackedKernel,
        NullableValueDifferentialKernels.LaunchPackedPointerKernel,
    ];

    internal static readonly DifferentialCase[] s_cases =
    [
        .. s_launches.Select(static launch => Create(launch, isNull: false)),
        .. s_launches.Select(static launch => Create(launch, isNull: true)),
    ];

    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => ShortName(c.Name))];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void NullableValue_WithAndWithoutAValue_MatchesCSharp(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => ShortName(c.Name) == caseName));

    // NullableValueDifferentialKernels.ValueKernel.WithoutValue -> ValueKernel.WithoutValue
    private static string ShortName(string name) => name[(nameof(NullableValueDifferentialKernels).Length + 1)..];

    private static DifferentialCase Create(DiffLaunch<int[], int[], int> launch, bool isNull)
    {
        string kernel = $"{nameof(NullableValueDifferentialKernels)}.{launch.Method.Name["Launch".Length..]}";
        return new DifferentialCase(isNull ? $"{kernel}.{WithoutValue}" : kernel)
        {
            SkippedPaths = isNull
                ? new Dictionary<DiffPath, string>
                {
                    [DiffPath.Cuda] =
                        "the release CUDA build does not check the value of a Nullable (semantics charter, section 3)",
                }
                : null,
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0],
            OracleExceptions = OracleExceptionMode.MatchOracle,
            Inputs = (_, _) => new DiffBuffers()
                .In("o", new[] { -1, -1 }, OutputPolicy.Exact)
                .In("isNull", new[] { isNull ? 1 : 0 }, OutputPolicy.Exact, readOnly: true),
            Launch = (b, s) => launch(
                b.Get<int>("o"),
                b.Get<int>("isNull"),
                K0,
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            OracleIsLaunch = true,
        };
    }
}

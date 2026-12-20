#nullable enable
using System;
using K = Kassyi.Curius.Tests.Shared.Differential.PropertyValueArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A property of an imported type passed to an <c>in</c> parameter is a copy of the value, on the managed, native and
/// CUDA paths. Every value is also checked against the number the C# definition gives, written in the comment of its
/// case.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class PropertyValueArgumentDifferentialTests
{
    // C#: q.Value is 5 before the callee stores 9: 5 * 10 + 9
    internal static readonly DifferentialCase s_value = Create(
        nameof(K.ValueKernel),
        values: [(5, 59), (-4, -31)],
        launch: static (b, s) => K.LaunchValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the cast of a value is a value: 5 * 10 + 9
    internal static readonly DifferentialCase s_castValue = Create(
        nameof(K.CastValueKernel),
        values: [(5, 59), (-4, -31)],
        launch: static (b, s) => K.LaunchCastValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: q.Value! is q.Value: 5 * 10 + 9
    internal static readonly DifferentialCase s_suppressedValue = Create(
        nameof(K.SuppressedValueKernel),
        values: [(5, 59), (-4, -31)],
        launch: static (b, s) => K.LaunchSuppressedValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: q.Value is 5 before Replace returns 7: 5 * 10 + 7
    internal static readonly DifferentialCase s_valueBesideWrite = Create(
        nameof(K.ValueBesideWriteKernel),
        values: [(5, 57), (-4, -33)],
        launch: static (b, s) => K.LaunchValueBesideWriteKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a field of a value is a value: 5 * 10 + 9
    internal static readonly DifferentialCase s_fieldOfValue = Create(
        nameof(K.FieldOfValueKernel),
        values: [(5, 59), (-4, -31)],
        launch: static (b, s) => K.LaunchFieldOfValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the method runs on a copy of the pair: 5 * 10 + 9
    internal static readonly DifferentialCase s_receiver = Create(
        nameof(K.ReceiverKernel),
        values: [(5, 59), (-4, -31)],
        launch: static (b, s) => K.LaunchReceiverKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: true before the callee stores null: 10 + 0 + 5
    internal static readonly DifferentialCase s_hasValue = Create(
        nameof(K.HasValueKernel),
        values: [(5, 15), (-4, 6)],
        launch: static (b, s) => K.LaunchHasValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: 1 before the callee cuts the span to 0: 10 + 0 + 5
    internal static readonly DifferentialCase s_spanLength = Create(
        nameof(K.SpanLengthKernel),
        values: [(5, 15), (-4, 6)],
        launch: static (b, s) => K.LaunchSpanLengthKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the element itself, which the callee sets to 9: 9 * 10 + 9
    internal static readonly DifferentialCase s_elementOfValue = Create(
        nameof(K.ElementOfValueKernel),
        values: [(5, 99), (-4, 99)],
        launch: static (b, s) => K.LaunchElementOfValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    public void Call_NullableValueWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_value);

    [SkippableFact]
    public void Call_CastOfNullableValueWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_castValue);

    [SkippableFact]
    public void Call_SuppressedNullableValueWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_suppressedValue);

    [SkippableFact]
    public void Call_NullableValueBesideAWrite_PassesTheOldValue() =>
        DifferentialRunner.Run(s_valueBesideWrite);

    [SkippableFact]
    public void Call_FieldOfNullableValueWrittenByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_fieldOfValue);

    [SkippableFact]
    public void Call_ReadonlyMethodOfNullableValue_RunsOnACopy() =>
        DifferentialRunner.Run(s_receiver);

    [SkippableFact]
    public void Call_NullableHasValueClearedByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_hasValue);

    [SkippableFact]
    public void Call_SpanLengthChangedByTheCallee_PassesACopy() =>
        DifferentialRunner.Run(s_spanLength);

    [SkippableFact]
    public void Call_ElementOfAnArrayInANullable_PassesTheVariable() =>
        DifferentialRunner.Run(s_elementOfValue);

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

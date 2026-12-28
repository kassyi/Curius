#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Differential tests of <c>a &lt; (b).C, d &gt; (e)</c> (<see cref="ManagedParenthesizedComparisonDifferentialKernels"/>), without and with a barrier: the line is two comparisons on every path. <c>a &lt; 500</c> gives 1 and <c>d &gt; e</c> is always true, which gives 2.</summary>
public class ManagedParenthesizedComparisonDifferentialTests
{
    private const int Rows = 441;

    internal static readonly DifferentialCase s_parenthesized = Case(
        ManagedParenthesizedComparisonDifferentialKernels.LaunchParenthesizedMemberInComparison,
        static x => (x < 500 ? 1 : 0) + 2);

    internal static readonly DifferentialCase s_parenthesizedAfterBarrier = Case(
        ManagedParenthesizedComparisonDifferentialKernels.LaunchParenthesizedMemberInComparisonAfterBarrier,
        static x => (x < 500 ? 1 : 0) + 2);

    internal static readonly DifferentialCase s_parenthesizedWaitingCall = Case(
        ManagedParenthesizedComparisonDifferentialKernels.LaunchParenthesizedWaitingCallInComparison,
        static x => (x < 500 ? 1 : 0) + 2);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Comparison_ParenthesizedMemberAndName_ReadsAsTwoComparisons() => DifferentialRunner.Run(s_parenthesized);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Comparison_ParenthesizedMemberAfterBarrier_ReadsAsTwoComparisons() => DifferentialRunner.Run(s_parenthesizedAfterBarrier);

    internal static readonly DifferentialCase s_waitingCall = Case(
        ManagedParenthesizedComparisonDifferentialKernels.LaunchWaitingCallInComparison,
        static x => (x < 500 ? 1 : 0) + 2);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Comparison_WaitingCall_ReadsAsTwoComparisons() => DifferentialRunner.Run(s_waitingCall);

    internal static readonly DifferentialCase s_waitingCallInTuple = Case(
        ManagedParenthesizedComparisonDifferentialKernels.LaunchWaitingCallInComparisonOfATuple,
        static x => (x < 500 ? 1 : 0) + 2);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Comparison_WaitingCallInTuple_ReadsAsTwoComparisons() => DifferentialRunner.Run(s_waitingCallInTuple);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Comparison_ParenthesizedWaitingCall_ReadsAsTwoComparisons() => DifferentialRunner.Run(s_parenthesizedWaitingCall);

    // A case of a kernel (int[] inputs, int[] r) that logs one value per input, which the model computes from input % 1000
    private static DifferentialCase Case(
        Int32PairLaunch launch,
        Func<int, int> model,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("inputs", DiffValues.Int32(rng, rows))
                .Out<int>("r", rows, ManagedParenthesizedComparisonDifferentialKernels.LoggedColumns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            inputName: "inputs",
            outputName: "r",
            reference: (b, _) =>
            {
                var inputs = b.Get<int>("inputs");
                var r = b.Get<int>("r");
                for (int k = 0; k < inputs.Length; k++)
                {
                    r[k] = model(inputs[k] % 1000);
                }
            },
            launchExpression: launchExpression);
}

#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the calls that C# removes for <c>[Conditional]</c>. A kernel without a barrier runs its own C#
/// as the oracle; a kernel with a barrier is compared with a C# model of it.
/// </summary>
public class RemovedCallDifferentialTests
{
    // expected gives the columns of every row where the kernel cannot run as C# (an operator macro)
    private static DifferentialCase Case(
        Int32RowsLaunch launch,
        string[] columns,
        Func<int, int[]>? expected = null,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(64),
            reference: expected == null ? null : (b, _) => WriteRows(b, columns.Length, expected),
            launchExpression: launchExpression);

    // expected gives the columns of a row from its input
    private static DifferentialCase BarrierCase(
        Int32PairLaunch launch,
        string[] columns,
        Func<int, int[]> expected,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shape: LaunchShape.ForRows(128, blockX: 64),
            reference: (b, _) => WriteRows(b, columns.Length, expected),
            launchExpression: launchExpression);

    private static void WriteRows(DiffBuffers buffers, int columnCount, Func<int, int[]> expected)
    {
        var a = buffers.Get<int>("a");
        var dst = buffers.Get<int>("dst");
        for (int t = 0; t < a.Length; t++)
        {
            expected(a[t]).CopyTo(dst, t * columnCount);
        }
    }

    internal static readonly DifferentialCase s_conditionalAccess = Case(
        RemovedCallDifferentialKernels.LaunchConditionalAccessKernel,
        ["nullable", "receiver_evaluations", "nested", "array", "expression_body", "kept"]);

    internal static readonly DifferentialCase s_conditionalAccessPlaces = Case(
        RemovedCallDifferentialKernels.LaunchConditionalAccessPlacesKernel,
        ["lambda", "local_function", "for_lists", "embedded", "do_while", "labeled"]);

    internal static readonly DifferentialCase s_declaredVariables = Case(
        RemovedCallDifferentialKernels.LaunchDeclaredVariablesKernel,
        ["out", "pattern", "conditional_access", "labeled", "switch_section", "for_initializer", "lambda",
            "local_function", "unwritten_type", "for_incrementor", "same_name_in_body"]);

    internal static readonly DifferentialCase s_readableVariables = Case(
        RemovedCallDifferentialKernels.LaunchReadableVariablesKernel,
        ["receiver", "for_receiver", "switch_receiver", "for_pattern", "switch_pattern", "expression_body_host_type",
            "for_host_type"]);

    internal static readonly DifferentialCase s_memberBodies = Case(
        RemovedCallDifferentialKernels.LaunchMemberBodiesKernel,
        ["log", "setter", "method", "conditional_access"]);

    internal static readonly DifferentialCase s_undefinedSymbol = Case(
        RemovedCallUndefinedSymbolKernels.LaunchUndefinedSymbolKernel,
        ["copied_setter", "lambda", "local_function", "copied_lambda", "copied_local_function"],
        static _ => [12, 1, 2, 3, 4]);

    internal static readonly DifferentialCase s_suspendingArgument = BarrierCase(
        RemovedCallDifferentialKernels.LaunchSuspendingArgumentKernel,
        ["suspending_argument", "after_expression_body", "kept_call", "extension_local_function",
            "extension_lambda"],
        static _ => [0, 1, 1, 0, 0]);

    internal static readonly DifferentialCase s_declaredVariablesAcrossBarrier = BarrierCase(
        RemovedCallDifferentialKernels.LaunchDeclaredVariablesAcrossBarrierKernel,
        ["out", "loop_body", "for_initializer", "conditional_access", "unwritten_type", "for_incrementor",
            "receiver"],
        static a => [unchecked(1 + a), 12, 34, 7, 23, 35, 1]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void RemovedCall_ThroughConditionalAccess_EvaluatesNeitherReceiverNorArguments() =>
        DifferentialRunner.Run(s_conditionalAccess);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_ThroughConditionalAccessInEachPlace_DoesNotRun() =>
        DifferentialRunner.Run(s_conditionalAccessPlaces);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_DeclaringVariables_LeavesThemDeclared() =>
        DifferentialRunner.Run(s_declaredVariables);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_DeclaringVariablesInItsReceiver_LeavesThemZero() =>
        DifferentialRunner.Run(s_readableVariables);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_AsTheBodyOfAStructMember_DoesNotRun() =>
        DifferentialRunner.Run(s_memberBodies);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_OfASymbolThatTheFileUndefines_DoesNotRun() =>
        DifferentialRunner.Run(s_undefinedSymbol);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_SuspendingArgumentThroughConditionalAccess_DoesNotWait() =>
        DifferentialRunner.Run(s_suspendingArgument);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void RemovedCall_DeclaringVariablesUsedAcrossABarrier_LeavesThemDeclared() =>
        DifferentialRunner.Run(s_declaredVariablesAcrossBarrier);
}

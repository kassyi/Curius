#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for a variable passed by reference without a keyword, however it is written: through a pointer,
/// in parentheses, with <c>!</c>, as a <c>ref</c> conditional, as <c>this</c>. The callee sees its own write to the
/// variable on every path, as in C# (#2820, #2910, #2911).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class ReferenceOperandDifferentialTests
{
    private const int Rows = 128;

    // left + 10 is written to the variable that left is, then left * 100 is added
    internal static readonly DifferentialCase s_macroOperand = CreateCase(
        ReferenceOperandDifferentialKernels.LaunchMacroOperandKernel,
        ReferenceOperandDifferentialKernels.MacroForms,
        static x => 101 * (x + 10));

    internal static readonly DifferentialCase s_inArgument = CreateCase(
        ReferenceOperandDifferentialKernels.LaunchInArgumentKernel,
        ReferenceOperandDifferentialKernels.ArgumentForms,
        static x => x + 7);

    // The getter gives x + 1 from the copy, and the field keeps x
    internal static readonly DifferentialCase s_suppressedReceiver = CreateCase(
        ReferenceOperandDifferentialKernels.LaunchSuppressedReceiverKernel,
        forms: 1,
        static x => ((x + 1) * 1000) + x);

    [SkippableFact]
    public void OperatorMacro_LeftOperandIsTheResult_PassesTheVariable() => DifferentialRunner.Run(s_macroOperand);

    [SkippableFact]
    public void InArgument_VariableWithoutKeyword_PassesTheVariable() => DifferentialRunner.Run(s_inArgument);

    [SkippableFact]
    public void Getter_SuppressedFieldOfAnInParameter_RunsOnACopy() => DifferentialRunner.Run(s_suppressedReceiver);

    // A kernel (int[] xs, int[] r) that writes the same expected value for each of its forms
    private static DifferentialCase CreateCase(
        Int32PairLaunch launch,
        int forms,
        Func<int, int> expected,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("xs", DiffValues.Int32(rng, rows))
                .Out<int>("r", rows * forms, OutputPolicy.Exact),
            shape: LaunchShape.ForRows(Rows, blockX: 64),
            inputName: "xs",
            outputName: "r",
            reference: (b, _) =>
            {
                var xs = b.Get<int>("xs");
                var r = b.Get<int>("r");
                for (int i = 0; i < r.Length; i++)
                {
                    r[i] = expected(xs[i / forms] & 0x3FF);
                }
            },
            launchExpression: launchExpression);
}

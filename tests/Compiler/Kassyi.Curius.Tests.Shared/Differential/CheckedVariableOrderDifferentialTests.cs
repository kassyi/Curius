#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for <c>checked(x)</c> and <c>unchecked(x)</c> next to an operand that reads <c>x</c> (#3226).
/// The expected values are computed by hand from the order in which C# evaluates the operands.
/// </summary>
public class CheckedVariableOrderDifferentialTests
{
    private const int Rows = 64;

    internal static readonly DifferentialCase s_writeThroughChecked = DiffCases.Create(
        CheckedVariableOrderDifferentialKernels.LaunchWriteThroughCheckedKernel,
        inputs: static (rng, rows) =>
            CreateBuffers(rng, rows, CheckedVariableOrderDifferentialKernels.WriteColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) =>
        {
            var data = b.Get<int>("data");
            var r = b.Get<int>("r");
            for (var t = 0; t < data.Length; t++)
            {
                var x = data[t] & 0x3FF;
                r[t * 6] = x * 10000 + x;
                r[t * 6 + 1] = x + x + 1;
                r[t * 6 + 2] = x * 10000 + 3;
                r[t * 6 + 3] = x * 10000 + x + 1;
                r[t * 6 + 4] = x * 10000 + x;
                r[t * 6 + 5] = x + x + 1;
            }
        });

    internal static readonly DifferentialCase s_aliasBoundThroughChecked = DiffCases.Create(
        CheckedVariableOrderDifferentialKernels.LaunchAliasBoundThroughCheckedKernel,
        inputs: static (rng, rows) =>
            CreateBuffers(rng, rows, CheckedVariableOrderDifferentialKernels.AliasColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) =>
        {
            var data = b.Get<int>("data");
            var r = b.Get<int>("r");
            for (var t = 0; t < data.Length; t++)
            {
                var x = data[t] & 0x3FF;
                r[t * 8] = x * 10000 + x;
                r[t * 8 + 1] = x * 10000 + 3;
                r[t * 8 + 2] = x + x + 1;
                r[t * 8 + 3] = x * 10000 + x + 1;
                r[t * 8 + 4] = x * 10000 + x;
                r[t * 8 + 5] = x * 10000 + x;
                r[t * 8 + 6] = x * 10000 + x;
                r[t * 8 + 7] = x * 10000 + x;
            }
        });

    internal static readonly DifferentialCase s_getterInsideChecked = DiffCases.Create(
        CheckedVariableOrderDifferentialKernels.LaunchGetterInsideCheckedKernel,
        inputs: static (rng, rows) =>
            CreateBuffers(rng, rows, CheckedVariableOrderDifferentialKernels.GetterColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) =>
        {
            var data = b.Get<int>("data");
            var r = b.Get<int>("r");
            for (var t = 0; t < data.Length; t++)
            {
                var x = data[t] & 0x3FF;
                r[t * 2] = x * 10000 + x + 1;
                r[t * 2 + 1] = (x + 1) * 10000 + x + 1;
            }
        });

    private static DiffBuffers CreateBuffers(DiffRandom rng, LaunchShape rows, string[] columns) =>
        new DiffBuffers()
            .In("data", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, columns, OutputPolicy.Exact);

    // mutant: without the checked arm of EffectWalker.AddLocation the native path reads p after the write
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughChecked_AfterAReadOfTheVariable_MatchesOracle() =>
        DifferentialRunner.Run(s_writeThroughChecked);

    // mutant: when AliasedVariables.AddRoot stops at the wrapper, the native path reads b after the write of p
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AliasBoundThroughChecked_NextToAWriteOfTheVariable_MatchesOracle() =>
        DifferentialRunner.Run(s_aliasBoundThroughChecked);

    // mutant: when MemberEffects.FindGetterProperty keeps the wrapper, the write of the getter to Count is lost
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void GetterInsideChecked_NextToAReadOfItsStruct_MatchesOracle() =>
        DifferentialRunner.Run(s_getterInsideChecked);
}

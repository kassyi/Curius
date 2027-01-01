#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for a variable with a second name next to a later write of the variable (#3093, #3187). The
/// expected values are computed by hand from the order in which C# evaluates the arguments.
/// </summary>
public class VariableAliasDifferentialTests
{
    private const int Rows = 64;

    internal static readonly DifferentialCase s_aliasOfCall = DiffCases.Create(
        VariableAliasDifferentialKernels.LaunchAliasOfCallKernel,
        inputs: static (rng, rows) => CreateBuffers(rng, rows, VariableAliasDifferentialKernels.CallColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) => FillReference(b, 8, writtenColumn: 7));

    internal static readonly DifferentialCase s_aliasOfStorage = DiffCases.Create(
        VariableAliasDifferentialKernels.LaunchAliasOfStorageKernel,
        inputs: static (rng, rows) => CreateBuffers(rng, rows, VariableAliasDifferentialKernels.StorageColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) => FillReference(b, 9, writtenColumn: 7));

    internal static readonly DifferentialCase s_aliasOfMemberParameter = DiffCases.Create(
        VariableAliasDifferentialKernels.LaunchAliasOfMemberParameterKernel,
        inputs: static (rng, rows) => CreateBuffers(rng, rows, VariableAliasDifferentialKernels.MemberColumns),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "data",
        outputName: "r",
        reference: static (b, _) => FillReference(b, 5, writtenColumn: 0));

    internal static readonly DifferentialCase s_writeThroughAlias = DiffCases.Create(
        VariableAliasDifferentialKernels.LaunchWriteThroughAliasKernel,
        inputs: static (rng, rows) => CreateBuffers(rng, rows, VariableAliasDifferentialKernels.WriteColumns),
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
                r[t * 8] = x * 10000 + 1;
                r[t * 8 + 1] = x * 1000000 + (x + 1) * 1000 + x + 1;
                r[t * 8 + 2] = x * 1000000 + (x + 1) * 1000 + x + 1;
                r[t * 8 + 3] = x * 10000 + x + 1;
                r[t * 8 + 4] = x * 10000 + 9;
                r[t * 8 + 5] = x * 10000 + 9;
                r[t * 8 + 6] = x * 10000 + 9;
                r[t * 8 + 7] = x * 10000 + x + 1;
            }
        });

    // Every column reads x first. The second argument is x as well (x++), or x + 1 in writtenColumn (a call that returns
    // the written value)
    private static void FillReference(DiffBuffers buffers, int columns, int writtenColumn)
    {
        var data = buffers.Get<int>("data");
        var r = buffers.Get<int>("r");
        for (var t = 0; t < data.Length; t++)
        {
            var x = data[t] & 0x3FF;
            for (var column = 0; column < columns; column++)
            {
                r[t * columns + column] = x * 10000 + x + (column == writtenColumn ? 1 : 0);
            }
        }
    }

    private static DiffBuffers CreateBuffers(DiffRandom rng, LaunchShape rows, string[] columns) =>
        new DiffBuffers()
            .In("data", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, columns, OutputPolicy.Exact);

    // mutant: without AliasedVariables.AddCall the native path reads the second name after the write
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AliasOfCall_NextToAWriteOfTheVariable_MatchesOracle() =>
        DifferentialRunner.Run(s_aliasOfCall);

    // mutant: without the foreach arm, IsBufferAddress or the pointer in MayReturnReference the native path reads the
    // element or the variable after the write
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AliasOfStorage_NextToAWriteOfTheVariable_MatchesOracle() =>
        DifferentialRunner.Run(s_aliasOfStorage);

    // mutant: when AliasedVariables.Contains is false for a parameter of a type the native path reads it last
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AliasOfMemberParameter_NextToAWriteOfTheParameter_MatchesOracle() =>
        DifferentialRunner.Run(s_aliasOfMemberParameter);

    // mutant: without AliasedVariables.AddCall, IsBufferAddress or the foreach arm the native path reads the variable
    // after the write through its other name
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughAlias_AfterAReadOfTheVariable_MatchesOracle() =>
        DifferentialRunner.Run(s_writeThroughAlias);
}

#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of a getter that changes its receiver by deconstruction, used before the readonly setter of a
/// compound assignment and as a plain read (<see cref="ReadonlySetterTupleGetterKernels"/>). The managed path must run the
/// getter on the variable of the element, as the native path and the C# oracle do.
/// </summary>
public class ReadonlySetterTupleGetterTests
{
    private const int Rows = 32;
    private const int Columns = 8;

    // The cell of slot i writes element i of the array that every cell holds
    private static ReadonlySetterTupleCell[] Cells(int[] data, int rows)
    {
        var cells = new ReadonlySetterTupleCell[rows * Columns];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = new ReadonlySetterTupleCell { Data = data, Slot = i };
        }

        return cells;
    }

    private static DifferentialCase Case(string kernel, Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(ReadonlySetterTupleGetterKernels), kernel))
        {
            Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
            Inputs = static (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, ReadonlySetterTupleGetterKernels.Columns, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    internal static readonly DifferentialCase s_compound = Case(
        nameof(ReadonlySetterTupleGetterKernels.CompoundKernel),
        static (b, s) => ReadonlySetterTupleGetterKernels.LaunchCompoundKernel(
            b.Get<int>("a"), Cells(b.Get<int>("dst"), s.Rows), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_read = Case(
        nameof(ReadonlySetterTupleGetterKernels.ReadKernel),
        static (b, s) => ReadonlySetterTupleGetterKernels.LaunchReadKernel(
            b.Get<int>("a"), Cells(b.Get<int>("dst"), s.Rows), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ReadonlySetter_CompoundWithDeconstructingGetter_RunsTheGetterOnTheWritableVariable() =>
        DifferentialRunner.Run(s_compound);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ReadonlySetter_DeconstructingGetterRead_ChangesTheReceiverOnce() => DifferentialRunner.Run(s_read);
}

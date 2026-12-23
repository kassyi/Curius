#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of getters that use a part of their struct through a reference
/// (<see cref="ReferenceFormGetterKernels"/>). A getter that changes the struct must run on the element itself on every
/// path, as in the C# oracle; one that only reads it must not be reported as a data race when the threads share the element.
/// </summary>
public class ReferenceFormGetterTests
{
    private const int Rows = 32;

    private static unsafe ReferenceFormCell[] Cells(int[] a)
    {
        var cells = new ReferenceFormCell[a.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            int seed = a[i] % 20;
            // B decides which part a ref conditional names: both sides are reached
            cells[i].A = seed;
            cells[i].B = 10 + i % 2 * -5;
            cells[i].K.N = seed + 1;
            cells[i].L.N = seed + 2;
            cells[i].I[0] = seed + 3;
            cells[i].I[1] = seed + 4;
            cells[i].J[0] = seed + 5;
            cells[i].J[1] = seed + 6;
            cells[i].F[0] = seed + 7;
            cells[i].F[1] = seed + 8;
        }

        return cells;
    }

    private static DifferentialCase Case(string kernel, Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(ReferenceFormGetterKernels), kernel))
        {
            Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
            Inputs = static (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, ReferenceFormGetterKernels.Columns, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    internal static readonly DifferentialCase s_references = Case(
        nameof(ReferenceFormGetterKernels.ChangingReferencesKernel),
        static (b, s) => ReferenceFormGetterKernels.LaunchChangingReferencesKernel(
            b.Get<int>("dst"), Cells(b.Get<int>("a")), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_elements = Case(
        nameof(ReferenceFormGetterKernels.ChangingElementsKernel),
        static (b, s) => ReferenceFormGetterKernels.LaunchChangingElementsKernel(
            b.Get<int>("dst"), Cells(b.Get<int>("a")), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_reads = Case(
        nameof(ReferenceFormGetterKernels.ReadingKernel),
        static (b, s) => ReferenceFormGetterKernels.LaunchReadingKernel(
            b.Get<int>("dst"), Cells(b.Get<int>("a")), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Getter_ChangesAFieldThroughAReference_KeepsTheChange() => DifferentialRunner.Run(s_references);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Getter_ChangesAnElementOfAnInlineArrayOrBuffer_KeepsTheChange() => DifferentialRunner.Run(s_elements);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Getter_OnlyReadsASharedElement_RunsWithoutARace() => DifferentialRunner.Run(s_reads);
}

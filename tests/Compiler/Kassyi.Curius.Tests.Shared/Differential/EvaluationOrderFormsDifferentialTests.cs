#nullable enable
using System;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.EvaluationOrderFormsDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// More forms of the order in which C# evaluates a target, a value and a check, on the managed, native and CUDA paths.
/// The oracle is the C# of each kernel, and every value is also checked against the number the C# definition gives,
/// written in the comment of its case. The arrays the forms write are compared too, also after an exception.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class EvaluationOrderFormsDifferentialTests
{
    // C#: the element named by ks[0] = 0 is incremented and r is its old value: r = 3, a = { 4, 7 }, ks = 1:
    // 3 * 1000 + 4 * 100 + 7 * 10 + 1 = 3471; ks = 1: r = 7, a = { 3, 8 }, ks = 2: 7382; a null array throws
    // NullReferenceException after the index moved on: ks = 1
    internal static readonly DifferentialCase s_postIncrementElement = Create(
        nameof(K.PostIncrementElementKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(3471)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 0 }, OutputPolicy.Exact),
            1 => Scalars(7382)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 1 }, OutputPolicy.Exact),
            _ => Scalars(0).InNullable<int>("a", null, readOnly: true).In("ks", new[] { 0 }, OutputPolicy.Exact),
        },
        launch: static (b, s) => K.LaunchPostIncrementElementKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.Get<int>("ks"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 2 ? Throws<NullReferenceException>() : null);

    // C#: as the post-increment, with r the new value: 4 * 1000 + 471 = 4471; 8 * 1000 + 382 = 8382
    internal static readonly DifferentialCase s_preIncrementElement = Create(
        nameof(K.PreIncrementElementKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(4471)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 0 }, OutputPolicy.Exact),
            1 => Scalars(8382)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 1 }, OutputPolicy.Exact),
            _ => Scalars(0).InNullable<int>("a", null, readOnly: true).In("ks", new[] { 0 }, OutputPolicy.Exact),
        },
        launch: static (b, s) => K.LaunchPreIncrementElementKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.Get<int>("ks"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 2 ? Throws<NullReferenceException>() : null);

    // C#: a = { 4, 7 }, ks = 1: 4 * 100 + 7 * 10 + 1 = 471; ks = 1: a = { 3, 8 }, ks = 2: 382; a null array throws
    // NullReferenceException after the index moved on: ks = 1
    internal static readonly DifferentialCase s_postIncrementElementStatement = Create(
        nameof(K.PostIncrementElementStatementKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(471)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 0 }, OutputPolicy.Exact),
            1 => Scalars(382)
                .InNullable("a", new[] { 3, 7 }, OutputPolicy.Exact)
                .In("ks", new[] { 1 }, OutputPolicy.Exact),
            _ => Scalars(0).InNullable<int>("a", null, readOnly: true).In("ks", new[] { 0 }, OutputPolicy.Exact),
        },
        launch: static (b, s) => K.LaunchPostIncrementElementStatementKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.Get<int>("ks"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 2 ? Throws<NullReferenceException>() : null);

    // C#: a[i].X += x / y names the field, with the null check of the array, before the division: a null array throws
    // NullReferenceException even when y is 0; with an array and y = 0 the division throws DivideByZeroException and a
    // stays { 3 }; 3 + 8 / 2 = 7
    internal static readonly DifferentialCase s_fieldOfElementCompoundDivision = Create(
        nameof(K.FieldOfElementCompoundDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0)
                .InNullable<EvalOrderFormHolder>("a", null, readOnly: true)
                .InScalar("i", 0)
                .InScalar("x", 8)
                .InScalar("y", 0),
            1 => Scalars(7)
                .InNullable("a", Holders(3), OutputPolicy.Exact)
                .InScalar("i", 0)
                .InScalar("x", 8)
                .InScalar("y", 2),
            2 => Scalars(0)
                .InNullable("a", Holders(3), OutputPolicy.Exact)
                .InScalar("i", 0)
                .InScalar("x", 8)
                .InScalar("y", 0),
            _ => Scalars(0)
                .InNullable<EvalOrderFormHolder>("a", null, readOnly: true)
                .InScalar("i", 0)
                .InScalar("x", 8)
                .InScalar("y", 1),
        },
        launch: static (b, s) => K.LaunchFieldOfElementCompoundDivisionKernel(
            b.Get<int>("o"), b.GetNullable<EvalOrderFormHolder>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<NullReferenceException>(),
            2 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i].X is read (3), (a[i].X = 5) writes it, and 3 + 5 is stored: 8 (10 if the value ran first); -4 + 5 = 1
    internal static readonly DifferentialCase s_fieldOfElementCompoundValueWritesField = Create(
        nameof(K.FieldOfElementCompoundValueWritesFieldKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(8).In("a", Holders(3), OutputPolicy.Exact).InScalar("i", 0)
            : Scalars(1).In("a", Holders(-4), OutputPolicy.Exact).InScalar("i", 0),
        launch: static (b, s) => K.LaunchFieldOfElementCompoundValueWritesFieldKernel(
            b.Get<int>("o"), b.Get<EvalOrderFormHolder>("a"), b.GetScalar<int>("i"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the target is a[0] (ks[0] = 0 when it is named), the value reads ks[0] = 1: a[0].X = 4, ks = 1:
    // 4 * 100 + 7 * 10 + 1 = 471; ks = 1: a[1].X = 7 + 2 = 9, ks = 2: 3 * 100 + 9 * 10 + 2 = 392
    internal static readonly DifferentialCase s_fieldOfElementCompoundIndexMovesOn = Create(
        nameof(K.FieldOfElementCompoundIndexMovesOnKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(471).In("a", Holders(3, 7), OutputPolicy.Exact).In("ks", new[] { 0 }, OutputPolicy.Exact)
            : Scalars(392).In("a", Holders(3, 7), OutputPolicy.Exact).In("ks", new[] { 1 }, OutputPolicy.Exact),
        launch: static (b, s) => K.LaunchFieldOfElementCompoundIndexMovesOnKernel(
            b.Get<int>("o"), b.Get<EvalOrderFormHolder>("a"), b.Get<int>("ks"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the outer target (mark 1), the inner target (mark 2), the value (mark 3), so t = 123, and both elements get
    // x: 123 * 100 + 9 * 10 + 9 = 12399; x = 4: 12344
    internal static readonly DifferentialCase s_chainedAssignmentOrder = Create(
        nameof(K.ChainedAssignmentOrderKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(12399)
                .In("a", new[] { 0, 0 }, OutputPolicy.Exact)
                .In("t", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("x", 9)
            : Scalars(12344)
                .In("a", new[] { 0, 0 }, OutputPolicy.Exact)
                .In("t", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("x", 4),
        launch: static (b, s) => K.LaunchChainedAssignmentOrderKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.Get<int>("t"), b.GetScalar<int>("x"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the division runs before both stores: y = 0 throws DivideByZeroException with b = { 0 }; with y = 2 the inner
    // store makes b = { 4 } before the outer store throws NullReferenceException; with both arrays, a = b = { 4 }
    internal static readonly DifferentialCase s_chainedAssignmentNullOuter = Create(
        nameof(K.ChainedAssignmentNullOuterKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(0)
                .InNullable<int>("a", null, readOnly: true)
                .In("b", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("x", 8)
                .InScalar("y", 0),
            1 => Scalars(0)
                .InNullable<int>("a", null, readOnly: true)
                .In("b", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("x", 8)
                .InScalar("y", 2),
            _ => Scalars(0)
                .InNullable("a", new[] { 0 }, OutputPolicy.Exact)
                .In("b", new[] { 0 }, OutputPolicy.Exact)
                .InScalar("x", 8)
                .InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchChainedAssignmentNullOuterKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.Get<int>("b"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            1 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: the targets a[0] and a[1] are named with k = 0, then k++ yields 0 and k becomes 1: a = { 0, 0, 5 }:
    // 0 * 1000 + 0 * 100 + 5 * 10 + 1 = 51 (5001 if the value ran first); k = 1: a = { 5, 1, 1 }, k = 2: 5112
    internal static readonly DifferentialCase s_chainedAssignmentValueMovesIndex = Create(
        nameof(K.ChainedAssignmentValueMovesIndexKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(51).In("a", new[] { 5, 5, 5 }, OutputPolicy.Exact).InScalar("k", 0)
            : Scalars(5112).In("a", new[] { 5, 5, 5 }, OutputPolicy.Exact).InScalar("k", 1),
        launch: static (b, s) => K.LaunchChainedAssignmentValueMovesIndexKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: both values are read before the first store: a = { 30, 20, 10 }: 30 * 10000 + 20 * 100 + 10 = 302010; with
    // i = j = 1 both targets and values are a[1]: a stays { 10, 20, 30 }: 102030
    internal static readonly DifferentialCase s_tupleSwap = Create(
        nameof(K.TupleSwapKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(302010).In("a", new[] { 10, 20, 30 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("j", 2)
            : Scalars(102030).In("a", new[] { 10, 20, 30 }, OutputPolicy.Exact).InScalar("i", 1).InScalar("j", 1),
        launch: static (b, s) => K.LaunchTupleSwapKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("j"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the targets are a[0] and a[1] (ks moves to 1 between them), then the values a[1] = 20 and a[0] = 10:
    // a = { 20, 10, 30 }: 201030, ks = 1; ks = 1: targets a[1] and a[2], values a[2] = 30 and a[1] = 20:
    // a = { 10, 30, 20 }: 103020, ks = 2
    internal static readonly DifferentialCase s_tupleSwapIndexMovesOn = Create(
        nameof(K.TupleSwapIndexMovesOnKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(201030)
                .In("a", new[] { 10, 20, 30 }, OutputPolicy.Exact)
                .In("ks", new[] { 0 }, OutputPolicy.Exact)
            : Scalars(103020)
                .In("a", new[] { 10, 20, 30 }, OutputPolicy.Exact)
                .In("ks", new[] { 1 }, OutputPolicy.Exact),
        launch: static (b, s) => K.LaunchTupleSwapIndexMovesOnKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.Get<int>("ks"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // An element out of range is written past the array on native and on CUDA (#718), so only the managed path runs
    // the seeds below that throw IndexOutOfRangeException; the other seeds run on every path

    // C#: a[i] += x / y reads the element first: index 5 throws IndexOutOfRangeException whether y is 0 or 2; with
    // index 0 and y = 0 the division throws DivideByZeroException; 3 + 8 / 2 = 7
    internal static readonly DifferentialCase s_outOfRangeElementCompoundDivision = Create(
        nameof(K.OutOfRangeElementCompoundDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(7).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            1 => Scalars(0).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 0),
            2 => Scalars(0).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
        },
        launch: static (b, s) => K.LaunchOutOfRangeElementCompoundDivisionKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            1 or 2 => Throws<IndexOutOfRangeException>(DiffPath.Managed),
            3 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i].X = x / y checks the element first: index 5 throws IndexOutOfRangeException whether y is 0 or 2; with
    // index 0 and y = 0 the division throws DivideByZeroException; 8 / 2 = 4
    internal static readonly DifferentialCase s_outOfRangeFieldOfElementDivision = Create(
        nameof(K.OutOfRangeFieldOfElementDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(4).In("a", Holders(3), OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            1 => Scalars(0).In("a", Holders(3), OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 0),
            2 => Scalars(0).In("a", Holders(3), OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0).In("a", Holders(3), OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
        },
        launch: static (b, s) => K.LaunchOutOfRangeFieldOfElementDivisionKernel(
            b.Get<int>("o"), b.Get<EvalOrderFormHolder>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            1 or 2 => Throws<IndexOutOfRangeException>(DiffPath.Managed),
            3 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i] = x / y runs the division before the check of the element: index 5 with y = 0 throws
    // DivideByZeroException, with y = 2 IndexOutOfRangeException; 8 / 2 = 4
    internal static readonly DifferentialCase s_outOfRangeElementDivision = Create(
        nameof(K.OutOfRangeElementDivisionKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(4).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            1 => Scalars(0).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 0),
            _ => Scalars(0).In("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 5).InScalar("x", 8).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchOutOfRangeElementDivisionKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            1 => Throws<DivideByZeroException>(),
            2 => Throws<IndexOutOfRangeException>(DiffPath.Managed),
            _ => null,
        });

    // C#: (x / y) runs before (a[0] / x): a null array with y = 0 throws DivideByZeroException, with y = 1
    // NullReferenceException; 8 and 4, 2: (4 / 2) / (8 / 4) = 1; x = 0, y = 1: the left is 0, the right divides by 0
    internal static readonly DifferentialCase s_nestedDivisionOrder = Create(
        nameof(K.NestedDivisionOrderKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0).InNullable<int>("a", null, readOnly: true).InScalar("x", 4).InScalar("y", 0),
            1 => Scalars(0).InNullable<int>("a", null, readOnly: true).InScalar("x", 4).InScalar("y", 1),
            2 => Scalars(1).InNullable("a", new[] { 8 }, OutputPolicy.Exact).InScalar("x", 4).InScalar("y", 2),
            _ => Scalars(0).InNullable("a", new[] { 8 }, OutputPolicy.Exact).InScalar("x", 0).InScalar("y", 1),
        },
        launch: static (b, s) => K.LaunchNestedDivisionOrderKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<DivideByZeroException>(),
            1 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: Length = 1 + (Count = 2 + 5) = 8 and Count = 7: 8 * 100 + 7 + (7 + 12) * 1000 = 19807
    internal static readonly DifferentialCase s_lengthFieldCompound = Create(
        nameof(K.LengthFieldCompoundKernel),
        seeds: [0],
        inputs: static _ => Scalars(19807).InScalar("x", 1).InScalar("y", 2),
        launch: static (b, s) => K.LaunchLengthFieldCompoundKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: (3 + 4) * 100 + 3 = 703
    internal static readonly DifferentialCase s_unalignedLengthField = Create(
        nameof(K.UnalignedLengthFieldKernel),
        seeds: [0],
        inputs: static _ => Scalars(703).InScalar("x", 3).InScalar("y", 4),
        launch: static (b, s) => K.LaunchUnalignedLengthFieldKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: Length = 1 + 7 = 8 (1 is read before the call adds 100) and Count = 2 + 100: 8 * 1000 + 102 = 8102
    internal static readonly DifferentialCase s_unalignedTupleCompound = Create(
        nameof(K.UnalignedTupleCompoundKernel),
        seeds: [0],
        inputs: static _ => Scalars(8102).InScalar("x", 1).InScalar("y", 2),
        launch: static (b, s) => K.LaunchUnalignedTupleCompoundKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a = { 5, 1, 2 }: 4 * 10000 + 1 * 1000 + 3 * 100 + (5 + 1 + 2) * 10 + (5 + 3) = 41388
    internal static readonly DifferentialCase s_unalignedTupleArray = Create(
        nameof(K.UnalignedTupleArrayKernel),
        seeds: [0],
        inputs: static _ => Scalars(41388).In("a", new[] { 5, 1, 2 }, OutputPolicy.Exact).InScalar("x", 4),
        launch: static (b, s) => K.LaunchUnalignedTupleArrayKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: t keeps Count = 2, u is (1, 5): 2 * 100 + 1 * 10 + 5 = 215
    internal static readonly DifferentialCase s_tupleWith = Create(
        nameof(K.TupleWithKernel),
        seeds: [0],
        inputs: static _ => Scalars(215).InScalar("x", 1).InScalar("y", 2),
        launch: static (b, s) => K.LaunchTupleWithKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PostIncrement_ElementWhoseIndexMovesOn_IncrementsTheElementNamedFirst() =>
        DifferentialRunner.Run(s_postIncrementElement);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PreIncrement_ElementWhoseIndexMovesOn_IncrementsTheElementNamedFirst() =>
        DifferentialRunner.Run(s_preIncrementElement);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PostIncrementStatement_ElementWhoseIndexMovesOn_IncrementsTheElementNamedFirst() =>
        DifferentialRunner.Run(s_postIncrementElementStatement);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void FieldCompoundAssignment_NullArrayAndZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_fieldOfElementCompoundDivision);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FieldCompoundAssignment_ValueWritesTheField_ReadsTheFieldFirst() =>
        DifferentialRunner.Run(s_fieldOfElementCompoundValueWritesField);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FieldCompoundAssignment_IndexMovesOn_AddsToTheElementNamedFirst() =>
        DifferentialRunner.Run(s_fieldOfElementCompoundIndexMovesOn);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ChainedAssignment_TargetsAndValueWithEffects_EvaluatesFromLeftToRight() =>
        DifferentialRunner.Run(s_chainedAssignmentOrder);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ChainedAssignment_NullOuterArray_StoresTheInnerElementFirst() =>
        DifferentialRunner.Run(s_chainedAssignmentNullOuter);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ChainedAssignment_ValueMovesTheIndex_KeepsTheTargetsNamedFirst() =>
        DifferentialRunner.Run(s_chainedAssignmentValueMovesIndex);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TupleSwap_TwoElements_SwapsThem() =>
        DifferentialRunner.Run(s_tupleSwap);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TupleSwap_IndexMovesOn_NamesTheTargetsBeforeTheValues() =>
        DifferentialRunner.Run(s_tupleSwapIndexMovesOn);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CompoundAssignment_IndexOutOfRangeAndZeroDivisor_ThrowsIndexOutOfRangeFirst() =>
        DifferentialRunner.Run(s_outOfRangeElementCompoundDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void FieldAssignment_IndexOutOfRangeAndZeroDivisor_ThrowsIndexOutOfRangeFirst() =>
        DifferentialRunner.Run(s_outOfRangeFieldOfElementDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ElementAssignment_IndexOutOfRangeAndZeroDivisor_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_outOfRangeElementDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void NestedDivision_ZeroDivisorLeftAndNullArrayRight_ThrowsTheLeftExceptionFirst() =>
        DifferentialRunner.Run(s_nestedDivisionOrder);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CompoundAssignment_FieldNamedLength_KeepsTheFieldOfTheStruct() =>
        DifferentialRunner.Run(s_lengthFieldCompound);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Argument_UnalignedFieldNamedLength_ReadsTheFieldOfTheStruct() =>
        DifferentialRunner.Run(s_unalignedLengthField);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CompoundAssignment_UnalignedTupleElementNamedLength_ReadsTheElementFirst() =>
        DifferentialRunner.Run(s_unalignedTupleCompound);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Read_UnalignedTupleArrayNamedCount_ReadsTheArray() =>
        DifferentialRunner.Run(s_unalignedTupleArray);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void With_TupleElementNamedCount_ReplacesTheElement() =>
        DifferentialRunner.Run(s_tupleWith);

    // A buffer o of the result, and the number C# gives for it
    private static DiffBuffers Scalars(int result) => new DiffBuffers()
        .Out<int>("o", 1, OutputPolicy.Exact)
        .In("expected", new[] { result }, OutputPolicy.Exact, readOnly: true);

    private static EvalOrderFormHolder[] Holders(params int[] values)
    {
        var holders = new EvalOrderFormHolder[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            holders[i].X = values[i];
        }

        return holders;
    }

    private static ExceptionPolicy Throws<TException>(DiffPath? paths = null)
        where TException : Exception =>
        new(typeof(TException), paths ?? DiffPaths.CheckedPaths());

    // One thread, the oracle is the C# of the kernel; a seed with a policy throws, the others return the number in
    // "expected"
    private static DifferentialCase Create(
        string kernel,
        int[] seeds,
        Func<int, DiffBuffers> inputs,
        Action<DiffBuffers, LaunchShape> launch,
        Func<int, ExceptionPolicy?>? thrown = null) =>
        new(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = seeds,
            Inputs = (rng, _) => inputs(rng.Seed),
            Launch = launch,
            OracleIsLaunch = true,
            ExpectedException = thrown is null ? null : (rng, _) => thrown(rng.Seed),
            Verify = static (b, _) => VerifyResult(b.Get<int>("o"), b.Get<int>("expected")),
        };

    private static PropertyResult VerifyResult(int[] o, int[] expected) =>
        o.AsSpan().SequenceEqual(expected)
            ? PropertyResult.Passed
            : PropertyResult.Failed($"o is [{string.Join(", ", o)}], C# gives [{string.Join(", ", expected)}]");
}

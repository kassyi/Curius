#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the comparison of tuples (<c>==</c> and <c>!=</c>) and of tuple literals with
/// <c>Nullable</c> elements; the oracle is the C# the kernel is written in.
/// </summary>
public class TupleLiteralDifferentialTests
{
    private const int Rows = 441;

    internal static readonly DifferentialCase s_comparison = new(
        $"{nameof(TupleLiteralDifferentialKernels)}.{nameof(TupleLiteralDifferentialKernels.TupleComparison)}")
    {
        Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
        Inputs = static (rng, rows) =>
        {
            var (valsA, valsB) = DiffValues.Int32Pairs(rng, rows);
            var hasA = new int[rows];
            var hasB = new int[rows];
            for (int k = 0; k < rows; k++)
            {
                // Cycle through (0,0), (1,0), (0,1), (1,1) so both operands are null and present together
                hasA[k] = rng.IsBoundarySeed ? (k % 3 == 0 ? 0 : 1) : (rng.NextBool() ? 1 : 0);
                hasB[k] = rng.IsBoundarySeed ? ((k / 3) % 3 == 0 ? 0 : 1) : (rng.NextBool() ? 1 : 0);
                if (rng.IsBoundarySeed && k % 5 == 0)
                {
                    // Equal values with different presence: the HasValue test must tell them apart
                    valsB[k] = valsA[k];
                }

                if (k % 7 == 3)
                {
                    // A negative int and the uint of the same bits: (x, -1) == ((uint)y, -1L) is false in long, and true
                    // when the pair is compared as uint. Every seed has such rows, not only the boundary ones.
                    valsA[k] = -1 - k;
                    valsB[k] = valsA[k];
                }
            }

            return new DiffBuffers()
                .In("hasA", hasA)
                .In("valsA", valsA)
                .In("hasB", hasB)
                .In("valsB", valsB)
                .Out<int>("r", rows, TupleLiteralDifferentialKernels.ComparisonColumns, OutputPolicy.Exact);
        },
        Launch = static (b, s) => TupleLiteralDifferentialKernels.LaunchTupleComparison(
            operands: new NullablePairOperands
            {
                FirstPresence = b.Get<int>("hasA"),
                FirstValues = b.Get<int>("valsA"),
                SecondPresence = b.Get<int>("hasB"),
                SecondValues = b.Get<int>("valsB"),
            },
            results: b.Get<int>("r"),
            gridDimX: s.GridX,
            blockDimX: s.BlockX),
        OracleIsLaunch = true,
    };

    internal static readonly DifferentialCase s_elementConversions = DiffCases.Create(
        TupleLiteralDifferentialKernels.LaunchElementConversions,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows,
                ["wide", "wide_high", "count", "typed_wide", "typed_count", "cast_first", "cast_second",
                    "assigned_first", "narrow", "widened", "kept", "cast_first_high"],
                OutputPolicy.Exact),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        launchExpression: "TupleLiteralDifferentialKernels.LaunchElementConversions");

    internal static readonly DifferentialCase s_conversionForms = DiffCases.Create(
        TupleLiteralDifferentialKernels.LaunchTupleConversionForms,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, TupleLiteralDifferentialKernels.ConversionFormColumns, OutputPolicy.Exact),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        launchExpression: "TupleLiteralDifferentialKernels.LaunchTupleConversionForms");

    internal static readonly DifferentialCase s_nullableConversionForms = DiffCases.Create(
        TupleLiteralDifferentialKernels.LaunchNullableTupleConversionForms,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, TupleLiteralDifferentialKernels.NullableConversionFormColumns, OutputPolicy.Exact),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        launchExpression: "TupleLiteralDifferentialKernels.LaunchNullableTupleConversionForms");

    internal static readonly DifferentialCase s_commonTypeForms = DiffCases.Create(
        TupleLiteralDifferentialKernels.LaunchConditionalCommonTypeForms,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, TupleLiteralDifferentialKernels.CommonTypeFormColumns, OutputPolicy.Exact),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        launchExpression: "TupleLiteralDifferentialKernels.LaunchConditionalCommonTypeForms");

    internal static readonly DifferentialCase s_castForms = DiffCases.Create(
        TupleLiteralDifferentialKernels.LaunchTupleCastForms,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, TupleLiteralDifferentialKernels.CastFormColumns, OutputPolicy.Exact),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        launchExpression: "TupleLiteralDifferentialKernels.LaunchTupleCastForms");

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleComparison_NullableMixedSignAndEvaluationOrder_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_comparison);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleDeconstruction_ElementsConvertedToTheirVariables_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_elementConversions);

    // mutant: TupleValues casts a whole tuple element, a tuple cast uses static_cast on a double or Nullable element, a
    // tuple leaf is stored unconverted, TupleEqualityEmitter drops an explicit cast or fails a pair of null literals, a
    // deconstruction binds no target before a user-defined element conversion (#2804 review)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleConversions_ElementByElementAndBeforeComparison_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_conversionForms);

    // mutant: TupleValues casts a whole Nullable tuple element or writes an explicit double-to-int cast as a static_cast,
    // DeconstructionAssignment stores a Nullable tuple element unconverted or declares a conditional's temporary with the
    // unconverted type, TupleEqualityEmitter reads a Nullable tuple element as one leaf of a tuple cast (#2804 review)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleConversions_NullableTupleElementsAndExplicitCasts_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nullableConversionForms);

    // mutant: DeconstructionAssignment converts the element of a conditional's branch straight to its variable, or
    // stores it unconverted in a declared variable, without the conditional's element type (#2804 review)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleConversions_ConditionalBranchThroughItsCommonType_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_commonTypeForms);

    // mutant: CastExpressionTranspilerRule casts the tuple in one piece (the C++ does not compile)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleCasts_ToOtherElementTypes_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_castForms);
}

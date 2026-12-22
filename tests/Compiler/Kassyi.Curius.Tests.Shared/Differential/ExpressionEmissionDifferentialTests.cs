#nullable enable
using System;
using Kassyi.Curius.Core;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for <see cref="ExpressionEmissionDifferentialKernels"/>: switch expressions whose arms have
/// different types or whose input is floating-point, the null-forgiving operator and <c>??</c> / <c>??=</c> on arrays,
/// implicitly converted constructor arguments and array elements, and nested member initializers.
/// </summary>
public sealed class ExpressionEmissionDifferentialTests
{
    private const int Rows = 64;

    // Values that the switch arms name, their neighbours, and the values C# equality treats specially
    private static readonly double[] s_doubleCases =
    [
        0.5, 1.5, 0.0, -0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue,
        double.Epsilon, -0.5, 0.25, 1.0, -double.Epsilon, double.MinValue, BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_0001),
        -1.5
    ];

    private static readonly float[] s_singleCases =
    [
        0.5f, -2.5f, 0f, -0f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MinValue, float.MaxValue,
        float.Epsilon, 2.5f, -0.5f
    ];

    private static readonly int[] s_conversionCases =
    [
        0, 1, -1, 2, 3, 16_777_217, -16_777_217, int.MaxValue, int.MinValue, 0x7F, 0x80, 0xFF, 0x7FFF, 0x8000, 0xFFFF,
        0x1_0000, 123_456_789
    ];

    internal static readonly DifferentialCase s_switchArmConversion = DiffCases.CreateRows<int, long, float>(
        ExpressionEmissionDifferentialKernels.LaunchSwitchArmConversionKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Mixed(rng, rows, s_conversionCases, DiffValues.NextInt32))
            .Out<long>("dst", rows, ["int_long_arms", "uint_int_arms", "nested_narrow_arms", "arms_in_operand"], OutputPolicy.Bitwise)
            .Out<float>("fdst", rows, ["int_float_long_arms", "int_double_arms", "char_float_arms", "narrow_nan_arms"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "a",
        secondInputName: "dst",
        outputName: "fdst");

    internal static readonly DifferentialCase s_floatingSwitch = DiffCases.CreateRows<double, float, int>(
        ExpressionEmissionDifferentialKernels.LaunchFloatingSwitchKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("d", DiffValues.Cycled(rng, rows, s_doubleCases,
                static r => BitConverter.Int64BitsToDouble(unchecked((long)r.NextUInt64()))))
            .In("f", DiffValues.Cycled(rng, rows, s_singleCases, DiffValues.NextSingle))
            .Out<int>("dst", rows, ["double_arms", "float_arms", "evaluated_once", "nested_floating"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "d",
        secondInputName: "f");

    internal static readonly DifferentialCase s_nullableSwitch = DiffCases.CreateRows<int, double, int>(
        ExpressionEmissionDifferentialKernels.LaunchNullableSwitchKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .In("d", DiffValues.Cycled(rng, rows, s_doubleCases,
                static r => BitConverter.Int64BitsToDouble(unchecked((long)r.NextUInt64()))))
            .Out<int>("dst", rows, ["null_arms", "nullable_int_input", "nullable_double_input", "array_null_arm"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "a",
        secondInputName: "d");

    internal static readonly DifferentialCase s_nullForgivingAndArrayCoalesce = DiffCases.Create(
        ExpressionEmissionDifferentialKernels.LaunchNullForgivingAndArrayCoalesceKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .In("b", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, ["null_forgiving", "coalesce", "coalesce_assign", "coalesce_operand"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows));

    internal static readonly DifferentialCase s_implicitArgumentConversion = new(
        $"{nameof(ExpressionEmissionDifferentialKernels)}.{nameof(ExpressionEmissionDifferentialKernels.ImplicitArgumentConversionKernel)}")
    {
        Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
        Inputs = static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Mixed(rng, rows, s_conversionCases, DiffValues.NextInt32))
            .In("la", DiffValues.Random(rng, rows, static r => unchecked((long)r.NextUInt64()) >> (int)(r.NextUInt32() & 63)))
            .Out<float>("dst", rows, ["vector2", "vector3", "vector4", "array_initializer"], OutputPolicy.Bitwise)
            .Out<double>("ddst", rows, ["nullable_int", "nullable_long", "vector2_long", "initializer_long"], OutputPolicy.Bitwise),
        Launch = static (b, s) => ExpressionEmissionDifferentialKernels.LaunchImplicitArgumentConversionKernel(
            inputs: new ImplicitConversionInputs
            {
                Int32Values = b.Get<int>("a"),
                Int64Values = b.Get<long>("la"),
            },
            results: new ImplicitConversionResults
            {
                SingleResults = b.Get<float>("dst"),
                DoubleResults = b.Get<double>("ddst"),
            },
            rowCount: s.Rows,
            gridDimX: s.GridX,
            blockDimX: s.BlockX),
        OracleIsLaunch = true,
    };

    internal static readonly DifferentialCase s_nestedMemberInitializer = DiffCases.Create(
        ExpressionEmissionDifferentialKernels.LaunchNestedMemberInitializerKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Int32(rng, rows))
            .Out<int>("dst", rows, ["nested_member", "nested_order", "two_levels", "after_constructor"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows));

    internal static readonly DifferentialCase s_switchArmZeroOfNarrowEnum = DiffCases.CreateRows<int, long>(
        ExpressionEmissionDifferentialKernels.LaunchSwitchArmZeroOfNarrowEnumKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Mixed(rng, rows, s_conversionCases, DiffValues.NextInt32))
            .Out<long>("dst", rows,
            [
                "byte_enum", "sbyte_enum", "short_enum", "ushort_enum", "int_enum", "uint_enum", "long_enum", "ulong_enum",
                "first_arm_byte", "first_arm_long", "assigned_byte", "assigned_long", "constant_zero", "default_literal",
                "nested_byte", "nested_ulong", "double_input_byte", "double_input_uint", "argument", "device_function_result",
                "cast_operand", "conditional_branch", "same_member_sbyte", "same_member_long"
            ], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows));

    internal static readonly DifferentialCase s_localFunctionReturnsMixedTypes = DiffCases.CreateRows<int, long>(
        ExpressionEmissionDifferentialKernels.LaunchLocalFunctionReturnsMixedTypesKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Mixed(rng, rows, s_conversionCases, DiffValues.NextInt32))
            .Out<long>("dst", rows,
            [
                "int_and_long", "double_expression_body", "single_wide_return", "nullable_result", "byte_enum", "ulong_enum",
                "float_result", "uint_result", "byte_result", "returns_in_loop_and_switch", "nested_functions", "recursive",
                "static_function", "lambda_inside", "tuple_result", "mutual_recursion", "enum_conditional_and_enum",
                "stack_linq_result"
            ], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows));

    internal static readonly DifferentialCase s_blockLambdaReturnsMixedTypes = DiffCases.CreateRows<int, long>(
        ExpressionEmissionDifferentialKernels.LaunchBlockLambdaReturnsMixedTypesKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("a", DiffValues.Mixed(rng, rows, s_conversionCases, DiffValues.NextInt32))
            .Out<long>("dst", rows,
            [
                "int_and_long", "double_block_body", "double_expression_body", "anonymous_method", "static_lambda",
                "nullable_result", "byte_enum", "ulong_enum", "device_function_argument", "own_delegate_type",
                "lambda_inside", "float_and_uint", "enum_conditional_and_enum", "stack_linq_result"
            ], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void SwitchExpression_ArmsOfDifferentTypes_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_switchArmConversion);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void SwitchExpression_FloatingPointInput_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_floatingSwitch);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void SwitchExpression_NullArmsAndNullableInput_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nullableSwitch);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ExpressionEmission_NullForgivingAndArrayCoalesce_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nullForgivingAndArrayCoalesce);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ExpressionEmission_ImplicitlyConvertedBraceArguments_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_implicitArgumentConversion);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void MemberInitializer_NestedMembers_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nestedMemberInitializer);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void SwitchExpression_ArmZeroOfEnumWithNarrowUnderlyingType_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_switchArmZeroOfNarrowEnum);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void LocalFunction_ReturnsOfDifferentTypes_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_localFunctionReturnsMixedTypes);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void BlockLambda_ReturnsOfDifferentTypes_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_blockLambdaReturnsMixedTypes);
}

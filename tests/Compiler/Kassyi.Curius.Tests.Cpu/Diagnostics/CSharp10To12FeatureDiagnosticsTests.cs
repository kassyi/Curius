using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// C# 10 to 12 forms that device code reports instead of building: each is reported at the construct by the analyzer
/// in both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp10To12Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp10To12FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp10To12Forms.cs";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CSharp10To12Forms_CompiledAsCSharp_HasNoCompilerErrors()
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);

        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // record struct == and != are user-defined operators (CURI0060) and Equals is not compiled (CURI0107); a readonly record struct reports the same
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructEquality_EqualityOperatorsAndEquals_ReportsCuri0060AndCuri0107(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 142, 23, 142, 25)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Equality' of 'FeatureRecordPoint"));
        Assert.Equal(
            [(Analyzer, 142, 42, 142, 44)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Inequality"));
        Assert.Equal(
            [(Analyzer, 151, 22, 151, 24)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Equality' of 'FeatureReadonlyRecordPoint"));
        Assert.Equal(
            [(Analyzer, 142, 60, 142, 71)],
            diagnostics.Ranges(CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "FeatureRecordPoint.Equals"));
    }

    // GetHashCode of a record struct is written by the compiler and not compiled for the GPU: CURI0107
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructHashCode_GetHashCode_ReportsCuri0107(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 159, 20, 159, 35)],
            diagnostics.Ranges(CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "FeatureRecordPoint.GetHashCode"));
    }

    // var (a, b) = p on a record struct is a deconstruction of a value that is not a tuple literal: CURI0003 at the deconstructed value p
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructDeconstruct_DeconstructionDeclaration_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 167, 26, 167, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "deconstruction of a value that is not a tuple literal"));
    }

    // an extended property pattern (In.A) is a property pattern: CURI0003 for is, a switch statement label and a switch expression arm
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExtendedPropertyPattern_IsSwitchStatementAndSwitchExpression_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 177, 17, 177, 35), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 180, 17, 180, 34), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "CasePatternSwitchLabel"));
        Assert.Contains((Analyzer, 186, 17, 186, 30), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
    }

    // list and slice patterns on an array, a Span and a string parameter: CURI0003 for is, a switch statement label and a switch expression arm
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ListPattern_IsSwitchStatementAndSwitchExpression_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 198, 17, 198, 36), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 199, 17, 199, 36), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 200, 17, 200, 45), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 228, 49, 228, 63), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 213, 17, 213, 30), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "CasePatternSwitchLabel"));
        Assert.Contains((Analyzer, 108, 13, 108, 15), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
        Assert.Contains((Analyzer, 109, 13, 109, 20), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
        Assert.Contains((Analyzer, 110, 13, 110, 31), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
    }

    // a constant string pattern on a ReadOnlySpan<char>: CURI0003 for is, and for a case label that cannot name a C++ case
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConstantStringPattern_ReadOnlySpanOfChar_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 236, 17, 236, 27), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Equal(
            [(Analyzer, 239, 22, 239, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "case value that is not an integer, char, bool or enum constant"));
    }

    // an interpolated string converted to a handler struct: CURI0003 at the interpolated string
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InterpolatedStringHandler_HandlerArgument_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 249, 24, 249, 43)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "InterpolatedStringExpression"));
    }

    // T.Make(v) and T.Id in a generic device function: the function is not compiled (CURI0123) and the static property lives in host memory (CURI0065)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticAbstractMember_ThroughTypeParameter_ReportsCuri0123AndCuri0065(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 122, 27, 122, 37)],
            diagnostics.Ranges(CuriusDiagnostics.GenericDeviceFunctionNotCompiled.Id, "UseFactory"));
        Assert.Equal(
            [(Analyzer, 126, 30, 126, 34)],
            diagnostics.Ranges(CuriusDiagnostics.StaticMemberAccessNotSupported.Id, "IFeatureFactory.Id"));
    }

    // a generic device function constrained to INumber<T>: not compiled (CURI0123), a T result (CURI0004), T.Zero (CURI0065) and + on T (CURI0060)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericMathConstraint_INumberDeviceFunction_ReportsCuri0123Curi0004Curi0065AndCuri0060(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 114, 25, 114, 30)],
            diagnostics.Ranges(CuriusDiagnostics.GenericDeviceFunctionNotCompiled.Id, "SumTo"));
        Assert.Equal(
            [(Analyzer, 114, 25, 114, 30)],
            diagnostics.Ranges(CuriusDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "SumTo"));
        Assert.Equal(
            [(Analyzer, 117, 21, 117, 27)],
            diagnostics.Ranges(CuriusDiagnostics.StaticMemberAccessNotSupported.Id, "INumberBase.Zero"));
        Assert.Contains((Analyzer, 118, 24, 118, 25), diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Addition"));
    }

    // int.Abs, int.Clamp, uint.PopCount and uint.RotateLeft have no implementation in the dialect: CURI0109 at each call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericMathStatics_PrimitiveMembers_ReportsCuri0109AtEachCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 272, 20, 272, 30)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "int.Abs(int)"));
        Assert.Equal(
            [(Analyzer, 272, 33, 272, 52)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "int.Clamp(int, int, int)"));
        Assert.Equal(
            [(Analyzer, 272, 60, 272, 76)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "uint.PopCount(uint)"));
        Assert.Equal(
            [(Analyzer, 272, 84, 272, 105)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "uint.RotateLeft(uint, int)"));
    }

    // user-defined +, checked +, >>> and << with a struct count are CURI0060; checked(a + b) is CURI0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UserOperators_PlainCheckedUnsignedShiftAndRelaxedShift_ReportsCuri0060AndCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 281, 25, 281, 26), diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Addition"));
        Assert.Equal(
            [(Analyzer, 282, 29, 282, 32)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_UnsignedRightShift"));
        Assert.Equal(
            [(Analyzer, 283, 26, 283, 28)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_LeftShift"));
        Assert.Equal(
            [(Analyzer, 284, 35, 284, 36)],
            diagnostics.Ranges(CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, "op_CheckedAddition"));
        Assert.Equal(
            [(Analyzer, 284, 25, 284, 39)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "CheckedExpression"));
    }

    // a ref struct with a ref field kept across Gpu.SyncThreads(): CURI0039 at the variable
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructAcrossBarrier_RefFieldHolder_ReportsCuri0039AtTheDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 293, 17, 293, 23)],
            diagnostics.Ranges(CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, "holder"));
    }

    // b[^1] on an [InlineArray] struct is CURI0003; the ReadOnlySpan<int> made from it and kept across a barrier is CURI0039
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InlineArray_IndexFromEndAndSpanAcrossBarrier_ReportsCuri0003AndCuri0039(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 304, 22, 304, 24)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IndexExpression"));
        Assert.Equal(
            [(Analyzer, 305, 31, 305, 32)],
            diagnostics.Ranges(CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, "'r'"));
    }

    // a local of an aliased tuple type is built from a tuple literal (line 314): accepted, with no CURI0003 of any kind there
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task UsingAlias_TupleLiteralOfTheAliasedType_ReportsNothingAtTheLiteral(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id)
            .Where(static r => r.StartLine == 314)
            .ToList());
    }

    // an is list pattern on a kernel array parameter and on a Span: CURI0003 at each is expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ListPatternParameter_KernelArrayAndSpanIs_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 375, 17, 375, 37), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 376, 17, 376, 34), diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
    }

    // an anonymous type and a with expression on it: CURI0003 at the creation and at the with
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_AnonymousType_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 322, 21, 322, 46)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "AnonymousObjectCreationExpression"));
        Assert.Equal(
            [(Analyzer, 323, 21, 323, 37)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "with expression on a reference type"));
    }

    // new of a record class and of a class with a primary constructor: CURI0001 at each new, and at the collection
    // expression of IEnumerable<int> (line 355)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordClass_NewOfRecordAndPrimaryConstructorClass_ReportsCuri0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 331, 21, 331, 46), (Analyzer, 332, 21, 332, 47), (Analyzer, 355, 34, 355, 40)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
    }

    // an async device function that returns Task<int> and awaits Task.Yield(): CURI0004 at the name and CURI0109 at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncDeviceFunction_TaskResult_ReportsCuri0004AndCuri0109(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 130, 39, 130, 51)],
            diagnostics.Ranges(CuriusDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "AwaitedValue"));
        Assert.Equal(
            [(Analyzer, 132, 19, 132, 31)],
            diagnostics.Ranges(CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "Task.Yield()"));
    }

    // int[] e = [] is a zero-length array: CURI0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task EmptyCollectionExpression_ArrayTarget_ReportsCuri0003ZeroLengthArray(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 347, 23, 347, 25)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "zero-length array"));
    }

    // IEnumerable<int> e = [t, 2] is a class value that device code cannot represent: CURI0001 at the collection
    // expression, and no CURI0071 about an iterator value
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CollectionExpression_EnumerableTarget_ReportsCuri0001AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 355, 34, 355, 40)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine == 355)
                .ToList());
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.IteratorValueMustBeEnumeratedInPlace.Id, "'e'"));
    }

    // (params int[] xs) => ... on a lambda: CURI0034 at the parameter
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ParamsLambda_ArrayParameter_ReportsCuri0034AtTheParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 365, 22, 365, 37)],
            diagnostics.Ranges(CuriusDiagnostics.ParamsModifierNotSupported.Id));
    }
}

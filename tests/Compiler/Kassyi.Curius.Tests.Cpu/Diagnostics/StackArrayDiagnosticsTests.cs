using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays;
using Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Curius keeps a local array, the stack array of a span and the storage of a <c>stackalloc</c> in a C++ array of the
/// innermost scope around it. A use that would outlive that scope is CURI0091; an array that cannot be a stack array is
/// CURI0003 (multidimensional, zero length), and an array created outside a declaration is CURI0001 (#623, Z4, Z5, Z8).
/// </summary>
[Category(TestCategory.Compiler)]
public class StackArrayDiagnosticsTests
{
    private const string Escapes = "Analyzers/StackArrays/StackArrayEscapes.cu.cs";
    private const string LambdaCaptures = "Analyzers/StackArrays/StackArrayLambdaCaptures.cu.cs";
    private const string DelegateStores = "Analyzers/StackArrays/StackArrayDelegateStores.cu.cs";
    private const string Shapes = "Analyzers/StackArrays/StackArrayShapes.cu.cs";
    private const string FromEnd = "Analyzers/StackArrays/ElementFromEnd.cu.cs";
    private const string MultidimensionalParameters = "Analyzers/MultidimensionalArrayParameters.cu.cs";
    private const string MultiArgumentIndexerCase = "Analyzers/MultiArgumentIndexer.cu.cs";
    private const string ArrayLikeMultidimensionalField = "Analyzers/ArrayLikeMultidimensionalField.cu.cs";
    private const string CyclicStructParameter = "Analyzers/CyclicStructParameter.cu.cs";
    private const string CollectionSpanSpread = "Analyzers/StackArrays/CollectionSpanSpreadWithBarrier.cu.cs";
    private const string SpreadAcrossJump = "Analyzers/StackArrays/SpreadAcrossJump.cu.cs";
    private const string RefLocalChain = "Analyzers/StackArrays/RefLocalChain.cu.cs";
    private const string ReferenceReceivers = "Analyzers/StackArrays/ReferenceReceiverEscapes.cu.cs";
    private const string CarrierStructs = "Analyzers/CarrierStructs.cs";
    private const string RefArrayParameter = "Analyzers/StackArrays/RefArrayParameterStackArray.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayThatOutlivesScope_EscapingSpan_ReportsCuri0091AtUse(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Escapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 21, 16, 21, 17),
                (Analyzer, 32, 9, 32, 18),
                (Analyzer, 33, 14, 33, 19),
                (Analyzer, 42, 9, 42, 29),
                (Analyzer, 43, 9, 43, 22),
                (Analyzer, 54, 13, 54, 23),
                (Analyzer, 65, 20, 65, 41),
                (Analyzer, 78, 17, 78, 26),
                (Analyzer, 94, 26, 94, 35),
                (Analyzer, 111, 36, 111, 45),
                (Analyzer, 122, 16, 122, 24),
                (Analyzer, 133, 13, 133, 32),
                (Analyzer, 134, 13, 134, 50),
                (Analyzer, 147, 9, 147, 18),
                (Analyzer, 148, 9, 148, 22),
                (Analyzer, 159, 13, 159, 22),
                (Analyzer, 181, 13, 181, 26),
                (Analyzer, 184, 17, 184, 26),
                (Analyzer, 253, 9, 253, 23),
                (Analyzer, 254, 15, 254, 20),
                (Analyzer, 266, 13, 266, 22),
                (Analyzer, 284, 42, 284, 51),
                (Analyzer, 296, 13, 296, 34),
                (Analyzer, 313, 13, 313, 46),
                (Analyzer, 315, 13, 315, 53),
                (Analyzer, 341, 13, 341, 38),
                (Analyzer, 342, 13, 342, 39),
                (Analyzer, 363, 17, 363, 42),
                (Analyzer, 372, 13, 372, 22),
                (Analyzer, 384, 16, 384, 21),
                (Analyzer, 432, 17, 432, 30),
                (Analyzer, 434, 17, 434, 29),
                (Analyzer, 504, 17, 504, 38),
                (Analyzer, 505, 17, 505, 53),
                (Analyzer, 507, 17, 507, 51),
                (Analyzer, 532, 20, 532, 37),
                (Analyzer, 545, 13, 545, 47)
            ],
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id));
    }

    // A form that is not valid C# is one that no user code has. Two old cases are not: the address of a local outside a
    // fixed statement (148) and a stackalloc assigned to a pointer after its declaration (296)
    [Theory]
    [InlineData(Escapes, new[] { 148, 296 })]
    [InlineData(RefLocalChain, new int[0])]
    [InlineData(ReferenceReceivers, new int[0])]
    [Scenario(TestScenario.HappyPath)]
    public void StackArrayTestCase_CompiledAsCSharp_HasOnlyTheKnownErrors(string testCase, int[] knownErrorLines)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(testCase));

        Assert.Equal(
            knownErrorLines,
            compilation.GetDiagnostics()
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(static d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
                .Order());
    }

    // A receiver of an extension method, and an argument of an in parameter, are passed by reference without a keyword.
    // Only a call that returns that reference on every path is reported: Pick returns another one
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayThatOutlivesScope_ReferencePassedWithoutKeyword_ReportsCuri0091AtReturn(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ReferenceReceivers, dialect);

        Assert.Equal(
            [
                (Analyzer, 43, 16, 43, 31),
                (Analyzer, 50, 16, 50, 33),
                (Analyzer, 57, 16, 57, 58),
                (Analyzer, 64, 16, 64, 36),
                (Analyzer, 151, 16, 151, 21),
                (Analyzer, 158, 16, 158, 42),
                (Analyzer, 222, 16, 222, 63),
                (Analyzer, 229, 16, 229, 45),
                (Analyzer, 236, 16, 236, 66),
                (Analyzer, 250, 16, 250, 72)
            ],
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id));
    }

    // The analysis of a chain of conditional refs must not grow with the number of paths through it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task StackArrayThatOutlivesScope_ChainOfConditionalRefLocals_ReportsCuri0091InTime()
    {
        var diagnostics = await Task.Run(static () => KernelDiagnostics.RunTestCaseAsync(RefLocalChain, "Cpu"))
            .WaitAsync(TimeSpan.FromMinutes(2));

        Assert.Equal(
            [(Analyzer, 67, 13, 67, 38)],
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id));
    }

    // The name of each field says whether a value of its type can refer to a stack array
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task IsCarrier_GenericStructs_FollowsTheFieldsAndEndsForARecursiveStruct()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CarrierStructs));
        var structs = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.TestCases.Analyzers.CarrierStructs");
        Assert.NotNull(structs);
        var fields = structs.GetMembers().OfType<IFieldSymbol>().ToArray();
        Assert.Equal(11, fields.Length);

        var carriers = await Task.Run(() =>
        {
            var types = new CarrierTypes();
            return fields.Where(field => types.IsCarrier(field.Type)).Select(static field => field.Name).ToArray();
        }).WaitAsync(TimeSpan.FromMinutes(2));

        Assert.Equal(fields.Select(static field => field.Name).Where(static name => name.StartsWith("Yes", StringComparison.Ordinal)), carriers);
    }

    // The message names the storage and the use, so that the user sees which rule applies
    [Theory]
    [InlineData("'a' cannot be returned", 21)]
    [InlineData("'a' cannot be reassigned", 32)]
    [InlineData("'a' cannot be passed by ref or out", 33)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 42)]
    [InlineData("'cur' cannot be assigned to a variable declared outside its scope", 54)]
    [InlineData("'stackalloc' cannot be assigned to a variable declared outside its scope", 65)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 78)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 94)]
    [InlineData("'a' cannot be passed to a call with a ref or out argument that outlives it", 111)]
    [InlineData("'a' cannot be returned", 122)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 133)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 134)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 147)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 148)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 159)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 181)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 184)]
    [InlineData("'s' cannot be reassigned", 253)]
    [InlineData("'s' cannot be passed by ref or out", 254)]
    [InlineData("'collection expression' cannot be assigned to a variable declared outside its scope", 266)]
    [InlineData("'collection expression' cannot be passed to a call with a ref or out argument that outlives it", 284)]
    [InlineData("'stackalloc' cannot be assigned to a variable declared outside its scope", 296)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 313)]
    [InlineData("'s' cannot be assigned to a variable declared outside its scope", 315)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 341)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 342)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 363)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 372)]
    [InlineData("'a' cannot be returned", 384)]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayEscape_DiagnosticMessage_NamesStorageAndUse(string messagePart, int line)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Escapes, "Cuda");

        Assert.Contains(
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id, messagePart),
            range => range.StartLine == line);
    }

    // A lambda refers to the stack arrays it captures, so a delegate kept after their block is a use that outlives
    // them; a delegate that is returned from a lambda or passed to a call is used while the array lives
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayCapture_LambdaKeptPastBlock_ReportsCuri0091AtTheStoreOnly(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(LambdaCaptures, dialect);

        // The store of the kept lambda (19), the lambda that the lambda of the array returns (49), the lambda that a
        // lambda returns into a variable outside the block (62), and the same store in an accessor (82) and an operator
        // (101), the lambda that a local function returns to the function of the array (119), and one that an earlier call
        // of a local function stored (156). Nothing for the lambda that is returned from a lambda while the array lives, or passed to a call
        (DiagnosticOrigin, int, int, int, int)[] expected =
            [
                (Analyzer, 19, 13, 19, 29),
                (Analyzer, 49, 20, 49, 32),
                (Analyzer, 62, 13, 62, 23),
                (Analyzer, 82, 17, 82, 33),
                (Analyzer, 101, 13, 101, 29),
                (Analyzer, 119, 20, 119, 27),
                (Analyzer, 156, 20, 156, 37)
            ];
        var actual = diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id);

        Assert.Equal("missing lines:",
            "missing lines:" + string.Join(",", expected.Except(actual).Select(r => " " + r.Item2)));
        Assert.Equal("extra lines:",
            "extra lines:" + string.Join(",", actual.Except(expected).Select(r => " " + r.Item2)));
        Assert.Equal(expected, actual);
    }

    // Each way to reach the function that stores its argument is reported at the store; a function that only reads, and
    // one that never gets a stack array, are not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayPassedToDelegate_StoredOutsideItsScope_ReportsCuri0091AtEachMarkedStore(string dialect)
    {
        var expected = RoslynTestUtility.ReadTestCase(DelegateStores)
            .Split('\n')
            .Index()
            .Where(static line => line.Item.TrimEnd().EndsWith("// store", StringComparison.Ordinal))
            .Select(static line => line.Index + 1)
            .ToArray();
        Assert.Equal(20, expected.Length);

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(DelegateStores, dialect);

        Assert.Equal(
            expected,
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id).Select(static range => range.StartLine));
    }

    // The analyzers are off under tests/, so the build of the differential kernels does not show a wrong report
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task StackArrayArgument_ReadOrHandedBack_ReportsNoCuri0091(string dialect)
    {
        var kernels = File.ReadAllText(RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared",
            "Differential", "StackArrayArgumentKernels.cu.cs"));

        var diagnostics = await KernelDiagnostics.RunAsync(kernels, dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id));
    }

    // The launcher gives the caller the array a ref or out parameter holds after the kernel, whose C++ scope has ended
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayEscape_AssignedToRefOrOutArrayParameter_ReportsCuri0091AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RefArrayParameter, dialect);

        Assert.Equal(
            [(Analyzer, 14, 9, 14, 18), (Analyzer, 21, 9, 21, 18)],
            diagnostics.Ranges(CuriusDiagnostics.StackArrayEscapes.Id,
                "'local' cannot be stored in a field, an element, a parameter or a ref local"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArray_ArrayCreation_ReportsCuri0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 17, 20, 17, 33),
                (Analyzer, 18, 21, 18, 28)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "multidimensional array"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DynamicStackAllocInArgument_NonConstantSize_ReportsCuri0003AtSize(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [(Analyzer, 45, 43, 45, 44)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'dynamic array size'"));
    }

    // An index from the end has no rule, so the access never reaches the element index helper unchecked
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IndexFromEnd_StackArrayInlineArrayAndSegment_ReportsCuri0003AtTheIndex(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(FromEnd, dialect);

        Assert.Equal(
            [
                (Analyzer, 22, 23, 22, 25),
                (Analyzer, 29, 23, 29, 25),
                (Analyzer, 35, 23, 35, 25)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'IndexExpression'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ZeroLengthArray_ArrayCreation_ReportsCuri0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 25, 19, 25, 29),
                (Analyzer, 26, 19, 26, 22),
                (Analyzer, 27, 19, 27, 21)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'zero-length array'"));
    }

    // A size that is a zero of another integer type is the same zero length: the length that the bounds check and the
    // view read (StackArrayLocals.TryGetConstantSize) and the shape check agree, so that new int[0L] is not declared as
    // a C++ array of length zero
    // mutant: the shape check reading only an int zero leaves new int[0L] unreported
    [Theory]
    [InlineData("0")]
    [InlineData("0L")]
    [InlineData("0u")]
    [InlineData("0UL")]
    [Scenario(TestScenario.Boundary)]
    public async Task ZeroLengthArray_SizeOfAnyIntegerType_ReportsCuri0003(string size)
    {
        var source = $$"""
            using System;
            using Kassyi.Curius.Core;

            namespace ZeroLengthArraySize;

            public static partial class Kernels
            {
                [GpuKernel]
                public static void ZeroKernel(int[] output)
                {
                    int[] a = new int[{{size}}];
                    Span<int> s = new int[{{size}}];
                    output[0] = a.Length + s.Length;
                }
            }
            """;

        foreach (var dialect in (string[])["Cpu", "Cuda"])
        {
            var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

            Assert.Equal(2, diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'zero-length array'").Count);
        }
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayCreatedOutsideDeclaration_HeapAllocation_ReportsCuri0001Once(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [(Analyzer, 35, 25, 35, 35)],
            diagnostics.Ranges(CuriusDiagnostics.ObjectCreationNotSupported.Id));
        // The transpiler used to report CURI0003 'ArrayCreationExpression' here
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "ArrayCreationExpression"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArrayParameterAndField_MultidimensionalType_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(MultidimensionalParameters, dialect);

        Assert.Equal(
            [
                (Analyzer, 19, 34, 19, 41),
                (Analyzer, 21, 16, 21, 31),
                (Analyzer, 25, 36, 25, 47),
                (Analyzer, 27, 16, 27, 32),
                (Analyzer, 31, 37, 31, 43),
                (Analyzer, 31, 50, 31, 61),
                (Analyzer, 31, 67, 31, 84),
                (Analyzer, 33, 9, 33, 20),
                (Analyzer, 34, 21, 34, 31),
                (Analyzer, 34, 39, 34, 55),
                (Analyzer, 34, 63, 34, 88),
                (Analyzer, 34, 96, 34, 114)
            ],
            diagnostics.Ranges(
                CuriusDiagnostics.UnsupportedSyntax.Id,
                "multidimensional array (GPU memory is flat and linear; C# multi-dimensional arrays have heap headers and cannot be passed to device code. Use a 1D array 'T[]' and calculate the index as 'y * width + x')"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArrayInsideArrayLikeStructMember_NestedType_ReportsCuri0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ArrayLikeMultidimensionalField, dialect);

        Assert.Equal(
            [
                (Analyzer, 21, 37, 21, 50),
                (Analyzer, 21, 60, 21, 75)
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, GpuCodeConstraints.MultidimensionalArray));
    }

    // Only the check itself: the whole analyzer run on this case still overflows in TypeLayoutCalculator (#1039)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ContainsMultidimensionalArray_CyclicStruct_TerminatesRecursionSafely()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CyclicStructParameter));
        var cyc = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.TestCases.Analyzers.CyclicStructParameter+Cyc");
        Assert.NotNull(cyc);

        Assert.False(GpuCodeConstraints.ContainsMultidimensionalArray(cyc));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void MultidimensionalElementAccess_ElementAccess_FailsWithoutEmittingCommaOperator(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(
            RoslynTestUtility.ReadTestCase(MultidimensionalParameters),
            dialect);

        var generatedSources = string.Join("\n", output.SyntaxTrees.Select(static tree => tree.ToString()));
        Assert.DoesNotContain("[1,0]", generatedSources, StringComparison.Ordinal);
        Assert.DoesNotContain("[1,2,3]", generatedSources, StringComparison.Ordinal);
        Assert.DoesNotContain("[0,1]", generatedSources, StringComparison.Ordinal);
        Assert.Contains("(21,16): CURI0003:", generatedSources, StringComparison.Ordinal);
        Assert.Contains("(34,21): CURI0003:", generatedSources, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task MultiArgumentIndexer_StructIndexer_IsCalledNotReported(string dialect)
    {
        // An indexer of a struct with two arguments is a call of its accessor function, not the C++ comma operator
        // (StructIndexerTests holds the values)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(MultiArgumentIndexerCase, dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CollectionSpanWithSpread_BeforeBarrier_ReportsCuri0003OnceAtSpread(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(CollectionSpanSpread, dialect);

        Assert.Equal(
            [(Analyzer, 13, 24, 13, 31)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'SpreadElement'"));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, StackArrayClassifier.SpreadElement));
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.CrossBarrierRefStructProhibited.Id));

        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CollectionSpanSpread));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);
        Assert.Equal([("(13,24): CURI0003", true)], KernelDiagnostics.FindStatedFailures(run));

        var expectedSyntax = dialect == "Cuda" ? "'SpreadElement'" : $"'{StackArrayClassifier.SpreadElement}'";
        var expectedMessage =
            $"#error \"\"(13,24): CURI0003: The syntax {expectedSyntax} is not supported in Curius GPU kernels\"\"";
        Assert.Contains(
            run.Output.SyntaxTrees,
            tree => tree.ToString().Contains(expectedMessage, StringComparison.Ordinal));
    }

    // The declaration that a goto jumps over is written as its storage and a fill, which knows no length of a spread
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayWithSpread_UnderAGoto_ReportsCuri0003AtSpread(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(SpreadAcrossJump, dialect);

        Assert.Equal(
            [(Analyzer, 17, 20, 17, 27)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "'SpreadElement'"));

        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(SpreadAcrossJump));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);
        Assert.Equal([("(17,20): CURI0003", true)], KernelDiagnostics.FindStatedFailures(run));
    }
}

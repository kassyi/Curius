#nullable enable
using System.Reflection;
using System.Runtime.Loader;
using Kassyi.Curius.Naming;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// A struct of the source and a struct of an extern-aliased reference with the same full name in one kernel: the source
/// type is numbered (<c>_o{n}</c>, after the types of the references), so that the two never share a C++ name or an
/// include guard, and the values of one are not read through the layout of the other.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class TypeNameCollisionTests
{
    private static readonly string s_librarySource =
        RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_Library.cs");

    // The source declares the same full names with wider fields, so a read through the wrong layout gives another value
    private static readonly string s_kernelSource =
        RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_WiderSourceTypes.cs");

    private static byte[] BuildLibrary(string assemblyName)
    {
#pragma warning disable RS0030 // The single place that parses the source of the in-memory reference library
        var library = CSharpCompilation.Create(assemblyName,
            [CSharpSyntaxTree.ParseText(s_librarySource)],
            RoslynTestUtility.BaseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
#pragma warning restore RS0030
        using var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);
        return image.ToArray();
    }

    // Part of the text, after the place, that the generator writes where two types reach one C++ name
    private const string SharedNameError = "): CURI0090: ";

    // A library that declares the types and no device function, so it has no device export record
    private static readonly string s_typesOnlyLibrarySource =
        RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_TypesOnlyLibrary.cs");

    // The library as its own build makes it: the generator runs on it, so it exports device code (its records)
    private static MetadataReference BuildExportingLibrary(string assemblyName, string alias) =>
        DeviceLibraryBuilder.Build(assemblyName, null, s_librarySource).WithAliases([alias]);

    private static string GeneratedText(Compilation output, Compilation input)
    {
        var inputTrees = input.SyntaxTrees.ToHashSet();
        return string.Concat(output.SyntaxTrees.Where(tree => !inputTrees.Contains(tree)).Select(static tree => tree.ToString()));
    }

    private static int CountOf(string text, string token)
    {
        var count = 0;
        for (var at = text.IndexOf(token, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static (Compilation Input, Compilation Output) Generate(string dialect, string source,
        params MetadataReference[] references)
    {
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(references);
        var (_, output, _) = GeneratorTestRunner.RunGenerator(input, dialect);
        return (input, output);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Generate_SourceTypeAndAliasedTypeWithOneFullName_NumbersTheSourceType(string dialect)
    {
        var library = BuildExportingLibrary("AliasedLib", "X");

        var (input, output) = Generate(dialect, s_kernelSource, library);

        var text = GeneratedText(output, input);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(new KernelDiagnosticsRun(input, output, [], [])));
        // The source type is numbered and the referenced one keeps its name: both are written, each with its own guard
        Assert.True(CountOf(text, "__curius_ty_N__T_o1") > 0);
        Assert.True(CountOf(text, "__curius_ty_N__T") > CountOf(text, "__curius_ty_N__T_o1"));
        Assert.True(CountOf(text, "__curius_ty_N__O_o1__I") > 0);
        Assert.True(CountOf(text, "__curius_ty_N__O__I") > 0);
        Assert.True(CountOf(text, "__CURIUS_STRUCT___curius_ty_N__T_o1") > 0);
        Assert.True(CountOf(text, "__CURIUS_STRUCT___curius_ty_N__T") > CountOf(text, "__CURIUS_STRUCT___curius_ty_N__T_o1"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_NoReferenceDeclaresTheFullName_AddsNoOrdinal()
    {
        var library = BuildExportingLibrary("AliasedLib", "X");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_OtherNamespace.cs");

        var (input, output) = Generate("Cuda", source, library);

        Assert.DoesNotContain("__curius_ty_M__T_o", GeneratedText(output, input), StringComparison.Ordinal);
    }

    // A source type that two references share its full name with comes after both, whatever the order of the references
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generate_TwoReferencesDeclareTheFullName_NumbersAfterBothInAnyOrder()
    {
        var x = BuildExportingLibrary("AliasedLibX", "X");
        var y = BuildExportingLibrary("AliasedLibY", "Y");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_TwoReferences.cs");

        var (inputXy, outputXy) = Generate("Cuda", source, x, y);
        var (inputYx, outputYx) = Generate("Cuda", source, y, x);

        var xy = GeneratedText(outputXy, inputXy);
        Assert.Contains("__curius_ty_N__T_o2", xy, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_ty_N__T_o1", xy, StringComparison.Ordinal);
        Assert.Equal(xy, GeneratedText(outputYx, inputYx));
    }

    // The aliased library was itself built against an aliased library that declares the same full names, so its types are
    // numbered (_o1) in its records, and the source does not reference that other library: the types of the source come
    // after the recorded number, or the two would share _o1 and one include guard
    // mutant: GlobalCppNames.FindFreeOrdinal without FindRecordedOrdinal
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Generate_AliasedTypeIsNumberedInItsLibrary_NumbersTheSourceTypeAfterIt(string dialect)
    {
        var numberedSource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NumberedLibrary.cs");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_RecordedOrdinal.cs");
        var firstSource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_FirstLibrary.cs");
        var first = DeviceLibraryBuilder.Build("FirstLib", null, firstSource).WithAliases(["E"]);
        var numbered = DeviceLibraryBuilder.BuildWithReferences("NumberedLib", null, [first], numberedSource)
            .WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(numbered);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.Empty(run.Analyzer.Concat(run.Generator).Where(static d => d.Severity == DiagnosticSeverity.Error));
        var text = GeneratedText(run.Output, input);
        Assert.Contains("__curius_ty_N__T_o1", text, StringComparison.Ordinal);
        Assert.Contains("__curius_ty_N__T_o2", text, StringComparison.Ordinal);
        Assert.Contains("__curius_fn_N__F_o1__Next", text, StringComparison.Ordinal);
        Assert.Contains("__curius_fn_N__F_o2__Next", text, StringComparison.Ordinal);
        Assert.Contains("_e_o1", text, StringComparison.Ordinal);
        Assert.Contains("_e_o2", text, StringComparison.Ordinal);
    }

    // Two referenced types with one full name that one kernel uses have no source side to number
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyze_TwoReferencedTypesWithOneFullName_ReportsCuri0090(string dialect)
    {
        var x = BuildExportingLibrary("AliasedLibX", "X");
        var y = BuildExportingLibrary("AliasedLibY", "Y");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_ReferencedPair.cs");

        var run = await KernelDiagnostics.RunCompilationAsync(
            RoslynTestUtility.CreateCompilation(source).AddReferences(x, y), dialect);

        Assert.Contains(run.Analyzer.Concat(run.Generator),
            static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SourceTypeAndAliasedType_ManagedRunReadsBothLayouts()
    {
        var libraryBytes = BuildLibrary("AliasedLib");
        var input = RoslynTestUtility.CreateCompilation(s_kernelSource)
            .AddReferences(MetadataReference.CreateFromImage(libraryBytes).WithAliases(["X"]));
        var (_, output, _) = GeneratorTestRunner.RunGenerator(input, "Cpu");
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));

        var context = new AssemblyLoadContext("CollisionRun", isCollectible: true);
        context.Resolving += (_, name) =>
            name.Name == "AliasedLib" ? context.LoadFromStream(new MemoryStream(libraryBytes)) : null;
        try
        {
            image.Position = 0;
            var assembly = context.LoadFromStream(image);
            var result = new long[1];
            ManagedKernelRun.Run(() => InvokeLaunch(assembly, result));

            Assert.Equal((1L << 40) + 7 + (1L << 41) + 9 + 3 + (1L << 42) + 4, result[0]);
        }
        finally
        {
            context.Unload();
        }
    }

    // The library kinds that export no device code: a plain library and a Curius library without device functions
    public static TheoryData<string, string> RecordlessLibraries => new()
    {
        { "Cpu", "Plain" },
        { "Cuda", "Plain" },
        { "Cpu", "NoDeviceFunctions" },
        { "Cuda", "NoDeviceFunctions" },
    };

    private static MetadataReference BuildRecordlessLibrary(string kind, string alias) => kind == "Plain"
        ? MetadataReference.CreateFromImage(BuildLibrary("AliasedLib")).WithAliases([alias])
        : DeviceLibraryBuilder.Build("AliasedLib", null, s_typesOnlyLibrarySource).WithAliases([alias]);

    // The repro of the issue: the reference has no record, and still its N.T must not share a name with the source N.T
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(RecordlessLibraries))]
    public void Generate_SourceTypeAndAliasedTypeOfALibraryWithoutRecords_NumbersTheSourceType(string dialect, string kind)
    {
        var library = BuildRecordlessLibrary(kind, "X");

        var (input, output) = Generate(dialect, s_kernelSource, library);

        var text = GeneratedText(output, input);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(new KernelDiagnosticsRun(input, output, [], [])));
        Assert.DoesNotContain(SharedNameError, text, StringComparison.Ordinal);
        Assert.True(CountOf(text, "__curius_ty_N__T_o1") > 0);
        Assert.True(CountOf(text, "__curius_ty_N__T") > CountOf(text, "__curius_ty_N__T_o1"));
        Assert.True(CountOf(text, "__curius_ty_N__O_o1__I") > 0);
        Assert.True(CountOf(text, "__curius_ty_N__O__I") > 0);
        Assert.True(CountOf(text, "__CURIUS_STRUCT___curius_ty_N__T_o1") > 0);
    }

    // Two aliased references without records and no source type of the name: nothing to number, so it is reported
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyze_TwoReferencedTypesOfLibrariesWithoutRecords_ReportsCuri0090AndWritesNoSecondDefinition(
        string dialect)
    {
        var x = BuildRecordlessLibrary("Plain", "X");
        var y = MetadataReference.CreateFromImage(BuildLibrary("AliasedLibY")).WithAliases(["Y"]);
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_RecordlessPair.cs");
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(x, y);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.True(run.Analyzer.Concat(run.Generator).Any(static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id),
            string.Join(";", run.Analyzer.Concat(run.Generator).Select(static d => d.Id)));
        Assert.Contains(SharedNameError, GeneratedText(run.Output, input), StringComparison.Ordinal);
    }

    // The type that a kernel uses first is not the one that the message names first: that would differ between runs,
    // because the analyzer transpiles the kernels concurrently
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu", "X", "Y")]
    [InlineData("Cpu", "Y", "X")]
    [InlineData("Cuda", "X", "Y")]
    [InlineData("Cuda", "Y", "X")]
    public async Task Analyze_TwoReferencedTypesInEitherOrder_ReportsOneMessageAtTheKernel(string dialect, string first,
        string second)
    {
        var x = MetadataReference.CreateFromImage(BuildLibrary("AliasedLibX")).WithAliases(["X"]);
        var y = MetadataReference.CreateFromImage(BuildLibrary("AliasedLibY")).WithAliases(["Y"]);
        var source = $$"""
            extern alias X;
            extern alias Y;
            using Kassyi.Curius.Core;
            namespace CollisionRun
            {
                public static partial class OrderedPairKernels
                {
                    [GpuKernel]
                    public static void OrderedPairKernel(int[] o)
                    {
                        var a = new {{first}}::N.T { V = 1 };
                        var b = new {{second}}::N.T { V = 2 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(x, y);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        var reported = Assert.Single(run.Analyzer.Where(static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id));
        Assert.StartsWith("'N.T' of 'AliasedLibX' and the same path in 'AliasedLibY'", reported.GetMessage(),
            StringComparison.Ordinal);
        Assert.True(reported.Location.IsInSource);
        Assert.Equal("OrderedPairKernel",
            reported.Location.SourceTree?.GetText().ToString(reported.Location.SourceSpan));
        // The generated source states the same failure at the same place
        Assert.Contains(KernelDiagnostics.FindStatedFailures(run),
            static f => f.Failure.EndsWith(": CURI0090", StringComparison.Ordinal) && f.IsReported);
    }

    // A namespace path that equals the path of a nested type of a reference: N.O.I of the source and N.O+I of X
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyze_NamespacePathEqualToANestedTypePath_ReportsCuri0090AndWritesNoSecondDefinition(
        string dialect)
    {
        var library = BuildRecordlessLibrary("Plain", "X");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NestedTypePath.cs");
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(library);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.True(run.Analyzer.Concat(run.Generator).Any(static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id),
            string.Join(";", run.Analyzer.Concat(run.Generator).Select(static d => d.Id)));
        Assert.Contains(SharedNameError, GeneratedText(run.Output, input), StringComparison.Ordinal);
    }

    // The same pair the other way round, with a library that exports its device code: the alias numbers nothing here,
    // because no type of the library has the full name N.O of the source or N.O+I
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu", true)]
    [InlineData("Cuda", true)]
    [InlineData("Cpu", false)]
    [InlineData("Cuda", false)]
    public async Task Analyze_NestedTypePathEqualToAnExportedNamespacePath_ReportsCuri0090(string dialect, bool isStruct)
    {
        var librarySource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NamespacePathLibrary.cs");
        var structSource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NamespacePathStruct.cs");
        var functionSource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NamespacePathFunction.cs");
        var library = DeviceLibraryBuilder.Build("ExportedPathLib", null, librarySource).WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(isStruct ? structSource : functionSource)
            .AddReferences(library);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.Contains(run.Analyzer, static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id);
    }

    // The function of a type that both sides declare in full: the type of the source is numbered, so its functions are
    // too, and both functions are emitted
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyze_FunctionsOfTypesWithOneFullName_ReportsNothing(string dialect)
    {
        var librarySource = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_FunctionLibrary.cs");
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_NumberedFunction.cs");
        var library = DeviceLibraryBuilder.Build("NumberedLib", null, librarySource).WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(source).AddReferences(library);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.Empty(run.Analyzer.Concat(run.Generator).Where(static d => d.Severity == DiagnosticSeverity.Error));
        var text = GeneratedText(run.Output, input);
        Assert.Contains("1234", text, StringComparison.Ordinal);
        Assert.Contains("5678", text, StringComparison.Ordinal);
    }

    // Tuple element names are no part of a type: the closed types that differ only in them share one C++ definition
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Analyze_TypeArgumentsThatDifferInTupleElementNames_ReportsNothing(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_TupleElementNames.cs");
        var input = RoslynTestUtility.CreateCompilation(source);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.Empty(run.Analyzer.Concat(run.Generator).Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.DoesNotContain(SharedNameError, GeneratedText(run.Output, input), StringComparison.Ordinal);
    }

    // Without an extern alias the source type hides the one of the reference, as in C#: nothing shares its name
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generate_ReferenceWithoutAlias_AddsNoOrdinal()
    {
        var library = DeviceLibraryBuilder.Build("PlainLib", null, s_librarySource);
        var source = RoslynTestUtility.ReadTestCase("Generator/TypeNameCollision_UnaliasedReference.cs");

        var (input, output) = Generate("Cuda", source, library);

        var text = GeneratedText(output, input);
        Assert.True(CountOf(text, "__curius_ty_N__T") > 0);
        Assert.Equal(0, CountOf(text, "__curius_ty_N__T_o"));
    }

    // Reflection is the only way to call an assembly that the test compiled at run time
    private static void InvokeLaunch(Assembly assembly, long[] o)
    {
#pragma warning disable RS0030 // The runner lives in an assembly compiled by this test
        var go = assembly.GetType("CollisionRun.Runner")?.GetMethod("Go");
        Assert.NotNull(go);
        go.Invoke(null, [o]);
#pragma warning restore RS0030
    }

    // The ordinal of a type is the one the grammar already has: the name decodes to the path with the ordinal
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TryDecodePath_OrdinalOnATypeSegment_RoundTrips()
    {
        var path = new GlobalNamePath([new GlobalNameSegment("N"), new GlobalNameSegment("T", overloadOrdinal: 1)]);

        var encoded = CuriusNameEncoding.Encode(path);

        Assert.Equal("N__T_o1", encoded);
        Assert.True(CuriusNameEncoding.TryDecodePath(encoded, out var decoded));
        Assert.Equal(path, decoded);
    }
}

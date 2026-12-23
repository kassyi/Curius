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
    private const string LibrarySource = """
        using Kassyi.Curius.Core;

        namespace N
        {
            public struct T { public int V; }
            public struct O { public int A; public struct I { public int V; } }
            public struct G<U> { public U V; }

            public static class LibraryFunctions
            {
                [GpuDeviceFunction]
                public static int Use(T t, O.I i, G<int> g) => t.V + i.V + g.V;
            }
        }
        """;

    // The source declares the same full names with wider fields, so a read through the wrong layout gives another value
    private const string KernelSource = """
        extern alias X;
        using Kassyi.Curius.Core;
        namespace N
        {
            public struct T { public long V; }
            public struct O { public long A; public struct I { public long V; } }
            public struct G<U> { public U V; public long W; }
        }

        namespace CollisionRun
        {
            public static partial class CollisionKernels
            {
                [GpuKernel]
                public static void CollisionKernel(long[] o)
                {
                    int t = ThreadIndex.X;
                    var a = new N.T { V = 1L << 40 };
                    var b = new X::N.T { V = 7 };
                    var c = new N.O.I { V = 1L << 41 };
                    var d = new X::N.O.I { V = 9 };
                    var e = new N.G<int> { V = 3, W = 1L << 42 };
                    var f = new X::N.G<int> { V = 4 };
                    o[t] = a.V + b.V + c.V + d.V + e.V + e.W + f.V;
                }
            }

            public static class Runner
            {
                public static void Go(long[] o) => CollisionKernels.LaunchCollisionKernel(o, blockDimX: 1);
            }
        }
        """;

    private static byte[] BuildLibrary(string assemblyName)
    {
#pragma warning disable RS0030 // The single place that parses the source of the in-memory reference library
        var library = CSharpCompilation.Create(assemblyName,
            [CSharpSyntaxTree.ParseText(LibrarySource)],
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
    private const string TypesOnlyLibrarySource = """
        namespace N
        {
            public struct T { public int V; }
            public struct O { public int A; public struct I { public int V; } }
            public struct G<U> { public U V; }
        }
        """;

    // The library as its own build makes it: the generator runs on it, so it exports device code (its records)
    private static MetadataReference BuildExportingLibrary(string assemblyName, string alias) =>
        DeviceLibraryBuilder.Build(assemblyName, null, LibrarySource).WithAliases([alias]);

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

        var (input, output) = Generate(dialect, KernelSource, library);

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
        const string Source = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace M { public struct T { public long V; } }
            namespace CollisionRun
            {
                public static partial class PlainKernels
                {
                    [GpuKernel]
                    public static void PlainKernel(long[] o)
                    {
                        var a = new M.T { V = 1L << 40 };
                        var b = new X::N.T { V = 7 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;

        var (input, output) = Generate("Cuda", Source, library);

        Assert.DoesNotContain("__curius_ty_M__T_o", GeneratedText(output, input), StringComparison.Ordinal);
    }

    // A source type that two references share its full name with comes after both, whatever the order of the references
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generate_TwoReferencesDeclareTheFullName_NumbersAfterBothInAnyOrder()
    {
        var x = BuildExportingLibrary("AliasedLibX", "X");
        var y = BuildExportingLibrary("AliasedLibY", "Y");
        const string Source = """
            extern alias X;
            extern alias Y;
            using Kassyi.Curius.Core;
            namespace N { public struct T { public long V; } }
            namespace CollisionRun
            {
                public static partial class OrderKernels
                {
                    [GpuKernel]
                    public static void OrderKernel(long[] o)
                    {
                        var a = new N.T { V = 1L << 40 };
                        var b = new X::N.T { V = 7 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;

        var (inputXy, outputXy) = Generate("Cuda", Source, x, y);
        var (inputYx, outputYx) = Generate("Cuda", Source, y, x);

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
        const string Numbered = """
            using Kassyi.Curius.Core;
            namespace N
            {
                public struct T { public int V; }
                public struct G<U> { public U V; }
                public static partial class F
                {
                    [GpuDeviceFunction] public static int Next(int i) => i + 5678;
                    [GpuDeviceFunction] public static int Use(T t, G<int> g) => t.V + g.V;
                }
            }
            """;
        const string Source = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace N
            {
                public struct T { public long V; }
                public struct G<U> { public U V; public long W; }
                public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 1234; }
            }
            namespace CollisionRun
            {
                public static partial class RecordedOrdinalKernels
                {
                    [GpuKernel]
                    public static void RecordedOrdinalKernel(long[] o)
                    {
                        var a = new N.T { V = 1L << 40 };
                        var b = new N.G<int> { V = 3, W = 1L << 42 };
                        int c = X::N.F.Use(new X::N.T { V = 7 }, new X::N.G<int> { V = 4 });
                        o[ThreadIndex.X] = a.V + b.V + b.W + c + N.F.Next(1) + X::N.F.Next(1);
                    }
                }
            }
            """;
        const string First = """
            namespace N
            {
                public struct T { public short V; }
                public struct G<U> { public U V; public short W; }
                public static class F { }
            }
            """;
        var first = DeviceLibraryBuilder.Build("FirstLib", null, First).WithAliases(["E"]);
        var numbered = DeviceLibraryBuilder.BuildWithReferences("NumberedLib", null, [first], Numbered)
            .WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(Source).AddReferences(numbered);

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
        const string Source = """
            extern alias X;
            extern alias Y;
            using Kassyi.Curius.Core;
            namespace CollisionRun
            {
                public static partial class PairKernels
                {
                    [GpuKernel]
                    public static void PairKernel(int[] o)
                    {
                        var a = new X::N.T { V = 1 };
                        var b = new Y::N.T { V = 2 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;

        var run = await KernelDiagnostics.RunCompilationAsync(
            RoslynTestUtility.CreateCompilation(Source).AddReferences(x, y), dialect);

        Assert.Contains(run.Analyzer.Concat(run.Generator),
            static d => d.Id == CuriusDiagnostics.DeviceExportNameCollision.Id);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SourceTypeAndAliasedType_ManagedRunReadsBothLayouts()
    {
        var libraryBytes = BuildLibrary("AliasedLib");
        var input = RoslynTestUtility.CreateCompilation(KernelSource)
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
        : DeviceLibraryBuilder.Build("AliasedLib", null, TypesOnlyLibrarySource).WithAliases([alias]);

    // The repro of the issue: the reference has no record, and still its N.T must not share a name with the source N.T
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(RecordlessLibraries))]
    public void Generate_SourceTypeAndAliasedTypeOfALibraryWithoutRecords_NumbersTheSourceType(string dialect, string kind)
    {
        var library = BuildRecordlessLibrary(kind, "X");

        var (input, output) = Generate(dialect, KernelSource, library);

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
        const string Source = """
            extern alias X;
            extern alias Y;
            using Kassyi.Curius.Core;
            namespace CollisionRun
            {
                public static partial class PlainPairKernels
                {
                    [GpuKernel]
                    public static void PlainPairKernel(int[] o)
                    {
                        var a = new X::N.T { V = 1 };
                        var b = new Y::N.T { V = 2 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;
        var input = RoslynTestUtility.CreateCompilation(Source).AddReferences(x, y);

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
        const string Source = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace N.O { public struct I { public long V; } }
            namespace CollisionRun
            {
                public static partial class NestedPathKernels
                {
                    [GpuKernel]
                    public static void NestedPathKernel(long[] o)
                    {
                        var a = new N.O.I { V = 1L << 40 };
                        var b = new X::N.O.I { V = 7 };
                        o[ThreadIndex.X] = a.V + b.V;
                    }
                }
            }
            """;
        var input = RoslynTestUtility.CreateCompilation(Source).AddReferences(library);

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
        const string Library = """
            using Kassyi.Curius.Core;
            namespace N.O
            {
                public struct I { public int V; }
                public static class F
                {
                    [GpuDeviceFunction] public static int Read(I i) => i.V;
                    [GpuDeviceFunction] public static int Next(int i) => i + 1;
                }
            }
            """;
        const string StructSource = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace N { public struct O { public long A; public struct I { public long V; } } }
            namespace CollisionRun
            {
                public static partial class ExportedPathKernels
                {
                    [GpuKernel]
                    public static void ExportedPathKernel(long[] o)
                    {
                        var a = new N.O.I { V = 1L << 40 };
                        var b = new X::N.O.I { V = 7 };
                        o[ThreadIndex.X] = a.V + X::N.O.F.Read(b);
                    }
                }
            }
            """;
        const string FunctionSource = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace N
            {
                public static partial class O
                {
                    public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 100; }
                }
            }
            namespace CollisionRun
            {
                public static partial class ExportedPathKernels
                {
                    [GpuKernel]
                    public static void ExportedPathKernel(int[] o)
                    {
                        o[ThreadIndex.X] = N.O.F.Next(1) + X::N.O.F.Next(1);
                    }
                }
            }
            """;
        var library = DeviceLibraryBuilder.Build("ExportedPathLib", null, Library).WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(isStruct ? StructSource : FunctionSource).AddReferences(library);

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
        const string Library = """
            using Kassyi.Curius.Core;
            namespace N { public static class F { [GpuDeviceFunction] public static int Next(int i) => i + 5678; } }
            """;
        const string Source = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace N { public static partial class F { [GpuDeviceFunction] public static int Next(int i) => i + 1234; } }
            namespace CollisionRun
            {
                public static partial class NumberedFunctionKernels
                {
                    [GpuKernel]
                    public static void NumberedFunctionKernel(int[] o)
                    {
                        o[ThreadIndex.X] = N.F.Next(1) + X::N.F.Next(1);
                    }
                }
            }
            """;
        var library = DeviceLibraryBuilder.Build("NumberedLib", null, Library).WithAliases(["X"]);
        var input = RoslynTestUtility.CreateCompilation(Source).AddReferences(library);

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
        const string Source = """
            using Kassyi.Curius.Core;
            namespace CollisionRun
            {
                public struct G<U> { public U V; public struct Nested { public U W; } }
                public struct Holder { public G<(int A, int B)> F; }
                public static partial class TupleKernels
                {
                    [GpuDeviceFunction]
                    public static int Read(G<(int X, int Y)> g) => g.V.X;

                    [GpuKernel]
                    public static void TupleKernel(int[] o)
                    {
                        int t = ThreadIndex.X;
                        var h = new Holder { F = new G<(int A, int B)> { V = (t, 1) } };
                        var b = new G<(int C, int D)> { V = (2, t) };
                        var c = new G<(int, int)> { V = (3, 4) };
                        var d = new G<((int A, int B) P, int Q)>.Nested { W = ((t, 1), 2) };
                        var e = new G<((int, int), int)>.Nested { W = ((3, t), 4) };
                        o[t] = Read(h.F) + b.V.D + c.V.Item1 + d.W.P.A + e.W.Item1.Item2;
                    }
                }
            }
            """;
        var input = RoslynTestUtility.CreateCompilation(Source);

        var run = await KernelDiagnostics.RunCompilationAsync(input, dialect);

        Assert.Empty(run.Analyzer.Concat(run.Generator).Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.DoesNotContain(SharedNameError, GeneratedText(run.Output, input), StringComparison.Ordinal);
    }

    // Without an extern alias the source type hides the one of the reference, as in C#: nothing shares its name
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generate_ReferenceWithoutAlias_AddsNoOrdinal()
    {
        var library = DeviceLibraryBuilder.Build("PlainLib", null, LibrarySource);
        const string Source = """
            using Kassyi.Curius.Core;
            namespace N { public struct T { public long V; } }
            namespace CollisionRun
            {
                public static partial class UnaliasedKernels
                {
                    [GpuKernel]
                    public static void UnaliasedKernel(long[] o)
                    {
                        var a = new N.T { V = 5 };
                        o[ThreadIndex.X] = a.V;
                    }
                }
            }
            """;

        var (input, output) = Generate("Cuda", Source, library);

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

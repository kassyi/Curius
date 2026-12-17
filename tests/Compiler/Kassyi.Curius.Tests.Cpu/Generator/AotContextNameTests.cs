using System.Text;
using Kassyi.Curius.Tests.Shared.Generator.AotContextName;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// Verifies that structs which would share one <c>AotContexts</c> name, or have the name of a helper, get names of their
/// own, and that every other struct keeps its readable name.
/// </summary>
[Category(TestCategory.Compiler)]
public class AotContextNameTests
{
    // Both structs of a collision take the name of their C++ type, which spells the whole C# path, so that neither of them
    // is AotContexts.Pair; the demangler and the C++ output use the same name
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("AotContextName_Namespaces.cs", "Pair", "__curius_ty_N1__Pair", "__curius_ty_N2__Pair")]
    [InlineData("AotContextName_ContextSuffix.cs", "Foo",
        "__curius_ty_AotNameTest__FooContext", "__curius_ty_AotNameTest__Foo")]
    [InlineData("AotContextName_GenericNameCollision.cs", "Box_Int32",
        "__curius_ty_AotNameTest__Box_g1_bSystem__Int32_e", "__curius_ty_AotNameTest__Box_uInt32")]
    [InlineData("AotContextName_NestedArgumentNames.cs", "Pair_Holder1_Int32_Inner_Q",
        "__curius_ty_AotNameTest__Pair_g2_*", "__curius_ty_AotNameTest__Pair_g3_*")]
    public async Task AotContext_StructsWithSameName_GetNamesOfTheirOwn(string file, string readable, string first,
        string second)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", file));
        foreach (var dialect in new[] { "Cpu", "Cuda" })
        {
            var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
            Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

            var names = GetShadowNames(source, dialect, "AotNameTest.K");
            Assert.DoesNotContain(readable, names);
            Assert.Single(names, name => Matches(name, first));
            Assert.Single(names, name => Matches(name, second));
        }
    }

    // Box<(int A, int B)> and Box<(int, int)> are one type at run time, so they share one shadow with a readable name
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task AotContext_TupleElementNamesInATypeArgument_ShareOneShadow(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct Box<T> where T : unmanaged { public T Value; public int[] Data; }

            public static partial class TupleNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, Box<(int A, int B)> named, Box<(int, int)> unnamed)
                {
                    data[0] = named.Value.A + unnamed.Value.Item2;
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        var names = GetShadowNames(Source, dialect, "TupleNameKernels");
        Assert.Single(names, static name => name.StartsWith("Box_", StringComparison.Ordinal));
    }

    // The launcher of a kernel in one file uses a name that a kernel in another file decides: after the edit that adds
    // N2.Pair, the first file's launcher and the shadow it names change together
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AotContext_CollisionAddedInAnotherFile_RenamesInBothFiles(string dialect)
    {
        const string First = """
            using Kassyi.Curius.Core;

            namespace N1 { public struct Pair { public int A; public int[] Data; } }
            namespace N2 { public struct Pair { public long A; public int[] Data; } }

            public static partial class TwoFileKernels
            {
                [GpuKernel]
                public static void FirstKernel(N1.Pair pair) => pair.Data[0] = (int)pair.A;
            }
            """;
        const string Second = """
            using Kassyi.Curius.Core;

            public static partial class TwoFileKernels
            {
                [GpuKernel]
                public static void SecondKernel(N1.Pair pair) => pair.Data[0] = (int)pair.A;
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(First, Second);
        var tree = compilation.SyntaxTrees[1];
        var edited = compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(
            SourceText.From(Second.Replace("N1.Pair", "N2.Pair", StringComparison.Ordinal), Encoding.UTF8)));

        var (driver, before, _) = GeneratorTestRunner.RunGenerator(compilation, dialect);
        Assert.Contains("Pair", GetShadowNames(before, "TwoFileKernels"));
        driver.RunGeneratorsAndUpdateCompilation(edited, out var after, out _);

        var names = GetShadowNames(after, "TwoFileKernels");
        Assert.DoesNotContain("Pair", names);
        Assert.Contains("__curius_ty_N1__Pair", names);
        Assert.Contains("__curius_ty_N2__Pair", names);
    }

    // A struct used by several kernels keeps one readable name, and a generic struct appends its type argument.
    // The project builds only when the generated AotContexts members are unique.
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AotContext_OneNameUsedTwice_KeepsReadableNames()
    {
        Assert.Equal("Pair", nameof(AotContextNameKernels.AotContexts.Pair));
        Assert.Equal("Box_Int32", nameof(AotContextNameKernels.AotContexts.Box_Int32));
    }

    // Box<int> and Box<long> declare different shadows, so no kernel class has to choose one construction; the same
    // holds for a struct in a class in a generic struct (S<int>.C.Leaf and S<long>.C.Leaf)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AotContextName_GenericConstructions.cs", "Cpu")]
    [InlineData("AotContextName_GenericConstructions.cs", "Cuda")]
    [InlineData("AotContextName_StructInClassInGenericStruct.cs", "Cpu")]
    [InlineData("AotContextName_StructInClassInGenericStruct.cs", "Cuda")]
    public async Task AotContext_TwoConstructionsOfOneGenericStruct_ReportsNothing(string file, string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", file));

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    // The made-up name of a shadow can be the name of a field it keeps (Box<int> with a field Box_Int32), of the shadow
    // around it (Outer<int>.Outer_Int32) or of a field of that shadow (Holder.G<int> next to a field G_Int32); C# lets
    // none of them be the struct's own name, so only the generated code would fail (CS0542, CS0102)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AotContext_MadeUpNameOfAMemberOrTheEnclosingShadow_GeneratesValidCode(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct Box<T> where T : unmanaged { public T Value; public int Box_Int32; }

            public struct Outer<T> where T : unmanaged
            {
                public T Value;
                public Outer_Int32 Nested;

                public struct Outer_Int32 { public int X; }
            }

            public struct Holder
            {
                public G<int> G_Int32;

                public struct G<T> where T : unmanaged { public T V; }
            }

            public static partial class ShadowMemberNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, Box<int> box, Outer<int> outer, Holder holder)
                {
                    data[0] = box.Value + box.Box_Int32 + outer.Nested.X + holder.G_Int32.V;
                }
            }
            """;

        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(Source, dialect);

        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    // The shadow also declares a DebugName_{field} constant for each field (DebugName_Value<int> with a field
    // Value_Int32 would declare DebugName_Value_Int32 inside the struct DebugName_Value_Int32: CS0542)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AotContext_MadeUpNameOfADebugName_GeneratesValidCode(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct DebugName_Value<T> where T : unmanaged { public T V; public int Value_Int32; }

            public static partial class ShadowDebugNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, DebugName_Value<int> named)
                {
                    data[0] = named.V + named.Value_Int32;
                }
            }
            """;

        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(Source, dialect);

        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var generated = string.Concat(output.SyntaxTrees.Select(static tree => tree.ToString()));
        Assert.Contains("partial struct DebugName_Value_Int32_", generated);
    }

    // AotContexts declares the helpers of each struct next to the shadows: Marshal_Box<int> is the struct
    // Marshal_Box_Int32, the name of the Marshal_ helper of Box<int>. The shadow takes a name of its own in either
    // parameter order; Box<int>, which no other struct is named like, keeps Box_Int32
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "Box<int> box, Marshal_Box<int> marshalBox")]
    [InlineData("Cuda", "Box<int> box, Marshal_Box<int> marshalBox")]
    [InlineData("Cpu", "Marshal_Box<int> marshalBox, Box<int> box")]
    [InlineData("Cuda", "Marshal_Box<int> marshalBox, Box<int> box")]
    public async Task AotContext_ShadowWithTheNameOfAHelper_GetsANameOfItsOwn(string dialect, string parameters)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            public struct Box<T> where T : unmanaged { public T Value; public float[] Data; }

            public struct Marshal_Box<T> where T : unmanaged { public T Value; public float[] Data; }

            public static partial class ShadowHelperNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, {{parameters}})
                {
                    data[0] = box.Value + marshalBox.Value;
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        var names = GetShadowNames(source, dialect, "ShadowHelperNameKernels");
        Assert.Contains("Box_Int32", names);
        Assert.Contains("__curius_ty_Marshal_uBox_g1_bSystem__Int32_e", names);
        Assert.DoesNotContain("Marshal_Box_Int32", names);
    }

    // Box is a struct without arrays, so no dialect writes CopyArrays_Box for it, and a struct of that name keeps it.
    // With an array in Box the CPU writes the helper, and the shadow has the same new name on CUDA, because code that
    // names it compiles in both
    // mutant: StructHelperMethods.Of counts the array helpers of every struct
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("", "CopyArrays_Box", false)]
    [InlineData("public float[] Data;", "CopyArrays_Box", true)]
    [InlineData("", "UnmarshalArrays_Box", false)]
    [InlineData("public float[] Data;", "UnmarshalArrays_Box", true)]
    [InlineData("", "Marshal_Box", true)]
    public void AotContext_ShadowWithTheNameOfAHelperThatMayNotExist_IsRenamedOnlyWhereItExists(string arrayField,
        string shadow, bool isRenamed)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            public struct Box { public int V; {{arrayField}} }

            public struct {{shadow}} { public int V; }

            public static partial class UnwrittenHelperNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, Box a, {{shadow}} b)
                {
                    data[0] = a.V + b.V;
                }
            }
            """;

        foreach (var dialect in new[] { "Cpu", "Cuda" })
        {
            var names = GetShadowNames(source, dialect, "UnwrittenHelperNameKernels");
            Assert.Equal(!isRenamed, names.Contains(shadow));
            Assert.Contains("Box", names);
        }
    }

    // A name that starts like a helper is not changed: with no Box<int> in the kernel class there is no helper
    // Marshal_Box_Int32, so Marshal_Box<int> keeps its public name and nothing is reported
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task AotContext_HelperLikeNameWithoutTheHelper_KeepsItsName(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct Marshal_Box<T> where T : unmanaged { public T Value; public float[] Data; }

            public static partial class HelperLikeNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, Marshal_Box<int> marshalBox)
                {
                    data[0] = marshalBox.Value;
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        var (_, output, _) = GeneratorTestRunner.RunGenerator(Source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var generated = string.Concat(output.SyntaxTrees.Select(static tree => tree.ToString()));
        Assert.Contains("partial struct Marshal_Box_Int32\n", generated.Replace("\r\n", "\n"));
        Assert.DoesNotContain("Marshal_Box_Int32_", generated);
    }

    // A pattern that ends with * gives the start of the name
    private static bool Matches(string name, string pattern) =>
        pattern.EndsWith('*') ? name.StartsWith(pattern[..^1], StringComparison.Ordinal) : name == pattern;

    private static List<string> GetShadowNames(string source, string dialect, string kernelClass)
    {
        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        return GetShadowNames(output, kernelClass);
    }

    // The structs that AotContexts of a class declares, in output that builds
    private static List<string> GetShadowNames(Compilation output, string kernelClass)
    {
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var contexts = output.GetTypeByMetadataName($"{kernelClass}+AotContexts");
        Assert.NotNull(contexts);
        return [.. contexts.GetTypeMembers().Select(static type => type.Name)];
    }
}

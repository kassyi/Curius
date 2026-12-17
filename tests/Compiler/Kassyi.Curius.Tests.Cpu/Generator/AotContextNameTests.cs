using Kassyi.Curius.Tests.Shared.Generator.AotContextName;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// Verifies that two structs which would share one <c>AotContexts</c> name are reported instead of failing in the
/// generated code with CS0102.
/// </summary>
[Category(TestCategory.Compiler)]
public class AotContextNameTests
{
    // The sources are test cases that must not build with the test project, so they are read from TestCases. The
    // analyzer reports the second struct at its declaration; the generator reports nothing.
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AotContextName_Namespaces.cs", "Cpu", 4, 30, 4, 34)]
    [InlineData("AotContextName_Namespaces.cs", "Cuda", 4, 30, 4, 34)]
    [InlineData("AotContextName_ContextSuffix.cs", "Cpu", 7, 19, 7, 22)]
    [InlineData("AotContextName_ContextSuffix.cs", "Cuda", 7, 19, 7, 22)]
    [InlineData("AotContextName_GenericNameCollision.cs", "Cpu", 6, 19, 6, 28)]
    [InlineData("AotContextName_GenericNameCollision.cs", "Cuda", 6, 19, 6, 28)]
    [InlineData("AotContextName_NestedArgumentNames.cs", "Cpu", 9, 19, 9, 23)]
    [InlineData("AotContextName_NestedArgumentNames.cs", "Cuda", 9, 19, 9, 23)]
    public async Task AotContext_StructsWithSameName_ReportsCURI0058(
        string file,
        string dialect,
        int startLine,
        int startColumn,
        int endLine, int endColumn)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", file));

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, startLine, startColumn, endLine, endColumn)],
            diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        // The second struct gets no helper, so the generated code does not add CS0102 on top of the report.
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Id == "CS0102");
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
    // Marshal_Box_Int32, the name of the Marshal_ helper of Box<int>. The shadow is reported at its declaration
    // (line 5) in either parameter order, and the generated class does not declare both (CS0102)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu", "Box<int> box, Marshal_Box<int> marshalBox")]
    [InlineData("Cuda", "Box<int> box, Marshal_Box<int> marshalBox")]
    [InlineData("Cpu", "Marshal_Box<int> marshalBox, Box<int> box")]
    [InlineData("Cuda", "Marshal_Box<int> marshalBox, Box<int> box")]
    public async Task AotContext_ShadowWithTheNameOfAHelper_ReportsCURI0058(string dialect, string parameters)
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
        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 5, 15, 5, 26)],
            diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));
        var report = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.DuplicateAotContextName.Id);
        Assert.Contains(
            "'global::Box<global::System.Int32>' and 'global::Marshal_Box<global::System.Int32>' both map to " +
            "'AotContexts.Marshal_Box_Int32'",
            report.Message);

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Id == "CS0102");
        var generated = string.Concat(output.SyntaxTrees.Select(static tree => tree.ToString()));
        Assert.DoesNotContain("partial struct Marshal_Box_Int32", generated);
        Assert.Contains("void Marshal_Box_Int32(", generated);
    }

    // Box is a struct without arrays, so no dialect writes CopyArrays_Box for it, and CUDA writes it for no struct; a
    // struct of that name compiles. With an array in Box the CPU writes the helper, and the shadow is reported there
    // mutant: StructHelperMethods.Of counts the array helpers of every struct, or those of the CPU on CUDA
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "", "CopyArrays_Box", false)]
    [InlineData("Cuda", "", "CopyArrays_Box", false)]
    [InlineData("Cpu", "public float[] Data;", "CopyArrays_Box", true)]
    [InlineData("Cuda", "public float[] Data;", "CopyArrays_Box", false)]
    [InlineData("Cpu", "", "UnmarshalArrays_Box", false)]
    [InlineData("Cuda", "public float[] Data;", "UnmarshalArrays_Box", true)]
    [InlineData("Cuda", "", "Marshal_Box", true)]
    public async Task AotContext_ShadowWithTheNameOfAHelperThatMayNotExist_IsReportedOnlyWhereItExists(string dialect,
        string arrayField, string shadow, bool isReported)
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

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Equal(isReported ? 1 : 0, diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id).Count());

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        var errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(errors, d => !isReported || d.Id == "CS0102");
    }

    // Only CUDA converts the elements of E[] (Float4 has another layout there), so only CUDA writes Marshal_E; on the CPU
    // a struct of that name compiles
    // mutant: CollectUniqueStructs takes the helper owners from the structs of both dialects
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", 0)]
    [InlineData("Cuda", 1)]
    public async Task AotContext_HelperOfAnElementOnlyCudaConverts_IsReportedOnlyOnCuda(string dialect, int reports)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct E { public float X; public Float4 F; }

            public struct Marshal_E { public int V; }

            public static partial class ConvertedElementHelperKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, E[] a, Marshal_E b)
                {
                    data[0] = (int)a[0].X + b.V;
                }
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);

        Assert.Equal(reports, diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id).Count());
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
}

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
}

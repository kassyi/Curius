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
    // Both structs of a collision take the name of their C++ type, which spells the whole C# path, so that neither
    // of them is AotContexts.Pair; the demangler and the C++ output use the same name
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

    // The typed Launch{Name}Ptr of an overloaded kernel names the shadow of each element as GpuBuffer<AotContexts.P>,
    // also when every launcher copies the array as it is
    // mutant: CollectBufferStructs collects nothing -> CS0426
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "N1.P[] b, int c", "P")]
    [InlineData("Cuda", "N1.P[] b, int c", "P")]
    [InlineData("Cpu", "N2.P[] b", "__curius_ty_N1__P", "__curius_ty_N2__P")]
    [InlineData("Cuda", "N2.P[] b", "__curius_ty_N1__P", "__curius_ty_N2__P")]
    public void AotContext_ArrayOfAnOverloadedKernel_DeclaresTheShadowOfTheElement(string dialect, string parameters,
        params string[] shadows)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace N1 { public struct P { public int A; } }
            namespace N2 { public struct P { public long A; } }

            public static partial class OverloadKernels
            {
                [GpuKernel]
                public static void FillKernel(N1.P[] a) => a[0].A = 1;

                [GpuKernel]
                public static void FillKernel(N1.P[] a, {{parameters}})
                {
                    a[0].A = 1;
                    b[0].A = 2;
                }
            }
            """;

        Assert.Equal(shadows, GetShadowNames(source, dialect, "OverloadKernels").Order(StringComparer.Ordinal));
    }

    // A partial kernel is no overload of itself: its array has no shadow, and AotContexts.P stays the one of N1.P
    // mutant: IsOverloaded compares the members with the kernel symbol -> AotContexts.P is the shadow of N2.P
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "", "[GpuKernel]")]
    [InlineData("Cuda", "", "[GpuKernel]")]
    [InlineData("Cpu", "[GpuKernel]", "")]
    [InlineData("Cuda", "[GpuKernel]", "")]
    public void AotContext_ArrayOfAPartialKernel_LeavesTheNameToTheOtherStruct(string dialect, string onDefinition,
        string onImplementation)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace N1 { public struct P { public int First; } }
            namespace N2 { public struct P { public long Second; } }

            public static partial class PartialKernels
            {
                {{onDefinition}}
                public static partial void FillKernel(N2.P[] data);

                {{onImplementation}}
                public static partial void FillKernel(N2.P[] data) => data[0].Second = 7;

                [GpuKernel]
                public static void ReadKernel(int[] data, N1.P value) => data[0] = value.First;
            }
            """;

        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(["P"], GetShadowNames(output, "PartialKernels"));
        var shadow = output.GetTypeByMetadataName("PartialKernels+AotContexts+P");
        Assert.NotNull(shadow);
        Assert.NotEmpty(shadow.GetMembers("First"));
    }

    // No launcher takes a GpuBuffer for an array that the kernel assigns, so N1.P has no shadow to tell apart
    // mutant: CollectBufferStructs without IsWritten -> N2.P is AotContexts.__curius_ty_N2__P
    // mutant: ArrayReferenceParameters reads the defining part of a partial kernel -> the same for the partial ones
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "[GpuKernel] public static void SwapKernel(ref N1.P[] a, ref N1.P[] b)")]
    [InlineData("Cuda", "[GpuKernel] public static void SwapKernel(ref N1.P[] a, ref N1.P[] b)")]
    [InlineData("Cpu", """
        public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b);
        [GpuKernel] public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b)
        """)]
    [InlineData("Cuda", """
        public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b);
        [GpuKernel] public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b)
        """)]
    [InlineData("Cpu", """
        [GpuKernel] public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b);
        public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b)
        """)]
    [InlineData("Cuda", """
        [GpuKernel] public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b);
        public static partial void SwapKernel(ref N1.P[] a, ref N1.P[] b)
        """)]
    public void AotContext_AssignedArrayOfAnOverloadedKernel_LeavesTheNameToTheOtherStruct(string dialect,
        string declaration)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace N1 { public struct P { public int A; } }
            namespace N2 { public struct P { public long A; } }

            public static partial class AssignedArrayKernels
            {
                {{declaration}} => a = b;

                [GpuKernel]
                public static void SwapKernel(int[] data, N2.P value) => data[0] = (int)value.A;
            }
            """;

        Assert.Equal(["P"], GetShadowNames(source, dialect, "AssignedArrayKernels"));
    }

    // The analyzer names the structs of a kernel class inside a generic type before CURI0111 rejects the kernel
    // mutant: AppendKey follows the containing type of a type parameter -> the compiler ends with a stack overflow
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu", "K<T> where T : unmanaged", "Args")]
    [InlineData("Cuda", "K<T> where T : unmanaged", "Args")]
    [InlineData("Cpu", "K<T> where T : unmanaged", "Box<T>")]
    [InlineData("Cuda", "K<T> where T : unmanaged", "Box<T>[]")]
    [InlineData("Cpu", "Outer<T> where T : unmanaged { public static partial class K", "Box<T>[]", " }")]
    [InlineData("Cuda", "Outer<T> where T : unmanaged { public static partial class K", "Box<T>", " }")]
    public async Task AotContext_KernelInAGenericType_ReportsOnlyTheDeclaration(string dialect, string declaration,
        string parameter, string end = "")
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            public struct Box<T> where T : unmanaged { public T V; public Float4 F; }

            public static partial class {{declaration}}
            {
                public struct Args { public int V; }

                [GpuKernel]
                public static void ReadKernel(int[] data, {{parameter}} value) => data[0] = 1;
            }{{end}}
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Single(diagnostics.Ranges(CuriusDiagnostics.KernelDeclarationNotSupported.Id));
    }

    // V<V<int>> grows out of V<int>, which the first kernel has and the second one has not
    // mutant: the kernels of a class are collected into one set -> N1.V<N1.V<int>> is skipped and both structs of the
    // second kernel are AotContexts.V_V1_Int32
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task AotContext_LargerConstructionInAnotherKernel_IsToldApartToo(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            namespace N1
            {
                public struct V<T> where T : unmanaged { public T X; public Float4 F; public V<T> Self => default; }
            }

            namespace N2
            {
                public struct V<T> where T : unmanaged
                {
                    public long Q;
                    public T X;
                    public Float4 F;
                    public V<T> Self => default;
                }
            }

            public static partial class LargerConstructionKernels
            {
                [GpuKernel]
                public static void SmallKernel(int[] data, N1.V<int> a) => data[0] = a.X;

                [GpuKernel]
                public static void LargeKernel(int[] data, N1.V<N1.V<int>> a, N2.V<N1.V<int>> b) =>
                    data[0] = a.X.X + b.X.X;
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);
        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));

        var names = GetShadowNames(Source, dialect, "LargerConstructionKernels");
        Assert.Contains("V_Int32", names);
        Assert.Equal(2, names.Count(static name => name.StartsWith("__curius_ty_", StringComparison.Ordinal)));
    }

    // The shadow of Part is declared inside a shadow of HoldsArray_A, which no kernel takes; the CPU helper
    // HoldsArray_A of the struct A has that name
    // mutant: AotShadowNames.Create without the structs around a collected one -> CS0102
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AotContext_StructAroundAParameterHasTheNameOfAHelper_GetsANameOfItsOwn(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct A { public int X; public int[] Data; }

            public struct HoldsArray_A
            {
                public int Unused;

                public struct Part { public int P; public int[] Data; }
            }

            public static partial class EnclosingNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, A a, HoldsArray_A.Part part) => data[0] = a.X + part.P;
            }
            """;

        var names = GetShadowNames(Source, dialect, "EnclosingNameKernels");
        Assert.Equal(["A", "__curius_ty_HoldsArray_uA"], names.Order(StringComparer.Ordinal));
    }

    // CUDA converts the elements of the array and meets Box<(int A, int B)> first; the CPU copies that array as it is
    // and reaches the struct through the other parameter only, under other element names
    // mutant: RenderStructs compares the structs of the CPU by symbol -> the CPU has no Marshal_ method (CS0117)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AotContext_CpuReachesTheStructUnderOtherTupleNames_DeclaresTheShadowOnTheCpuToo(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            public struct Box<T> where T : unmanaged { public T V; public Float4 F; }

            public static partial class CpuTupleNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, Box<(int A, int B)>[] boxes, Box<(int, int)> box) =>
                    data[0] = boxes[0].V.A + box.V.Item1;
            }
            """;

        var names = GetShadowNames(Source, dialect, "CpuTupleNameKernels");
        Assert.Single(names, static name => name.StartsWith("Box_", StringComparison.Ordinal));
    }

    // Context without its suffix is no name at all, and a struct AotContexts inside the class AotContexts is CS0542
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "Context")]
    [InlineData("Cuda", "Context")]
    [InlineData("Cpu", "AotContexts")]
    [InlineData("Cuda", "AotContexts")]
    public void AotContext_ReadableNameThatCannotBeDeclared_TakesTheNameOfTheCppType(string dialect, string name)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            public struct {{name}} { public int A; public int[] Data; }

            public static partial class UnusableNameKernels
            {
                [GpuKernel]
                public static void ReadKernel(int[] data, global::{{name}} value) => data[0] = value.A;
            }
            """;

        Assert.Equal([$"__curius_ty_{name}"], GetShadowNames(source, dialect, "UnusableNameKernels"));
    }

    // A function pointer has no form in a C++ name, so a collision in the same class must not ask for the name of Tag
    // mutant: GlobalCppNames.HasTypeName is always true -> the analyzer throws (AD0001) and CURI0058 is not reported
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task AotContext_CollisionOfStructsWithoutACppName_ReportsDuplicateAotContextName(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            namespace N1 { public struct Tag<T> { public int X; public int[] Data; } }
            namespace N2 { public struct Tag<T> { public long X; public int[] Data; } }

            public static partial class FunctionPointerNameKernels
            {
                [GpuKernel]
                public static unsafe void ReadKernel(int[] data, N1.Tag<delegate*<int, int>[]> first,
                    N2.Tag<delegate*<int, int>[]> second) => data[0] = first.X;
            }
            """;

        var diagnostics = await KernelDiagnostics.RunAsync(Source, dialect);
        Assert.Single(diagnostics.Ranges(CuriusDiagnostics.DuplicateAotContextName.Id));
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

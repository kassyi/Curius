using Kassyi.Curius.Compiler.NativeApi;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// Verifies that the generated wrapper of every kernel class gets its own source hint name, derived from the class's
/// full C# path.
/// </summary>
[Category(TestCategory.Compiler)]
public class GeneratorHintNameTests
{
    // Kernel classes with the same name in two namespaces used to be added twice as "K.g.cs", which made the generator
    // throw (CS8785) and contribute no output at all.
    private static readonly string s_sameNamedKernelClasses =
        RoslynTestUtility.ReadTestCase("Generator/HintName_SameNamedKernelClasses.cu.cs");

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void HintName_SameNamedKernelClassesInDifferentNamespaces_ProducesDistinctHintNames(string dialect)
    {
        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(s_sameNamedKernelClasses, dialect);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "N1__K.g.cs");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "N2__K.g.cs");
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HintName_KernelClassInGlobalNamespace_UsesClassName()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_GlobalNamespaceKernelClass.cu.cs");

        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source, "Cpu");

        Assert.Contains(driver.GetRunResult().Results.Single().GeneratedSources,
            s => s.HintName == "TopLevel_uKernels.g.cs");
    }

    // Roslyn compares hint names without regard to case: classes K and k used to become P__K.g.cs and P__k.g.cs, which
    // made the generator throw (CS8785) and drop the wrappers of every class, the one without a twin included (#1783).
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void HintName_ClassesDifferingOnlyInCase_ProducesDistinctHintNames(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_CaseOnlyKernelClasses.cu.cs");

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, dialect);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__K.c3.g.cs");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__k.c1.g.cs");
        // The class without a case twin keeps its plain name
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__Solo.g.cs");
        // Both launchers exist, so the calls of the Caller class compile
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HintName_NamespacesDifferingOnlyInCase_ProducesDistinctHintNames()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_CaseOnlyNamespaces.cu.cs");

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__K.c3.g.cs");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "p__K.c2.g.cs");
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    // A namespace and a type of the same parent differ only in case: A.C (namespace A) and a.C (nested in the class a)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HintName_NamespaceAndTypeDifferingOnlyInCase_ProducesDistinctHintNames()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_CaseOnlyNamespaceAndType.cu.cs");

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Equal(2, result.GeneratedSources.Count(static s => s.HintName.StartsWith("A__C", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    // The twins are two nested classes, or two outer classes that differ only in case
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Generator/HintName_CaseOnlyNestedClasses.cu.cs", "Outer__K.c12.g.cs", "Outer__k.c10.g.cs")]
    [InlineData("Generator/HintName_CaseOnlyOuterClasses.cu.cs", "Outer__K.c12.g.cs", "OUTER__K.cf3.g.cs")]
    public void HintName_NestedClassesDifferingOnlyInCase_ProducesDistinctHintNames(string testCase, string first,
        string second)
    {
        var source = RoslynTestUtility.ReadTestCase(testCase);

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == first);
        Assert.Contains(result.GeneratedSources, s => s.HintName == second);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HintName_CaseOnlyClassesWithDeviceFunctions_ProducesDistinctStateMachineNames()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_CaseOnlyDeviceFunctionClasses.cu.cs");

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__Ops.c3.DeviceStateMachines.g.cs");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__ops.c1.DeviceStateMachines.g.cs");
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HintName_CaseOnlyCudaImportClasses_ProducesDistinctHintNames()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Generator/HintName_CaseOnlyCudaImportClasses.cs"));

        var driver = CSharpGeneratorDriver.Create(
            generators: [new CudaImportGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview)
        ).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CS8785");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__Invoker.c30.CudaImport.g.cs");
        Assert.Contains(result.GeneratedSources, s => s.HintName == "P__invoker.c10.CudaImport.g.cs");
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HintName_NoCaseTwin_KeepsPlainName()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_SameNamedKernelClasses.cu.cs");

        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source, "Cpu");

        var names = driver.GetRunResult().Results.Single().GeneratedSources.Select(static s => s.HintName).ToArray();
        Assert.Contains("N1__K.g.cs", names);
        Assert.Contains("N2__K.g.cs", names);
        Assert.DoesNotContain(names, static name => HasCaseSuffix(name));
    }

    // ".c" and hexadecimal digits, as in "P__K.c3.g.cs"; the ".cs" of every name does not match
    private static bool HasCaseSuffix(string name)
    {
        for (var i = 0; i + 2 < name.Length; i++)
        {
            if (name[i] == '.' && name[i + 1] == 'c' && char.IsAsciiHexDigit(name[i + 2]))
            {
                return true;
            }
        }

        return false;
    }

    // A third spelling of a name never renames the other two: the suffix is a function of the name alone
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HintName_ThreeCaseVariants_EachDistinctAndStable()
    {
        var source = RoslynTestUtility.ReadTestCase("Generator/HintName_ThreeCaseVariants.cu.cs");

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        Assert.Equal(["P__AB.c7.g.cs", "P__Ab.c3.g.cs", "P__ab.c1.g.cs"],
            result.GeneratedSources.Select(static s => s.HintName).Where(static n => n.StartsWith("P__", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    // Names above the shortening threshold: the case suffix goes into the shortened name, so the hint name stays within
    // the threshold and its extension (a file name above 255 characters fails with CS0016 when generated files are written)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HintName_LongNamesDifferingOnlyInCase_ProducesDistinctShortHintNames()
    {
        var longName = new string('x', 150) + "Kernels" + new string('y', 150);
        var upper = "A" + longName;
        var lower = "a" + longName;
        var source = $$"""
            using Kassyi.Curius.Core;
            namespace P
            {
                public static partial class {{upper}}
                {
                    [GpuKernel]
                    [SkipSnapshotConsistency("Generator case")]
                    public static void Run1(int[] data) { data[ThreadIndex.X] = 1; }
                }

                public static partial class {{lower}}
                {
                    [GpuKernel]
                    public static void Run2(int[] data) { data[ThreadIndex.X] = 2; }
                }
            }
            """;

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(source, "Cpu");
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785");
        var names = result.GeneratedSources.Select(static s => s.HintName)
            .Where(static n => n.StartsWith("P__", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, names.Length);
        Assert.Equal(2, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, static n => Assert.InRange(n.Length, 1, GlobalCppNames.ShortenThreshold + ".g.cs".Length));
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    // The IDE adds the twin in a later run; a class whose wrapper was cached under its plain name must not collide
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HintName_TwinAddedInLaterRun_KeepsHintNamesDistinct()
    {
        var withTwin = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Generator/HintName_SameNamedKernelClasses.cu.cs"),
            RoslynTestUtility.ReadTestCase("Generator/HintName_LateCaseTwin.cu.cs"));
        var twin = withTwin.SyntaxTrees.Single(static tree => tree.ToString().Contains("class k", StringComparison.Ordinal));
        var compilation = withTwin.RemoveSyntaxTrees(twin);
        var generator = new GpuKernelGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu", null));
        driver = driver.RunGenerators(compilation);

        driver = driver.RunGenerators(withTwin);
        var result = driver.GetRunResult().Results.Single();

        Assert.Null(result.Exception);
        var names = result.GeneratedSources.Select(static s => s.HintName).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}

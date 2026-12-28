#nullable enable
using System.Reflection;
using System.Runtime.Loader;
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// The managed IR route in the generated managed versions (<see cref="IrManagedMethodBodies"/>): which methods take it,
/// that a whole generation is the one of the syntax route, and the values the generated copies compute.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrManagedRouteTests(ITestOutputHelper output)
{
    private static IrManagedRouteComparison Compare(string name) =>
        IrManagedRouteComparer.Compare(IrTestCases.Compile(IrManagedInputs.Cases), IrManagedInputs.Method(name));

    // mutant: ManagedCSharpTranspiler.GenerateCopy never asks IrManagedMethodBodies
    [Theory]
    [InlineData("ManagedDivideParameters")]
    [InlineData("ManagedRemainderParameters")]
    [InlineData("ManagedDivideParenthesized")]
    [InlineData("ManagedDivideKeywordParameter")]
    [InlineData("ManagedDivideExpressionBodied")]
    [InlineData("ManagedDivideLocal")]
    [InlineData("ManagedDivideConditionalDirective")]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_DivisionWithTheRequest_IsWrittenFromTheIr(string name)
    {
        var comparison = Compare(name);

        Assert.True(comparison.UsedIr, comparison.Ir);
        Assert.Null(comparison.Difference);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KeptDirective_StaysOnTheSyntaxRoute()
    {
        var comparison = Compare("ManagedDividePragma");

        Assert.False(comparison.UsedIr);
        Assert.Equal(comparison.Legacy, comparison.Ir);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusManagedVersions_DifferOnlyInTheListedKinds()
    {
        var results = new ConcurrentBag<(IrCorpusMethod Method, IrManagedRouteComparison Comparison)>();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is { } symbol && GpuExecutionSpace.IsGpuFunction(symbol) &&
                        declaration.HasBody() && !GenericDefinitions.IsLeftOut(symbol, compilation) &&
                        !symbol.HasAttribute(KnownAttributes.GpuKernel) &&
                        MethodEmissionPlan.Create(declaration, model, isKernel: false).IsInManagedIrPopulation)
                    {
                        results.Add((IrCoverageInputs.Locate(tree, symbol),
                            IrManagedRouteComparer.Compare(compilation, symbol)));
                    }
                }
            }
        }, everyKernelFile: true);

        var fromIr = results.Where(static result => result.Comparison.UsedIr).ToArray();
        output.WriteLine($"{fromIr.Length} of {results.Count} managed versions are written from the IR");
        Assert.NotEmpty(fromIr);
        Assert.Empty(fromIr
            .Where(static result => result.Comparison.Difference is not null)
            .Select(static result => $"{result.Method}: {result.Comparison.Difference}\n{result.Comparison.Ir}"));
        Assert.Empty(results
            .Where(static result => !result.Comparison.UsedIr && result.Comparison.Legacy != result.Comparison.Ir)
            .Select(static result => result.Method.ToString()));
    }

    // The project asks through the feature that CuriusIrManaged sets; the copies then run with the values of C#, and
    // with the values of the GPU where .NET throws (the minimum divided by -1)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_GeneratedDivisions_GiveTheDefinedValues()
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview).WithFeatures(
            [new KeyValuePair<string, string>(IrRouteSwitch.ManagedFeature, "")]);
        Compilation compilation = IrTestCases.Compile(IrManagedInputs.Cases);
        foreach (var tree in compilation.SyntaxTrees)
        {
            compilation = compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(tree.GetRoot(), options));
        }

        compilation = compilation.WithOptions(((CSharpCompilationOptions)compilation.Options)
            .WithOutputKind(OutputKind.DynamicallyLinkedLibrary));
        var writes = new IrWriteCounter();
        Compilation generated;
        using (IrBodyProbe.Observe(writes))
        {
            (_, generated, _) = GeneratorTestRunner.RunGenerator(compilation, "Cpu", parseOptions: options);
        }

        Assert.True(writes.Count > 0, "No managed version was written from the IR.");
        using var image = new MemoryStream();
        var emitted = generated.Emit(image);
        Assert.True(emitted.Success,
            string.Join("\n", emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
        image.Position = 0;
        var context = new AssemblyLoadContext("IrManagedRoute", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(image);
            Assert.Equal(-3, Invoke(assembly, "ManagedDivideParameters", 7, -2));
            Assert.Equal(-3, Invoke(assembly, "ManagedDivideParameters", -7, 2));
            Assert.Equal(int.MinValue, Invoke(assembly, "ManagedDivideParameters", int.MinValue, -1));
            Assert.Equal(1, Invoke(assembly, "ManagedRemainderParameters", 7, -2));
            Assert.Equal(-1, Invoke(assembly, "ManagedRemainderParameters", -7, 2));
            Assert.Equal(0, Invoke(assembly, "ManagedRemainderParameters", int.MinValue, -1));
            Assert.Equal(int.MinValue, Invoke(assembly, "ManagedDivideLocal", int.MinValue, -1));
        }
        finally
        {
            context.Unload();
        }
    }

    private static object? Invoke(Assembly assembly, string name, int x, int y)
    {
#pragma warning disable RS0030 // Reflection to call an assembly that the test compiled at run time
        var copy = assembly.GetType(IrManagedInputs.Type, throwOnError: true)
            ?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Single(method => method.Name.StartsWith(CuriusInternalNames.ManagedVersion.MethodPrefix,
                                  StringComparison.Ordinal) &&
                              method.Name.EndsWith(name, StringComparison.Ordinal));
        Assert.NotNull(copy);
        return copy.Invoke(null, [x, y]);
#pragma warning restore RS0030
    }
}

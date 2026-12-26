using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// The stack check of a recursive function asks for the largest frame below it. The .NET JIT inlines hot functions, which
/// puts several frames into one, so the managed copy of a function with a large frame is written as <c>NoInlining</c>.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedLargeFrameGeneratorTests
{
    private const string NoInlining =
        "global::System.Runtime.CompilerServices.MethodImpl(" +
        "global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)";

    private static SyntaxNode Generate()
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
                ("cases.cs", RoslynTestUtility.ReadTestCase("Generators/ManagedLargeFrameCases.cs")))
            .WithAssemblyName("ManagedLargeFrameTest");
        var result = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu"))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _)
            .GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var source = result.GeneratedSources
            .Single(static s => s.HintName == "ManagedLargeFrameCase__Functions.DeviceStateMachines.g.cs");
        return CSharpSyntaxTree.ParseText(source.SourceText).GetRoot();
    }

    private static bool IsNotInlined(SyntaxList<AttributeListSyntax> lists)
    {
        var attributes = lists.SelectMany(static l => l.Attributes)
            .Where(static a => a.ArgumentList is not null)
            .Select(static a => a.WithoutTrivia().ToString())
            .Where(static a => a.Contains("MethodImpl", StringComparison.Ordinal))
            .ToList();
        // Two MethodImpl attributes on one function do not compile
        Assert.True(attributes.Count <= 1, string.Join(", ", attributes));
        return attributes.Contains(NoInlining, StringComparer.Ordinal);
    }

    // CallsLarge has a small frame, but its copy calls the copy of Large, which the original would not
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Large", true)]
    [InlineData("CallsLarge", false)]
    [InlineData("Recursive", false)]
    public void ManagedVersion_FrameOfTheFunction_DecidesWhetherItIsInlined(string function, bool expected)
    {
        var name = CuriusInternalNames.ManagedVersion.MethodPrefix + "ManagedLargeFrameCase__Functions__" + function;

        var copy = Generate().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == name);

        Assert.Equal(expected, IsNotInlined(copy.AttributeLists));
    }

    // The MethodImpl that the user wrote gives way, since a function has only one
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LargeLocal", true)]
    [InlineData("SmallLocal", false)]
    public void ManagedVersion_FrameOfALocalFunction_DecidesWhetherItIsInlined(string function, bool expected)
    {
        var copy = Generate().DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Single(f => f.Identifier.ValueText == function);

        Assert.Equal(expected, IsNotInlined(copy.AttributeLists));
    }
}

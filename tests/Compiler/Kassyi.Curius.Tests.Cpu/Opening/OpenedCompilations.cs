#nullable enable
using Kassyi.Curius.Compiler.Opening;

namespace Kassyi.Curius.Tests.Cpu.Opening;

/// <summary>Compilations of a test case that ask for the opening, as a project does through its parse options.</summary>
internal static class OpenedCompilations
{
    /// <summary>The parse options with the switch on.</summary>
    public static CSharpParseOptions Options { get; } = new CSharpParseOptions(LanguageVersion.Preview)
        .WithFeatures([new KeyValuePair<string, string>(DeconstructionScope.Feature, "")]);

    /// <summary>The compilation of the source text <paramref name="source"/> with the switch on.</summary>
    public static Compilation Create(string source) =>
        TurnOn(RoslynTestUtility.CreateCompilationAt("Kernels.cu.cs", source));

    /// <summary><paramref name="compilation"/> with the switch on for every tree.</summary>
    public static Compilation TurnOn(Compilation compilation)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            compilation = compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(tree.GetRoot(), Options));
        }

        return compilation;
    }

    /// <summary>The method of <paramref name="compilation"/> that is named <paramref name="name"/>.</summary>
    public static MethodDeclarationSyntax GetMethod(Compilation compilation, string name) =>
        compilation.SyntaxTrees
            .SelectMany(static tree => tree.GetRoot().DescendantNodes())
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);

    /// <summary>The opened form of the method that is named <paramref name="name"/>.</summary>
    public static MethodDeclarationSyntax Open(Compilation compilation, string name)
    {
        var method = GetMethod(compilation, name);
        return OpenedSources.Map(method, compilation.GetSemanticModel(method.SyntaxTree)).Node;
    }
}

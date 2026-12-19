#nullable enable
using System.Collections.Generic;
using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The size at which a construction of a generic struct counts as endless (CURI0126): the nesting that nvcc instantiates
/// in a C++ template by default, and a number of types that doubling reaches after 16 turns.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ConstructionLimitTests
{
    // Kept inline: two one-line structs that the test constructs itself
    private const string Source = """
        public struct Layer<T> { public T Inner; }
        public struct Pair<T, U> { public T First; public U Second; }
        """;

    // mutant: MaxNesting is 199 (the first case is reached) or 201 (the second is not)
    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    [Scenario(TestScenario.Boundary)]
    public void IsReached_NestedTypeArguments_EndsPast200(int nesting, bool expected)
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var layer = compilation.GetTypeByMetadataName("Layer`1");
        Assert.NotNull(layer);
        ITypeSymbol type = compilation.GetSpecialType(SpecialType.System_Int32);
        for (var i = 0; i < nesting; i++)
        {
            type = layer.Construct(type);
        }

        Assert.Equal(expected, IsReached(type));
    }

    // Each turn doubles the types: 65,535 of them, then 131,071
    // mutant: MaxParts is 32,768 (the first case is reached) or 262,144 (the second is not)
    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    [Scenario(TestScenario.Boundary)]
    public void IsReached_DoubledTypeArguments_EndsPast65536Types(int turns, bool expected)
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var pair = compilation.GetTypeByMetadataName("Pair`2");
        Assert.NotNull(pair);
        ITypeSymbol type = compilation.GetSpecialType(SpecialType.System_Int32);
        for (var i = 0; i < turns; i++)
        {
            type = pair.Construct(type, type);
        }

        Assert.Equal(expected, IsReached(type));
    }

    private static bool IsReached(ITypeSymbol type) =>
        ConstructionLimit.IsReached((INamedTypeSymbol)type, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default));
}

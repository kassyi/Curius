using Kassyi.Curius.Compiler.Helpers;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// The hash code of constructed types that differ only in the order of their nesting (<c>ConstructedSymbolComparer</c>).
/// </summary>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ConstructedSymbolComparerTests
{
    private const int Depth = 8;

    // Every row of Depth types made of two definitions, around int
    private static INamedTypeSymbol[] NestInEveryOrder(Compilation compilation)
    {
        var first = compilation.GetTypeByMetadataName("GenericClass`1");
        var second = compilation.GetTypeByMetadataName("GenericWithoutMemory`1");
        Assert.NotNull(first);
        Assert.NotNull(second);
        var types = new INamedTypeSymbol[1 << Depth];
        for (var order = 0; order < types.Length; order++)
        {
            var type = compilation.GetSpecialType(SpecialType.System_Int32);
            for (var level = 0; level < Depth; level++)
            {
                type = ((order >> level) & 1) == 0 ? first.Construct(type) : second.Construct(type);
            }

            types[order] = type;
        }

        return types;
    }

    // mutant: ConstructedSymbolComparer.cs:Mix `=> hash + next` (9 hash codes for 256 types)
    // mutant: ConstructedSymbolComparer.cs:Combine without the arguments (2 hash codes)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetHashCode_OfTypesNestedInAnotherOrder_Differs()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/SourceStructs_Plain.cs"));
        var comparer = ConstructedSymbolComparer.Instance;

        var types = NestInEveryOrder(compilation);
        var again = NestInEveryOrder(compilation);

        Assert.Equal(types.Length, new HashSet<ISymbol>(types, comparer).Count);
        // A few equal hash codes are chance
        Assert.True(types.Select(comparer.GetHashCode).Distinct().Count() > types.Length * 9 / 10);
        for (var i = 0; i < types.Length; i++)
        {
            Assert.NotSame(types[i], again[i]);
            Assert.True(comparer.Equals(types[i], again[i]));
            Assert.Equal(comparer.GetHashCode(types[i]), comparer.GetHashCode(again[i]));
        }
    }
}

#nullable enable
using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// <see cref="StructTypeExpansion"/>: which generic struct definitions name constructions of themselves that never end,
/// and the member that names the next one.
/// </summary>
[Category(TestCategory.Compiler)]
public class StructTypeExpansionTests
{
    private const string Namespace = "Kassyi.Curius.Tests.TestCases.Diagnostics.";

    private static readonly Compilation s_compilation =
        RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase("Diagnostics/GenericMemberExpansion.cu.cs"));

    private static INamedTypeSymbol Definition(string metadataName) =>
        s_compilation.GetTypeByMetadataName(Namespace + metadataName) ??
        throw new InvalidOperationException($"The test case has no type {metadataName}");

    // The members and the types that name a larger construction of their struct, or none that ends it: the same shapes as
    // the diagnostics test, one definition each
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ShapeBox`1", null)]
    [InlineData("FinitePropertyOfSelf`1", null)]
    [InlineData("FiniteConstantArgument`1", null)]
    [InlineData("FiniteSwap`2", null)]
    [InlineData("FiniteUnusedArgument`1", null)]
    [InlineData("FinitePointer`1", null)]
    [InlineData("FiniteStatic`1", null)]
    [InlineData("FiniteNonGrowingArgument", null)]
    [InlineData("FiniteLateDead`1", null)]
    [InlineData("FiniteArrayOfOtherStruct`1", null)]
    [InlineData("FiniteMemoryOfConstant`1", null)]
    [InlineData("HoldsEndless", null)]
    [InlineData("EndlessDelegate`1", null)]
    [InlineData("EndlessArray`1", "Next")]
    [InlineData("EndlessMemory`1", "Next")]
    [InlineData("EndlessReadOnlyMemory`1", "Next")]
    [InlineData("EndlessJagged`1", "Next")]
    [InlineData("EndlessMutualFirst`1", "Next")]
    [InlineData("EndlessMutualSecond`1", "Next")]
    [InlineData("EndlessTwoArguments`2", "Next")]
    [InlineData("EndlessSwapGrow`2", "Next")]
    [InlineData("EndlessContainer`1+Inner", "Next")]
    [InlineData("EndlessPointer`1", "Next")]
    [InlineData("EndlessProperty`1", "Up")]
    [InlineData("EndlessIndexerType`1", "this[]")]
    [InlineData("EndlessIndexerArgument`1", "i")]
    [InlineData("EndlessThroughOtherStruct`1", "Next")]
    [InlineData("EndlessTuple`1", "Next")]
    [InlineData("EndlessNullableArray`1", "Next")]
    [InlineData("EndlessUnaligned`1", "Next")]
    public void FindMember_EachShape_NamesTheMemberOrNull(string metadataName, string? member)
    {
        // mutant: the walk takes a BCL struct (Memory<T>) as one that holds nothing of its type arguments
        // mutant: the edge of a type parameter that is passed on as it is counts as expansive
        var definition = Definition(metadataName);

        Assert.Equal(member, StructTypeExpansion.FindMember(definition)?.Name);
        Assert.Equal(member is not null, StructTypeExpansion.IsEndless(definition));
    }

    // A type argument that no member of its struct uses may still name a larger construction without end: the walks that
    // follow every type argument cannot stop on the definition alone
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("FiniteUnusedArgument`1")]
    [InlineData("EndlessDelegate`1")]
    public void IsEndlessThroughTypeArguments_UnusedTypeArgument_IsTrue(string metadataName)
    {
        var definition = Definition(metadataName);

        Assert.False(StructTypeExpansion.IsEndless(definition));
        Assert.True(StructTypeExpansion.IsEndlessThroughTypeArguments(definition));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("FiniteSwap`2")]
    [InlineData("FiniteStatic`1")]
    public void IsEndlessThroughTypeArguments_FiniteDefinition_IsFalse(string metadataName) =>
        Assert.False(StructTypeExpansion.IsEndlessThroughTypeArguments(Definition(metadataName)));

    // There<T> names the same There<Pair<int>> whatever its T is: the way back grows, but no type parameter goes there
    // mutant: Cycles.Contains without After
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NamesEndlessThroughInterfaces_ConstantOnTheWayThere_IsFalse()
    {
        var compilation = RoslynTestUtility.CreateCompilation("""
            interface INames<T>;
            struct Pair<T>;
            struct There<T> : INames<Back<int>>;
            struct Back<T> : INames<There<Pair<T>>>;
            """);

        foreach (var name in (string[])["There`1", "Back`1"])
        {
            var definition = compilation.GetTypeByMetadataName(name);
            Assert.NotNull(definition);
            Assert.False(StructTypeExpansion.NamesEndlessThroughInterfaces(definition));
        }
    }

    // A chain of definitions, each of which names a larger construction of the next. Only the one whose end leads back is
    // endless. The length is far beyond what a search for each edge can do
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("int", false)]
    [InlineData("Level0<Pair<T>>", true)]
    public void NamesEndlessThroughInterfaces_LongChain_AnswersForEachDefinition(string end, bool isEndless)
    {
        // mutant: Cycles.Contains without Before
        const int Length = 300;
        var source = new System.Text.StringBuilder("interface INames<T>; struct Pair<T>;\n");
        for (var i = 0; i < Length; i++)
        {
            var next = i + 1 < Length ? $"Level{i + 1}<Pair<T>>" : end;
            source.Append($"struct Level{i}<T> : INames<{next}>;\n");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());

        for (var i = 0; i < Length; i++)
        {
            var definition = compilation.GetTypeByMetadataName($"Level{i}`1");
            Assert.NotNull(definition);
            Assert.Equal(isEndless, StructTypeExpansion.NamesEndlessThroughInterfaces(definition));
        }
    }
}

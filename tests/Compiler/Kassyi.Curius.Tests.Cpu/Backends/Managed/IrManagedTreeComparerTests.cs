#nullable enable
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// <see cref="IrManagedTreeComparer"/> on pairs of one method as the syntax route and the IR writer write it: the
/// normalizations it lists, and the differences it does not let pass.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrManagedTreeComparerTests
{
    private const string Cases = "Ir/IrManagedTreeComparerCases.cs";
    private const string Type = "IrManagedCases.IrManagedTreeComparerCases";

    [Theory]
    [InlineData("ExpressionBody", "ExpressionBody:1")]
    [InlineData("VoidExpressionBody", "ExpressionBody:1")]
    [InlineData("Declarators", "Declarators:2")]
    [InlineData("KeywordType", "TypeSpelling:1")]
    [InlineData("NullableType", "TypeSpelling:1")]
    [InlineData("NativeInteger", "TypeSpelling:1")]
    [InlineData("VerbatimIdentifier", "")]
    [InlineData("Comment", "")]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_EquivalentPairs_AreEqualWithTheListedKind(string pair, string listed)
    {
        var comparison = ComparePair(pair);

        Assert.Null(comparison.Unlisted);
        Assert.True(comparison.IsEqual);
        Assert.Equal(listed, string.Join(",", comparison.Listed));
    }

    [Theory]
    [InlineData("OtherVariable", "IdentifierToken 'x' vs 'y'")]
    [InlineData("LiteralText", "NumericLiteralToken '1L' vs '1l'")]
    [InlineData("HexLiteral", "NumericLiteralToken '0x10' vs '16'")]
    [InlineData("Parentheses", "ParenthesizedExpression vs IdentifierName")]
    [InlineData("MissingElse", "IfStatement")]
    [InlineData("Braces", "Block vs ReturnStatement")]
    [InlineData("ThrowExpressionBody", "ArrowExpressionClause vs Block")]
    [InlineData("SignatureType", "QualifiedName vs PredefinedType")]
    [Scenario(TestScenario.SadPath)]
    public void Compare_DifferentPairs_AreUnlisted(string pair, string described)
    {
        var comparison = ComparePair(pair);

        Assert.False(comparison.IsEqual);
        Assert.Contains(described, comparison.Unlisted, StringComparison.Ordinal);
    }

    // The two methods of a pair under one name, so that only what the pair is about differs
    private static IrManagedTreeComparison ComparePair(string pair)
    {
        var compilation = IrTestCases.Compile(Cases);
        return IrManagedTreeComparer.Compare(Declaration(compilation, pair + "Legacy"),
            Declaration(compilation, pair + "Ir"), compilation);
    }

    private static MethodDeclarationSyntax Declaration(Compilation compilation, string name) =>
        IrCppRouteComparer.Declaration(compilation, IrTestCases.FindMethod(compilation, Type, name)).Declaration
            .WithIdentifier(SyntaxFactory.Identifier("M"));
}

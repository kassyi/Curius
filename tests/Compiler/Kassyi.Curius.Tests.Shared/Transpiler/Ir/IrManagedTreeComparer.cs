#nullable enable
using Kassyi.Curius.Compiler.Extensions;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Compares a method written by the syntax route with the same method written by the IR managed writer, as syntax
/// trees: whitespace and comments are ignored, identifiers are compared by their value (<c>@x</c> is <c>x</c>),
/// literals by their text and every node kind by itself. Before the comparison, a closed list of normalizations, each
/// equal by the C# specification, is applied to the body of the syntax route's method only (never to the IR method,
/// never to the signature); each one that changed something is a listed kind with its count.
/// </summary>
internal static class IrManagedTreeComparer
{
    /// <summary>The syntax route keeps <c>=&gt; e;</c>, the IR writes <c>{ return e; }</c>.</summary>
    public const string ExpressionBody = "ExpressionBody";

    /// <summary>The syntax route keeps <c>T a = x, b = a;</c>, the IR writes one declaration per local.</summary>
    public const string Declarators = "Declarators";

    /// <summary>
    /// The syntax route writes <c>global::System.Int32</c>, <c>global::System.Nullable&lt;T&gt;</c> or <c>nint</c> as
    /// the user named the type, the IR writes <c>int</c>, <c>T?</c> or <c>global::System.IntPtr</c>.
    /// </summary>
    public const string TypeSpelling = "TypeSpelling";

    /// <summary>
    /// Compares <paramref name="legacy"/> (the syntax route) with <paramref name="ir"/> (the IR writer). The keyword
    /// names of <c>TypeSpelling</c> are the special types of <paramref name="compilation"/>.
    /// </summary>
    public static IrManagedTreeComparison Compare(MethodDeclarationSyntax legacy, MethodDeclarationSyntax ir,
        Compilation compilation)
    {
        var normalizer = new LegacyNormalizer(KeywordNames(compilation));
        var normalized = Normalize(legacy, normalizer, out var expressionBodies);

        var listed = ImmutableArray.CreateBuilder<IrManagedDifference>();
        AddIfAny(listed, ExpressionBody, expressionBodies);
        AddIfAny(listed, Declarators, normalizer.Declarators);
        AddIfAny(listed, TypeSpelling, normalizer.TypeSpellings);

        var left = normalized.NormalizeWhitespace();
        var right = ir.NormalizeWhitespace();
        string? unlisted = null;
        if (!SyntaxFactory.AreEquivalent(left, right, topLevel: false))
        {
            unlisted = FirstDifference(left, right, []) ?? "a difference the walk did not find";
        }
        else if (!Directives(normalized).SequenceEqual(Directives(ir)))
        {
            unlisted = "Directives: " + string.Join(" ", Directives(normalized)) + " vs " +
                       string.Join(" ", Directives(ir));
        }

        return new IrManagedTreeComparison(listed.ToImmutable(), unlisted);
    }

    /// <summary>
    /// The names of the special types that C# writes as a keyword (<c>Int32</c> -> <c>int</c>), without <c>void</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, SyntaxKind> KeywordNames(Compilation compilation)
    {
        var names = new Dictionary<string, SyntaxKind>(StringComparer.Ordinal);
        for (var type = SpecialType.System_Object; type <= SpecialType.System_String; type++)
        {
            if (type != SpecialType.System_Void && type.GetCsharpKeyword() is { } keyword)
            {
                names.Add(compilation.GetSpecialType(type).Name, SyntaxFacts.GetKeywordKind(keyword));
            }
        }

        return names;
    }

    private static void AddIfAny(ImmutableArray<IrManagedDifference>.Builder listed, string kind, int count)
    {
        if (count > 0)
        {
            listed.Add(new IrManagedDifference(kind, count));
        }
    }

    // The body normalized by the rewriter, then an expression body (not a throw) written as a block
    private static MethodDeclarationSyntax Normalize(MethodDeclarationSyntax legacy, LegacyNormalizer normalizer,
        out int expressionBodies)
    {
        expressionBodies = 0;
        if (legacy.Body is { } body)
        {
            return legacy.WithBody((BlockSyntax)normalizer.Visit(body));
        }

        if (legacy.ExpressionBody is not { } arrow)
        {
            return legacy;
        }

        var rewritten = (ArrowExpressionClauseSyntax)normalizer.Visit(arrow);
        if (rewritten.Expression is ThrowExpressionSyntax)
        {
            return legacy.WithExpressionBody(rewritten);
        }

        expressionBodies = 1;
        var returnsVoid = legacy.ReturnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };
        StatementSyntax statement = returnsVoid
            ? SyntaxFactory.ExpressionStatement(rewritten.Expression)
            : SyntaxFactory.ReturnStatement(rewritten.Expression);
        return legacy.WithExpressionBody(null).WithSemicolonToken(default).WithBody(SyntaxFactory.Block(statement));
    }

    private static string[] Directives(MethodDeclarationSyntax method) =>
        method.GetBodyNode() is { } body
            ? [.. body.DescendantTrivia().Where(static trivia => trivia.IsDirective)
                .Select(static trivia => trivia.Kind().ToString())]
            : [];

    // The path of node kinds to the first position where the two trees differ, and what differs there; null when the
    // walk finds none
    private static string? FirstDifference(SyntaxNodeOrToken left, SyntaxNodeOrToken right, List<string> path)
    {
        if (left.Kind() != right.Kind())
        {
            return At(path, $"{left.Kind()} vs {right.Kind()}");
        }

        if (left.IsToken)
        {
            var leftToken = left.AsToken();
            var rightToken = right.AsToken();
            // An identifier by its value (@x is x), any other token by its text (1L is not 1l)
            var (leftText, rightText) = leftToken.IsKind(SyntaxKind.IdentifierToken)
                ? (leftToken.ValueText, rightToken.ValueText)
                : (leftToken.Text, rightToken.Text);
            return leftText == rightText ? null : At(path, $"{left.Kind()} '{leftText}' vs '{rightText}'");
        }

        var leftChildren = left.ChildNodesAndTokens();
        var rightChildren = right.ChildNodesAndTokens();
        path.Add(left.Kind().ToString());
        for (var i = 0; i < Math.Min(leftChildren.Count, rightChildren.Count); i++)
        {
            if (FirstDifference(leftChildren[i], rightChildren[i], path) is { } difference)
            {
                return difference;
            }
        }

        var counts = leftChildren.Count == rightChildren.Count
            ? null
            : At(path, $"{leftChildren.Count} children vs {rightChildren.Count}");
        path.RemoveAt(path.Count - 1);
        return counts;
    }

    private static string At(List<string> path, string what) => string.Join("/", path) + ": " + what;

    // Applies the normalizations of TypeSpelling and Declarators to a body and counts them
    private sealed class LegacyNormalizer(IReadOnlyDictionary<string, SyntaxKind> keywordNames) : CSharpSyntaxRewriter
    {
        private static readonly TypeSyntax s_intPtr = SyntaxFactory.ParseTypeName("global::System.IntPtr");
        private static readonly TypeSyntax s_uintPtr = SyntaxFactory.ParseTypeName("global::System.UIntPtr");

        public int Declarators { get; private set; }

        public int TypeSpellings { get; private set; }

        // T a = x, b = a;  ->  T a = x; T b = a;  (same modifiers), n - 1 per statement
        public override SyntaxNode? VisitBlock(BlockSyntax node)
        {
            var block = (BlockSyntax)(base.VisitBlock(node) ?? node);
            var statements = new List<StatementSyntax>();
            foreach (var statement in block.Statements)
            {
                if (statement is LocalDeclarationStatementSyntax { Declaration.Variables.Count: >= 2 } local)
                {
                    Declarators += local.Declaration.Variables.Count - 1;
                    statements.AddRange(local.Declaration.Variables.Select(variable =>
                        local.WithDeclaration(local.Declaration.WithVariables(
                            SyntaxFactory.SingletonSeparatedList(variable)))));
                    continue;
                }

                statements.Add(statement);
            }

            return block.WithStatements(SyntaxFactory.List(statements));
        }

        // global::System.Int32 -> int, global::System.Nullable<T> -> T?
        public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
        {
            var visited = base.VisitQualifiedName(node);
            if (visited is not QualifiedNameSyntax
                {
                    Left: AliasQualifiedNameSyntax
                    {
                        Alias.Identifier.RawKind: (int)SyntaxKind.GlobalKeyword,
                        Name.Identifier.ValueText: "System"
                    }
                } qualified)
            {
                return visited;
            }

            switch (qualified.Right)
            {
                case IdentifierNameSyntax { Identifier.ValueText: var name }
                    when keywordNames.TryGetValue(name, out var keyword):
                    TypeSpellings++;
                    return SyntaxFactory.PredefinedType(SyntaxFactory.Token(keyword));
                case GenericNameSyntax { Identifier.ValueText: "Nullable", TypeArgumentList.Arguments: [var argument] }:
                    TypeSpellings++;
                    return SyntaxFactory.NullableType(argument);
                default:
                    return visited;
            }
        }

        // nint -> global::System.IntPtr, nuint -> global::System.UIntPtr, where the name is a type
        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if ((node.IsNint || node.IsNuint) && IsTypePosition(node))
            {
                TypeSpellings++;
                return node.IsNint ? s_intPtr : s_uintPtr;
            }

            return base.VisitIdentifierName(node);
        }

        private static bool IsTypePosition(IdentifierNameSyntax node) => node.Parent switch
        {
            VariableDeclarationSyntax declaration => declaration.Type == node,
            ParameterSyntax parameter => parameter.Type == node,
            CastExpressionSyntax cast => cast.Type == node,
            LocalFunctionStatementSyntax function => function.ReturnType == node,
            TypeArgumentListSyntax or ArrayTypeSyntax or NullableTypeSyntax or PointerTypeSyntax or RefTypeSyntax =>
                true,
            _ => false
        };
    }
}

/// <summary>The result of <see cref="IrManagedTreeComparer.Compare"/>.</summary>
/// <param name="Listed">The normalizations that changed the syntax route's method, with their counts.</param>
/// <param name="Unlisted">
/// The first difference left after the normalizations (the path of node kinds and what differs), or
/// <see langword="null"/> when the trees are equal.
/// </param>
internal sealed record IrManagedTreeComparison(ImmutableArray<IrManagedDifference> Listed, string? Unlisted)
{
    /// <summary>Whether the trees are equal after the listed normalizations.</summary>
    public bool IsEqual => Unlisted is null;
}

/// <summary>A normalization that changed the syntax route's method, and how many times.</summary>
/// <param name="Kind">The kind (<see cref="IrManagedTreeComparer.ExpressionBody"/>, ...).</param>
/// <param name="Count">How many times it applied.</param>
internal readonly record struct IrManagedDifference(string Kind, int Count)
{
    /// <summary><c>Kind:Count</c>.</summary>
    public override string ToString() => Kind + ":" + Count;
}

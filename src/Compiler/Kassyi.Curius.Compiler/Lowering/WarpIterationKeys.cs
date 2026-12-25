namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The iteration keys of a warp collective of the CPU paths in a lowered body: the pass counters of the loops around it,
/// numbered by <see cref="WarpIterationKeyInserter"/>, carried on the call as an annotation until the state
/// machine lowering or the stack emitter writes them.
/// </summary>
internal static class WarpIterationKeys
{
    /// <summary>
    /// Annotation kind on a collective, or on a call of a device function that reaches one: the numbers of the counters of
    /// the loops around it, outermost first, separated by commas (empty when no loop is around it).
    /// </summary>
    public const string AnnotationKind = "CuriusWarpIterationKeys";

    /// <summary>
    /// The number of keys that a call whose loops are not counted gives, instead of its counters: one more than the
    /// preludes keep (<c>__curius_warp_unknown_depth</c>).
    /// </summary>
    public const int UnknownDepth = 17;

    private const string UnknownAnnotationKind = "CuriusWarpUnknownIteration";

    /// <summary>
    /// Marks <paramref name="call"/>, a call in a local function or a lambda, as one whose loops are not counted.
    /// </summary>
    public static InvocationExpressionSyntax AnnotateUnknown(InvocationExpressionSyntax call) =>
        call.WithAdditionalAnnotations(new SyntaxAnnotation(UnknownAnnotationKind));

    /// <summary>Whether <paramref name="call"/> is one whose loops are not counted.</summary>
    public static bool IsUnknown(InvocationExpressionSyntax call) => call.HasAnnotations(UnknownAnnotationKind);

    /// <summary>Marks <paramref name="call"/> with <paramref name="counters"/>, outermost first.</summary>
    public static InvocationExpressionSyntax Annotate(InvocationExpressionSyntax call, ImmutableArray<int> counters) =>
        call.WithAdditionalAnnotations(new SyntaxAnnotation(AnnotationKind, string.Join(",", counters)));

    /// <summary>
    /// Whether <paramref name="call"/> is marked, and the numbers of the counters of the loops around it, outermost first.
    /// </summary>
    public static bool TryGet(InvocationExpressionSyntax call, out ImmutableArray<int> counters)
    {
        foreach (var annotation in call.GetAnnotations(AnnotationKind))
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            var data = annotation.Data ?? string.Empty;
            if (data.Length > 0)
            {
                foreach (var part in data.Split(','))
                {
                    builder.Add(int.Parse(part, CultureInfo.InvariantCulture));
                }
            }

            counters = builder.ToImmutable();
            return true;
        }

        counters = ImmutableArray<int>.Empty;
        return false;
    }

    /// <summary>The name of the counter <paramref name="counter"/>.</summary>
    public static string GetName(int counter) =>
        CuriusInternalNames.Lowering.IterationCounterPrefix + counter.ToString(CultureInfo.InvariantCulture);

    // ulong <counter> = 0;
    public static StatementSyntax DeclareCounter(int counter) =>
        SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ULongKeyword)),
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(GetName(counter)))
                        .WithInitializer(SyntaxFactory.EqualsValueClause(
                            SyntaxFactory.LiteralExpression(
                                SyntaxKind.NumericLiteralExpression,
                                SyntaxFactory.Literal(0)))))
            )
        ).NormalizeWhitespace();

    // <counter> = 0;
    public static StatementSyntax Reset(int counter) =>
        SyntaxFactory.ExpressionStatement(
            SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                SyntaxFactory.IdentifierName(GetName(counter)),
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(0))));

    // ++<counter>;
    public static StatementSyntax Advance(int counter) =>
        SyntaxFactory.ExpressionStatement(
            SyntaxFactory.PrefixUnaryExpression(
                SyntaxKind.PreIncrementExpression,
                SyntaxFactory.IdentifierName(GetName(counter))));
}

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The first statement of the managed copy of a function that can call itself (<see cref="Analysis.RecursionCycles"/>):
/// <c>global::Kassyi.Curius.Core.ManagedGpuContext.__curius_ensure_stack("&lt;name&gt;", "&lt;place&gt;");</c>, which fails
/// with <see cref="InsufficientExecutionStackException"/> where C# would end the process with a stack overflow.
/// </summary>
internal static class ManagedStackCheck
{
    public const string MethodImplName = "global::System.Runtime.CompilerServices.MethodImpl";

    public const string NoInlining = "global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining";

    /// <summary>
    /// Adds the check to the start of <paramref name="method"/>, whose expression body becomes a block.
    /// <paramref name="memberName"/> is the name the user wrote, and <paramref name="reserveBytes"/> the stack that the
    /// function uses until the next check when that is large (<see cref="Analysis.RecursionStackReserve"/>).
    /// </summary>
    public static MethodDeclarationSyntax Add(MethodDeclarationSyntax method, string memberName, string place,
        long reserveBytes)
    {
        var body = WithCheck(Create(memberName, place, reserveBytes), method.Body, method.ExpressionBody,
            IsVoid(method.ReturnType));
        return method.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
    }

    /// <summary>Adds the check to the start of <paramref name="function"/>, whose expression body becomes a block.</summary>
    public static LocalFunctionStatementSyntax Add(LocalFunctionStatementSyntax function, string memberName,
        string place, long reserveBytes)
    {
        var body = WithCheck(Create(memberName, place, reserveBytes), function.Body, function.ExpressionBody,
            IsVoid(function.ReturnType));
        return function.WithExpressionBody(null).WithSemicolonToken(default).WithBody(body);
    }

    /// <summary>
    /// Keeps the .NET JIT from inlining <paramref name="function"/>, whose large frame would then be a part of the frame
    /// of its caller (<see cref="Analysis.RecursionCycles.LocalFunctionKeepsOwnManagedFrame"/>). A <c>MethodImpl</c> of
    /// the user makes room, since a function has one.
    /// </summary>
    public static LocalFunctionStatementSyntax KeepOwnFrame(LocalFunctionStatementSyntax function)
    {
        var lists = SyntaxFactory.List<AttributeListSyntax>();
        foreach (var list in function.AttributeLists)
        {
            var kept = list.Attributes;
            for (var i = kept.Count - 1; i >= 0; i--)
            {
                if (GetLastName(kept[i].Name) is "MethodImpl" or "MethodImplAttribute")
                {
                    kept = kept.RemoveAt(i);
                }
            }

            if (kept.Count > 0)
            {
                lists = lists.Add(list.WithAttributes(kept));
            }
        }

        var attribute = SyntaxFactory.Attribute(SyntaxFactory.ParseName(MethodImplName))
            .AddArgumentListArguments(SyntaxFactory.AttributeArgument(SyntaxFactory.ParseExpression(NoInlining)));
        return function.WithAttributeLists(lists.Insert(0,
            SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(attribute))));
    }

    private static string GetLastName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => ""
    };

    private static bool IsVoid(TypeSyntax type) =>
        type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };

    // { <check> <statements> } or { <check> <expression>; } / { <check> return <expression>; }
    private static BlockSyntax WithCheck(StatementSyntax check, BlockSyntax? body, ArrowExpressionClauseSyntax? arrow,
        bool returnsVoid)
    {
        if (body is not null)
        {
            return body.WithStatements(body.Statements.Insert(0, check));
        }

        var expression = arrow?.Expression ??
                         throw new InvalidOperationException("A function that can call itself has no body.");
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax throwExpression => SyntaxFactory.ThrowStatement(throwExpression.Expression),
            _ when returnsVoid => SyntaxFactory.ExpressionStatement(expression),
            _ => SyntaxFactory.ReturnStatement(expression)
        };
        return SyntaxFactory.Block(check, statement);
    }

    // global::Kassyi.Curius.Core.ManagedGpuContext.__curius_ensure_stack("<name>", "<place>");
    // with <reserveBytes>L as a third argument when it is not 0
    private static StatementSyntax Create(string memberName, string place, long reserveBytes)
    {
        var arguments = SyntaxFactory.SeparatedList(
        [
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(memberName))),
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(place)))
        ]);
        if (reserveBytes > 0)
        {
            arguments = arguments.Add(SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(
                SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(reserveBytes))));
        }

        return SyntaxFactory.ExpressionStatement(
            SyntaxFactory.InvocationExpression(
                ManagedNames.CreateMemberAccess(CuriusInternalNames.Prelude.EnsureStack),
                SyntaxFactory.ArgumentList(arguments)
            )
        );
    }
}

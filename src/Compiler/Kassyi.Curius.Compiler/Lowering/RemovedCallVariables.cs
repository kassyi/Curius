namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Keeps the variables that the arguments of a removed call declare (<c>Log(TryGet(out int z))</c>,
/// <c>Log(o is int y ? y : 0)</c>) and that code after the call uses: C# removes the call (<see cref="RemovedCalls"/>)
/// but not the variables, whose scope is the statement list around it.
/// </summary>
/// <remarks>
/// [WHY] The variables of the arguments are unassigned after the call, as in C#, so their declarations have no value.
/// Those of the receiver of <c>?.</c> (<c>Find(out int z)?.Log()</c>) are different: C# removes the receiver too, but
/// lets the code after it read them, and they are zero there (<see cref="IsReadable"/>). A variable that only removed
/// calls name is not declared: its type need not exist on the device (<c>out string s</c>), and a local that nothing
/// uses is CS0168 in the generated file.
/// </remarks>
internal static class RemovedCallVariables
{
    /// <summary>
    /// The variables that <paramref name="statement"/>, a statement of a list, leaves to the code around it when it is
    /// a removed call, labeled or not; empty for any other statement, and for an embedded one, whose variables end with
    /// it.
    /// </summary>
    public static ImmutableArray<SingleVariableDesignationSyntax> Find(StatementSyntax statement, SemanticModel model)
    {
        var outermost = statement;
        while (outermost.Parent is LabeledStatementSyntax label)
        {
            outermost = label;
        }

        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        // The sections of a switch share one scope
        var scope = outermost.Parent is SwitchSectionSyntax section ? section.Parent : outermost.Parent as BlockSyntax;
        return scope != null &&
               statement is ExpressionStatementSyntax { Expression: var call } &&
               RemovedCalls.IsRemovedCall(call, model)
            ? FindUsed(call, scope, model)
            : ImmutableArray<SingleVariableDesignationSyntax>.Empty;
    }

    /// <summary>
    /// The variables that the removed initializers and incrementors of <paramref name="loop"/> leave to the loop: those
    /// of an initializer to all of it, those of an incrementor to the other incrementors.
    /// </summary>
    public static ImmutableArray<SingleVariableDesignationSyntax> FindInLoopLists(ForStatementSyntax loop,
        SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<SingleVariableDesignationSyntax>();
        AddFrom(loop.Initializers);
        AddFrom(loop.Incrementors);
        return found.ToImmutable();

        void AddFrom(SeparatedSyntaxList<ExpressionSyntax> expressions)
        {
            foreach (var expression in expressions)
            {
                if (RemovedCalls.IsRemovedCall(expression, model))
                {
                    found.AddRange(FindUsed(expression, loop, model));
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="statements"/>, each visited by <paramref name="rewriter"/>, with the declarations of the
    /// variables of a removed call after it, or <see langword="null"/> when there is none to declare.
    /// </summary>
    public static SyntaxList<StatementSyntax>? TryVisit(SyntaxList<StatementSyntax> statements,
        CSharpSyntaxRewriter rewriter, SemanticModel model)
    {
        if (!statements
                .AsStackEnumerable()
                .Any(model, static (statement, m) => !Find(statement, m).IsEmpty))
        {
            return null;
        }

        var visited = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count + 1);
        foreach (var statement in statements)
        {
            if (rewriter.Visit(statement) is StatementSyntax rewritten)
            {
                visited.Add(rewritten);
            }

            visited.AddRange(Declare(statement, model));
        }

        return SyntaxFactory.List(visited);
    }

    /// <summary>
    /// <c>&lt;type&gt; &lt;name&gt;;</c> for each variable that <paramref name="statement"/> leaves
    /// (<see cref="Find"/>), with the value <c>default(&lt;type&gt;)</c> for one that can be read
    /// (<see cref="IsReadable"/>).
    /// </summary>
    public static ImmutableArray<StatementSyntax> Declare(StatementSyntax statement, SemanticModel model) =>
        Declare(Find(statement, model), statement, model);

    /// <summary>
    /// <c>&lt;type&gt; &lt;name&gt;;</c>, or <c>&lt;type&gt; &lt;name&gt; = default(&lt;type&gt;);</c>, for each of
    /// <paramref name="variables"/>, with the original spans of <paramref name="origin"/> and of the variable, through
    /// which the passes after it find the symbol and its type.
    /// </summary>
    public static ImmutableArray<StatementSyntax> Declare(ImmutableArray<SingleVariableDesignationSyntax> variables,
        StatementSyntax origin, SemanticModel model)
    {
        var declarations = ImmutableArray.CreateBuilder<StatementSyntax>(variables.Length);
        foreach (var variable in variables)
        {
            var type = GetLocal(variable, model).Type
                .ToCsharpTypeSyntax()
                .WithSpilledTypeSpanFrom(variable, model.Compilation);
            var declarator = SyntaxFactory.VariableDeclarator(variable.Identifier.WithoutTrivia());
            if (IsReadable(variable, model))
            {
                declarator = declarator.WithInitializer(SyntaxFactory.EqualsValueClause(
                    SyntaxFactory.DefaultExpression(type).WithSpilledTypeSpanFrom(variable, model.Compilation)));
            }

            declarator = declarator.WithOriginalSpanFrom(variable);
            declarations.Add(
                SyntaxFactory.LocalDeclarationStatement(
                    SyntaxFactory.VariableDeclaration(type, SyntaxFactory.SingletonSeparatedList(declarator))
                ).NormalizeWhitespace()
                .WithOriginalSpanFrom(origin)
            );
        }

        return declarations.ToImmutable();
    }

    /// <summary>
    /// Whether C# lets the code after the removed call around <paramref name="variable"/> read it before assigning it:
    /// it is declared in the receiver of a <c>?.</c>, which C# takes as evaluated when it checks assignments.
    /// </summary>
    public static bool IsReadable(SingleVariableDesignationSyntax variable, SemanticModel model)
    {
        SyntaxNode node = variable;
        while (node.Parent is { } parent and not StatementSyntax)
        {
            if (parent is ConditionalAccessExpressionSyntax access &&
                access.Expression == node &&
                RemovedCalls.IsRemovedCall(access, model))
            {
                return true;
            }

            node = parent;
        }

        return false;
    }

    /// <summary>The local that <paramref name="variable"/> declares.</summary>
    /// <exception cref="InvalidOperationException">The semantic model does not know the variable.</exception>
    public static ILocalSymbol GetLocal(SingleVariableDesignationSyntax variable, SemanticModel model) =>
        model.GetDeclaredSymbol<ILocalSymbol>(variable) ?? throw new InvalidOperationException(
            $"The variable '{variable}' of a removed call could not be resolved from the semantic model.");

    // The variables that call declares, those of its lambdas left out, and that code of scope that runs names
    private static ImmutableArray<SingleVariableDesignationSyntax> FindUsed(ExpressionSyntax call, SyntaxNode scope,
        SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<SingleVariableDesignationSyntax>();
        foreach (var node in call.DescendantNodes(static n => n is not AnonymousFunctionExpressionSyntax))
        {
            if (node is SingleVariableDesignationSyntax variable && IsUsed(variable, scope, model))
            {
                found.Add(variable);
            }
        }

        return found.ToImmutable();
    }

    // By symbol: a member or another local of the same name is no use of the variable, and declaring it beside that
    // local can be CS0136. A name that resolves to nothing (a copy without its original span) counts as a use
    private static bool IsUsed(SingleVariableDesignationSyntax variable, SyntaxNode scope, SemanticModel model)
    {
        var local = GetLocal(variable, model);
        foreach (var node in RemovedCalls.DescendantNodesThatRun(scope, model))
        {
            if (node is IdentifierNameSyntax name &&
                name.Identifier.ValueText == local.Name &&
                (model.GetSymbol(name) is not { } symbol || SymbolEqualityComparer.Default.Equals(symbol, local)))
            {
                return true;
            }
        }

        return false;
    }
}

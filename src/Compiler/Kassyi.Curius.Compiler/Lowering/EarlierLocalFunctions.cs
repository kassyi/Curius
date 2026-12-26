namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The local functions of a statement list that a statement up to a <c>using</c> declaration calls, directly or
/// through another one, whether the call can run or not.
/// </summary>
/// <remarks>
/// [WHY] <see cref="UsingDeclarationScopes"/> puts these functions in front of the <c>using</c> statement, where none
/// of them may read the resource, and CURI0003 refuses the ones that do
/// (<see cref="Transpiler.Helpers.Locals.JumpedOverDeclarations.HasUndeclarableCapture"/>). Both ask this class: a
/// function that only one of them counted would read a resource that nothing assigned. The initializer of the
/// declaration itself counts, and so does a function behind a label.
/// <para>
/// [WHY] Functions are compared by declaration, not by name: a type, a parameter or a local of another function may
/// share the name.
/// </para>
/// </remarks>
internal static class EarlierLocalFunctions
{
    /// <summary>The local functions that <paramref name="statements"/> declares, also behind labels.</summary>
    public static Dictionary<DeclarationKey, LocalFunctionStatementSyntax> FindFunctions(
        SyntaxList<StatementSyntax> statements, SemanticModel? model)
    {
        var functions = new Dictionary<DeclarationKey, LocalFunctionStatementSyntax>();
        foreach (var statement in statements)
        {
            if (StateMachineLocalFunctions.GetMoved(statement) is { } function)
            {
                functions[LoweringIdentity.ForDeclaration(function, model)] = function;
            }
        }

        return functions;
    }

    /// <summary>
    /// The keys that the statements up to <paramref name="statements"/>[<paramref name="index"/>] reference, with those
    /// of the functions they call. The body of a function runs only where it is called, so its declaration references
    /// nothing.
    /// </summary>
    /// <param name="functions">The local functions of the list (<see cref="FindFunctions"/>).</param>
    /// <param name="statements">The statement list.</param>
    /// <param name="index">The last statement to read.</param>
    /// <param name="model">The semantic model of the tree of the list.</param>
    /// <param name="last">
    /// The last declarator to read of the declaration at <paramref name="index"/>, or <see langword="null"/> to read
    /// the whole statement.
    /// </param>
    public static HashSet<DeclarationKey> FindCalled(
        Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions,
        SyntaxList<StatementSyntax> statements,
        int index,
        SemanticModel? model,
        VariableDeclaratorSyntax? last = null)
    {
        var called = new HashSet<DeclarationKey>();
        if (functions.Count == 0)
        {
            return called;
        }

        for (var k = 0; k <= index; k++)
        {
            if (k == index && last?.Parent is VariableDeclarationSyntax declaration)
            {
                foreach (var variable in declaration.Variables)
                {
                    called.UnionWith(StateMachineLocalFunctions.FindReferences(variable, model));
                    if (variable == last)
                    {
                        break;
                    }
                }
            }
            else if (StateMachineLocalFunctions.GetMoved(statements[k]) is null)
            {
                called.UnionWith(StateMachineLocalFunctions.FindReferences(statements[k], model));
            }
        }

        int count;
        do
        {
            count = called.Count;
            foreach (var function in functions)
            {
                if (called.Contains(function.Key))
                {
                    called.UnionWith(StateMachineLocalFunctions.FindReferences(function.Value, model));
                }
            }
        }
        while (called.Count != count);

        return called;
    }

    /// <summary>
    /// Whether a function that is called before <paramref name="resource"/>, a variable of
    /// <paramref name="declaration"/>, has its value reads it: a statement above the declaration, the initializer of
    /// the variable or that of an earlier one calls the function.
    /// </summary>
    /// <remarks>
    /// [WHY] The initializer of a later variable may read an earlier one, itself or through a function, as C# has
    /// assigned it by then: <c>using T a = e, b = F(a);</c>. The outputs write such a function between the two.
    /// </remarks>
    public static bool ReadResource(LocalDeclarationStatementSyntax declaration, VariableDeclaratorSyntax resource,
        SemanticModel model)
    {
        StatementSyntax statement = declaration;
        while (statement.Parent is LabeledStatementSyntax labeled)
        {
            statement = labeled;
        }

        if (statement.Parent is not BlockSyntax { Statements: var statements })
        {
            return false;
        }

        var functions = FindFunctions(statements, model);
        var called = FindCalled(functions, statements, statements.IndexOf(statement), model, resource);
        return IsRead(functions, called, resource, model);
    }

    /// <summary>
    /// Whether a function that <paramref name="statements"/> up to the <c>using</c> declaration
    /// <paramref name="declaration"/> at <paramref name="index"/> call reads one of its variables. For a declaration
    /// that is not refused (<see cref="ReadResource"/>), it is a call in the initializer of a later variable.
    /// </summary>
    public static bool ReadAnyResource(SyntaxList<StatementSyntax> statements, int index,
        LocalDeclarationStatementSyntax declaration, SemanticModel? model)
    {
        var functions = FindFunctions(statements, model);
        var called = FindCalled(functions, statements, index, model);
        foreach (var variable in declaration.Declaration.Variables)
        {
            if (IsRead(functions, called, variable, model))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the body of a called function names the variable
    private static bool IsRead(Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions,
        HashSet<DeclarationKey> called, VariableDeclaratorSyntax variable, SemanticModel? model)
    {
        var key = LoweringIdentity.ForDeclaration(variable, model);
        foreach (var function in functions)
        {
            if (called.Contains(function.Key) &&
                StateMachineLocalFunctions.FindReferences(function.Value, model).Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The statement behind the labels of <paramref name="statement"/>.</summary>
    public static StatementSyntax Unlabel(StatementSyntax statement)
    {
        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        return statement;
    }
}

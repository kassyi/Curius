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
    public static HashSet<DeclarationKey> FindCalled(
        Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions,
        SyntaxList<StatementSyntax> statements,
        int index,
        SemanticModel? model)
    {
        var called = new HashSet<DeclarationKey>();
        if (functions.Count == 0)
        {
            return called;
        }

        for (var k = 0; k <= index; k++)
        {
            if (StateMachineLocalFunctions.GetMoved(statements[k]) is null)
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
    /// Whether a function that a statement up to <paramref name="declaration"/> calls reads
    /// <paramref name="resource"/>, one of its variables.
    /// </summary>
    /// <remarks>
    /// [WHY] The initializer of a later variable of the declaration may read an earlier one itself, as C# has assigned
    /// it by then: <c>using T a = e, b = F(a);</c>. Only the body of a called function counts.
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
        var called = FindCalled(functions, statements, statements.IndexOf(statement), model);
        var key = LoweringIdentity.ForDeclaration(resource, model);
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

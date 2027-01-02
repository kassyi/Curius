namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The <c>ref</c> locals and by-reference parameters that a ref assignment inside an expression binds to another
/// variable (<c>r.X = (r = ref p).X + 1</c>).
/// </summary>
/// <remarks>
/// <para>
/// Using a ref variable as a location reads its binding, and <c>r = ref p</c> writes it. <see cref="ExpressionEffects"/>
/// and the effects of the IR record both under the symbol of the ref variable; what the variable refers to is
/// <see cref="VariableSet.Memory"/>.
/// </para>
/// <para>
/// [WHY] A binding that changes only in statements of its own (<c>r = ref p;</c>, an incrementor of a <c>for</c>) has no
/// operand next to it that could see the change, so it is not recorded, and such a variable stays free of effects.
/// </para>
/// <para>
/// Computed once per member declaration; the cache holds spans for the reason that <see cref="AliasedVariables"/> gives.
/// </para>
/// </remarks>
internal static class RefBindings
{
    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<TextSpan>> s_rebound = new();
    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<string>> s_reboundNames = new();

    /// <summary>
    /// Whether <paramref name="variable"/> is a ref local or by-reference parameter that an expression of its member
    /// binds to another variable.
    /// </summary>
    public static bool IsReboundInExpression(ISymbol variable, Compilation compilation) =>
        IsRefVariable(variable) &&
        variable.DeclaringSyntaxReferences is [var reference, ..] &&
        compilation.ContainsSyntaxTree(reference.SyntaxTree) &&
        // The receiver parameter of an extension block stands in no member: any member of the block may bind it
        (AliasedVariables.GetOutermostMember(reference.GetSyntax()) is not { } member ||
         s_rebound.GetValue(member, m => Collect(m, compilation)).Contains(reference.Span));

    /// <summary>
    /// Whether <paramref name="variable"/> is a ref local or by-reference parameter: a set of effects names one only for
    /// its binding.
    /// </summary>
    public static bool IsRefVariable(object variable) =>
        variable is ILocalSymbol { IsRef: true } or IParameterSymbol { RefKind: not RefKind.None };

    /// <summary>
    /// Whether <paramref name="parameter"/> is a by-reference parameter that its member binds to another variable, in a
    /// statement or inside an expression (<c>x = ref y;</c>): from there on, a use of it is a use of a variable that is
    /// not the one the caller passed.
    /// </summary>
    /// <remarks>
    /// Read from the syntax alone, by name, so that the operations of a control flow graph, which have no semantic
    /// model, get the same answer. Only the body that declares the parameter can bind it, not a local function or lambda
    /// inside (CS1628), whose own variables may have the same name. A by-reference parameter without syntax counts as
    /// bound.
    /// </remarks>
    public static bool IsRebound(IParameterSymbol parameter)
    {
        if (parameter.RefKind == RefKind.None || parameter.IsThis)
        {
            return false;
        }

        // The defining part of a partial method has no body
        parameter = parameter.OriginalDefinition;
        if (parameter.ContainingSymbol is IMethodSymbol { PartialImplementationPart: { } implementation } &&
            parameter.Ordinal < implementation.Parameters.Length)
        {
            parameter = implementation.Parameters[parameter.Ordinal];
        }

        // The method, accessor, local function or lambda that declares the parameter, around its parameter list
        return parameter.DeclaringSyntaxReferences is not [var reference, ..] ||
               reference.GetSyntax() is not ParameterSyntax declaration ||
               (declaration.Parent is LambdaExpressionSyntax ? declaration.Parent : declaration.Parent?.Parent)
               is not { } owner ||
               s_reboundNames.GetValue(owner, static o => CollectNames(o)).Contains(parameter.Name);
    }

    /// <summary>
    /// Whether an argument of <paramref name="access"/> binds a ref variable that its receiver uses to another variable
    /// (<c>r[(r = ref p).X]</c>): C# finds the receiver first, so it is still the variable bound before.
    /// </summary>
    public static bool IsReceiverRebound(ElementAccessExpressionSyntax access, SemanticModel model)
    {
        // Only a ref assignment written in the arguments can bind the variable: no call can bind it from outside
        if (!access.ArgumentList.DescendantNodes()
                .AsStackEnumerable()
                .Any(static node => node is AssignmentExpressionSyntax { Right: RefExpressionSyntax }))
        {
            return false;
        }

        var receiver = ExpressionEffects.OfLocation(access.Expression, model);
        return access.ArgumentList.Arguments
            .AsStackEnumerable()
            .Any((receiver, model), static (argument, s) =>
                s.receiver.IsReboundBy(ExpressionEffects.Of(argument.Expression, s.model))
            );
    }

    /// <summary>
    /// Whether the target or the value of <paramref name="assignment"/> holds a ref assignment
    /// (<c>r.P = (r = ref p).X + 1</c>, <c>(r = ref p).P = r.X + 1</c>), so that the order of the two decides which
    /// variable the other one uses. Not for a ref assignment itself (<c>r = ref p</c>).
    /// </summary>
    public static bool HoldsRefAssignment(AssignmentExpressionSyntax assignment) =>
        assignment.Right is not RefExpressionSyntax &&
        assignment.DescendantNodes()
            .AsStackEnumerable()
            .Any(static node => node is AssignmentExpressionSyntax { Right: RefExpressionSyntax });

    /// <summary>
    /// Whether <paramref name="variable"/>, a ref variable or the ref assignment that yields one, refers to a variable
    /// that C# does not let it write (<c>ref readonly</c>, <c>in</c>).
    /// </summary>
    public static bool IsReadOnlyReference(ExpressionSyntax variable, SemanticModel model)
    {
        var name = variable.UnwrapParentheses() is AssignmentExpressionSyntax { Right: RefExpressionSyntax } binding
            ? binding.Left
            : variable;
        return model.GetSymbol(name.UnwrapParentheses()) is
            ILocalSymbol { RefKind: RefKind.RefReadOnly } or
            IParameterSymbol { RefKind: RefKind.In or RefKind.RefReadOnlyParameter };
    }

    /// <summary>
    /// Whether nothing reads the value of <paramref name="assignment"/>: a statement, or an initializer or incrementor
    /// of a <c>for</c>.
    /// </summary>
    public static bool IsStatement(AssignmentExpressionSyntax assignment) =>
        assignment.Parent is ExpressionStatementSyntax ||
        (assignment.Parent is ForStatementSyntax loop && loop.Condition != assignment);

    // The names that a ref assignment in owner binds, without those in the functions inside it
    private static HashSet<string> CollectNames(SyntaxNode owner)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in owner.DescendantNodes(inner =>
                     inner == owner || inner is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (node is AssignmentExpressionSyntax { Right: RefExpressionSyntax } assignment &&
                assignment.Left.UnwrapParentheses() is IdentifierNameSyntax target)
            {
                names.Add(target.Identifier.ValueText);
            }
        }

        return names;
    }

    private static HashSet<TextSpan> Collect(SyntaxNode member, Compilation compilation)
    {
        var model = compilation.GetCachedSemanticModel(member.SyntaxTree);
        var rebound = new HashSet<TextSpan>();
        foreach (var node in member.DescendantNodesAndSelf())
        {
            if (node is AssignmentExpressionSyntax { Right: RefExpressionSyntax } assignment &&
                !IsStatement(assignment) &&
                model.GetSymbolInfo(assignment.Left.UnwrapParentheses()).Symbol is { } variable &&
                IsRefVariable(variable) &&
                variable.DeclaringSyntaxReferences is [var reference, ..])
            {
                rebound.Add(reference.Span);
            }
        }

        return rebound;
    }
}

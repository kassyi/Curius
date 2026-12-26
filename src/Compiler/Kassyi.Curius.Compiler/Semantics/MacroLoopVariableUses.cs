namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>What a node of a loop macro body does with the loop variable.</summary>
internal enum MacroLoopVariableUse
{
    /// <summary>Nothing, or it reads the value.</summary>
    Read,

    /// <summary>
    /// An assignment, a step, or an argument with <c>ref</c> or <c>out</c>, which the analyzer rejects.
    /// </summary>
    Write,

    /// <summary>The address (<c>&amp;i</c>) or an argument with <c>in</c>, which the analyzer rejects.</summary>
    Address,

    /// <summary>
    /// A reference that needs a variable of the iteration: the receiver of an extension member that takes it by
    /// reference (<c>i.Inc()</c>), an argument of an <c>in</c> parameter without a keyword, or
    /// <c>ref int r = ref i</c>.
    /// </summary>
    Reference
}

/// <summary>
/// How the body of <c>Gpu.ForUnroll</c> and <c>Gpu.GridStrideLoop</c> uses its loop variable. The analyzer
/// (<c>MacroLoopBodyChecks</c>) and the three writers of an unrolled loop ask here, so that they agree on which body
/// needs a variable.
/// </summary>
/// <remarks>
/// In C# the loop variable is a parameter of the lambda: a variable of one iteration. An unrolled loop writes the
/// constant index or its own counter in its place, which has no address or must not change.
/// </remarks>
internal static class MacroLoopVariableUses
{
    /// <summary>What <paramref name="node"/> itself, not a node below it, does with the loop variable.</summary>
    public static MacroLoopVariableUse Classify(SyntaxNode node, SemanticModel model, ISymbol loopVariable) =>
        node switch
        {
            AssignmentExpressionSyntax assignment when IsVariable(assignment.Left, model, loopVariable) =>
                MacroLoopVariableUse.Write,
            PrefixUnaryExpressionSyntax prefix when IsVariable(prefix.Operand, model, loopVariable) =>
                prefix.Kind() switch
                {
                    SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression =>
                        MacroLoopVariableUse.Write,
                    SyntaxKind.AddressOfExpression => MacroLoopVariableUse.Address,
                    _ => MacroLoopVariableUse.Read
                },
            PostfixUnaryExpressionSyntax postfix
                when postfix.IsKind(SyntaxKind.PostIncrementExpression, SyntaxKind.PostDecrementExpression) &&
                     IsVariable(postfix.Operand, model, loopVariable) => MacroLoopVariableUse.Write,
            ArgumentSyntax argument when IsVariable(argument.Expression, model, loopVariable) =>
                ClassifyArgument(argument, model),
            RefExpressionSyntax reference when IsVariable(reference.Expression, model, loopVariable) =>
                MacroLoopVariableUse.Reference,
            MemberAccessExpressionSyntax member
                when IsVariable(member.Expression, model, loopVariable) &&
                     ExtensionBlocks.GetReceiverRefKind(model.GetSymbol(member)) != RefKind.None =>
                MacroLoopVariableUse.Reference,
            _ => MacroLoopVariableUse.Read
        };

    /// <summary>
    /// Whether <paramref name="body"/> takes a reference to its loop variable, so that each iteration needs a variable
    /// that holds the index. Without a semantic model nothing can be told, and the answer is <see langword="false"/>.
    /// </summary>
    public static bool NeedsVariable(LambdaExpressionSyntax body, ParameterSyntax loopParameter, SemanticModel? model)
    {
        if (model?.GetDeclaredSymbol<IParameterSymbol>(loopParameter)?.OriginalDefinition is not { } loopVariable)
        {
            return false;
        }

        foreach (var node in body.Body.DescendantNodesAndSelf())
        {
            if (Classify(node, model, loopVariable) == MacroLoopVariableUse.Reference)
            {
                return true;
            }
        }

        return false;
    }

    private static MacroLoopVariableUse ClassifyArgument(ArgumentSyntax argument, SemanticModel model) =>
        argument.RefKindKeyword.Kind() switch
        {
            SyntaxKind.RefKeyword or SyntaxKind.OutKeyword => MacroLoopVariableUse.Write,
            SyntaxKind.InKeyword => MacroLoopVariableUse.Address,
            _ => TakesByReference(argument, model) ? MacroLoopVariableUse.Reference : MacroLoopVariableUse.Read
        };

    // An argument without a keyword of an in or ref readonly parameter. A conversion passes a temporary instead
    private static bool TakesByReference(ArgumentSyntax argument, SemanticModel model) =>
        argument.Parent is ArgumentListSyntax { Parent: { } call } list &&
        model.GetSymbol(call) is IMethodSymbol method &&
        method.FindParameter(list.Arguments, list.Arguments.IndexOf(argument)) is
            { RefKind: RefKind.In or RefKind.RefReadOnlyParameter, Type.SpecialType: SpecialType.System_Int32 };

    // The loop variable, possibly in parentheses or among the targets of a deconstruction
    private static bool IsVariable(ExpressionSyntax expression, SemanticModel model, ISymbol loopVariable) =>
        expression switch
        {
            IdentifierNameSyntax name => model.GetSymbol(name)?.OriginalDefinition.IsEqualTo(loopVariable) == true,
            ParenthesizedExpressionSyntax parenthesized => IsVariable(parenthesized.Expression, model, loopVariable),
            TupleExpressionSyntax { Parent: AssignmentExpressionSyntax or ArgumentSyntax } tuple => tuple.Arguments
                .AsStackEnumerable()
                .Any(
                    (model, loopVariable),
                    static (argument, state) => IsVariable(argument.Expression, state.model, state.loopVariable)
                ),
            _ => false
        };
}

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The split points of a body with a <c>using</c> that the state machine cannot run in the C# order: those that an
/// operand of the same statement comes before, in a statement that the split pass of the IR left
/// (<see cref="IrSplitLoweringPass"/>).
/// </summary>
/// <remarks>
/// [WHY] The syntax passes move such a split in front of the statement and leave the operands before it behind, so the
/// value is wrong without a diagnostic (#3182). In the initializers and the scope of a <c>using</c> they count as not
/// split (<see cref="LoweredStateMachine.UnsplitPoints"/>): the kernel runs on stacks, or is reported (CURI0062) when it
/// asks for the state machine. The same statement without a <c>using</c> is not covered here.
/// </remarks>
internal static class UsingOperandOrder
{
    /// <summary>Finds the split points in <paramref name="rewritten"/>, the output of the split pass of the IR.</summary>
    public static ImmutableArray<InvocationExpressionSyntax> FindUnordered(BlockSyntax rewritten, SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        foreach (var node in rewritten.DescendantNodes(static node =>
                     node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (node is InvocationExpressionSyntax split && BarrierHelper.IsPhaseBarrier(split) &&
                FindHoistedPart(split) is { } part && HasOperandBefore(part, split, model))
            {
                found.Add(split);
            }
        }

        return found.ToImmutable();
    }

    /// <summary>
    /// Whether a split point of <paramref name="statement"/>, or something after it, reads a pattern variable that the
    /// statement declares: the variable stays in the expression, and the state after the split does not have it. Of an
    /// <c>if</c>, only the condition is asked.
    /// </summary>
    public static bool ReadsPatternVariableAtSplit(StatementSyntax statement)
    {
        var variables = new HashSet<string>(StringComparer.Ordinal);
        var isAfterSplit = false;
        foreach (var node in (statement is IfStatementSyntax @if ? @if.Condition : (SyntaxNode)statement)
                 .DescendantNodesAndSelf(static node =>
                     node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            switch (node)
            {
                case SingleVariableDesignationSyntax
                {
                    Parent: not DeclarationExpressionSyntax
                } variable:
                    variables.Add(variable.Identifier.ValueText);
                    break;
                case InvocationExpressionSyntax call when BarrierHelper.IsPhaseBarrier(call):
                    isAfterSplit = true;
                    break;
                case IdentifierNameSyntax name when isAfterSplit && variables.Contains(name.Identifier.ValueText):
                    return true;
            }
        }

        return false;
    }

    // The part of the statement of split that a syntax pass moves the split in front of: one initializer of a using,
    // whose variables become statements of their own (UsingDeclaratorSplitter), or the whole expression or declaration.
    // Null when the IR wrote the statement, or when no using is around it
    private static SyntaxNode? FindHoistedPart(InvocationExpressionSyntax split)
    {
        SyntaxNode part = split;
        VariableDeclaratorSyntax? declarator = null;
        while (part.Parent is not (null or StatementSyntax))
        {
            part = part.Parent;
            declarator = part as VariableDeclaratorSyntax ?? declarator;
        }

        if (part.Parent is not StatementSyntax statement ||
            statement.HasAnnotations(LoweringAnnotations.IrLoweredAnnotationKind))
        {
            return null;
        }

        if (statement is UsingStatementSyntax || UsingTranspiler.IsUsingDeclaration(statement))
        {
            return declarator ?? part;
        }

        return IsInUsingScope(statement) ? part : null;
    }

    private static bool IsInUsingScope(StatementSyntax statement)
    {
        for (SyntaxNode node = statement; node.Parent is { } parent; node = parent)
        {
            if (parent is UsingStatementSyntax ||
                (parent is BlockSyntax block && block.Statements
                    .AsStackEnumerable()
                    .Any(node, static (other, inner) =>
                        other.SpanStart < inner.SpanStart &&
                        UsingTranspiler.IsUsingDeclaration(EarlierLocalFunctions.Unlabel(other)))))
            {
                return true;
            }
        }

        return false;
    }

    // Whether part evaluates something before split whose value or effect the split can change. The arguments of the
    // split itself move with it
    private static bool HasOperandBefore(SyntaxNode part, InvocationExpressionSyntax split, SemanticModel model)
    {
        foreach (var node in part.DescendantNodesAndSelf())
        {
            if (node == split)
            {
                return false;
            }

            if (!node.Span.Contains(split.Span) && IsOperand(node, model))
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] Every expression that reads or runs something holds one of these; a name that is not listed as fixed counts
    private static bool IsOperand(SyntaxNode node, SemanticModel model) => node switch
    {
        InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ThisExpressionSyntax => true,
        IdentifierNameSyntax { IsVar: true } => false,
        // new T { Name = <split> }, F(name: <split>)
        IdentifierNameSyntax
        {
            Parent: NameColonSyntax or AssignmentExpressionSyntax
            {
                Parent: InitializerExpressionSyntax { RawKind: (int)SyntaxKind.ObjectInitializerExpression }
            }
        } => false,
        IdentifierNameSyntax name => model.GetSymbol(name) switch
        {
            IMethodSymbol or ITypeSymbol or INamespaceSymbol => false,
            IFieldSymbol { IsConst: true } or ILocalSymbol { IsConst: true } => false,
            // name = <split>: C# does not read a variable that it assigns
            ILocalSymbol or IParameterSymbol => name.Parent is not AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleAssignmentExpression
            } assignment || assignment.Left != name,
            _ => true
        },
        _ => false
    };
}

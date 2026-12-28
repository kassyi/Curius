using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Whether the operands a plan evaluates into temporaries can be copied out of their statement as
/// <c>var t = &lt;operand&gt;;</c>, which the C# of the managed path compiles: the operand needs a type of its own,
/// and the overflow context of a <c>checked(...)</c> or <c>unchecked(...)</c> around it would not come with it.
/// </summary>
internal static class IrOperandCopies
{
    /// <summary>
    /// Why an operand <paramref name="steps"/> evaluate into a temporary cannot be copied out;
    /// <see cref="IrSpillApplySkip.None"/> when each one can.
    /// </summary>
    /// <param name="steps">The steps of a plan.</param>
    /// <param name="root">The root of the tree of the method in the compilation.</param>
    /// <param name="semanticModel">A semantic model of that tree.</param>
    public static IrSpillApplySkip Check(ImmutableArray<IrSpillStep> steps, SyntaxNode root,
        SemanticModel semanticModel)
    {
        // [WHY] All the steps are looked at together: the operands of checked(a[i] += Wait()) have no arithmetic, but
        // the step that stores the result does, and it is a statement of its own only when they are copied out
        var readsOverflowContext = steps
            .AsStackEnumerable()
            .Any(root, static (step, root) =>
                SyntaxOf(step, root) is var syntax && IsInOverflowContext(syntax) && ReadsOverflowContext(syntax));
        foreach (var step in steps)
        {
            var skip = step switch
            {
                IrSpillValue or IrSpillCheck or IrSpillReference => Check(
                    SyntaxOf(step, root),
                    step is IrSpillValue,
                    readsOverflowContext,
                    semanticModel
                ),
                IrSpillConditional conditional => CheckBranches(conditional, root, semanticModel),
                _ => IrSpillApplySkip.None
            };
            if (skip != IrSpillApplySkip.None)
            {
                return skip;
            }
        }

        return IrSpillApplySkip.None;
    }

    private static IrSpillApplySkip CheckBranches(IrSpillConditional conditional, SyntaxNode root,
        SemanticModel semanticModel)
    {
        foreach (var branch in conditional.Branches)
        {
            var skip = Check(branch, root, semanticModel);
            if (skip != IrSpillApplySkip.None)
            {
                return skip;
            }
        }

        return IrSpillApplySkip.None;
    }

    // An implicit conversion has the span of its operand, whose own type is what var gives the temporary; the
    // location of a check has the type of its element
    private static IrSpillApplySkip Check(SyntaxNode syntax, bool needsType, bool readsOverflowContext,
        SemanticModel semanticModel)
    {
        if (syntax is not ExpressionSyntax expression ||
            (needsType && semanticModel.GetTypeInfo(expression).Type is null))
        {
            return IrSpillApplySkip.NoNaturalType;
        }

        return readsOverflowContext && IsInOverflowContext(expression)
            ? IrSpillApplySkip.OverflowContextOperand
            : IrSpillApplySkip.None;
    }

    private static bool IsInOverflowContext(SyntaxNode syntax) =>
        syntax.Ancestors().AsStackEnumerable().Any(static node => node is CheckedExpressionSyntax);

    private static SyntaxNode SyntaxOf(IrSpillStep step, SyntaxNode root) =>
        root.FindNode(step.Node.Source.Span, getInnermostNodeForTie: true);

    // [WHY] A copy leaves the checked(...) around it behind, which changes only arithmetic and casts. What is listed
    // has neither (a callee has a context of its own); every other form counts as arithmetic
    private static bool ReadsOverflowContext(SyntaxNode syntax) => syntax switch
    {
        IdentifierNameSyntax or LiteralExpressionSyntax or PredefinedTypeSyntax => false,
        ParenthesizedExpressionSyntax parenthesized => ReadsOverflowContext(parenthesized.Expression),
        MemberAccessExpressionSyntax member => ReadsOverflowContext(member.Expression),
        AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment =>
            ReadsOverflowContext(assignment.Left) || ReadsOverflowContext(assignment.Right),
        InvocationExpressionSyntax call =>
            ReadsOverflowContext(call.Expression) ||
            call.ArgumentList.Arguments
                .AsStackEnumerable()
                .Any(static argument => ReadsOverflowContext(argument.Expression)),
        _ => true
    };
}

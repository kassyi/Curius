namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Finds the operand of a lowered expression that corresponds to an operand the semantic model found in the original
/// expression. The semantic model knows only the original tree, while the CPU state machine writes a lowered tree
/// whose operands were rewritten (a call that suspends is read from a context temporary, a local from the context
/// struct); an emitter that writes the original operand would write the names the lowering replaced.
/// </summary>
internal static class LoweredOperands
{
    /// <summary>
    /// The node of <paramref name="lowered"/> that sits where <paramref name="operand"/> sits in
    /// <paramref name="original"/>, or <paramref name="operand"/> itself when the two trees do not have the same shape
    /// there (or are the same tree).
    /// </summary>
    public static ExpressionSyntax? Counterpart(ExpressionSyntax? operand, SyntaxNode original, SyntaxNode lowered)
    {
        if (operand == null || ReferenceEquals(original, lowered) || operand.SyntaxTree != original.SyntaxTree ||
            !original.FullSpan.Contains(operand.FullSpan))
        {
            return operand;
        }

        // The semantic model gives the expression inside the parentheses of an operand, while the lowering replaces the
        // operand as a whole, parentheses included, ((A + 1) * B with the call A that suspends): the operand is the
        // outermost of those parentheses. checked(...) and unchecked(...) have no operation of their own either
        SyntaxNode target = operand;
        while (target.Parent is ParenthesizedExpressionSyntax or CheckedExpressionSyntax && target.Parent != original)
        {
            target = target.Parent;
        }

        // The child indices from the original down to the operand: the depth is counted first, and the indices are
        // written from the operand up, so that the path is already in the order from the original
        var depth = 0;
        for (SyntaxNode? current = target; current != null && current != original; current = current.Parent)
        {
            depth++;
        }

        var path = new int[depth];
        var position = depth;
        for (SyntaxNode? current = target; current != null && current != original; current = current.Parent)
        {
            if (current.Parent is not { } parent)
            {
                return operand;
            }

            var index = 0;
            foreach (var child in parent.ChildNodes())
            {
                if (child == current)
                {
                    break;
                }

                index++;
            }

            path[--position] = index;
        }

        SyntaxNode? originalStep = original;
        SyntaxNode? loweredStep = lowered;
        for (var step = 0; step < path.Length; step++)
        {
            originalStep = ChildAt(originalStep, path[step]);
            loweredStep = ChildAt(loweredStep, path[step]);

            // The operand itself may have been replaced by another form (a call that suspends is read from a context
            // temporary), but the nodes above it keep their kind
            var isOperand = step == path.Length - 1;
            if (originalStep == null || loweredStep == null ||
                (!isOperand && originalStep.RawKind != loweredStep.RawKind))
            {
                return operand;
            }
        }

        return loweredStep as ExpressionSyntax ?? operand;
    }

    private static SyntaxNode? ChildAt(SyntaxNode? node, int index)
    {
        if (node == null)
        {
            return null;
        }

        var position = 0;
        foreach (var child in node.ChildNodes())
        {
            if (position++ == index)
            {
                return child;
            }
        }

        return null;
    }
}

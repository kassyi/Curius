namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Provides shared logic for transpiling C# anonymous functions and local functions into C++ capture-by-reference lambdas.
/// </summary>
internal static class LambdaTranspilerHelper
{
    /// <summary>Writes the body of a lambda, a local function or a member of a struct that the kernel's code reaches. A failed check in it disposes the guards around its definition.</summary>
    /// <param name="context">The context whose writer receives the body.</param>
    /// <param name="block">The block body, or null for an expression body.</param>
    /// <param name="expressionBody">The expression body, or null for a block body.</param>
    /// <param name="isVoidExpression">Whether the expression body has no value to return.</param>
    public static void TranspileLambdaBody(
        ref TranspileContext context,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        bool isVoidExpression = false,
        RecursionStackCheck.Entry? stackCheck = null)
    {
        context.Emitter.CallableDepth++;
        try
        {
            if (block != null)
            {
                if (stackCheck is { } check && RecursionStackCheck.Needs(check, ref context))
                {
                    using (context.Emitter.Writer.Scope())
                    {
                        RecursionStackCheck.TryWrite(check, ref context);
                        ActiveMaskIterationEmitter.VisitCallableBody(block, ref context);
                    }
                }
                else
                {
                    ActiveMaskIterationEmitter.VisitCallableBody(block, ref context);
                }
            }
            else if (expressionBody != null)
            {
                // [WHY] The keys of the loops around a macro body do not follow a callable made in it: the callable runs
                // where it is called, as a block body does through ActiveMaskIterationEmitter.VisitCallableBody
                var prefixKeys = context.Emitter.ActiveMaskPrefixKeys;
                context.Emitter.ActiveMaskPrefixKeys = ImmutableArray<IterationKey>.Empty;
                try
                {
                    WriteExpressionBody(ref context, expressionBody, isVoidExpression, stackCheck);
                }
                finally
                {
                    context.Emitter.ActiveMaskPrefixKeys = prefixKeys;
                }
            }
        }
        finally
        {
            context.Emitter.CallableDepth--;
        }
    }

    /// <summary>
    /// Whether a value that a lambda or a local function returns (or its expression body) has a type other than
    /// <paramref name="result"/>, the result type it declares. C++ deduces the result of a lambda from its returns, which
    /// must agree, so the result type is written then (<c>-&gt; long long</c>) and C++ converts each value as C# does.
    /// </summary>
    /// <param name="block">The block body, or null for an expression body.</param>
    /// <param name="expressionBody">The expression body, or null for a block body.</param>
    /// <param name="result">The declared result type.</param>
    /// <param name="model">The semantic model that gives the types of the returned values.</param>
    public static bool ReturnsOtherType(
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        ITypeSymbol result,
        SemanticModel model)
    {
        if (expressionBody is not null)
        {
            return !SymbolEqualityComparer.Default.Equals(model.GetTypeSymbol(expressionBody), result);
        }

        if (block is null)
        {
            return false;
        }

        // The returns of a lambda or a local function inside belong to that one
        foreach (var child in block.DescendantNodes(
                     static n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax))
        {
            if (child is ReturnStatementSyntax { Expression: { } value } &&
                !SymbolEqualityComparer.Default.Equals(model.GetTypeSymbol(value), result))
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteExpressionBody(
        ref TranspileContext context,
        ExpressionSyntax expressionBody,
        bool isVoidExpression,
        RecursionStackCheck.Entry? stackCheck)
    {
        using (context.Emitter.Writer.Scope())
        {
            if (stackCheck is { } check)
            {
                RecursionStackCheck.TryWrite(check, ref context);
            }

            // A SharedMemory<T> created inside the expression is declared before the return, as for a method
            StatementPrelude.Emit(expressionBody, ref context);
            context.Emitter.Writer.AppendIf(!isVoidExpression, "return ");
            context.Visitor.Visit(expressionBody);
            context.Emitter.Writer.AppendLine(";");
        }
    }
}

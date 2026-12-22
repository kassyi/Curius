namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Reads the declared element count or size expression of a stack array local for <c>Length</c> folding.
/// </summary>
internal static class StackArraySizeQuery
{
    /// <summary>
    /// The size that the declaration of <paramref name="local"/> gives, for its <c>Length</c>: the syntax path writes
    /// it in place of the member.
    /// </summary>
    internal static bool TryGetStackArraySize(ILocalSymbol local, Compilation compilation, out StackArraySize size)
    {
        size = default;
        return StackArrayLocals.IsStackArray(local, out var declarator) &&
               TryGetDeclaredSize(declarator, compilation.GetCachedSemanticModel(declarator.SyntaxTree), out size);
    }

    internal static bool TryGetStackArraySize(MemberAccessExpressionSyntax node, SemanticModel semanticModel,
        out StackArraySize size)
    {
        size = default;
        return node.Name.Identifier.Text == "Length" &&
               semanticModel.GetSymbol(node.Expression) is ILocalSymbol local &&
               StackArrayLocals.IsStackArray(local, out var declarator) &&
               TryGetDeclaredSize(declarator, semanticModel, out size);
    }

    // The declarator comes from StackArrayLocals.IsStackArray, so that every reader of the size (the syntax writer,
    // the IR decision) takes the same locals as stack arrays: a declarator outside a local declaration statement is not
    // one
    private static bool TryGetDeclaredSize(VariableDeclaratorSyntax declarator, SemanticModel semanticModel,
        out StackArraySize size)
    {
        size = default;
        if (declarator.Initializer == null ||
            !InitializationSyntaxExtractor.TryGetArrayInitialization(declarator.Initializer.Value, out var count,
                out var sizeExpression, out _))
        {
            return false;
        }

        if (count.HasValue)
        {
            size = new StackArraySize(count, null);
            return true;
        }

        if (sizeExpression == null)
        {
            return false;
        }

        // A constant size is written as its value, as the declaration writes it: a const local it names is not
        // declared again when the state machine resumes
        size = StackArrayLocals.TryGetConstantSize(sizeExpression, semanticModel, out var constant)
            ? new StackArraySize(constant, null)
            : new StackArraySize(null, sizeExpression);
        return true;
    }
}

/// <param name="Count">The size when it is known at compile time.</param>
/// <param name="Expression">
/// The size expression of the declaration, when <paramref name="Count"/> is not known.
/// </param>
internal readonly record struct StackArraySize(int? Count, ExpressionSyntax? Expression);

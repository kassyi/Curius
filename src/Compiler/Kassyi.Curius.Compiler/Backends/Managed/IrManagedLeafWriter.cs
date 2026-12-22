using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>Spells the leaves of an expression: literals and the names of locals and parameters.</summary>
internal static class IrManagedLeafWriter
{
    /// <summary>The literal of <paramref name="constant"/> as the source wrote it.</summary>
    /// <exception cref="InvalidOperationException">
    /// The constant has no literal text, or its text is not one literal token.
    /// </exception>
    public static LiteralExpressionSyntax WriteConstant(IrConstant constant)
    {
        if (constant is not { LiteralText: { } text, Value: not null })
        {
            throw new InvalidOperationException(
                $"The writer spells a constant only as its literal, at offset {constant.Source.Start}.");
        }

        var token = SyntaxFactory.ParseToken(text);
        var kind = SyntaxFacts.GetLiteralExpression(token.Kind());
        if (kind == SyntaxKind.None || token.Text != text || token.ContainsDiagnostics)
        {
            throw new InvalidOperationException($"The literal text '{text}' is not one literal token.");
        }

        return SyntaxFactory.LiteralExpression(kind, token);
    }

    /// <summary>The name of the local or parameter of <paramref name="reference"/>.</summary>
    /// <exception cref="InvalidOperationException">The variable is <see langword="this"/> or a temporary.</exception>
    public static IdentifierNameSyntax WriteVariable(IrVariableReference reference) =>
        SyntaxFactory.IdentifierName(IrManagedNames.Identifier(reference.Variable));
}

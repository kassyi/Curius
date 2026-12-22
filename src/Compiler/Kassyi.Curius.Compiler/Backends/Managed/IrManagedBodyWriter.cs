namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// Writes the decided IR body of a method as a C# block built with <see cref="SyntaxFactory"/>. It decides nothing,
/// holds no semantic model and writes no trivia; the managed route does not sequence the body.
/// </summary>
internal static class IrManagedBodyWriter
{
    /// <summary>The body of <paramref name="context"/> as a block.</summary>
    /// <exception cref="InvalidOperationException">The body holds a node the writer does not spell.</exception>
    public static BlockSyntax Write(in IrManagedContext context) =>
        SyntaxFactory.Block(IrManagedStatementWriter.WriteStatements(context.Body.Decided.Body.Statements,
            in context));
}

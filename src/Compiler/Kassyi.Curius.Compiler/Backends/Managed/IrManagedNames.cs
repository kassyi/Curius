using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>
/// The C# names of the variables of a body: the user's names, with <c>@</c> before a reserved keyword.
/// </summary>
internal static class IrManagedNames
{
    /// <summary>
    /// The identifier of <paramref name="variable"/>: <c>@name</c> when the name is a reserved keyword, the name
    /// otherwise (a contextual keyword such as <c>var</c> needs no <c>@</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The variable is <see langword="this"/> or a temporary.</exception>
    public static SyntaxToken Identifier(IrVariable variable)
    {
        if (variable.Kind is not (IrVariableKind.Local or IrVariableKind.Parameter))
        {
            throw new InvalidOperationException($"A {variable.Kind} has no name of the user's.");
        }

        var name = variable.Name;
        return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            ? SyntaxFactory.VerbatimIdentifier(default, name, name, default)
            : SyntaxFactory.Identifier(name);
    }
}

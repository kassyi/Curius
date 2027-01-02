namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// The names of the variables that the opened statements of one method add. They are ordinary C# names, since the opened
/// method is checked like any other (CURI0055 refuses <c>__</c>), so they start with a word that no identifier of the
/// method starts with.
/// </summary>
internal sealed class OpenedNames
{
    private readonly string _prefix;
    private int _next;

    public OpenedNames(MethodDeclarationSyntax method)
    {
        _prefix = "opened";
        for (var i = 1; IsUsed(method, _prefix); i++)
        {
            _prefix = $"opened{i}";
        }
    }

    /// <summary>A name that nothing in the method has: the prefix, <paramref name="role"/> and a number.</summary>
    public string Next(string role) => $"{_prefix}{role}{_next++}";

    private static bool IsUsed(MethodDeclarationSyntax method, string prefix)
    {
        foreach (var token in method.DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.IdentifierToken) &&
                token.ValueText.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

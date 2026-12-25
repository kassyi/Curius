namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// A temporary that a lowering pass declared for a value, by name, and the marks by which an analysis tells the names
/// that the passes made: the semantic model knows none of them.
/// </summary>
/// <param name="Name">The name of the temporary.</param>
internal sealed record LoweringTemporary(string Name)
{
    /// <summary>The annotation kind on each use of a temporary that holds a value.</summary>
    public const string ValueAnnotationKind = "CuriusTemporary";

    /// <summary>The annotation kind on the declarator and each use of a reference that a pass bound.</summary>
    public const string ReferenceAnnotationKind = "CuriusRefTemp";

    /// <summary>Whether <paramref name="node"/> is the use of a temporary that holds a value.</summary>
    public static bool IsValue(SyntaxNode node) => node.HasAnnotations(ValueAnnotationKind);

    /// <summary>
    /// Whether <paramref name="node"/> is the declarator or a use of a reference that a pass bound. It names a variable
    /// of the user, so its value can change.
    /// </summary>
    public static bool IsReference(SyntaxNode node) => node.HasAnnotations(ReferenceAnnotationKind);
}

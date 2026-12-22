namespace Kassyi.Curius.Compiler.Models;

/// <summary>
/// Turns the cacheable description of a place in the source (a path or a tree ordinal, a span and its lines) back into a
/// <see cref="Location"/> of a compilation, for the models that hold only values (<see cref="HeldRefLocalSite"/>,
/// <see cref="InternalErrorSite"/>).
/// </summary>
internal static class SourceSiteLocations
{
    /// <summary>
    /// The tree with <paramref name="path"/>, or the tree at <paramref name="treeOrdinal"/> when it has no path; null when
    /// the compilation holds none.
    /// </summary>
    public static SyntaxTree? FindTree(Compilation compilation, string path, int treeOrdinal)
    {
        var trees = SemanticModelExtensions.GetSyntaxTrees(compilation);
        if (path.Length == 0)
        {
            return treeOrdinal >= 0 && treeOrdinal < trees.Length && trees[treeOrdinal].FilePath.Length == 0
                ? trees[treeOrdinal]
                : null;
        }

        return trees
            .AsStackEnumerable()
            .FirstOrDefault(path, static (tree, name) => tree.FilePath == name);
    }

    /// <summary>
    /// The location of the site in the tree of <paramref name="compilation"/> that holds it, so that the editor marks it;
    /// otherwise a location in the file at <paramref name="path"/>, or <see cref="Location.None"/> without a path.
    /// </summary>
    public static Location Create(Compilation compilation, string path, int treeOrdinal, TextSpan span,
        LinePositionSpan lineSpan) =>
        FindTree(compilation, path, treeOrdinal) is { } tree
            ? Location.Create(tree, span)
            : path.Length > 0
                ? Location.Create(path, span, lineSpan)
                : Location.None;
}

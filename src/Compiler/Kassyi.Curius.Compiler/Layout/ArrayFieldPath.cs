namespace Kassyi.Curius.Compiler.Layout;

/// <summary>A field of a user struct that <see cref="ArrayFieldPaths.Find"/> found, and how the host reaches it.</summary>
/// <param name="Path">The field as a C# member access below the struct (<c>Inner.Items</c>), also in the native shadow struct.</param>
/// <param name="Steps">The fields on the path, outermost first.</param>
internal readonly record struct ArrayFieldPath(string Path, ImmutableArray<ArrayFieldStep> Steps);

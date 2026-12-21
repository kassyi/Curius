namespace Kassyi.Curius.Compiler.Layout;

/// <summary>One field on the path of an <see cref="ArrayFieldPath"/>.</summary>
/// <param name="Owner">The struct that declares the field.</param>
/// <param name="Name">The field's name as a C# identifier.</param>
/// <param name="ViaMirror">
/// Whether generated code cannot name the field on <paramref name="Owner"/> (a private field, an internal field of
/// another assembly), so the host reads it through the host mirror of <paramref name="Owner"/>
/// (<c>HostFieldAccess.CanName</c>).
/// </param>
internal readonly record struct ArrayFieldStep(INamedTypeSymbol Owner, string Name, bool ViaMirror);

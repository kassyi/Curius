namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// A hoisted context field with the type that <see cref="HoistedFieldTypeResolver"/> resolved for it and its name in
/// the managed state machine; for a local declared again on every resume, how it is declared (<see cref="ResumeLocals"/>).
/// With <c>IsFrameField</c>, a stackalloc pointer that is a field of the frame, as its block is.
/// </summary>
internal readonly record struct ManagedContextField(
    VariableDeclaratorSyntax Declarator,
    TypeSyntax DeclaredType,
    ITypeSymbol ResolvedType,
    string Name,
    ResumeLocal? Resume = null,
    bool IsFrameField = false)
{
    /// <summary>The managed stackalloc storage of the resume local named <paramref name="name"/>.</summary>
    public static string GetStorageName(string name) =>
        CuriusInternalNames.Lowering.ResumeStoragePrefix + name.TrimStart('@');

    /// <summary>The managed stackalloc storage that a resume local is bound to where it is declared.</summary>
    public string StorageName => GetStorageName(Name);
}

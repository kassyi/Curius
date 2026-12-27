using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>Which members of a struct are parts of it that a write of another part leaves alone.</summary>
internal static class StructParts
{
    /// <summary>
    /// Whether <paramref name="member"/> is an instance field or an auto-property of a struct whose fields do not
    /// overlap (no explicit layout).
    /// </summary>
    public static bool IsPart(ISymbol? member) => member switch
    {
        IFieldSymbol { IsStatic: false } => HasSeparateFields(member.ContainingType),
        IPropertySymbol { IsStatic: false } property =>
            StructAbiMembers.IsAutoProperty(property) && HasSeparateFields(member.ContainingType),
        _ => false
    };

    private static bool HasSeparateFields(INamedTypeSymbol type)
    {
        if (!type.IsValueType)
        {
            return false;
        }

        StructLayoutReader.Read(type, out var kind, out _, out _);
        return kind != TypeLayoutKind.Explicit;
    }
}

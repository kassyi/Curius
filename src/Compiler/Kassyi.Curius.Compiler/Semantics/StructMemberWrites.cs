namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a member access on a struct may run code of the struct (a property, an indexer, an extension member), which
/// may assign any of its fields: what <see cref="ArrayReferenceParameters"/> asks for a chain that names no field.
/// </summary>
/// <remarks>
/// Only a member that certainly assigns no array field of the struct is told apart: a field, an auto-property (its
/// accessors touch their own backing field) and the read of a getter that is <c>readonly</c> or whose body only reads
/// (<see cref="GetterBodyWrites"/>). Every other member counts as a write, which costs the kernel a slot for
/// the array parameter and never a wrong value.
/// </remarks>
internal static class StructMemberWrites
{
    /// <summary>
    /// The number of leading segments of <paramref name="chain"/>, a member chain from a variable of type
    /// <paramref name="root"/>, that are fields, and the type they lead to; <paramref name="member"/> is the first one
    /// that is not a field, or <see langword="null"/> when all are or when the type declares no such member.
    /// </summary>
    public static int LeadingFields(ITypeSymbol root, string[] chain, out ITypeSymbol holder, out ISymbol? member)
    {
        holder = root;
        member = null;
        for (var i = 0; i < chain.Length; i++)
        {
            IFieldSymbol? field = null;
            foreach (var candidate in holder.GetMembers(chain[i].TrimStart('@')))
            {
                member ??= candidate;
                field ??= candidate as IFieldSymbol;
            }

            if (field is null)
            {
                return i;
            }

            member = null;
            holder = field.Type;
        }

        return chain.Length;
    }

    /// <summary>Whether an assignment to <paramref name="member"/> may assign another field of its struct.</summary>
    public static bool MayAssignOnWrite(ISymbol? member) => member is not IPropertySymbol property || !IsAuto(property);

    /// <summary>
    /// Whether naming <paramref name="member"/> may assign a field of its struct; a method does so only when it is
    /// called, which the caller checks on the call.
    /// </summary>
    public static bool MayAssignOnRead(ISymbol? member) => member switch
    {
        IMethodSymbol => false,
        IPropertySymbol property => property.GetMethod is { IsReadOnly: false } getter && !IsAuto(property) &&
            GetterBodyWrites.MayAssign(getter),
        _ => true
    };

    // A partial property's accessors may have bodies in its other part. A positional record struct declares its
    // properties as parameters
    private static bool IsAuto(IPropertySymbol property) =>
        property.DeclaringSyntaxReferences.Length > 0 &&
        property.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .All(static reference => reference.GetSyntax() switch
            {
                ParameterSyntax => true,
                PropertyDeclarationSyntax { ExpressionBody: null, AccessorList.Accessors: var accessors } declaration =>
                    !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                    accessors
                        .AsStackEnumerable()
                        .All(static accessor => accessor is { Body: null, ExpressionBody: null }),
                _ => false
            });
}

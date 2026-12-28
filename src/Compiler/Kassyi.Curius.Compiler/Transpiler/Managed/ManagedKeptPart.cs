using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>A part of a ref struct whose bytes a managed frame keeps across a suspension.</summary>
/// <param name="Reference">An expression for the first value of the part.</param>
/// <param name="Count">How many values follow each other.</param>
/// <param name="NeedsUnsafe">Whether the expression needs an unsafe context.</param>
internal readonly record struct ManagedKeptPart(string Reference, int Count, bool NeedsUnsafe)
{
    private const string Entries = "global::Kassyi.Curius.Core.ManagedGpuContext.";

    /// <summary>
    /// Spells the part at <paramref name="path"/> of <paramref name="variable"/> for code of <paramref name="within"/>,
    /// with a stub of <paramref name="accessors"/> for each field that it cannot take a reference to by its name.
    /// </summary>
    public static ManagedKeptPart Spell(string variable, ImmutableArray<StructAbiMember> path,
        ManagedAccessorSet accessors, INamedTypeSymbol within, Compilation compilation)
    {
        var reference = variable;
        foreach (var member in path)
        {
            // KeptParameters takes only members with a field
            if (member.StorageField is not { } field)
            {
                throw new InvalidOperationException($"The kept part '{member.Name}' has no field.");
            }

            reference = KeptParameters.IsNamed(member, within, compilation)
                ? $"{reference}.{field.Name.ToCSharpIdentifier()}"
                : accessors.SpellField(field, reference);
        }

        if (path.IsEmpty)
        {
            return new ManagedKeptPart(reference, 1, NeedsUnsafe: false);
        }

        var last = path[path.Length - 1];
        if (last.Kind == StructAbiMemberKind.FixedBuffer)
        {
            return new ManagedKeptPart($"{reference}[0]", last.ElementCount, NeedsUnsafe: true);
        }

        // A pointer cannot be a type argument
        return last.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol
            ? new ManagedKeptPart($"*(nint*)&{reference}", 1, NeedsUnsafe: true)
            : new ManagedKeptPart(reference, 1, NeedsUnsafe: false);
    }

    /// <summary>
    /// <c>ManagedGpuContext.&lt;entry&gt;(&lt;bytes&gt;, ref &lt;part&gt;, &lt;count&gt;);</c>, which copies between
    /// <paramref name="bytes"/>, the field of the frame, and the part.
    /// </summary>
    public string SpellCall(string entry, string bytes) => $"{Entries}{entry}({bytes}, ref {Reference}, {Count});";
}

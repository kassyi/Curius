using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>The fields from a struct variable down to one of its parts.</summary>
/// <param name="Fields">The fields, the outermost first; empty for the whole variable.</param>
/// <param name="IsKnown">False when a use names the part by a symbol that no field of the variable stands for.</param>
internal readonly record struct FieldPath(ImmutableArray<IFieldSymbol> Fields, bool IsKnown)
{
    /// <summary>The whole variable.</summary>
    public static FieldPath Root => new(ImmutableArray<IFieldSymbol>.Empty, IsKnown: true);

    /// <summary>A part that no field names.</summary>
    public static FieldPath Unknown => new(ImmutableArray<IFieldSymbol>.Empty, IsKnown: false);

    /// <summary>A text that is equal for equal paths of one variable.</summary>
    public string Key
    {
        get
        {
            if (!IsKnown)
            {
                return "?";
            }

            var key = "";
            foreach (var member in Fields)
            {
                key += "/" + member.Name;
            }

            return key;
        }
    }

    /// <summary>The part <paramref name="field"/> of this part.</summary>
    /// <remarks>
    /// [WHY] A second time through a field of a struct that holds itself (CS0523, which the IDE analyzes while it is being
    /// typed) no field stands for the part: a member that runs itself on that field would make the path longer without end.
    /// </remarks>
    public FieldPath Add(IFieldSymbol field) =>
        !IsKnown ? this : Repeats(field) ? Unknown : this with { Fields = Fields.Add(field) };

    // Box<Box<int>>.Value.Value also names one definition twice, but Box does not hold itself
    private bool Repeats(IFieldSymbol field) =>
        Fields
            .AsStackEnumerable()
            .Any(field, static (earlier, added) =>
                SymbolEqualityComparer.Default.Equals(earlier.OriginalDefinition, added.OriginalDefinition)) &&
        GrowingGenericStructs.HoldsItselfByValue(field.ContainingType.OriginalDefinition);

    /// <summary>
    /// This part as seen from the part at <paramref name="start"/>, which it overlaps: the whole of that one when it lies
    /// inside this part.
    /// </summary>
    public FieldPath From(in FieldPath start) => !IsKnown || !start.IsKnown
        ? Unknown
        : Fields.Length <= start.Fields.Length
            ? Root
            : this with { Fields = Fields.RemoveRange(0, start.Fields.Length) };

    /// <summary>
    /// The part that a member of <paramref name="type"/>, which this part holds, names by <paramref name="captured"/>, a
    /// parameter of the primary constructor: the hidden field that Roslyn declares for it.
    /// </summary>
    public FieldPath AddCaptured(INamedTypeSymbol type, IParameterSymbol captured)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol field &&
                StructAbiMembers.TryGetCapturedParameterName(field, out var name) &&
                name == captured.Name)
            {
                return Add(field);
            }
        }

        return Unknown;
    }

    /// <summary>
    /// Whether one of the two parts contains the other: the shorter path leads to a part around the longer one.
    /// </summary>
    /// <remarks>
    /// The fields compare by their definitions: the body of a generic struct names those of the open type.
    /// </remarks>
    public bool Overlaps(in FieldPath other)
    {
        if (!IsKnown || !other.IsKnown)
        {
            return true;
        }

        for (var i = 0; i < Fields.Length && i < other.Fields.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(Fields[i].OriginalDefinition,
                    other.Fields[i].OriginalDefinition))
            {
                return false;
            }
        }

        return true;
    }
}

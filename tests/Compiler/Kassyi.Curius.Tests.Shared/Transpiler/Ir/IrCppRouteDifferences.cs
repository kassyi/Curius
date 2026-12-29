#nullable enable
namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// The kinds of difference allowed between the text of the IR route and of the syntax route of one method, and the
/// expected file that lists them. Both C++ dialects share the kinds, so that neither allows more than the other.
/// </summary>
internal static class IrCppRouteDifferences
{
    private const string NullSpelling = "NullSpelling";
    private const string DiscardCast = "DiscardCast";

    /// <summary>
    /// The kind of the difference of <paramref name="comparison"/>, or <see langword="null"/> when it fits none:
    /// the whole text is the same but for the cast to void of a discard, or the method holds a null constant (the IR
    /// spells null, default and default(T) by the type, the syntax route by the shape of the syntax).
    /// </summary>
    public static string? KindOf(IrRouteComparison comparison, bool holdsNull)
    {
        if (IrCppRouteComparer.DiffersInDiscardCastOnly(comparison))
        {
            return DiscardCast;
        }

        return holdsNull ? NullSpelling : null;
    }

    /// <summary>
    /// The text of the expected file of <paramref name="route"/>: the kind, the method and the number of lines that
    /// differ, for each of <paramref name="differences"/>.
    /// </summary>
    public static string Render(string route,
        IReadOnlyList<(string? Kind, string Method, int Lines)> differences) =>
        "# The differences between the IR route and the syntax route of the device functions of the corpus that\n" +
        $"# take the IR route of {route}, by kind of difference: the kind, the method and the number of lines\n" +
        "# that differ. Generate_CorpusEligibleMethods_AreIdenticalExceptTheListedDifferences fails on a\n" +
        "# difference that fits no kind.\n" +
        "#\n" +
        "#   NullSpelling: the IR holds null, default and default(T) as one constant and spells it by its type (the\n" +
        "#                 empty view for an array, the zero value for any other type); the syntax route spells\n" +
        "#                 each by the shape of the syntax. The value is the same.\n" +
        "#   DiscardCast:  the IR casts the value of every discarded assignment to void; the syntax route leaves\n" +
        "#                 the cast out where the discard is a whole expression body. Nothing else differs.\n" +
        "differences:" + (differences.Count == 0
            ? " []\n"
            : "\n" + string.Concat(differences.Select(static difference =>
                $"  - {{kind: \"{difference.Kind}\", method: \"{difference.Method}\", lines: {difference.Lines}}}\n")));
}

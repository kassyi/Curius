namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Where the statement of a cell stands when its place is a member of <c>this</c>.</summary>
internal enum MatrixPlaceOwner
{
    /// <summary>The place is a local of the kernel or reached through one.</summary>
    None,

    /// <summary>The place is a primary constructor parameter, and a method of its struct holds the statement.</summary>
    PrimaryConstructor,

    /// <summary>The place is a field, and a method of its struct holds the statement.</summary>
    Method,

    /// <summary>The place is a <c>readonly</c> field, and an <c>init</c> accessor of its struct holds the
    /// statement.</summary>
    InitAccessor,
}

/// <summary>A place of <c>x</c>.</summary>
/// <param name="Name">The value name.</param>
/// <param name="IsIndexed">Whether the place is an element selected by the local <c>at</c>.</param>
/// <param name="Declare">Declares the storage from the local <c>v</c>, which holds the initial value.</param>
/// <param name="Storage">The storage; for an indexed place, what stands before the index.</param>
/// <param name="Written">The storage as the later operand names it, when that is another expression.</param>
/// <param name="Loop">The header of a loop around the statement that declares the storage.</param>
/// <param name="Owner">The member that holds the statement.</param>
/// <param name="CanEnumerate">Whether <c>foreach</c> can go through the storage.</param>
internal sealed record MatrixPlace(
    string Name,
    bool IsIndexed,
    Func<MatrixCellNames, string> Declare,
    Func<MatrixCellNames, string> Storage,
    Func<MatrixCellNames, string>? Written = null,
    Func<MatrixCellNames, string>? Loop = null,
    MatrixPlaceOwner Owner = MatrixPlaceOwner.None,
    bool CanEnumerate = false)
{
    /// <summary>Whether a method of the struct that holds the statement can write the place.</summary>
    internal bool IsReachedByMethods => Owner is MatrixPlaceOwner.PrimaryConstructor or MatrixPlaceOwner.Method;
}

/// <summary>The places of <c>x</c>.</summary>
internal static class MatrixPlaces
{
    /// <summary>The places. The first one is the plainest.</summary>
    internal static IReadOnlyList<MatrixPlace> All { get; } =
    [
        new("local", false, static _ => string.Empty, static c => c.Local("v")),
        new(
            "field",
            false,
            static c => $"var {c.Local("h")} = new Hold{c.ElementSuffix} {{ V = {c.Local("v")} }};",
            static c => c.Local("h") + ".V"),
        new(
            "nested-field",
            false,
            static c =>
                $"var {c.Local("h")} = new Outer{c.ElementSuffix} {{ " +
                $"N = new Hold{c.ElementSuffix} {{ V = {c.Local("v")} }} }};",
            static c => c.Local("h") + ".N.V"),
        Indexed("array", static c => $"{c.Element}[] {c.Local("a")} = new {c.Element}[4];", canEnumerate: true),
        Indexed("pointer", static c => $"{c.Element}* {c.Local("a")} = stackalloc {c.Element}[4];"),
        Indexed("span", static c => $"Span<{c.Element}> {c.Local("a")} = stackalloc {c.Element}[4];", canEnumerate: true),
        Indexed("inline-array", static c => $"var {c.Local("a")} = new Inline{c.ElementSuffix}();", canEnumerate: true),
        Indexed(
            MatrixAxes.FixedBuffer,
            static c => $"var {c.Local("a")} = new Fixed{c.ElementSuffix}();",
            static c => c.Local("a") + ".F"),
        new(
            "tuple-field",
            false,
            static c => $"({c.Element} A, int B) {c.Local("h")} = ({c.Local("v")}, 1);",
            static c => c.Local("h") + ".A"),
        new(
            "ref-local",
            false,
            static c => $"ref {c.Element} {c.Local("h")} = ref {c.Local("v")};",
            static c => c.Local("h")),
        new(
            MatrixAxes.ForeachVariableField,
            false,
            static c =>
                $"Hold{c.ElementSuffix}[] {c.Local("items")} = new Hold{c.ElementSuffix}[2]; " +
                $"{c.Local("items")}[0].V = {c.Local("v")}; {c.Local("items")}[1].V = {c.Local("v")};",
            static c => c.Local("c") + ".V",
            Loop: static c => $"foreach (var {c.Local("c")} in {c.Local("items")})"),
        Indexed(
            "held-inline-array",
            static c =>
                $"HoldInline{c.ElementSuffix}* {c.Local("p")} = stackalloc HoldInline{c.ElementSuffix}[2]; " +
                $"int {c.Local("j")} = (inB[{c.Local("gid")}] & 0) + 1;",
            static c => $"{c.Local("p")}[{c.Local("j")}].Arr",
            canEnumerate: true),
        new("primary-parameter", false, static _ => string.Empty, static c => c.Local("start"), Owner: MatrixPlaceOwner.PrimaryConstructor),
        new("this-field", false, static _ => string.Empty, static c => c.Local("start"), Owner: MatrixPlaceOwner.Method),
        new(
            "ref-property",
            false,
            static c => $"var {c.Local("h")} = new RefHold{c.ElementSuffix} {{ V = {c.Local("v")} }};",
            static c => c.Local("h") + ".V",
            Written: static c => c.Local("h") + ".Ref"),
        new(MatrixAxes.InitReadonlyField, false, static _ => string.Empty, static c => c.Local("start"), Owner: MatrixPlaceOwner.InitAccessor),
    ];

    /// <summary>Returns the place <paramref name="name"/>.</summary>
    internal static MatrixPlace Find(string name)
    {
        foreach (var place in All)
        {
            if (string.Equals(place.Name, name, StringComparison.Ordinal))
            {
                return place;
            }
        }

        throw new ArgumentException($"There is no place '{name}'.", nameof(name));
    }

    // An element of a four-element storage. The other elements hold values of their own, so that a write to the wrong
    // element shows.
    private static MatrixPlace Indexed(
        string name,
        Func<MatrixCellNames, string> declare,
        Func<MatrixCellNames, string>? storage = null,
        bool canEnumerate = false)
    {
        storage ??= static c => c.Local("a");
        return new MatrixPlace(
            name,
            true,
            c =>
            {
                string s = storage(c);
                return $"{declare(c)} {s}[0] = {c.Make("3")}; {s}[1] = {c.Local("v")}; " +
                    $"{s}[2] = {c.Make("20")}; {s}[3] = {c.Make("11")};";
            },
            storage,
            CanEnumerate: canEnumerate);
    }
}

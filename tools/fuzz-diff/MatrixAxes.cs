namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>The axes of a matrix cell, in the order of <see cref="MatrixAxes.All"/>.</summary>
internal enum MatrixAxisId
{
    /// <summary>The expression or statement that holds the two operands.</summary>
    Form,

    /// <summary>Where the location <c>x</c> lives.</summary>
    Place,

    /// <summary>The type of <c>x</c>.</summary>
    Type,

    /// <summary>How the operand that C# evaluates first reads <c>x</c>.</summary>
    First,

    /// <summary>How the operand that C# evaluates later writes <c>x</c>, or selects another element.</summary>
    Later,

    /// <summary>Where the split point stands in the later operand.</summary>
    Split,

    /// <summary>Whether the <c>Auto</c> kernel reads <c>Warp.ActiveMask()</c>; the <c>Stack</c> kernel always does.</summary>
    Mask,

    /// <summary>Whether the later operand is in parentheses.</summary>
    Parens,
}

/// <summary>An axis: its name and its closed list of values. The first value is the plainest one.</summary>
/// <param name="Name">The name in reports, in <c>--only</c> and in <c>matrix-expected.yml</c>.</param>
/// <param name="Values">The value names.</param>
internal sealed record MatrixAxis(string Name, IReadOnlyList<string> Values);

/// <summary>The names and types a cell uses in its C# text.</summary>
/// <param name="Id">The cell and model number, part of every local name, so that an error in generated C++ can be
/// traced to its kernel.</param>
/// <param name="Type">The C# type of <c>x</c>.</param>
/// <param name="TypeSuffix">The suffix of the helpers for <paramref name="Type"/>.</param>
/// <param name="Counted">Whether <c>x</c> is the field of a struct with a getter that changes it.</param>
internal readonly record struct MatrixCellNames(string Id, string Type, string TypeSuffix, bool Counted)
{
    /// <summary>The type stored at the place: the type of <c>x</c>, or the struct that holds it.</summary>
    internal string Element => Counted ? "Count" + TypeSuffix : Type;

    /// <summary>The suffix of the helper types that store an <see cref="Element"/>.</summary>
    internal string ElementSuffix => Counted ? "Count" + TypeSuffix : TypeSuffix;

    /// <summary>Returns the local variable <paramref name="name"/> of this kernel.</summary>
    internal string Local(string name) => name + Id;

    /// <summary>Returns an <see cref="Element"/> that holds <paramref name="value"/>.</summary>
    internal string Make(string value) =>
        Counted ? $"new Count{TypeSuffix} {{ V = ({Type})({value}) }}" : $"({Type})({value})";
}

/// <summary>A place of <c>x</c>.</summary>
/// <param name="Name">The value name.</param>
/// <param name="IsIndexed">Whether the place is an element selected by the local <c>at</c>.</param>
/// <param name="Declare">Declares the storage from the local <c>v</c>, which holds the initial value.</param>
/// <param name="Storage">The storage; for an indexed place, what stands before the index.</param>
internal sealed record MatrixPlace(
    string Name,
    bool IsIndexed,
    Func<MatrixCellNames, string> Declare,
    Func<MatrixCellNames, string> Storage);

/// <summary>A form: a statement that evaluates <c>p</c>, then <c>q</c>, and sets the local <c>r</c>.</summary>
/// <param name="Name">The value name.</param>
/// <param name="Render">Writes the statement for the operands <c>p</c> and <c>q</c>.</param>
/// <param name="RenderIn">Writes the statement when <c>x</c> itself is the <c>in</c> argument of the form, or
/// <see langword="null"/> when the form has no argument of its own.</param>
/// <param name="Logs">Whether the form has a side effect of its own between the operands.</param>
internal sealed record MatrixForm(
    string Name,
    Func<MatrixCellNames, string, string, string> Render,
    Func<MatrixCellNames, string, string, string>? RenderIn = null,
    bool Logs = false);

/// <summary>
/// The closed tables of the matrix: every axis, its values and the C# each value stands for. A cell evaluates an operand
/// that reads a location <c>x</c>, then an operand that writes <c>x</c>; C# fixes that order, so a path that swaps them
/// gives another value.
/// </summary>
internal static class MatrixAxes
{
    internal const string Compound = "compound";
    internal const string ForInitializer = "for-init";
    internal const string Read = "read";
    internal const string InArgument = "in";
    internal const string LogOrder = "log";
    internal const string Assign = "assign";
    internal const string AddAssign = "add-assign";
    internal const string RefArgument = "ref";
    internal const string MutatingGetter = "getter";
    internal const string MoveIndex = "index";
    internal const string NoSplit = "none";
    internal const string ShuffleValue = "shuffle-value";
    internal const string BarrierBefore = "barrier-before";
    internal const string ShuffleAfter = "shuffle-after";
    internal const string FixedBuffer = "fixed-buffer";
    internal const string Yes = "yes";

    /// <summary>The forms.</summary>
    internal static IReadOnlyList<MatrixForm> Forms { get; } =
    [
        new("binary", static (c, p, q) => $"{R(c)} = {p} * 3 + {q};"),
        new(
            "call",
            static (c, p, q) => $"{R(c)} = Mix({p}, {q});",
            static (c, x, q) => $"{R(c)} = MixIn{c.TypeSuffix}(in {x}, {q});"),
        new(
            "named-arguments",
            static (c, p, q) => $"{R(c)} = Mix(y: {p}, x: {q});",
            static (c, x, q) => $"{R(c)} = MixInLast{c.TypeSuffix}(y: in {x}, x: {q});"),
        new("constructor", static (c, p, q) => $"var {c.Local("o")} = new Duo({p}, {q}); {ReadDuo(c)}"),
        new(
            "tuple",
            static (c, p, q) =>
                $"var {c.Local("t")} = ({p}, {q}); {R(c)} = {c.Local("t")}.Item1 * 3 + {c.Local("t")}.Item2;"),
        new(
            "deconstruction",
            static (c, p, q) =>
                $"int {c.Local("d")}, {c.Local("e")}; ({c.Local("d")}, {c.Local("e")}) = ({p}, {q}); " +
                $"{R(c)} = {c.Local("d")} * 3 + {c.Local("e")};"),
        new(
            "nested-deconstruction",
            static (c, p, q) =>
                $"int {c.Local("d")}, {c.Local("e")}, {c.Local("f")}; " +
                $"(({c.Local("d")}, {c.Local("e")}), {c.Local("f")}) = (({p}, 1), {q}); " +
                $"{R(c)} = {c.Local("d")} * 3 + {c.Local("e")} + {c.Local("f")} * 5;"),
        new(
            "object-initializer",
            static (c, p, q) => $"var {c.Local("o")} = new Duo {{ A = {p}, B = {q} }}; {ReadDuo(c)}"),
        new(
            "with",
            static (c, p, q) =>
                $"var {c.Local("b")} = new Duo(1, 2); " +
                $"var {c.Local("o")} = {c.Local("b")} with {{ A = {p}, B = {q} }}; {ReadDuo(c)}"),
        new("checked", static (c, p, q) => $"{R(c)} = checked({p} * 3 + {q});"),
        new(
            "index",
            static (c, p, q) =>
                $"int* {c.Local("n")} = stackalloc int[4]; " +
                $"{c.Local("n")}[0] = 0; {c.Local("n")}[1] = 0; {c.Local("n")}[2] = 0; {c.Local("n")}[3] = 0; " +
                $"{c.Local("n")}[{p} & 3] = {q}; " +
                $"{R(c)} = {c.Local("n")}[0] + {c.Local("n")}[1] * 3 + {c.Local("n")}[2] * 5 + {c.Local("n")}[3] * 7;"),
        new(Compound, static (c, x, q) => $"{x} += ({c.Type})({q}); {R(c)} = 0;"),
        new("conditional", static (c, p, q) => $"{R(c)} = {p} * 3 + (BlockDimension.X > 0 ? {q} : 1);"),
        new(
            "coalesce-assign",
            static (c, p, q) => $"int? {c.Local("n")} = null; {R(c)} = {p} * 3 + ({c.Local("n")} ??= {q});"),
        new(
            "collection",
            static (c, p, q) =>
                $"Span<int> {c.Local("s")} = [{p}, {q}]; {R(c)} = {c.Local("s")}[0] * 3 + {c.Local("s")}[1];"),
        new("lifted", static (c, p, q) => $"int? {c.Local("n")} = (int?)({p}) * 3 + {q}; {R(c)} = {c.Local("n")}.Value;"),
        new("receiver", static (c, p, q) => $"{R(c)} = new Duo({p}, 1).Add({q});"),
        new(
            ForInitializer,
            static (c, p, q) =>
                $"{R(c)} = 0; for (int {c.Local("i")} = 0, {c.Local("k")} = {p} * 3 + {q}; {c.Local("i")} < 2; " +
                $"{c.Local("i")}++) {{ {R(c)} = {R(c)} * 3 + {c.Local("k")}; }}"),
        new(
            "setter-initializer",
            static (c, p, q) =>
                $"var {c.Local("o")} = new Setter {{ L = log, I = {c.Local("gid")}, P = {p}, B = {q} }}; {ReadDuo(c)}",
            Logs: true),
        new(
            "setter-with",
            static (c, p, q) =>
                $"var {c.Local("b")} = new Setter {{ L = log, I = {c.Local("gid")} }}; " +
                $"var {c.Local("o")} = {c.Local("b")} with {{ P = {p}, B = {q} }}; {ReadDuo(c)}",
            Logs: true),
    ];

    /// <summary>The places of <c>x</c>.</summary>
    internal static IReadOnlyList<MatrixPlace> Places { get; } =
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
        Indexed("array", static c => $"{c.Element}[] {c.Local("a")} = new {c.Element}[4];", string.Empty),
        Indexed("pointer", static c => $"{c.Element}* {c.Local("a")} = stackalloc {c.Element}[4];", string.Empty),
        Indexed("span", static c => $"Span<{c.Element}> {c.Local("a")} = stackalloc {c.Element}[4];", string.Empty),
        Indexed("inline-array", static c => $"var {c.Local("a")} = new Inline{c.ElementSuffix}();", string.Empty),
        Indexed(FixedBuffer, static c => $"var {c.Local("a")} = new Fixed{c.ElementSuffix}();", ".F"),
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
    ];

    /// <summary>The types of <c>x</c> and the suffix of the helpers for each.</summary>
    internal static IReadOnlyList<(string Type, string Suffix)> Types { get; } =
        [("int", "Int"), ("byte", "Byte"), ("long", "Long"), ("float", "Float")];

    /// <summary>The axes, indexed by <see cref="MatrixAxisId"/>.</summary>
    internal static IReadOnlyList<MatrixAxis> All { get; } =
    [
        new("form", Names(Forms, static f => f.Name)),
        new("place", Names(Places, static p => p.Name)),
        new("type", Names(Types, static t => t.Type)),
        new("first", [Read, "increment", InArgument, LogOrder]),
        new("later", [Assign, AddAssign, RefArgument, MutatingGetter, MoveIndex]),
        new("split", [NoSplit, ShuffleValue, BarrierBefore, ShuffleAfter]),
        new("mask", ["no", Yes]),
        new("parens", ["no", Yes]),
    ];

    /// <summary>The number of values of each axis.</summary>
    internal static IReadOnlyList<int> Sizes { get; } = CountValues();

    /// <summary>Returns the value name of <paramref name="cell"/> on <paramref name="axis"/>.</summary>
    internal static string Value(IReadOnlyList<int> cell, MatrixAxisId axis) =>
        All[(int)axis].Values[cell[(int)axis]];

    /// <summary>Returns <c>form=tuple place=local ...</c> for <paramref name="cell"/>.</summary>
    internal static string Describe(IReadOnlyList<int> cell)
    {
        using var writer = new SourceWriter();
        for (int axis = 0; axis < cell.Count; axis++)
        {
            writer.Append(axis == 0 ? string.Empty : " ").Append(All[axis].Name).Append('=')
                .Append(All[axis].Values[cell[axis]]);
        }

        return writer.ToString();
    }

    /// <summary>Returns <c>form=tuple model=Stack</c> for some axis values; the axis after the last one is the execution
    /// model.</summary>
    internal static string Describe(IReadOnlyList<(int Axis, int Value)> values)
    {
        using var writer = new SourceWriter();
        foreach (var (axis, value) in values)
        {
            writer.Append(writer.Length == 0 ? string.Empty : " ").Append(AxisName(axis)).Append('=')
                .Append(ValueName(axis, value));
        }

        return writer.ToString();
    }

    /// <summary>Returns <c>form=tuple+call model=Stack</c> for the values of some axes; the axis after the last one is
    /// the execution model.</summary>
    internal static string Describe(IReadOnlyDictionary<int, HashSet<int>> values)
    {
        using var writer = new SourceWriter();
        foreach (var (axis, set) in new SortedDictionary<int, HashSet<int>>(new Dictionary<int, HashSet<int>>(values)))
        {
            writer.Append(writer.Length == 0 ? string.Empty : " ").Append(AxisName(axis));
            char separator = '=';
            foreach (int value in new SortedSet<int>(set))
            {
                writer.Append(separator).Append(ValueName(axis, value));
                separator = '+';
            }
        }

        return writer.Length == 0 ? "every cell" : writer.ToString();
    }

    /// <summary>
    /// Reads <c>form=tuple,call split=none</c> style filters: values of one axis are joined by <c>+</c>, axes by commas.
    /// Returns an error message, or <see langword="null"/>.
    /// </summary>
    internal static string? TryParseFilter(string text, Dictionary<int, HashSet<int>> filter)
    {
        foreach (string part in FuzzSyntaxHelpers.SplitNonEmpty(text, ","))
        {
            int equals = part.IndexOf('=');
            string axisName = equals < 0 ? part : part.AsSpan(0, equals).ToString();
            string values = equals < 0 ? string.Empty : part.AsSpan(equals + 1).ToString();
            foreach (string value in FuzzSyntaxHelpers.SplitNonEmpty(values, "+"))
            {
                if (AddValue(axisName, value, filter) is { } error)
                {
                    return error;
                }
            }

            if (values.Length == 0)
            {
                return $"'{part}' is not <axis>=<value>[+<value>].";
            }
        }

        // An empty filter would cover every cell
        return filter.Count == 0 ? $"'{text}' names no axis." : null;
    }

    /// <summary>Adds the value <paramref name="valueName"/> of the axis <paramref name="axisName"/>; returns an error
    /// message when the tables have no such name.</summary>
    internal static string? AddValue(string axisName, string valueName, Dictionary<int, HashSet<int>> filter)
    {
        for (int axis = 0; axis < All.Count; axis++)
        {
            if (!string.Equals(All[axis].Name, axisName, StringComparison.Ordinal))
            {
                continue;
            }

            for (int value = 0; value < All[axis].Values.Count; value++)
            {
                if (string.Equals(All[axis].Values[value], valueName, StringComparison.Ordinal))
                {
                    if (!filter.TryGetValue(axis, out var allowed))
                    {
                        filter[axis] = allowed = [];
                    }

                    allowed.Add(value);
                    return null;
                }
            }

            return $"The axis '{axisName}' has no value '{valueName}'.";
        }

        return $"There is no axis '{axisName}'.";
    }

    /// <summary>Whether <paramref name="cell"/> has an allowed value on every axis of <paramref name="filter"/>.</summary>
    internal static bool Matches(IReadOnlyList<int> cell, IReadOnlyDictionary<int, HashSet<int>> filter)
    {
        foreach (var (axis, values) in filter)
        {
            if (!values.Contains(cell[axis]))
            {
                return false;
            }
        }

        return true;
    }

    private static string AxisName(int axis) => axis == All.Count ? "model" : All[axis].Name;

    private static string ValueName(int axis, int value) =>
        axis < All.Count ? All[axis].Values[value] : value == 1 ? "Stack" : "Auto";

    // An element of a four-element storage. The other elements hold values of their own, so that a write to the wrong
    // element shows.
    private static MatrixPlace Indexed(string name, Func<MatrixCellNames, string> declare, string member) =>
        new(
            name,
            true,
            c =>
            {
                string storage = c.Local("a") + member;
                return $"{declare(c)} {storage}[0] = {c.Make("3")}; {storage}[1] = {c.Local("v")}; " +
                    $"{storage}[2] = {c.Make("20")}; {storage}[3] = {c.Make("11")};";
            },
            c => c.Local("a") + member);

    private static int[] CountValues()
    {
        int[] sizes = new int[All.Count];
        for (int axis = 0; axis < sizes.Length; axis++)
        {
            sizes[axis] = All[axis].Values.Count;
        }

        return sizes;
    }

    private static string R(MatrixCellNames c) => c.Local("r");

    private static string ReadDuo(MatrixCellNames c) => $"{R(c)} = {c.Local("o")}.A * 3 + {c.Local("o")}.B;";

    private static List<string> Names<T>(IReadOnlyList<T> items, Func<T, string> name)
    {
        var names = new List<string>(items.Count);
        foreach (var item in items)
        {
            names.Add(name(item));
        }

        return names;
    }
}

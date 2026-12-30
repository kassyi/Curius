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

    /// <summary>The statement around the form.</summary>
    Surround,

    /// <summary>How the local with the initial value of <c>x</c> is declared.</summary>
    Declaration,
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
/// <param name="Width">A positive number that is the same for every thread but no constant.</param>
internal readonly record struct MatrixCellNames(
    string Id,
    string Type,
    string TypeSuffix,
    bool Counted,
    string Width = "BlockDimension.X")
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

/// <summary>
/// The closed tables of the matrix: every axis, its values and the C# each value stands for. A cell evaluates an operand
/// that reads a location <c>x</c>, then an operand that writes <c>x</c>; C# fixes that order, so a path that swaps them
/// gives another value.
/// </summary>
internal static class MatrixAxes
{
    internal const string None = "none";
    internal const string Yes = "yes";
    internal const string Compound = "compound";
    internal const string Coalesce = "coalesce";
    internal const string ConditionalAccess = "conditional-access";
    internal const string RefAndValue = "ref-and-value";
    internal const string FixedBuffer = "fixed-buffer";
    internal const string ForeachVariableField = "foreach-variable-field";
    internal const string InitReadonlyField = "init-readonly-field";
    internal const string Read = "read";
    internal const string Increment = "increment";
    internal const string InArgument = "in";
    internal const string LogOrder = "log";
    internal const string Assign = "assign";
    internal const string AddAssign = "add-assign";
    internal const string RefArgument = "ref";
    internal const string MutatingGetter = "getter";
    internal const string MoveIndex = "index";
    internal const string ThisMethod = "this-method";
    internal const string ExtensionBlock = "extension-block";
    internal const string CheckedTarget = "checked-target";
    internal const string ShuffleValue = "shuffle-value";
    internal const string BarrierBefore = "barrier-before";
    internal const string ShuffleAfter = "shuffle-after";
    internal const string Around = "around";
    internal const string UsingStatement = "using";
    internal const string UsingDeclaration = "using-declaration";
    internal const string ForeachSource = "foreach-source";
    internal const string Plain = "plain";

    /// <summary>The types of <c>x</c> and the suffix of the helpers for each.</summary>
    internal static IReadOnlyList<(string Type, string Suffix)> Types { get; } =
        [("int", "Int"), ("byte", "Byte"), ("long", "Long"), ("float", "Float")];

    /// <summary>The axes, indexed by <see cref="MatrixAxisId"/>.</summary>
    internal static IReadOnlyList<MatrixAxis> All { get; } =
    [
        new("form", Names(MatrixForms.All, static f => f.Name)),
        new("place", Names(MatrixPlaces.All, static p => p.Name)),
        new("type", Names(Types, static t => t.Type)),
        new("first", [Read, Increment, InArgument, LogOrder, "in-implicit"]),
        new(
            "later",
            [
                Assign, AddAssign, RefArgument, MutatingGetter, MoveIndex, ThisMethod, ExtensionBlock,
                "pre-increment", CheckedTarget,
            ]),
        new("split", [None, ShuffleValue, BarrierBefore, ShuffleAfter, Around]),
        new("mask", ["no", Yes]),
        new("parens", ["no", Yes]),
        new("surround", [None, "for", "foreach", UsingStatement, "switch", UsingDeclaration, ForeachSource]),
        new("declaration", [Plain, "out-var", "deconstruction-var", "deconstruction-typed"]),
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

    private static int[] CountValues()
    {
        int[] sizes = new int[All.Count];
        for (int axis = 0; axis < sizes.Length; axis++)
        {
            sizes[axis] = All[axis].Values.Count;
        }

        return sizes;
    }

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

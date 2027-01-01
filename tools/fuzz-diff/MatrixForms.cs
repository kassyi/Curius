namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A form: a statement that evaluates <c>p</c>, then <c>q</c>, and sets the local <c>r</c>.</summary>
/// <param name="Name">The value name.</param>
/// <param name="Render">Writes the statement for the operands <c>p</c> and <c>q</c>.</param>
/// <param name="RenderIn">Writes the statement when <c>x</c> itself is the <c>in</c> argument of the form (<c>in x</c> or
/// only <c>x</c>), or <see langword="null"/> when the form has no argument of its own.</param>
/// <param name="Logs">Whether the form has a side effect of its own between the operands.</param>
/// <param name="RenderRead">Writes the statement when <c>p</c> only reads <c>x</c>, or <see langword="null"/> when
/// <paramref name="Render"/> does. The forms that use <c>p</c> after <c>q</c> need it: an assignment of <c>p</c> to another
/// variable would hide a path that reads <c>x</c> too late. Such a form compares the lowest bit of <c>x</c>. The later
/// operands add an odd number to <c>x</c>, assign an odd one or select an element that holds an even one, so a late read
/// shows for every other value of <c>x</c>.</param>
internal sealed record MatrixForm(
    string Name,
    Func<MatrixCellNames, string, string, string> Render,
    Func<MatrixCellNames, string, string, string>? RenderIn = null,
    bool Logs = false,
    Func<MatrixCellNames, string, string, string>? RenderRead = null);

/// <summary>The forms of the matrix. Each one is an operation with two operands that C# evaluates in a fixed
/// order.</summary>
internal static class MatrixForms
{
    /// <summary>The forms. The first one is the plainest.</summary>
    internal static IReadOnlyList<MatrixForm> All { get; } =
    [
        new("binary", static (c, p, q) => $"{R(c)} = {p} * 3 + {q};"),
        new(
            "call",
            static (c, p, q) => $"{R(c)} = Mix({p}, {q});",
            static (c, x, q) => $"{R(c)} = MixIn{c.TypeSuffix}({x}, {q});"),
        new(
            "named-arguments",
            static (c, p, q) => $"{R(c)} = Mix(y: {p}, x: {q});",
            static (c, x, q) => $"{R(c)} = MixInLast{c.TypeSuffix}(y: {x}, x: {q});"),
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
        new("index", static (c, p, q) => $"{FourZeros(c)} {c.Local("n")}[{p} & 3] = {q}; {R(c)} = {SumOfFour(c)};"),
        new(MatrixAxes.Compound, static (c, x, q) => $"{x} += ({c.Type})({q}); {R(c)} = 0;"),
        new("conditional", static (c, p, q) => $"{R(c)} = {p} * 3 + ({c.Width} > 0 ? {q} : 1);"),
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
            "for-init",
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
        new("conditional-true", static (c, p, q) => Kept(c, $"({K(c)} = {p}) < 700 ? {q} : 1")),
        new("conditional-false", static (c, p, q) => Kept(c, $"({K(c)} = {p}) > 700 ? 1 : {q}")),
        new(MatrixAxes.Coalesce, static (c, p, q) => Kept(c, $"Maybe({K(c)} = {p}) ?? ({q} + 1)")),
        new(
            "coalesce-assign-target",
            static (c, p, q) =>
                $"int?* {c.Local("n")} = stackalloc int?[2]; {c.Local("n")}[0] = null; {c.Local("n")}[1] = null; " +
                $"{c.Local("n")}[{p} & 1] ??= {q}; {R(c)} = ({c.Local("n")}[0] ?? 3) + ({c.Local("n")}[1] ?? 5) * 7;"),
        new("logical-and-or", static (c, p, q) => Kept(c, $"(({K(c)} = {p}) < 700 && {q} > 5) ? 1 : 2")),
        new(
            "tuple-equality",
            static (c, p, q) => Kept(c, $"({K(c)} = {p}, 1) == (77, {q} - 76) ? 1 : 2"),
            RenderRead: static (c, x, q) => $"{R(c)} = ({x} & 1, 1) == (0, {q} & 1) ? 1 : 2;"),
        new(
            "constructor-initializer",
            static (c, p, q) => $"var {c.Local("o")} = new Duo({p}, 1) {{ B = {q} }}; {ReadDuo(c)}"),
        new(
            "with-receiver",
            static (c, p, q) => $"var {c.Local("o")} = MakeDuo({p}) with {{ B = {q} }}; {ReadDuo(c)}"),
        new(
            "deconstruction-target",
            static (c, p, q) =>
                $"{FourZeros(c)} ({c.Local("n")}[{p} & 3], {R(c)}) = ({q}, 1); {R(c)} += {SumOfFour(c)};"),
        new(
            "declarators",
            static (c, p, q) => $"int {c.Local("d")} = {p}, {c.Local("e")} = {q}; {R(c)} = {c.Local("d")} * 3 + {c.Local("e")};"),
        new(
            "array-initializer",
            static (c, p, q) => $"int[] {c.Local("n")} = {{ {p}, {q} }}; {R(c)} = {c.Local("n")}[0] * 3 + {c.Local("n")}[1];"),
        new(
            "array-receiver",
            static (c, p, q) =>
                Kept(c, $"(({K(c)} = {p}) < 70 ? inA : inB)[({q} & 1) + {c.Local("gid")} - ({c.Local("gid")} & 1)]"),
            RenderRead: static (c, x, q) =>
                $"{R(c)} = (({x} & 1) == 1 ? inA : inB)[({q} & 1) + {c.Local("gid")} - ({c.Local("gid")} & 1)];"),
        new("indexer-receiver", static (c, p, q) => $"{R(c)} = new Grid({p})[{q}];"),
        new("indexer-arguments", static (c, p, q) => $"{R(c)} = new Grid(5)[{p}, {q}];"),
        new(
            "inline-array-receiver",
            static (c, p, q) =>
                $"InlineInt* {c.Local("n")} = stackalloc InlineInt[2]; " +
                $"for (int {c.Local("i")} = 0; {c.Local("i")} < 8; {c.Local("i")}++) " +
                $"{c.Local("n")}[{c.Local("i")} >> 2][{c.Local("i")} & 3] = {c.Local("i")} * {c.Local("i")}; " +
                $"{R(c)} = {c.Local("n")}[{p} & 1][{q} & 3];"),
        new(
            "pointer-element",
            static (c, p, q) =>
                $"int* {c.Local("n")} = stackalloc int[8]; " +
                $"for (int {c.Local("i")} = 0; {c.Local("i")} < 8; {c.Local("i")}++) " +
                $"{c.Local("n")}[{c.Local("i")}] = {c.Local("i")} * {c.Local("i")}; " +
                $"{R(c)} = ({c.Local("n")} + ({p} & 3))[{q} & 3];"),
        For("for-init-condition", static (c, p, q) => ($"int {c.Local("i")} = {p}, {c.Local("k")} = 0", $"{c.Local("k")} < ({q} & 0) + 2", $"{c.Local("k")}++")),
        For("for-init-increment", static (c, p, q) => ($"int {c.Local("i")} = {p}, {c.Local("k")} = 0", $"{c.Local("k")} < 2", $"{c.Local("k")} += ({q} & 0) + 1")),
        new(
            "for-condition-increment",
            static (c, p, q) =>
                $"int {K(c)} = 0; {R(c)} = 0; for (int {c.Local("i")} = 0; {c.Local("i")} < 2 && ({K(c)} = {p}) < 700; " +
                $"{c.Local("i")} += ({q} & 0) + 1) {{ {R(c)} = {R(c)} * 3 + {c.Local("i")} + {K(c)} + 1; }}"),
        For("for-increment-condition", static (c, p, q) => ($"int {c.Local("i")} = 0, {c.Local("k")} = 0", $"{c.Local("k")} < ({c.Local("k")} == 0 ? 2 : ({q} & 0) + 2)", $"{c.Local("i")} += {p}, {c.Local("k")}++")),
        For("for-init-list", static (c, p, q) => ($"{c.Local("i")} = {p}, {c.Local("k")} = {q} & 0", $"{c.Local("k")} < 2", $"{c.Local("k")}++"), declaresOutside: true),
        For("for-increment-list", static (c, p, q) => ($"int {c.Local("i")} = 0, {c.Local("k")} = 0", $"{c.Local("k")} < 2", $"{c.Local("i")} += {p}, {c.Local("k")} += ({q} & 0) + 1")),
        new(
            "self-initializer",
            static (c, p, q) => $"int {c.Local("t")} = ({c.Local("t")} = {p}) + {q} + {c.Local("t")}; {R(c)} = {c.Local("t")};"),
        new("lifted-or", static (c, p, q) => $"int? {c.Local("n")} = {p} | (int?)({q}); {R(c)} = {c.Local("n")} ?? 5;"),
        new(
            MatrixAxes.ConditionalAccess,
            static (c, p, q) => $"{R(c)} = ((Duo?)new Duo({p}, 1))?.Add({q}) ?? 5;"),
        new(
            "element-field-target",
            static (c, p, q) =>
                $"Duo* {c.Local("n")} = stackalloc Duo[2]; {c.Local("n")}[0] = new Duo(1, 2); {c.Local("n")}[1] = new Duo(3, 4); " +
                $"{c.Local("n")}[{p} & 1].A = {q}; " +
                $"{R(c)} = {c.Local("n")}[0].A + {c.Local("n")}[1].A * 3 + {c.Local("n")}[0].B * 5;"),
        // P is the second argument and Q the call itself, which writes x through the first one
        new(MatrixAxes.RefAndValue, static (c, p, q) => $"{R(c)} = {q};"),
    ];

    private static MatrixForm For(
        string name,
        Func<MatrixCellNames, string, string, (string Initializer, string Condition, string Increment)> header,
        bool declaresOutside = false) =>
        new(name, (c, p, q) =>
        {
            var (initializer, condition, increment) = header(c, p, q);
            string outside = declaresOutside ? $"int {c.Local("i")}, {c.Local("k")}; " : string.Empty;
            return $"{R(c)} = 0; {outside}for ({initializer}; {condition}; {increment}) " +
                $"{{ {R(c)} = {R(c)} * 3 + {c.Local("i")} + 1; }}";
        });

    // A form in which p only decides what is evaluated: every thread must decide the same, as the later operand may hold a
    // split point, so the value of p goes into r of its own
    private static string Kept(MatrixCellNames c, string value) =>
        $"int {K(c)}; {R(c)} = {value}; {R(c)} += {K(c)} * 3;";

    private static string FourZeros(MatrixCellNames c) =>
        $"int* {c.Local("n")} = stackalloc int[4]; " +
        $"{c.Local("n")}[0] = 0; {c.Local("n")}[1] = 0; {c.Local("n")}[2] = 0; {c.Local("n")}[3] = 0;";

    private static string SumOfFour(MatrixCellNames c) =>
        $"{c.Local("n")}[0] + {c.Local("n")}[1] * 3 + {c.Local("n")}[2] * 5 + {c.Local("n")}[3] * 7";

    private static string K(MatrixCellNames c) => c.Local("k");

    private static string R(MatrixCellNames c) => c.Local("r");

    private static string ReadDuo(MatrixCellNames c) => $"{R(c)} = {c.Local("o")}.A * 3 + {c.Local("o")}.B;";
}

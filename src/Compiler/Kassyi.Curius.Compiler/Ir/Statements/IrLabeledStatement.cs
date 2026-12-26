namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>A statement with a label the user wrote (<c>L: statement</c>), or a label alone (<c>L: ;</c>).</summary>
/// <param name="label">The label, of kind <see cref="IrLabelKind.User"/>.</param>
/// <param name="statement">
/// The statement, or <see langword="null"/> for <c>L: ;</c>. A pass that puts statements before it puts them inside
/// the label, as <c>L: { ...; statement }</c>.
/// </param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrLabeledStatement(IrLabel label, IrStatement? statement, IrSource source)
    : IrStatement(source)
{
    /// <summary>The label.</summary>
    public IrLabel Label { get; } = label;

    /// <summary>The statement, or <see langword="null"/> for <c>L: ;</c>.</summary>
    public IrStatement? Statement { get; } = statement;

    /// <summary>This node with the given statement; this node itself when it is the same.</summary>
    public IrLabeledStatement Update(IrStatement? statement) =>
        statement == Statement ? this : KeepSpelling(new IrLabeledStatement(Label, statement, Source));
}

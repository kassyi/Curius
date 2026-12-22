namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>
/// A <see langword="break"/>, <see langword="continue"/> or <see langword="goto"/>: a leaf that names the label it
/// goes to. The owner of the label is found by scope, as the declaration of a variable is, so the tree stays a tree.
/// </summary>
/// <remarks>
/// A <see langword="break"/> or <see langword="continue"/> always goes to a label of the nearest enclosing loop; one
/// to an outer loop (C# 15 <c>break L;</c>) stays opaque.
/// </remarks>
/// <param name="target">The label the jump goes to.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrJump(IrLabel target, IrSource source) : IrStatement(source)
{
    /// <summary>The label the jump goes to.</summary>
    public IrLabel Target { get; } = target;

    /// <summary>What the jump is written as, from the kind of its target.</summary>
    public IrJumpKind Kind => Target.Kind switch
    {
        IrLabelKind.Exit => IrJumpKind.Break,
        IrLabelKind.Continue => IrJumpKind.Continue,
        IrLabelKind.User => IrJumpKind.GoTo,
        _ => throw new InvalidOperationException($"A jump to a label of kind {Target.Kind}.")
    };
}

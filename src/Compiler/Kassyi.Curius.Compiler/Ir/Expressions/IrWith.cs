namespace Kassyi.Curius.Compiler.Ir.Expressions;

/// <summary>
/// A copy of a struct value with members assigned, <c>v with { F = w }</c>: the operand is evaluated and copied first,
/// then the values of the members in the order written; the member assignments target the copy
/// (<see cref="IrInitializedObject"/>).
/// </summary>
/// <remarks>
/// The split pass also writes what is left of <c>new S(args) { F = w }</c> as this node, once the constructor ran into a
/// temporary (<see cref="Splitting.IrSpillConstruction"/>): its source is then the creation.
/// </remarks>
/// <param name="operand">The value copied.</param>
/// <param name="initializers">The member assignments, in the order written.</param>
/// <param name="type">The struct type.</param>
/// <param name="category">How the holder uses the value.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrWith(IrExpression operand, ImmutableArray<IrAssignment> initializers, ITypeSymbol type,
    IrCategory category, IrSource source)
    : IrExpression(type, category, default, source)
{
    /// <summary>The value copied.</summary>
    public IrExpression Operand { get; } = operand;

    /// <summary>The member assignments, in the order written.</summary>
    public ImmutableArray<IrAssignment> Initializers { get; } = initializers;

    /// <summary>This node with the given children; this node itself when they are the same.</summary>
    public IrWith Update(IrExpression operand, ImmutableArray<IrAssignment> initializers) =>
        operand == Operand && initializers == Initializers
            ? this
            : KeepSpelling(new IrWith(operand, initializers, Type, Category, Source));
}

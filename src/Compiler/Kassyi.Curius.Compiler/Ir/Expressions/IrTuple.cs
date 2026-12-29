namespace Kassyi.Curius.Compiler.Ir.Expressions;

/// <summary>A tuple literal <c>(a, b)</c>: its elements are evaluated from left to right.</summary>
/// <remarks>Building the tuple has no effect besides those of its elements.</remarks>
/// <param name="elements">The elements in source order; a nested tuple literal is an element.</param>
/// <param name="type">The type of the tuple.</param>
/// <param name="category">How the holder uses the tuple.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrTuple(ImmutableArray<IrExpression> elements, ITypeSymbol type, IrCategory category,
    IrSource source) : IrExpression(type, category, default, source)
{
    /// <summary>The elements in source order.</summary>
    public ImmutableArray<IrExpression> Elements { get; } = elements;

    /// <summary>This node with the given elements; this node itself when they are the same.</summary>
    public IrTuple Update(ImmutableArray<IrExpression> elements) =>
        elements == Elements ? this : KeepSpelling(new IrTuple(elements, Type, Category, Source));
}

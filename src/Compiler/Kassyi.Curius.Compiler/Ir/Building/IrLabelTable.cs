namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>
/// The labels of one build: one <see cref="IrLabel"/> per label symbol, made by its owner (a labeled statement or a
/// loop the builder builds) before any statement is built, so that a forward <see langword="goto"/> finds its label.
/// </summary>
/// <remarks>
/// A jump only looks a label up. A miss means that no node owns the target (the exit label of a
/// <see langword="switch"/>, a <c>goto case</c>, a loop kept opaque), and the jump stays opaque.
/// </remarks>
internal sealed class IrLabelTable
{
    private readonly Dictionary<ILabelSymbol, IrLabel> _labels = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ILabelSymbol, IOperation> _owners = new(SymbolEqualityComparer.Default);

    /// <summary>Makes the label of <paramref name="symbol"/>, owned by <paramref name="owner"/>.</summary>
    /// <exception cref="InvalidOperationException">The label was made before.</exception>
    public IrLabel Register(ILabelSymbol symbol, IrLabelKind kind, IOperation owner, IrSource source)
    {
        if (_labels.ContainsKey(symbol))
        {
            throw new InvalidOperationException($"The label {symbol.Name} has two owners.");
        }

        var label = new IrLabel(symbol, kind, source);
        _labels.Add(symbol, label);
        _owners.Add(symbol, owner);
        return label;
    }

    /// <summary>The label of <paramref name="symbol"/>, when an owner made it.</summary>
    public bool TryGet(ILabelSymbol symbol, [NotNullWhen(true)] out IrLabel? label) =>
        _labels.TryGetValue(symbol, out label);

    /// <summary>
    /// The operation that owns the label of <paramref name="symbol"/>: a labeled operation or a loop.
    /// </summary>
    public bool TryGetOwner(ILabelSymbol symbol, [NotNullWhen(true)] out IOperation? owner) =>
        _owners.TryGetValue(symbol, out owner);
}

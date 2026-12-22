namespace Kassyi.Curius.Compiler.Ir;

/// <summary>
/// A place a jump goes to: a label the user wrote, or the continue or exit place of a loop. Compared by reference, as a
/// variable is: one instance per label symbol in a build, shared by the owner and every jump to it.
/// </summary>
/// <param name="symbol">The label symbol Roslyn gives the label.</param>
/// <param name="kind">Who owns the label.</param>
/// <param name="source">Where the owner (the labeled statement or the loop) comes from.</param>
internal sealed class IrLabel(ILabelSymbol symbol, IrLabelKind kind, IrSource source)
{
    /// <summary>The label symbol Roslyn gives the label.</summary>
    public ILabelSymbol Symbol { get; } = symbol;

    /// <summary>
    /// The name of the label; a writer spells it only for a <see cref="IrLabelKind.User"/> label, since the names of
    /// the labels of a loop are made by the compiler.
    /// </summary>
    public string Name => Symbol.Name;

    /// <summary>Who owns the label.</summary>
    public IrLabelKind Kind { get; } = kind;

    /// <summary>Where the owner comes from.</summary>
    public IrSource Source { get; } = source;
}

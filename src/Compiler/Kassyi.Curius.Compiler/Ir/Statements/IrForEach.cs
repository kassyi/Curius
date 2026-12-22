using Kassyi.Curius.Compiler.Ir.Decisions;

namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>
/// A <see langword="foreach"/> loop over an array, a span or an inline array: the collection is evaluated once, then
/// the body runs for each element in index order. Every other collection stays opaque.
/// </summary>
/// <param name="collection">
/// The collection as written, without the conversion to <see cref="System.Collections.IEnumerable"/> Roslyn adds to
/// an array.
/// </param>
/// <param name="variable">The iteration variable, whose scope is the body.</param>
/// <param name="collectionKind">What the collection is.</param>
/// <param name="element">How the iteration variable holds an element.</param>
/// <param name="body">The statement run for each element.</param>
/// <param name="continueLabel">Where a <see langword="continue"/> of the loop goes: the next element.</param>
/// <param name="exitLabel">Where a <see langword="break"/> of the loop goes.</param>
/// <param name="source">Where the node comes from.</param>
/// <param name="decision">
/// The null check of the collection; <see langword="null"/> before the decision pass, never for "no check".
/// </param>
internal sealed class IrForEach(IrExpression collection, IrVariable variable, IrForEachCollection collectionKind,
    IrForEachElement element, IrStatement body, IrLabel continueLabel, IrLabel exitLabel, IrSource source,
    IrForEachDecision? decision = null) : IrLoop(body, continueLabel, exitLabel, source)
{
    /// <summary>The collection as written.</summary>
    public IrExpression Collection { get; } = collection;

    /// <summary>The iteration variable, whose scope is the body.</summary>
    public IrVariable Variable { get; } = variable;

    /// <summary>What the collection is.</summary>
    public IrForEachCollection CollectionKind { get; } = collectionKind;

    /// <summary>How the iteration variable holds an element.</summary>
    public IrForEachElement Element { get; } = element;

    /// <summary>The null check of the collection; <see langword="null"/> when not decided yet.</summary>
    public IrForEachDecision? Decision { get; } = decision;

    /// <summary>
    /// This node with the given children; this node itself when they are the same. The decision is kept only when
    /// the collection is the same node, since it was decided for that node.
    /// </summary>
    public IrForEach Update(IrExpression collection, IrStatement body) =>
        collection == Collection && body == Body
            ? this
            : KeepSpelling(new IrForEach(collection, Variable, CollectionKind, Element, body, ContinueLabel,
                ExitLabel, Source, collection == Collection ? Decision : null));

    /// <summary>This node with <paramref name="decision"/>; this node itself when it is the same.</summary>
    public IrForEach WithDecision(IrForEachDecision decision) =>
        decision == Decision
            ? this
            : KeepSpelling(new IrForEach(Collection, Variable, CollectionKind, Element, Body, ContinueLabel,
                ExitLabel, Source, decision));
}

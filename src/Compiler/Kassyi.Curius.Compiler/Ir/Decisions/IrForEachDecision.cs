namespace Kassyi.Curius.Compiler.Ir.Decisions;

/// <summary>
/// The decision for an <see cref="Statements.IrForEach"/>: whether its collection is checked for null.
/// </summary>
/// <param name="collectionSite">
/// Where a null collection reports; <see langword="null"/> when no check is needed: a span, an inline array, or an
/// array proven non-null.
/// </param>
internal sealed class IrForEachDecision(IrErrorSite? collectionSite) : IrDecision
{
    /// <summary>Where a null collection reports; <see langword="null"/> when no check is needed.</summary>
    public IrErrorSite? CollectionSite { get; } = collectionSite;
}

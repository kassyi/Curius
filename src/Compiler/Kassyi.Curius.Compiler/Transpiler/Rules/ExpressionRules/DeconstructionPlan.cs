namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// The decision of how a deconstruction assignment is written; no text (<see cref="DeconstructionPlanner"/>).
/// </summary>
/// <param name="Targets">The targets of the left side in source order, nested ones flattened.</param>
/// <param name="Value">The right side, paired with the shape of the left side.</param>
internal readonly record struct DeconstructionPlan(ImmutableArray<DeconstructionTarget> Targets,
    DeconstructionValue Value);

/// <summary>A target of the flattened left side.</summary>
/// <param name="Node">The expression or the designation that names the location, or null for a discard.</param>
/// <param name="Location">The effects of finding the location.</param>
/// <param name="Root">What a store to the target changes (<see cref="ExpressionEffects.OfStore"/>).</param>
/// <param name="IsRefProperty">
/// Whether the target is a property that returns a <c>ref</c>: naming its location runs the getter, which
/// <paramref name="Location"/> does not show.
/// </param>
internal readonly record struct DeconstructionTarget(SyntaxNode? Node, ExpressionEffects Location, VariableSet Root,
    bool IsRefProperty = false);

/// <summary>The right side of a deconstruction, or a part of it, paired with the shape of the left side.</summary>
internal abstract record DeconstructionValue
{
    /// <summary>An expression that gives the value of one target.</summary>
    internal sealed record Leaf(ExpressionSyntax Expression, int TargetIndex) : DeconstructionValue;

    /// <summary>The elements of a tuple literal.</summary>
    internal sealed record Tuple(ImmutableArray<DeconstructionValue> Elements) : DeconstructionValue;

    /// <summary>
    /// A value of a tuple type: it is evaluated once into <c>__curius_tuple_src_&lt;Id&gt;</c>, and each element is
    /// read from it.
    /// </summary>
    internal sealed record TupleSource(ExpressionSyntax Source, int Id, DeconstructionValue Elements)
        : DeconstructionValue;

    /// <summary>
    /// The element of a tuple source, as its C++ member path (<c>__curius_tuple_src_0.Rest.Item2</c>), and the
    /// conversions C# makes of it on its way to the target.
    /// </summary>
    internal sealed record Path(string Text, int TargetIndex, DeconstructionConversion Conversion)
        : DeconstructionValue;

    /// <summary>
    /// A conditional. <c>ElementTypes</c> are the types of the targets from <c>FirstTarget</c> on, which both branches
    /// assign, from the tuple type of the conditional (default when it has none).
    /// </summary>
    internal sealed record Conditional(ExpressionSyntax Condition, DeconstructionValue WhenTrue,
        DeconstructionValue WhenFalse, ImmutableArray<ITypeSymbol> ElementTypes, int FirstTarget)
        : DeconstructionValue;
}

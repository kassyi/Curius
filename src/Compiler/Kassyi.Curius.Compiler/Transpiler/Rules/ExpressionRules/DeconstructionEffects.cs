namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// The effects of the values of a deconstruction, and the targets whose location they, or another target, could change.
/// </summary>
internal static class DeconstructionEffects
{
    /// <summary>The effects of every value and condition, in evaluation order.</summary>
    public static ImmutableArray<ExpressionEffects> OfValues(DeconstructionValue value, SemanticModel model)
    {
        var effects = ImmutableArray.CreateBuilder<ExpressionEffects>();
        AddValueEffects(value, model, effects);
        return effects.ToImmutable();
    }

    private static void AddValueEffects(DeconstructionValue value, SemanticModel model,
        ImmutableArray<ExpressionEffects>.Builder effects)
    {
        switch (value)
        {
            case DeconstructionValue.Leaf leaf:
                effects.Add(ExpressionEffects.Of(leaf.Expression, model));
                return;
            case DeconstructionValue.Tuple tuple:
                foreach (var element in tuple.Elements)
                {
                    AddValueEffects(element, model, effects);
                }

                return;
            case DeconstructionValue.TupleSource source:
                effects.Add(ExpressionEffects.Of(source.Source, model));
                AddConversionEffects(source.Elements, model, effects);
                return;
            case DeconstructionValue.Conditional conditional:
                effects.Add(ExpressionEffects.Of(conditional.Condition, model));
                AddValueEffects(conditional.WhenTrue, model, effects);
                AddValueEffects(conditional.WhenFalse, model, effects);
                return;
        }
    }

    // The calls of the user-defined operators that convert the elements of a tuple source to their targets, which run
    // before the stores: an operator that writes what the location of a target reads makes the target bound first
    private static void AddConversionEffects(DeconstructionValue value, SemanticModel model,
        ImmutableArray<ExpressionEffects>.Builder effects)
    {
        switch (value)
        {
            case DeconstructionValue.Tuple tuple:
                foreach (var element in tuple.Elements)
                {
                    AddConversionEffects(element, model, effects);
                }

                return;
            case DeconstructionValue.Path path:
                path.Conversion.AddOperatorEffects(model, effects);
                return;
        }
    }

    /// <summary>
    /// Whether the location of the target <paramref name="index"/> is bound to a reference before the values are
    /// evaluated, because finding it later would give another location or run in another order.
    /// </summary>
    public static bool NeedsBinding(int index, ImmutableArray<DeconstructionTarget> targets,
        ImmutableArray<ExpressionEffects> values)
    {
        // C# names the location of a ref property (runs its getter) before it evaluates the values
        if (targets[index].IsRefProperty)
        {
            return true;
        }

        var current = targets[index].Location;
        if (current.IsEmpty)
        {
            return false;
        }

        if (!current.Writes.IsEmpty)
        {
            return true;
        }

        for (var j = 0; j < index; j++)
        {
            if (current.Reads.Overlaps(targets[j].Root))
            {
                return true;
            }
        }

        for (var j = 0; j < targets.Length; j++)
        {
            if (j != index && current.InterferesWith(targets[j].Location))
            {
                return true;
            }
        }

        foreach (var value in values)
        {
            if (current.InterferesWith(value))
            {
                return true;
            }
        }

        return false;
    }
}

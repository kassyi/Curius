namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// The conversions C# makes of an element of a tuple source on its way to a target: explicitly to
/// <paramref name="Cast"/> when the source is the operand of a tuple cast (<c>((long, long))t</c>), then to the element
/// types of the conditionals it is a branch of (<c>f ? srcA : srcB</c> converts the element of <c>srcA</c> to the type
/// of the conditional), and then implicitly to <paramref name="Target"/>.
/// </summary>
/// <param name="Source">The type of the element.</param>
/// <param name="Cast">The element type of the tuple cast, if there is one.</param>
/// <param name="Target">
/// The type of the variable the element is assigned to; null for a discard or a declared variable, which has the type
/// of the element.
/// </param>
/// <param name="Origin">Where a failure is reported.</param>
/// <param name="Common">The element types of the conditionals, innermost first.</param>
internal readonly record struct DeconstructionConversion(ITypeSymbol Source, ITypeSymbol? Cast, ITypeSymbol? Target,
    SyntaxNode Origin, ImmutableArray<ITypeSymbol> Common = default)
{
    /// <summary>The type of the element before its conversion to <see cref="Target"/>.</summary>
    public ITypeSymbol Converted => !Common.IsDefaultOrEmpty ? Common[Common.Length - 1] : Cast ?? Source;

    /// <summary>
    /// The conversion that then converts the element to <paramref name="common"/>, the element type of a conditional
    /// around it.
    /// </summary>
    public DeconstructionConversion Through(ITypeSymbol common) =>
        SymbolEqualityComparer.Default.Equals(common, Converted)
            ? this
            : this with { Common = (Common.IsDefault ? ImmutableArray<ITypeSymbol>.Empty : Common).Add(common) };

    /// <summary>
    /// Whether the element is converted to the type of its variable before the store: a user-defined conversion, or one
    /// of a tuple to a tuple of other element types (also as the value of a <c>Nullable</c>), which C++ cannot make by
    /// itself.
    /// </summary>
    public bool ConvertsToTarget(Compilation compilation) =>
        Target != null &&
        !SymbolEqualityComparer.Default.Equals(Target, Converted) &&
        (compilation.ClassifyConversion(Converted, Target) is { IsUserDefined: true, MethodSymbol: not null } ||
         TupleElementConversion.ConvertsElements(Converted, Target));

    /// <summary>
    /// Whether the explicit conversion of a tuple cast converts the element, or an element of it at any depth, with a
    /// user-defined operator.
    /// </summary>
    public bool HasUserDefinedCast(Compilation compilation) =>
        Cast != null && TupleConversions.HasUserDefinedConversion(Source, Cast, compilation);

    /// <summary>
    /// Adds the calls of the user-defined operators that the conversions run, in order, to
    /// <paramref name="effects"/>.
    /// </summary>
    public void AddOperatorEffects(SemanticModel model, ImmutableArray<ExpressionEffects>.Builder effects)
    {
        // Most conversions run no operator, so the builder is made by the first one
        ImmutableArray<IMethodSymbol>.Builder? operators = null;
        var from = Source;
        if (Cast is not null)
        {
            TupleConversions.AddUserDefinedOperators(from, Cast, model.Compilation, ref operators);
            from = Cast;
        }

        if (!Common.IsDefault)
        {
            foreach (var common in Common)
            {
                TupleConversions.AddUserDefinedOperators(from, common, model.Compilation, ref operators);
                from = common;
            }
        }

        if (Target is not null)
        {
            TupleConversions.AddUserDefinedOperators(from, Target, model.Compilation, ref operators);
        }

        for (var i = 0; operators is not null && i < operators.Count; i++)
        {
            effects.Add(ExpressionEffects.OfCall(operators[i], null, model));
        }
    }
}

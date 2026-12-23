namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Plans a deconstruction: pairs the targets of the left side with the values of the right side, with the conversions
/// C# makes between them (<see cref="DeconstructionAssignment"/> writes the plan).
/// </summary>
internal static class DeconstructionPlanner
{
    /// <summary>
    /// The plan of the deconstruction <paramref name="node"/>; null when a nested left side meets a value that is not a
    /// tuple (a user-defined <c>Deconstruct</c> method).
    /// </summary>
    public static DeconstructionPlan? Create(AssignmentExpressionSyntax node, SemanticModel model)
    {
        var targets = ImmutableArray.CreateBuilder<DeconstructionTarget>();
        var next = 0;
        return CreateValue(node.Left, node.Right, targets, model, ref next) is { } value
            ? new DeconstructionPlan(targets.ToImmutable(), value)
            : null;
    }

    // Pairs the shape of the left side with the right side; null when a nested left side meets a value that is not a
    // tuple literal or a conditional. The targets are numbered from <next> in source order and added to <targets> the
    // first time (the second branch of a conditional assigns the same ones; <targets> is then null)
    private static DeconstructionValue? CreateValue(SyntaxNode left, ExpressionSyntax right,
        ImmutableArray<DeconstructionTarget>.Builder? targets, SemanticModel model, ref int next)
    {
        var shape = GetShape(left);
        if (shape.IsDefault)
        {
            targets?.Add(CreateTarget(left, model));
            return new DeconstructionValue.Leaf(right, next++);
        }

        right = right.UnwrapParentheses();
        switch (right)
        {
            case TupleExpressionSyntax tuple when tuple.Arguments.Count == shape.Length:
            {
                var elements = ImmutableArray.CreateBuilder<DeconstructionValue>(shape.Length);
                for (var i = 0; i < shape.Length; i++)
                {
                    if (CreateValue(shape[i], tuple.Arguments[i].Expression, targets, model, ref next) is not
                        { } element)
                    {
                        return null;
                    }

                    elements.Add(element);
                }

                return new DeconstructionValue.Tuple(elements.MoveToImmutable());
            }
            case ConditionalExpressionSyntax conditional:
                return CreateConditional(left, conditional, targets, model, ref next);
            default:
                return CreateTupleSource(shape, right, targets, model, ref next);
        }
    }

    // A conditional of tuples: both branches assign the same targets
    private static DeconstructionValue? CreateConditional(SyntaxNode left, ConditionalExpressionSyntax conditional,
        ImmutableArray<DeconstructionTarget>.Builder? targets, SemanticModel model, ref int next)
    {
        var firstTarget = next;
        if (CreateValue(left, conditional.WhenTrue, targets, model, ref next) is not { } whenTrue)
        {
            return null;
        }

        var end = next;
        next = firstTarget;
        if (CreateValue(left, conditional.WhenFalse, null, model, ref next) is not { } whenFalse)
        {
            return null;
        }

        var types = ImmutableArray.CreateBuilder<ITypeSymbol>(end - firstTarget);
        AddElementTypes(left, model.GetTypeSymbol(conditional) ?? model.GetConvertedTypeSymbol(conditional),
            types);
        if (types.Count != end - firstTarget)
        {
            return new DeconstructionValue.Conditional(conditional.Condition, whenTrue, whenFalse, default,
                firstTarget);
        }

        // [WHY] C# converts the branch to the type of the conditional before its elements reach their
        // variables, so an element of a tuple source is converted to that element type first: an int read as
        // float through (float, long) rounds before it is widened to a double variable
        whenTrue = AddCommonTypes(whenTrue, types, firstTarget);
        whenFalse = AddCommonTypes(whenFalse, types, firstTarget);

        // A slot that a branch writes converted to the type of its variable (a user-defined or a tuple
        // conversion, AppendConvertedElement) holds that type
        for (var k = 0; k < types.Count; k++)
        {
            if ((FindConvertedTarget(whenTrue, firstTarget + k, model.Compilation) ??
                 FindConvertedTarget(whenFalse, firstTarget + k, model.Compilation)) is { } converted)
            {
                types[k] = converted;
            }
        }

        return new DeconstructionValue.Conditional(conditional.Condition, whenTrue, whenFalse, types.MoveToImmutable(),
            firstTarget);
    }

    // <value>, a branch of a conditional whose element types of the targets <first>.. are <types>, with each element of
    // a tuple source in it converted to the element type of its target on the way (DeconstructionConversion.Common)
    private static DeconstructionValue AddCommonTypes(DeconstructionValue value,
        ImmutableArray<ITypeSymbol>.Builder types, int first)
    {
        switch (value)
        {
            case DeconstructionValue.Path path when path.TargetIndex - first is var k && k >= 0 && k < types.Count:
                return path with { Conversion = path.Conversion.Through(types[k]) };
            case DeconstructionValue.Tuple tuple:
            {
                var elements = ImmutableArray.CreateBuilder<DeconstructionValue>(tuple.Elements.Length);
                foreach (var element in tuple.Elements)
                {
                    elements.Add(AddCommonTypes(element, types, first));
                }

                return new DeconstructionValue.Tuple(elements.MoveToImmutable());
            }
            case DeconstructionValue.TupleSource source:
                return source with { Elements = AddCommonTypes(source.Elements, types, first) };
            case DeconstructionValue.Conditional conditional:
                return conditional with
                {
                    WhenTrue = AddCommonTypes(conditional.WhenTrue, types, first),
                    WhenFalse = AddCommonTypes(conditional.WhenFalse, types, first)
                };
            default:
                return value;
        }
    }

    // A value of a tuple type whose elements match the shape of the left side: it is read once, and each target takes
    // an element of it; null for any other value (a Deconstruct method)
    private static DeconstructionValue? CreateTupleSource(ImmutableArray<SyntaxNode> shape, ExpressionSyntax right,
        ImmutableArray<DeconstructionTarget>.Builder? targets, SemanticModel model, ref int next)
    {
        // An explicit tuple conversion, ((long, long))t, deconstructs t, each element converted as the cast says (C++
        // cannot convert one System_ValueTuple to another)
        INamedTypeSymbol? castType = null;
        var source = right;
        if (right is CastExpressionSyntax cast &&
            model.GetSymbol(cast) is not IMethodSymbol &&
            model.GetTypeSymbol(cast.Expression) is INamedTypeSymbol { IsTupleType: true } &&
            model.GetTypeSymbol(cast) is INamedTypeSymbol { IsTupleType: true } convertedType)
        {
            castType = convertedType;
            source = cast.Expression.UnwrapParentheses();
        }

        if (model.GetTypeSymbol(source) is not INamedTypeSymbol { IsTupleType: true } type ||
            type.TupleElements.Length != shape.Length)
        {
            return null;
        }

        var id = next;
        var path = $"{CuriusInternalNames.Lowering.TupleTempPrefix}src_{id}";
        return CreateElements(shape, type, castType, path, right, targets, model, ref next) is { } elements
            ? new DeconstructionValue.TupleSource(source, id, elements)
            : null;
    }

    // The targets of <shape> paired with the elements of <type>, which are read from <path>
    private static DeconstructionValue? CreateElements(ImmutableArray<SyntaxNode> shape, INamedTypeSymbol type,
        INamedTypeSymbol? castType, string path, SyntaxNode origin,
        ImmutableArray<DeconstructionTarget>.Builder? targets, SemanticModel model, ref int next)
    {
        var elements = ImmutableArray.CreateBuilder<DeconstructionValue>(shape.Length);
        for (var i = 0; i < shape.Length; i++)
        {
            var elementPath = path + "." + TupleElementNames.SpellIndex(i);
            var nested = GetShape(shape[i]);
            var elementCast = castType?.TupleElements[i].Type;
            if (nested.IsDefault)
            {
                targets?.Add(CreateTarget(shape[i], model));
                var conversion = new DeconstructionConversion(type.TupleElements[i].Type, elementCast,
                    GetTargetType(shape[i], model), origin);
                elements.Add(new DeconstructionValue.Path(elementPath, next++, conversion));
                continue;
            }

            if (type.TupleElements[i].Type is not INamedTypeSymbol { IsTupleType: true } nestedType ||
                nestedType.TupleElements.Length != nested.Length ||
                CreateElements(nested, nestedType, elementCast as INamedTypeSymbol, elementPath, origin, targets, model,
                    ref next) is not { } nestedValue)
            {
                return null;
            }

            elements.Add(nestedValue);
        }

        return new DeconstructionValue.Tuple(elements.MoveToImmutable());
    }

    // The type of the variable that a target names, which C# converts the element to; null for a discard and for a
    // variable that the deconstruction declares (it has the type of the element)
    private static ITypeSymbol? GetTargetType(SyntaxNode target, SemanticModel model) => target switch
    {
        ExpressionSyntax expression when !model.IsDiscard(expression) => model.GetTypeSymbol(expression),
        _ => null
    };

    // The elements of a nested left side, or default for a single target
    private static ImmutableArray<SyntaxNode> GetShape(SyntaxNode left)
    {
        switch (left)
        {
            case TupleExpressionSyntax tuple:
            {
                var elements = ImmutableArray.CreateBuilder<SyntaxNode>(tuple.Arguments.Count);
                foreach (var argument in tuple.Arguments)
                {
                    elements.Add(argument.Expression);
                }

                return elements.MoveToImmutable();
            }
            case DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax designation }:
                return GetShape(designation);
            case ParenthesizedVariableDesignationSyntax designation:
            {
                var elements = ImmutableArray.CreateBuilder<SyntaxNode>(designation.Variables.Count);
                foreach (var variable in designation.Variables)
                {
                    elements.Add(variable);
                }

                return elements.MoveToImmutable();
            }
            default:
                return default;
        }
    }

    private static DeconstructionTarget CreateTarget(SyntaxNode node, SemanticModel model) => node switch
    {
        DiscardDesignationSyntax => default,
        ExpressionSyntax expression when model.IsDiscard(expression) => default,
        // A variable declared by the deconstruction: its location is found without evaluating anything
        SingleVariableDesignationSyntax or DeclarationExpressionSyntax =>
            new DeconstructionTarget(node, default, default),
        // C# names every target location (an array element with its null and bounds check, ldelema) before it evaluates
        // the values, unlike a simple assignment, which checks its element when it stores
        ExpressionSyntax expression => CreateLocationTarget(WithoutNullForgiving(expression), model),
        _ => default
    };

    private static DeconstructionTarget CreateLocationTarget(ExpressionSyntax location, SemanticModel model) =>
        new(location, ExpressionEffects.OfLocation(location, model), ExpressionEffects.RootOf(location, model),
            MemberEffects.IsRefPropertyAccess(location, model));

    // x! is the variable x, and a property behind it is still written by its setter. The parentheses inside stay: C++
    // reads c ? x : y = v as c ? x : (y = v)
    private static ExpressionSyntax WithoutNullForgiving(ExpressionSyntax target)
    {
        while (target.UnwrapParentheses() is PostfixUnaryExpressionSyntax
               {
                   RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
               } suppressed)
        {
            target = suppressed.Operand;
        }

        return target;
    }

    // The element types of a tuple type, flattened as the left side is nested
    private static void AddElementTypes(SyntaxNode left, ITypeSymbol? type, ImmutableArray<ITypeSymbol>.Builder types)
    {
        var shape = GetShape(left);
        if (shape.IsDefault)
        {
            if (type != null)
            {
                types.Add(type);
            }

            return;
        }

        if (type is not INamedTypeSymbol { IsTupleType: true, TupleElements: var elements } ||
            elements.Length != shape.Length)
        {
            return;
        }

        for (var i = 0; i < shape.Length; i++)
        {
            AddElementTypes(shape[i], elements[i].Type, types);
        }
    }

    /// <summary>The first conditional whose element temporaries C++ cannot declare before its branches.</summary>
    public static ExpressionSyntax? FindUndeclarableType(DeconstructionValue value)
    {
        switch (value)
        {
            case DeconstructionValue.Tuple tuple:
                foreach (var element in tuple.Elements)
                {
                    if (FindUndeclarableType(element) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            case DeconstructionValue.TupleSource source:
                return FindUndeclarableType(source.Elements);
            case DeconstructionValue.Conditional conditional:
                if (conditional.ElementTypes.IsDefault ||
                    !conditional.ElementTypes
                        .AsStackEnumerable()
                        .All(static type => TypeMapping.HasDirectCppType(type)))
                {
                    return conditional.Condition.Parent as ExpressionSyntax;
                }

                return FindUndeclarableType(conditional.WhenTrue) ?? FindUndeclarableType(conditional.WhenFalse);
            default:
                return null;
        }
    }

    // The type of the variable of the target <index> when <value> writes it converted to that type
    // (DeconstructionConversion.ConvertsToTarget);
    // null otherwise
    private static ITypeSymbol? FindConvertedTarget(DeconstructionValue value, int index, Compilation compilation)
    {
        switch (value)
        {
            case DeconstructionValue.Path path when path.TargetIndex == index:
                return path.Conversion.ConvertsToTarget(compilation) ? path.Conversion.Target : null;
            case DeconstructionValue.Tuple tuple:
                foreach (var element in tuple.Elements)
                {
                    if (FindConvertedTarget(element, index, compilation) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            case DeconstructionValue.TupleSource source:
                return FindConvertedTarget(source.Elements, index, compilation);
            case DeconstructionValue.Conditional conditional:
                return FindConvertedTarget(conditional.WhenTrue, index, compilation) ??
                       FindConvertedTarget(conditional.WhenFalse, index, compilation);
            default:
                return null;
        }
    }

}

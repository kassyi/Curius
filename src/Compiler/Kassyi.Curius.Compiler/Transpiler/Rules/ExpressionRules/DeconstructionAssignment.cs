using System.Buffers;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Writes a deconstruction assignment (<c>(a, (b, c)) = (x, (y, z))</c>, <c>var (p, q) = f ? (x, y) : (y, x)</c>) and
/// an assignment to a discard (<c>_ = x</c>).
/// </summary>
/// <remarks>
/// <para>
/// C# finds the locations of the targets from left to right, then evaluates the right side (only one branch of a
/// conditional), then assigns the elements from left to right (C# spec §12.21.2, #996, #1102). Nested tuples on both
/// sides are flattened into one list of targets and one list of values in source order; the values are evaluated into
/// <c>__curius_tuple_&lt;i&gt;</c> inside an immediately invoked lambda, so that a swap reads every value before it
/// writes. A conditional value declares the temporaries of its elements with the types of its tuple type and assigns
/// them in an <c>if</c>:
/// </para>
/// <code>
/// (a, b) = f ? (b, a) : (a, b);
/// ([&amp;]() { int __curius_tuple_0{}; int __curius_tuple_1{};
///   if (f) { __curius_tuple_0 = b; __curius_tuple_1 = a; } else { __curius_tuple_0 = a; __curius_tuple_1 = b; }
///   a = __curius_tuple_0; b = __curius_tuple_1; }());
/// </code>
/// <para>
/// A target whose location evaluation writes something, reads a variable that an earlier target writes, or interferes
/// with another target or a value is bound to a reference first. A discard keeps only the evaluation of its value
/// (#1289); the variables of a deconstruction declaration are declared before the statement
/// (<see cref="StatementPrelude"/>).
/// </para>
/// </remarks>
internal static class DeconstructionAssignment
{
    /// <summary>The CURI0003 text for a deconstruction whose right side is neither a tuple nor a tuple literal.</summary>
    public const string ValueNotATuple =
        "deconstruction of a value that is not a tuple literal and has no tuple type (a user-defined Deconstruct method has no device form: read the fields into locals instead)";

    /// <summary>The CURI0003 text for a deconstruction assignment whose value (a tuple) is used.</summary>
    public const string ValueUsed = "deconstruction assignment whose value is used";

    /// <summary>The CURI0003 text for a tuple cast whose element conversion is a user-defined operator.</summary>
    public const string ElementUserDefinedCast =
        "tuple conversion that converts an element with a user-defined operator (convert the elements one by one)";

    /// <summary>The CURI0003 text for a conditional whose element type C++ cannot declare before the branches.</summary>
    public const string UndeclarableElementType = "deconstruction of a conditional whose element type is generic";

    // A target of the flattened left side: an expression or a designation that names the location, or null for a discard
    // IsRefProperty: the target is a property that returns a ref; naming its location runs the getter, which the
    // effects of the location do not show
    private readonly record struct Target(
        SyntaxNode? Node, ExpressionEffects Location, VariableSet Root, bool IsRefProperty = false);

    // The right side, paired with the shape of the left side
    private abstract record Value;

    private sealed record LeafValue(ExpressionSyntax Expression, int TargetIndex) : Value;

    private sealed record TupleValue(ImmutableArray<Value> Elements) : Value;

    // A value of a tuple type: it is evaluated once into __curius_tuple_src_<Id>, and each element is read from it
    private sealed record TupleSourceValue(ExpressionSyntax Source, int Id, Value Elements) : Value;

    // The element of a tuple source, as its C++ member path (__curius_tuple_src_0.Rest.Item2), and the conversions C#
    // makes of it on its way to the target
    private sealed record PathValue(string Path, int TargetIndex, ElementConversion Conversion) : Value;

    // An element of a tuple source of the type Source, converted explicitly to Cast when the source is the operand of a
    // tuple cast (((long, long))t), then to the element types of the conditionals it is a branch of (Common, innermost
    // first: f ? srcA : srcB converts the element of srcA to the type of the conditional), and then implicitly to Target
    // (the type of the variable it is assigned to; null for a discard or a declared variable, which has the type of the
    // element). Origin is where a failure is reported.
    private readonly record struct ElementConversion(ITypeSymbol Source, ITypeSymbol? Cast, ITypeSymbol? Target,
        SyntaxNode Origin, ImmutableArray<ITypeSymbol> Common = default)
    {
        // The type of the element before its conversion to Target
        public ITypeSymbol Converted => !Common.IsDefaultOrEmpty ? Common[Common.Length - 1] : Cast ?? Source;

        // The conversion that then converts the element to <common>, the element type of a conditional around it
        public ElementConversion Through(ITypeSymbol common) =>
            SymbolEqualityComparer.Default.Equals(common, Converted)
                ? this
                : this with { Common = (Common.IsDefault ? ImmutableArray<ITypeSymbol>.Empty : Common).Add(common) };
    }

    // The types of the targets FirstTarget.. that both branches assign, from the tuple type of the conditional (default
    // when it has none)
    private sealed record ConditionalValue(ExpressionSyntax Condition, Value WhenTrue, Value WhenFalse,
        ImmutableArray<ITypeSymbol> ElementTypes, int FirstTarget) : Value;

    // The bound temporary of a computed property target is its receiver's, which the store writes by visiting it
    private const int ReceiverBound = int.MaxValue;

    private readonly record struct Plan(ImmutableArray<Target> Targets, Value Value);

    /// <summary>Whether <paramref name="node"/> is a deconstruction (its left side is a tuple or a <c>var (...)</c>).</summary>
    public static bool IsDeconstruction(AssignmentExpressionSyntax node) =>
        node.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
        node.Left is TupleExpressionSyntax or
            DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax };

    /// <summary>
    /// Writes the assignment <paramref name="node"/> to a discard as its right side: <c>(void)(&lt;right&gt;)</c> as a
    /// statement, <c>(&lt;right&gt;)</c> where its value is used.
    /// </summary>
    public static void AppendDiscardedValue(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.AppendIf(!IntegerSemanticsEmitter.IsValueUsed(node, context.Query.SemanticModel), "(void)");
        using (writer.Parentheses())
        {
            context.Visitor.Visit(node.Right);
        }
    }

    /// <summary>Writes the deconstruction <paramref name="node"/>, or reports why it cannot be written.</summary>
    public static void Transpile(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (IntegerSemanticsEmitter.IsValueUsed(node, model))
        {
            Fail(node, ValueUsed, ref context);
            return;
        }

        var targets = ImmutableArray.CreateBuilder<Target>();
        var next = 0;
        if (CreateValue(node.Left, node.Right, targets, model, ref next) is not { } value)
        {
            Fail(node.Right, ValueNotATuple, ref context);
            return;
        }

        if (FindUndeclarableType(value) is { } conditional)
        {
            Fail(conditional, UndeclarableElementType, ref context);
            return;
        }

        Emit(new Plan(targets.ToImmutable(), value), ref context);
    }

    // Pairs the shape of the left side with the right side; null when a nested left side meets a value that is not a
    // tuple literal or a conditional. The targets are numbered from <next> in source order and added to <targets> the
    // first time (the second branch of a conditional assigns the same ones; <targets> is then null)
    private static Value? CreateValue(SyntaxNode left, ExpressionSyntax right, ImmutableArray<Target>.Builder? targets,
        SemanticModel model, ref int next)
    {
        var shape = GetShape(left);
        if (shape.IsDefault)
        {
            targets?.Add(CreateTarget(left, model));
            return new LeafValue(right, next++);
        }

        right = right.UnwrapParentheses();
        switch (right)
        {
            case TupleExpressionSyntax tuple when tuple.Arguments.Count == shape.Length:
            {
                var elements = ImmutableArray.CreateBuilder<Value>(shape.Length);
                for (var i = 0; i < shape.Length; i++)
                {
                    if (CreateValue(shape[i], tuple.Arguments[i].Expression, targets, model, ref next) is not
                        { } element)
                    {
                        return null;
                    }

                    elements.Add(element);
                }

                return new TupleValue(elements.MoveToImmutable());
            }
            case ConditionalExpressionSyntax conditional:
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
                    return new ConditionalValue(conditional.Condition, whenTrue, whenFalse, default, firstTarget);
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

                return new ConditionalValue(conditional.Condition, whenTrue, whenFalse, types.MoveToImmutable(),
                    firstTarget);
            }
            default:
                return CreateTupleSource(shape, right, targets, model, ref next);
        }
    }

    // <value>, a branch of a conditional whose element types of the targets <first>.. are <types>, with each element of a
    // tuple source in it converted to the element type of its target on the way (ElementConversion.Common)
    private static Value AddCommonTypes(Value value, ImmutableArray<ITypeSymbol>.Builder types, int first)
    {
        switch (value)
        {
            case PathValue path when path.TargetIndex - first is var k && k >= 0 && k < types.Count:
                return path with { Conversion = path.Conversion.Through(types[k]) };
            case TupleValue tuple:
            {
                var elements = ImmutableArray.CreateBuilder<Value>(tuple.Elements.Length);
                foreach (var element in tuple.Elements)
                {
                    elements.Add(AddCommonTypes(element, types, first));
                }

                return new TupleValue(elements.MoveToImmutable());
            }
            case TupleSourceValue source:
                return source with { Elements = AddCommonTypes(source.Elements, types, first) };
            case ConditionalValue conditional:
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
    private static Value? CreateTupleSource(ImmutableArray<SyntaxNode> shape, ExpressionSyntax right,
        ImmutableArray<Target>.Builder? targets, SemanticModel model, ref int next)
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
            ? new TupleSourceValue(source, id, elements)
            : null;
    }

    // The targets of <shape> paired with the elements of <type>, which are read from <path>
    private static Value? CreateElements(ImmutableArray<SyntaxNode> shape, INamedTypeSymbol type,
        INamedTypeSymbol? castType, string path, SyntaxNode origin, ImmutableArray<Target>.Builder? targets,
        SemanticModel model, ref int next)
    {
        var elements = ImmutableArray.CreateBuilder<Value>(shape.Length);
        for (var i = 0; i < shape.Length; i++)
        {
            var elementPath = path + "." + TupleElementNames.SpellIndex(i);
            var nested = GetShape(shape[i]);
            var elementCast = castType?.TupleElements[i].Type;
            if (nested.IsDefault)
            {
                targets?.Add(CreateTarget(shape[i], model));
                var conversion = new ElementConversion(type.TupleElements[i].Type, elementCast,
                    GetTargetType(shape[i], model), origin);
                elements.Add(new PathValue(elementPath, next++, conversion));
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

        return new TupleValue(elements.MoveToImmutable());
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

    private static Target CreateTarget(SyntaxNode node, SemanticModel model) => node switch
    {
        DiscardDesignationSyntax => default,
        ExpressionSyntax expression when model.IsDiscard(expression) => default,
        // A variable declared by the deconstruction: its location is found without evaluating anything
        SingleVariableDesignationSyntax or DeclarationExpressionSyntax => new Target(node, default, default),
        // C# names every target location (an array element with its null and bounds check, ldelema) before it evaluates
        // the values, unlike a simple assignment, which checks its element when it stores
        ExpressionSyntax expression => new Target(expression, ExpressionEffects.OfLocation(expression, model),
            ExpressionEffects.RootOf(expression, model), MemberEffects.IsRefPropertyAccess(expression, model)),
        _ => default
    };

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

    // The first conditional whose element temporaries C++ cannot declare before its branches
    private static ExpressionSyntax? FindUndeclarableType(Value value)
    {
        switch (value)
        {
            case TupleValue tuple:
                foreach (var element in tuple.Elements)
                {
                    if (FindUndeclarableType(element) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            case TupleSourceValue source:
                return FindUndeclarableType(source.Elements);
            case ConditionalValue conditional:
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

    private static void Emit(in Plan plan, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var targets = plan.Targets;
        var values = ImmutableArray.CreateBuilder<ExpressionEffects>();
        AddValueEffects(plan.Value, model, values);
        var boundTargets = ArrayPool<int>.Shared.Rent(targets.Length);
        var boundPaths = new UnalignedMemberPath?[targets.Length];
        var spilled = context.Emitter.SpilledExpressions;
        try
        {
            boundTargets.AsSpan(0, targets.Length).Fill(-1);
            using (context.Emitter.Writer.ImmediatelyInvokedLambda())
            {
                for (var i = 0; i < targets.Length; i++)
                {
                    boundTargets[i] = targets[i].Node is ExpressionSyntax target && NeedsBinding(i, targets, values)
                        ? BindTarget(target, ref context, out boundPaths[i])
                        : -1;
                }

                EmitValue(plan.Value, plan, declared: false, ref context);
                for (var i = 0; i < targets.Length; i++)
                {
                    EmitStore(targets[i].Node, boundTargets[i], boundPaths[i], i, ref context);
                }
            }
        }
        finally
        {
            for (var i = 0; i < targets.Length; i++)
            {
                if (boundTargets[i] == ReceiverBound &&
                    targets[i].Node is ExpressionSyntax target &&
                    target.UnwrapParentheses() is MemberAccessExpressionSyntax
                    {
                        Expression: var receiver
                    })
                {
                    spilled.Remove(receiver);
                }
            }

            ArrayPool<int>.Shared.Return(boundTargets);
        }
    }

    // A target is bound to a reference (auto&& __curius_seq_<n> = <target>); a property whose setter is called cannot
    // be, so its
    // receiver is, and the setter is called on it. Returns the temporary, or ReceiverBound for a receiver (the store
    // visits the target, which writes the receiver's temporary)
    private static int BindTarget(ExpressionSyntax target, ref TranspileContext context,
        out UnalignedMemberPath? path)
    {
        path = null;
        if (!PropertyAccessorCallEmitter.CallsSetter(target, ref context))
        {
            var location = EvaluationOrder.DeclareLocation(ref context, target);
            path = location.Path;
            return location.Temp;
        }

        if (target.UnwrapParentheses() is MemberAccessExpressionSyntax { Expression: var receiver })
        {
            context.Emitter.SpilledExpressions[receiver] =
                EvaluationOrder.DeclareTemp(ref context, receiver, reference: true);
        }

        return ReceiverBound;
    }

    // <target> = __curius_tuple_<i>; (<target>(__curius_tuple_<i>); for a setter call); nothing for a discard
    private static void EmitStore(SyntaxNode? target, int bound, UnalignedMemberPath? path, int index,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (target == null)
        {
            return;
        }

        if (target is ExpressionSyntax expression &&
            PropertyAccessorCallEmitter.CallsSetter(expression, ref context))
        {
            context.Visitor.Visit(expression);
            using (writer.Parentheses())
            {
                writer.Append($"{CuriusInternalNames.Lowering.TupleTempPrefix}{index}");
            }

            writer.AppendLine(";");
            return;
        }

        if (bound >= 0)
        {
            EvaluationOrder.AppendLocation(ref context, new EvaluationOrder.LocationTemp(bound, path));
        }
        else
        {
            context.Visitor.Visit(target);
        }

        writer
            .Append($" = {CuriusInternalNames.Lowering.TupleTempPrefix}{index}")
            .AppendLine(";");
    }

    // auto __curius_tuple_<i> = <value>; in order, (void)(<value>); for a discard, and the if of a conditional
    // <slots> holds the types of the temporaries that a conditional declared before its branches (default outside one)
    private static void EmitValue(Value value, in Plan plan, bool declared, ref TranspileContext context,
        ConditionalSlots slots = default)
    {
        var writer = context.Emitter.Writer;
        switch (value)
        {
            case LeafValue leaf:
                if (plan.Targets[leaf.TargetIndex].Node == null)
                {
                    writer.Append("(void)");
                    using (writer.Parentheses())
                    {
                        context.Visitor.Visit(leaf.Expression);
                    }
                }
                else
                {
                    writer.Append(declared
                        ? $"{CuriusInternalNames.Lowering.TupleTempPrefix}{leaf.TargetIndex} = "
                        : $"auto {CuriusInternalNames.Lowering.TupleTempPrefix}{leaf.TargetIndex} = ");
                    AppendLeafValue(leaf, slots.TypeOf(leaf.TargetIndex), ref context);
                }

                writer.AppendLine(";");
                return;
            case TupleValue tuple:
                foreach (var element in tuple.Elements)
                {
                    EmitValue(element, plan, declared, ref context, slots);
                }

                return;
            case TupleSourceValue source:
                writer.Append($"auto {CuriusInternalNames.Lowering.TupleTempPrefix}src_{source.Id} = ");
                context.Visitor.Visit(source.Source);
                writer.AppendLine(";");
                EmitValue(source.Elements, plan, declared, ref context, slots);
                return;
            case PathValue path:
                if (plan.Targets[path.TargetIndex].Node == null)
                {
                    // [WHY] C# converts the element of a tuple cast before it drops it, and a user-defined cast runs
                    // its operator; a conversion without one has no effect on a discarded value
                    if (HasUserDefinedCast(path.Conversion, context.Query.SemanticModel.Compilation))
                    {
                        Fail(path.Conversion.Origin, ElementUserDefinedCast, ref context);
                        writer.AppendLine(";");
                        return;
                    }

                    writer.AppendLine($"(void){path.Path};");
                    return;
                }

                writer.Append(declared
                    ? $"{CuriusInternalNames.Lowering.TupleTempPrefix}{path.TargetIndex} = "
                    : $"auto {CuriusInternalNames.Lowering.TupleTempPrefix}{path.TargetIndex} = ");
                AppendConvertedElement(path, ref context);
                writer.AppendLine(";");
                return;
            case ConditionalValue conditional:
                if (!declared)
                {
                    DeclareElements(conditional, plan, ref context);
                    slots = new ConditionalSlots(conditional.ElementTypes, conditional.FirstTarget);
                }

                writer.Append("if");
                using (writer.Parentheses())
                {
                    context.Visitor.Visit(conditional.Condition);
                }

                writer.AppendLine();
                using (writer.Scope())
                {
                    EmitValue(conditional.WhenTrue, plan, declared: true, ref context, slots);
                }

                writer.AppendLine("else");
                using (writer.Scope())
                {
                    EmitValue(conditional.WhenFalse, plan, declared: true, ref context, slots);
                }

                return;
        }
    }

    // The value of a target of a tuple literal; in a conditional's temporary of another tuple type (a slot that the other
    // branch writes converted to its variable, FindConvertedTarget) it is converted element by element, as C++ cannot
    // convert one System_ValueTuple to another
    private static void AppendLeafValue(LeafValue leaf, ITypeSymbol? slotType, ref TranspileContext context)
    {
        var expression = leaf.Expression;
        var model = context.Query.SemanticModel;
        if (slotType != null &&
            (model.GetConvertedTypeSymbol(expression) ?? model.GetTypeSymbol(expression)) is { } valueType &&
            TupleConversions.ConvertsElements(valueType, slotType))
        {
            TupleConversions.Append(valueType, slotType, (ref TranspileContext ctx) => ctx.Visitor.Visit(expression),
                ref context);
            return;
        }

        context.Visitor.Visit(expression);
    }

    // The types of the temporaries __curius_tuple_<First>.. that a conditional declares before its branches
    private readonly record struct ConditionalSlots(ImmutableArray<ITypeSymbol> Types, int First)
    {
        public ITypeSymbol? TypeOf(int index) =>
            !Types.IsDefault && index >= First && index - First < Types.Length ? Types[index - First] : null;
    }

    // The element as C# converts it on its way to the target: an explicit conversion of a tuple cast (element by
    // element for a tuple, the Value of a Nullable, a saturating helper for a float to an integer: TupleConversions),
    // the conversions to the element types of the conditionals around it, then the implicit conversion to the variable,
    // which C++ makes by itself unless it is a user-defined one (a call of its function) or one of a tuple to a tuple of
    // other element types (built element by element)
    private static void AppendConvertedElement(PathValue element, ref TranspileContext context)
    {
        var conversion = element.Conversion;
        var compilation = context.Query.SemanticModel.Compilation;
        var current = conversion.Source;
        var path = element.Path;
        UserDefinedConversionHelper.WriteOperand writePath = (ref TranspileContext ctx) => ctx.Emitter.Writer.Append(path);
        if (conversion.Cast != null && !SymbolEqualityComparer.Default.Equals(conversion.Cast, current))
        {
            if (HasUserDefinedCast(conversion, compilation))
            {
                Fail(conversion.Origin, ElementUserDefinedCast, ref context);
                return;
            }

            var source = current;
            var castType = conversion.Cast;
            var readPath = writePath;
            writePath = (ref TranspileContext ctx) => TupleConversions.Append(source, castType, readPath, ref ctx);
            current = castType;
        }

        if (!conversion.Common.IsDefault)
        {
            foreach (var common in conversion.Common)
            {
                var from = current;
                var readValue = writePath;
                writePath = (ref TranspileContext ctx) => TupleConversions.Append(from, common, readValue, ref ctx);
                current = common;
            }
        }

        if (ConvertsToTarget(current, conversion.Target, compilation))
        {
            // A user-defined conversion is a call of its function, a tuple (or a Nullable tuple) one is built element
            // by element; TupleConversions.Append makes both
            TupleConversions.Append(current, conversion.Target!, writePath, ref context);
            return;
        }

        writePath(ref context);
    }

    // Whether the element, of the type <current> after its cast, is converted to the type of its variable <target> before
    // the store: a user-defined conversion, or one of a tuple to a tuple of other element types (also as the value of a
    // Nullable), which C++ cannot make by itself
    private static bool ConvertsToTarget(ITypeSymbol current, ITypeSymbol? target, Compilation compilation) =>
        target != null &&
        !SymbolEqualityComparer.Default.Equals(target, current) &&
        (compilation.ClassifyConversion(current, target) is { IsUserDefined: true, MethodSymbol: not null } ||
         TupleConversions.ConvertsElements(current, target));

    // The type of the variable of the target <index> when <value> writes it converted to that type (ConvertsToTarget);
    // null otherwise
    private static ITypeSymbol? FindConvertedTarget(Value value, int index, Compilation compilation)
    {
        switch (value)
        {
            case PathValue path when path.TargetIndex == index:
                var conversion = path.Conversion;
                return ConvertsToTarget(conversion.Converted, conversion.Target, compilation)
                    ? conversion.Target
                    : null;
            case TupleValue tuple:
                foreach (var element in tuple.Elements)
                {
                    if (FindConvertedTarget(element, index, compilation) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            case TupleSourceValue source:
                return FindConvertedTarget(source.Elements, index, compilation);
            case ConditionalValue conditional:
                return FindConvertedTarget(conditional.WhenTrue, index, compilation) ??
                       FindConvertedTarget(conditional.WhenFalse, index, compilation);
            default:
                return null;
        }
    }

    // Whether the explicit conversion of a tuple cast converts the element, or an element of it at any depth, with a
    // user-defined operator
    private static bool HasUserDefinedCast(ElementConversion conversion, Compilation compilation) =>
        conversion.Cast != null &&
        TupleConversions.HasUserDefinedConversion(conversion.Source, conversion.Cast, compilation);

    // <T> __curius_tuple_<i>{}; for each target that the conditional assigns
    private static void DeclareElements(ConditionalValue conditional, in Plan plan, ref TranspileContext context)
    {
        for (var k = 0; k < conditional.ElementTypes.Length; k++)
        {
            var index = conditional.FirstTarget + k;
            if (plan.Targets[index].Node == null)
            {
                continue;
            }

            context.Emitter.Dialect.AppendType(ref context, conditional.ElementTypes[k]);
            context.Emitter.Writer.AppendLine($" {CuriusInternalNames.Lowering.TupleTempPrefix}{index}{{}};");
        }
    }

    // The effects of every value and condition, in evaluation order
    private static void AddValueEffects(Value value, SemanticModel model, ImmutableArray<ExpressionEffects>.Builder effects)
    {
        switch (value)
        {
            case LeafValue leaf:
                effects.Add(ExpressionEffects.Of(leaf.Expression, model));
                return;
            case TupleValue tuple:
                foreach (var element in tuple.Elements)
                {
                    AddValueEffects(element, model, effects);
                }

                return;
            case TupleSourceValue source:
                effects.Add(ExpressionEffects.Of(source.Source, model));
                AddConversionEffects(source.Elements, model, effects);
                return;
            case ConditionalValue conditional:
                effects.Add(ExpressionEffects.Of(conditional.Condition, model));
                AddValueEffects(conditional.WhenTrue, model, effects);
                AddValueEffects(conditional.WhenFalse, model, effects);
                return;
        }
    }

    // The calls of the user-defined operators that convert the elements of a tuple source to their targets, which run
    // before the stores: an operator that writes what the location of a target reads makes the target bound first
    private static void AddConversionEffects(Value value, SemanticModel model,
        ImmutableArray<ExpressionEffects>.Builder effects)
    {
        switch (value)
        {
            case TupleValue tuple:
                foreach (var element in tuple.Elements)
                {
                    AddConversionEffects(element, model, effects);
                }

                return;
            case PathValue { Conversion: { Target: { } target } conversion }:
                var operators = new List<IMethodSymbol>();
                var from = conversion.Cast ?? conversion.Source;
                if (!conversion.Common.IsDefault)
                {
                    foreach (var common in conversion.Common)
                    {
                        TupleConversions.AddUserDefinedOperators(from, common, model.Compilation, operators);
                        from = common;
                    }
                }

                TupleConversions.AddUserDefinedOperators(from, target, model.Compilation, operators);
                foreach (var method in operators)
                {
                    effects.Add(ExpressionEffects.OfCall(method, null, model));
                }

                return;
        }
    }

    private static bool NeedsBinding(int index, ImmutableArray<Target> targets,
        ImmutableArray<ExpressionEffects>.Builder values)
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

    internal static void Fail(SyntaxNode node, string message, ref TranspileContext context)
    {
        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, message);
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }
}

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
    /// <summary>
    /// The CURI0003 text for a deconstruction whose right side is neither a tuple nor a tuple literal.
    /// </summary>
    public const string ValueNotATuple =
        "deconstruction of a value that is not a tuple literal and has no tuple type " +
        "(a user-defined Deconstruct method has no device form: read the fields into locals instead)";

    /// <summary>The CURI0003 text for a deconstruction assignment whose value (a tuple) is used.</summary>
    public const string ValueUsed = "deconstruction assignment whose value is used";

    /// <summary>The CURI0003 text for a tuple cast whose element conversion is a user-defined operator.</summary>
    public const string ElementUserDefinedCast =
        "tuple conversion that converts an element with a user-defined operator (convert the elements one by one)";

    /// <summary>The CURI0003 text for a conditional whose element type C++ cannot declare before the branches.</summary>
    public const string UndeclarableElementType = "deconstruction of a conditional whose element type is generic";

    // The bound temporary of a computed property target is its receiver's, which the store writes by visiting it
    private const int ReceiverBound = int.MaxValue;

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

        if (DeconstructionPlanner.Create(node, model) is not { } plan)
        {
            Fail(node.Right, ValueNotATuple, ref context);
            return;
        }

        if (DeconstructionPlanner.FindUndeclarableType(plan.Value) is { } conditional)
        {
            Fail(conditional, UndeclarableElementType, ref context);
            return;
        }

        Emit(in plan, ref context);
    }

    private static void Emit(in DeconstructionPlan plan, ref TranspileContext context)
    {
        var targets = plan.Targets;
        var values = DeconstructionEffects.OfValues(plan.Value, context.Query.SemanticModel);
        var boundTargets = ArrayPool<int>.Shared.Rent(targets.Length);
        var boundLocations = new EvaluationOrder.LocationTemp[targets.Length];
        var spilled = context.Emitter.SpilledExpressions;
        try
        {
            boundTargets.AsSpan(0, targets.Length).Fill(-1);
            using (context.Emitter.Writer.ImmediatelyInvokedLambda())
            {
                for (var i = 0; i < targets.Length; i++)
                {
                    boundTargets[i] = targets[i].Node is ExpressionSyntax target &&
                                      DeconstructionEffects.NeedsBinding(i, targets, values)
                        ? BindTarget(target, ref context, out boundLocations[i])
                        : -1;
                }

                EmitValue(plan.Value, plan, declared: false, ref context);
                for (var i = 0; i < targets.Length; i++)
                {
                    EmitStore(targets[i].Node, boundTargets[i], in boundLocations[i], i, ref context);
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
    // be, so its receiver is, and the setter is called on it. Returns the temporary, or ReceiverBound for a receiver
    // (the store visits the target, which writes the receiver's temporary)
    private static int BindTarget(ExpressionSyntax target, ref TranspileContext context,
        out EvaluationOrder.LocationTemp location)
    {
        location = default;
        if (!PropertyAccessorCallEmitter.CallsSetter(target, ref context))
        {
            location = EvaluationOrder.DeclareLocation(ref context, target);
            return location.Temp;
        }

        // A receiver at an unaligned offset of a packed struct: the aligned struct around it is bound, and the store
        // calls the setter on a copy
        if (UnalignedReceiverEmitter.TryPlanSetter(target, readsFirst: false, ref context, out var unaligned))
        {
            location = UnalignedReceiverEmitter.Bind(ref context, in unaligned);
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
    private static void EmitStore(SyntaxNode? target, int bound, in EvaluationOrder.LocationTemp boundLocation, int index,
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
            // On a copy of a receiver at an unaligned offset of a packed struct, bound here when the value could not
            // change where it is
            var isUnaligned = UnalignedReceiverEmitter.TryPlanSetter(expression, readsFirst: false, ref context, out var unaligned);
            if (isUnaligned && bound >= 0 && !boundLocation.IsUnaligned)
            {
                throw new InvalidOperationException(
                    "Curius: internal error: an unaligned setter receiver was bound without its path (please report this Curius bug).");
            }

            var location = !isUnaligned ? default
                : bound >= 0 ? boundLocation
                : UnalignedReceiverEmitter.Bind(ref context, in unaligned);
            var copy = isUnaligned
                ? UnalignedReceiverEmitter.BeginCall(ref context, in unaligned, in location)
                : default;
            if (!isUnaligned &&
                UnalignedAccessors.IsTargetNeeded(expression, ref context, out var property, out var receiver) &&
                property.SetMethod is { } setter)
            {
                UnalignedAccessors.BeginCall(receiver, setter, ref context);
                writer.Append($",{CuriusInternalNames.Lowering.TupleTempPrefix}{index})");
            }
            else
            {
                context.Visitor.Visit(expression);
                using (writer.Parentheses())
                {
                    writer.Append($"{CuriusInternalNames.Lowering.TupleTempPrefix}{index}");
                }
            }

            writer.AppendLine(";");
            if (isUnaligned)
            {
                UnalignedReceiverEmitter.EndCall(ref context, in unaligned, in copy);
            }

            return;
        }

        if (bound >= 0)
        {
            EvaluationOrder.AppendLocation(ref context, in boundLocation);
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
    private static void EmitValue(DeconstructionValue value, in DeconstructionPlan plan, bool declared,
        ref TranspileContext context, ConditionalSlots slots = default)
    {
        var writer = context.Emitter.Writer;
        switch (value)
        {
            case DeconstructionValue.Leaf leaf:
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
            case DeconstructionValue.Tuple tuple:
                foreach (var element in tuple.Elements)
                {
                    EmitValue(element, plan, declared, ref context, slots);
                }

                return;
            case DeconstructionValue.TupleSource source:
                writer.Append($"auto {CuriusInternalNames.Lowering.TupleTempPrefix}src_{source.Id} = ");
                context.Visitor.Visit(source.Source);
                writer.AppendLine(";");
                EmitValue(source.Elements, plan, declared, ref context, slots);
                return;
            case DeconstructionValue.Path path:
                if (plan.Targets[path.TargetIndex].Node == null)
                {
                    // [WHY] C# converts the element of a tuple cast before it drops it, and a user-defined cast runs
                    // its operator; a conversion without one has no effect on a discarded value
                    if (path.Conversion.HasUserDefinedCast(context.Query.SemanticModel.Compilation))
                    {
                        Fail(path.Conversion.Origin, ElementUserDefinedCast, ref context);
                        writer.AppendLine(";");
                        return;
                    }

                    // In a checked context the cast of a discarded element throws as well when its value does not fit
                    if (GetCheckedPlace(path.Conversion, ref context) != null &&
                        CheckedConversionEmitter.CanThrow(path.Conversion.Source, path.Conversion.Cast))
                    {
                        writer.Append("(void)");
                        using (writer.Parentheses())
                        {
                            AppendConvertedElement(path, ref context);
                        }

                        writer.AppendLine(";");
                        return;
                    }

                    writer.AppendLine($"(void){path.Text};");
                    return;
                }

                writer.Append(declared
                    ? $"{CuriusInternalNames.Lowering.TupleTempPrefix}{path.TargetIndex} = "
                    : $"auto {CuriusInternalNames.Lowering.TupleTempPrefix}{path.TargetIndex} = ");
                AppendConvertedElement(path, ref context);
                writer.AppendLine(";");
                return;
            case DeconstructionValue.Conditional conditional:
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

    // The value of a target of a tuple literal; in a conditional's temporary of another tuple type (a slot that the
    // other branch writes converted to its variable, FindConvertedTarget) it is converted element by element, as C++
    // cannot convert one System_ValueTuple to another
    private static void AppendLeafValue(DeconstructionValue.Leaf leaf, ITypeSymbol? slotType,
        ref TranspileContext context)
    {
        var expression = leaf.Expression;
        var model = context.Query.SemanticModel;
        if (slotType != null &&
            (model.GetConvertedTypeSymbol(expression) ?? model.GetTypeSymbol(expression)) is { } valueType &&
            TupleElementConversion.ConvertsElements(valueType, slotType))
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
    // which C++ makes by itself unless it is a user-defined one (a call of its function) or one of a tuple to a tuple
    // of other element types (built element by element)
    private static void AppendConvertedElement(DeconstructionValue.Path element, ref TranspileContext context)
    {
        var conversion = element.Conversion;
        var compilation = context.Query.SemanticModel.Compilation;
        var current = conversion.Source;
        var path = element.Text;
        UserDefinedConversionHelper.WriteOperand writePath =
            (ref TranspileContext ctx) => ctx.Emitter.Writer.Append(path);
        if (conversion.Cast != null && !SymbolEqualityComparer.Default.Equals(conversion.Cast, current))
        {
            if (conversion.HasUserDefinedCast(compilation))
            {
                Fail(conversion.Origin, ElementUserDefinedCast, ref context);
                return;
            }

            var source = current;
            var castType = conversion.Cast;
            var readPath = writePath;
            // The cast is explicit: in a checked context each element that may not fit is tested
            var checkedAt = GetCheckedPlace(conversion, ref context);
            writePath = (ref TranspileContext ctx) =>
                TupleConversions.Append(source, castType, readPath, ref ctx, checkedAt);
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

        if (conversion.Target != null && conversion.ConvertsToTarget(compilation))
        {
            // A user-defined conversion is a call of its function, a tuple (or a Nullable tuple) one is built element
            // by element; TupleConversions.Append makes both
            TupleConversions.Append(current, conversion.Target, writePath, ref context);
            return;
        }

        writePath(ref context);
    }

    // The tuple cast of the element when it is written in a checked context, or null
    private static ExpressionSyntax? GetCheckedPlace(DeconstructionConversion conversion, ref TranspileContext context) =>
        conversion.Cast != null && conversion.Origin is ExpressionSyntax origin &&
        OverflowContext.IsChecked(context.Query.SemanticModel, origin)
            ? origin
            : null;

    // <T> __curius_tuple_<i>{}; for each target that the conditional assigns
    private static void DeclareElements(DeconstructionValue.Conditional conditional, in DeconstructionPlan plan,
        ref TranspileContext context)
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

    /// <summary>Reports CURI0003 with <paramref name="message"/> at <paramref name="node"/> and writes the placeholder for it.</summary>
    internal static void Fail(SyntaxNode node, string message, ref TranspileContext context)
    {
        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, message);
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }
}

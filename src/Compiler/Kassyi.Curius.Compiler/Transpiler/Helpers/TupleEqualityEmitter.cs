using Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;
using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the tuple comparison <c>(a, b) == (c, d)</c> and <c>!=</c> (C# spec §12.12.9): every element of the left
/// tuple and then of the right one is evaluated once, left to right, and then the elements are compared pairwise,
/// <c>==</c> as the conjunction and <c>!=</c> as the negation of it (Roslyn <c>LocalRewriter_TupleBinaryOperator</c>).
/// </summary>
/// <remarks>
/// <c>([&amp;]() { int __curius_seq_0 = &lt;a&gt;; long long __curius_seq_1 = &lt;b&gt;; ...; return (__curius_seq_0 ==
/// __curius_seq_2) &amp;&amp; (__curius_seq_1 == __curius_seq_3); }())</c>. The temporaries of a pair have the type
/// that C# converts the pair to, so that <c>(i, -1) == (i, u)</c> of <c>int</c> and <c>uint</c> compares <c>long</c>
/// values. An element of a <c>Nullable</c> type is compared as a lifted <c>==</c>, an element that is a tuple element
/// by element. An explicit tuple cast (<c>((int, int))p</c>) converts each element of the value as the cast says before
/// the pair is promoted, and a pair of two null literals is equal without a temporary.
/// </remarks>
internal static class TupleEqualityEmitter
{
    /// <summary>The CURI0003 text for a comparison of a tuple that may be null.</summary>
    public const string NullableTuple =
        "comparison of a nullable tuple (compare the elements, or its HasValue and Value)";

    /// <summary>The CURI0003 text for a comparison of tuples with an element that has no device equality.</summary>
    public const string UncomparableElement =
        "tuple comparison with an element whose type has no == in device code (compare the element separately)";

    private delegate void WriteValue(ref TranspileContext context);

    // One operand of the comparison while its elements are declared: the type of each leaf element (null for a null
    // literal paired with another one), the temporaries declared so far, the comparison as the semantic model knows it
    // and as it is written (LoweredOperands). Both arrays have one place per leaf element, which the types of the
    // operand count before the sides are made; a leaf is declared for each of them, so the places are never short
    private sealed class Side(ITypeSymbol?[] targets, SyntaxNode original, SyntaxNode lowered)
    {
        public ITypeSymbol?[] Targets { get; } = targets;

        public LiftedTemp[] Leaves { get; } = new LiftedTemp[targets.Length];

        public int LeafCount { get; private set; }

        public SyntaxNode Original { get; } = original;

        public SyntaxNode Lowered { get; } = lowered;

        // The type of the leaf that is declared next
        public ITypeSymbol? NextTarget => Targets[LeafCount];

        public void AddLeaf(LiftedTemp leaf) => Leaves[LeafCount++] = leaf;
    }

    /// <summary>Writes the comparison <paramref name="operation"/> of <paramref name="node"/>.</summary>
    public static void Append(BinaryExpressionSyntax node, ITupleBinaryOperation operation,
        ref TranspileContext context)
    {
        if (!IsTupleOperand(operation.LeftOperand) || !IsTupleOperand(operation.RightOperand))
        {
            DeconstructionAssignment.Fail(node, NullableTuple, ref context);
            return;
        }

        var leftTypes = ImmutableArray.CreateBuilder<ITypeSymbol?>();
        var rightTypes = ImmutableArray.CreateBuilder<ITypeSymbol?>();
        if (!CollectOperandTypes(operation.LeftOperand, leftTypes) ||
            !CollectOperandTypes(operation.RightOperand, rightTypes) ||
            leftTypes.Count != rightTypes.Count)
        {
            DeconstructionAssignment.Fail(node, UncomparableElement, ref context);
            return;
        }

        var compilation = context.Query.SemanticModel.Compilation;
        if (HasUserDefinedCast(operation.LeftOperand, compilation) ||
            HasUserDefinedCast(operation.RightOperand, compilation))
        {
            DeconstructionAssignment.Fail(node, DeconstructionAssignment.ElementUserDefinedCast, ref context);
            return;
        }

        var left = new Side(new ITypeSymbol?[leftTypes.Count], operation.Syntax, node);
        var right = new Side(new ITypeSymbol?[leftTypes.Count], operation.Syntax, node);
        for (var i = 0; i < leftTypes.Count; i++)
        {
            // (null, i) == (null, j): the two literals are equal, and only the other pairs are compared
            if (leftTypes[i] == null && rightTypes[i] == null)
            {
                continue;
            }

            if (!TryGetPairTypes(compilation, leftTypes[i], rightTypes[i], out var pair))
            {
                DeconstructionAssignment.Fail(node, UncomparableElement, ref context);
                return;
            }

            left.Targets[i] = pair.Left;
            right.Targets[i] = pair.Right;
        }

        var writer = context.Emitter.Writer;
        using var sequence = EvaluationOrder.BeginSequence(writer);
        Flatten(operation.LeftOperand, left, ref context);
        Flatten(operation.RightOperand, right, ref context);
        sequence.Return();
        writer.AppendIf(operation.OperatorKind == BinaryOperatorKind.NotEquals, "!");
        using (writer.Parentheses())
        {
            for (var i = 0; i < left.LeafCount; i++)
            {
                writer.AppendIf(i > 0, " && ");
                LiftedOperatorEmitter.AppendComparison(BinaryOperatorKind.Equals, left.Leaves[i], right.Leaves[i],
                    ref context);
            }
        }
    }

    // Whether <operand> is, or holds in a literal or as the operand of another cast (((double, int))((long, int))p), an
    // explicit tuple cast that converts an element with a user-defined operator
    private static bool HasUserDefinedCast(IOperation operand, Compilation compilation)
    {
        var source = Unwrap(operand);
        if (source is IConversionOperation
            {
                IsImplicit: false,
                Operand: { Type: { } castSource } castOperand,
                Type: { } castType
            } &&
            castSource.UnwrapNullable() is INamedTypeSymbol { IsTupleType: true })
        {
            return TupleConversions.HasUserDefinedConversion(castSource, castType, compilation) ||
                   HasUserDefinedCast(castOperand, compilation);
        }

        if (source is not ITupleOperation literal)
        {
            return false;
        }

        foreach (var element in literal.Elements)
        {
            if (HasUserDefinedCast(element, compilation))
            {
                return true;
            }
        }

        return false;
    }

    // A tuple value, or a tuple literal: (null, 1) has no type of its own (it converts to the type of the other side),
    // a Nullable tuple is neither
    private static bool IsTupleOperand(IOperation operand) =>
        Unwrap(operand) is ITupleOperation || operand.Type is INamedTypeSymbol { IsTupleType: true };

    // The types of the leaf elements of <operand>, nested tuples flattened: those of its tuple type, and for a literal
    // with no type of its own ((null, 1)) those that its elements are converted to; false for a type that has no device
    // equality
    private static bool CollectOperandTypes(IOperation operand, ImmutableArray<ITypeSymbol?>.Builder leaves)
    {
        var source = Unwrap(operand);
        if (source.Type is INamedTypeSymbol { IsTupleType: true } tuple)
        {
            return CollectLeafTypes(tuple, leaves);
        }

        if (source is not ITupleOperation literal)
        {
            return false;
        }

        foreach (var element in literal.Elements)
        {
            if (element.Type is INamedTypeSymbol { IsTupleType: true } || Unwrap(element) is ITupleOperation)
            {
                if (!CollectOperandTypes(element, leaves))
                {
                    return false;
                }

                continue;
            }

            // A null literal has no type of its own: it takes the type of the element it is paired with (null here)
            if (element.Type is { } type && !HasDeviceEquality(type))
            {
                return false;
            }

            leaves.Add(element.Type);
        }

        return true;
    }

    // The types of the leaf elements of <tuple>, nested tuples flattened; false for a type that has no device equality
    private static bool CollectLeafTypes(INamedTypeSymbol tuple, ImmutableArray<ITypeSymbol?>.Builder leaves)
    {
        foreach (var element in tuple.TupleElements)
        {
            if (element.Type is INamedTypeSymbol { IsTupleType: true } nested)
            {
                if (!CollectLeafTypes(nested, leaves))
                {
                    return false;
                }

                continue;
            }

            if (!HasDeviceEquality(element.Type))
            {
                return false;
            }

            leaves.Add(element.Type);
        }

        return true;
    }

    private static bool HasDeviceEquality(ITypeSymbol elementType)
    {
        var type = elementType.UnwrapNullable();
        return type.TypeKind == TypeKind.Enum ||
               type.SpecialType is not (SpecialType.None or SpecialType.System_String or SpecialType.System_Object or
                   SpecialType.System_Decimal or SpecialType.System_IntPtr or SpecialType.System_UIntPtr);
    }

    // The types the two elements of a pair are converted to: their binary numeric promotion, each one nullable as it
    // was. A null literal (no type) takes the Nullable of the type of the other element
    private static bool TryGetPairTypes(Compilation compilation, ITypeSymbol? left, ITypeSymbol? right,
        out (ITypeSymbol Left, ITypeSymbol Right) pair)
    {
        pair = default;
        if (left == null || right == null)
        {
            var other = left ?? right;
            if (other == null || !other.IsValueType)
            {
                return false;
            }

            var nullable = compilation.GetSpecialType(SpecialType.System_Nullable_T)
                .Construct(other.UnwrapNullable());
            pair = (left ?? nullable, right ?? nullable);
            return true;
        }

        var leftValue = left.UnwrapNullable();
        var rightValue = right.UnwrapNullable();
        ITypeSymbol? common = SymbolEqualityComparer.Default.Equals(leftValue, rightValue)
            ? leftValue
            : Promote(compilation, leftValue.SpecialType, rightValue.SpecialType);
        if (common == null)
        {
            return false;
        }

        pair = (Rewrap(compilation, left, common), Rewrap(compilation, right, common));
        return true;
    }

    private static ITypeSymbol Rewrap(Compilation compilation, ITypeSymbol original, ITypeSymbol value) =>
        original.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(value)
            : value;

    // The type C# converts two numeric operands to (C# spec §12.4.7.3); null when the types are not numeric
    private static ITypeSymbol? Promote(Compilation compilation, SpecialType x, SpecialType y)
    {
        if (!IsNumeric(x) || !IsNumeric(y))
        {
            return null;
        }

        var result = (x, y) switch
        {
            (SpecialType.System_Double, _) or (_, SpecialType.System_Double) => SpecialType.System_Double,
            (SpecialType.System_Single, _) or (_, SpecialType.System_Single) => SpecialType.System_Single,
            (SpecialType.System_UInt64, _) or (_, SpecialType.System_UInt64) => SpecialType.System_UInt64,
            (SpecialType.System_Int64, _) or (_, SpecialType.System_Int64) => SpecialType.System_Int64,
            (SpecialType.System_UInt32,
                    SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32) or
                (SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32,
                    SpecialType.System_UInt32) => SpecialType.System_Int64,
            (SpecialType.System_UInt32, _) or (_, SpecialType.System_UInt32) => SpecialType.System_UInt32,
            _ => SpecialType.System_Int32
        };
        return compilation.GetSpecialType(result);
    }

    private static bool IsNumeric(SpecialType type) => type is
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or
        SpecialType.System_UInt64 or SpecialType.System_Char or SpecialType.System_Single or SpecialType.System_Double;

    // Declares the elements of <operand> into temporaries in evaluation order, one per leaf element
    private static void Flatten(IOperation operand, Side side, ref TranspileContext context)
    {
        var source = Unwrap(operand);
        if (source is ITupleOperation literal)
        {
            FlattenLiteral(literal, side, ref context);
            return;
        }

        // An explicit tuple cast, ((int, int))p: p is evaluated once, and each element read from the copy is converted
        // as the cast converts it (C++ cannot convert one System_ValueTuple to another)
        if (source is IConversionOperation
            {
                IsImplicit: false,
                OperatorMethod: null,
                Operand:
                {
                    Type: INamedTypeSymbol { IsTupleType: true } castSource,
                    Syntax: ExpressionSyntax castOperand
                },
                Type: INamedTypeSymbol { IsTupleType: true } castType
            })
        {
            FlattenPath(castSource, castType, DeclareCopy(castOperand, side, ref context), string.Empty, side,
                ref context);
            return;
        }

        // A value of a tuple type is evaluated once, and its elements are read from the copy
        if (source is { Syntax: ExpressionSyntax syntax, Type: INamedTypeSymbol { IsTupleType: true } type })
        {
            FlattenPath(type, null, DeclareCopy(syntax, side, ref context), string.Empty, side, ref context);
        }
    }

    private static void FlattenLiteral(ITupleOperation literal, Side side, ref TranspileContext context)
    {
        foreach (var element in literal.Elements)
        {
            // A nested tuple, typed or not ((null, i) has no type), as CollectOperandTypes walks it
            if (element.Type is INamedTypeSymbol { IsTupleType: true } || Unwrap(element) is ITupleOperation)
            {
                Flatten(element, side, ref context);
                continue;
            }

            // A null literal paired with another one has nothing to evaluate
            if (side.NextTarget is not { } target)
            {
                side.AddLeaf(new LiftedTemp(LiftedOperandKind.NullConstant, -1));
                continue;
            }

            side.AddLeaf(DeclareLeaf(target, ref context, (ref TranspileContext ctx) =>
                TupleValues.AppendElement(element, target, side.Original, side.Lowered, ref ctx)));
        }
    }

    // auto __curius_seq_<n> = <syntax>;
    private static int DeclareCopy(ExpressionSyntax syntax, Side side, ref TranspileContext context)
    {
        var number = EvaluationOrder.BeginDeclaration(ref context);
        context.Visitor.Visit(LoweredOperands.Counterpart(syntax, side.Original, side.Lowered) ?? syntax);
        context.Emitter.Writer.AppendLine(";");
        return number;
    }

    // Reads each element of the tuple copy __curius_seq_<number> (of the type <sourceType>) into a temporary, converted
    // to the element of <castType> when it is the operand of an explicit tuple cast
    private static void FlattenPath(INamedTypeSymbol sourceType, INamedTypeSymbol? castType, int number, string path,
        Side side, ref TranspileContext context)
    {
        for (var i = 0; i < sourceType.TupleElements.Length; i++)
        {
            var elementPath = path + "." + TupleElementNames.SpellIndex(i);
            var elementType = sourceType.TupleElements[i].Type;
            var elementCast = castType?.TupleElements[i].Type;
            if (elementType is INamedTypeSymbol { IsTupleType: true } nested)
            {
                FlattenPath(nested, elementCast as INamedTypeSymbol, number, elementPath, side, ref context);
                continue;
            }

            UserDefinedConversionHelper.WriteOperand readElement = (ref TranspileContext ctx) =>
            {
                EvaluationOrder.AppendTempName(ctx.Emitter.Writer, number);
                ctx.Emitter.Writer.Append(elementPath);
            };

            // A cast that makes a tuple of an element that is not one (the Value of a (int, int)? element): the
            // converted element is copied once, and its elements are the leaves, as the comparison plans them
            if (elementCast is INamedTypeSymbol { IsTupleType: true } castTuple)
            {
                var converted = EvaluationOrder.BeginDeclaration(ref context);
                TupleConversions.Append(elementType, castTuple, readElement, ref context, side.Original);
                context.Emitter.Writer.AppendLine(";");
                FlattenPath(castTuple, null, converted, string.Empty, side, ref context);
                continue;
            }

            // A tuple type has no untyped element, so the pair always has types
            side.AddLeaf(DeclareLeaf(side.NextTarget!, ref context, (ref TranspileContext ctx) =>
                TupleConversions.Append(elementType, elementCast ?? elementType, readElement, ref ctx,
                    side.Original)));
        }
    }

    // The implicit conversion of a whole tuple, (int, int) to (long, long), converts each element on its own; an
    // explicit one (a cast) converts the elements first (Flatten)
    private static IOperation Unwrap(IOperation operation) =>
        operation is IConversionOperation
        {
            IsImplicit: true, OperatorMethod: null, Operand.Type.IsTupleType: true
        } conversion
            ? conversion.Operand
            : operation;

    // <type> __curius_seq_<n> = <value>;
    private static LiftedTemp DeclareLeaf(ITypeSymbol type, ref TranspileContext context,
        WriteValue writeValue)
    {
        var number = EvaluationOrder.BeginTypedDeclaration(ref context, type);
        writeValue(ref context);
        context.Emitter.Writer.AppendLine(";");
        var isNullable = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        return new LiftedTemp(
            isNullable ? LiftedOperandKind.Nullable : LiftedOperandKind.NonNull, number);
    }
}

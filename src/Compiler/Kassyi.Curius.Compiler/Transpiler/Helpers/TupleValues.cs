using Kassyi.Curius.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the values of a tuple type: a tuple literal as the brace initialization of its <c>System_ValueTuple</c>, and
/// an element as C# converts it to the type of the element.
/// </summary>
internal static class TupleValues
{
    /// <summary>The number of elements that a <c>System_ValueTuple</c> holds before its <c>Rest</c>.</summary>
    public const int ItemsBeforeRest = 7;

    /// <summary>
    /// Writes <c>System_ValueTuple&lt;...&gt;{e1, ..., e7, {e8, ...}}</c> for the tuple type <paramref name="type"/>
    /// and the <paramref name="elements"/> of its literal (the operations after their implicit conversions).
    /// </summary>
    public static void AppendLiteral(INamedTypeSymbol type, ImmutableArray<IOperation> elements, SyntaxNode original,
        SyntaxNode lowered, ref TranspileContext context)
    {
        context.Emitter.Dialect.AppendType(ref context, type);
        AppendInitializer(type, elements, 0, original, lowered, ref context);
    }

    // {e1, ..., e7, {e8, ...}} from the element <first>
    private static void AppendInitializer(INamedTypeSymbol type, ImmutableArray<IOperation> elements, int first,
        SyntaxNode original, SyntaxNode lowered, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Braces())
        {
            var last = Math.Min(first + ItemsBeforeRest, elements.Length);
            for (var i = first; i < last; i++)
            {
                writer.AppendIf(i > first, ", ");
                AppendElement(elements[i], type.TupleElements[i].Type, original, lowered, ref context);
            }

            if (elements.Length > first + ItemsBeforeRest)
            {
                writer.Append(", ");
                AppendInitializer(type, elements, first + ItemsBeforeRest, original, lowered, ref context);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="element"/> with the type <paramref name="type"/> that C# converts it to:
    /// <c>static_cast&lt;T&gt;(&lt;operand&gt;)</c> for an implicit conversion, a tuple converted element by element
    /// for a conversion of a tuple (or a <c>Nullable</c> tuple) to a tuple of other element types
    /// (<see cref="TupleConversions"/>), the element as written otherwise (an explicit cast included).
    /// </summary>
    /// <remarks>
    /// <paramref name="original"/> is the expression the semantic model knows and <paramref name="lowered"/> the one
    /// that is written (<see cref="NullChecks.LoweredOperands"/>).
    /// </remarks>
    public static void AppendElement(IOperation element, ITypeSymbol type, SyntaxNode original, SyntaxNode lowered,
        ref TranspileContext context)
    {
        // [WHY] The lowering evaluates an element, an explicit cast included, into a temporary as a whole. The operand of
        // the cast has no counterpart then, so that it would be written, and evaluated, once more
        if (element is IConversionOperation { IsImplicit: false, Syntax: ExpressionSyntax cast } &&
            NullChecks.LoweredOperands.Counterpart(cast, original, lowered) is { } temporary &&
            LoweringSyntax.IsTemporary(temporary))
        {
            context.Visitor.Visit(temporary);
            return;
        }

        if (element is IConversionOperation { OperatorMethod: null, Conversion.IsIdentity: false } conversion &&
            conversion.Operand.Syntax is ExpressionSyntax conversionOperand &&
            NullChecks.LoweredOperands.Counterpart(conversionOperand, original, lowered) is { } operand &&
            conversion.Operand.Type is { } operandType &&
            !SymbolEqualityComparer.Default.Equals(operandType, type))
        {
            // C++ has no conversion between two System_ValueTuple specializations, also as the value of a Nullable:
            // (int, int)? to (long, long)? keeps an absent value and converts the elements of a present one
            // checkedAt only names the site: a conversion that cannot throw (an implicit one) writes no check
            var checkedAt = OverflowContext.IsChecked(context.Query.SemanticModel, conversionOperand)
                ? conversionOperand
                : null;
            if (TupleElementConversion.ConvertsElements(operandType, type))
            {
                TupleConversions.Append(operandType, type, (ref TranspileContext ctx) => ctx.Visitor.Visit(operand),
                    ref context, checkedAt);
                return;
            }

            // The element of a literal that is cast as a whole, ((byte, byte))(a, b), is converted explicitly: in a
            // checked context a value that does not fit throws
            if (checkedAt != null &&
                CheckedConversionEmitter.TryAppend(operandType, type, OperationRanges.Of(conversion.Operand),
                    checkedAt, (ref TranspileContext ctx) => ctx.Visitor.Visit(operand), ref context))
            {
                return;
            }

            // An explicit cast written in the literal, ((int)v, 3), is written as it is below: the cast writer converts
            // a double to an int as .NET does (saturating, NaN giving 0), which a static_cast does not
            if (conversion.IsImplicit)
            {
                var writer = context.Emitter.Writer;
                writer.Append("static_cast<");
                context.Emitter.Dialect.AppendType(ref context, type);
                writer.Append(">");
                using (writer.Parentheses())
                {
                    context.Visitor.Visit(operand);
                }

                return;
            }
        }

        if (element.Syntax is ExpressionSyntax elementSyntax &&
            NullChecks.LoweredOperands.Counterpart(elementSyntax, original, lowered) is { } syntax)
        {
            context.Visitor.Visit(syntax);
        }
    }
}

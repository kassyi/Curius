using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>
/// The <see langword="foreach"/> loops the builder builds as an <see cref="Statements.IrForEach"/>: a closed list of
/// shapes; every other loop stays opaque.
/// </summary>
internal static class IrForEachShape
{
    /// <summary>
    /// Whether <paramref name="loop"/> has a shape the builder builds: a synchronous loop with one iteration variable
    /// over an array, a span or an inline array location, without an element conversion and without a local declared
    /// in the collection.
    /// </summary>
    /// <param name="loop">The loop.</param>
    /// <param name="compilation">The compilation of the loop.</param>
    /// <param name="kind">What the collection is.</param>
    /// <param name="element">How the iteration variable holds an element.</param>
    /// <param name="collection">The collection as written, without the conversion Roslyn adds to it.</param>
    public static bool TryOf(IForEachLoopOperation loop, Compilation compilation, out IrForEachCollection kind,
        out IrForEachElement element, [NotNullWhen(true)] out IOperation? collection)
    {
        kind = default;
        element = default;
        collection = null;
        if (loop.IsAsynchronous ||
            loop.LoopControlVariable is not IVariableDeclaratorOperation { Symbol: var variable } ||
            loop.Locals is not [var only] || !SymbolEqualityComparer.Default.Equals(only, variable) ||
            !TryElement(variable, out element) ||
            loop.Syntax is not ForEachStatementSyntax syntax ||
            IrDeclaredLocals.DeclaresAny(syntax.Expression))
        {
            return false;
        }

        var operand = Unwrap(loop.Collection);
        if (operand?.Type is not { } type || !TryKind(type, out kind) ||
            (kind == IrForEachCollection.InlineArray && !IsLocation(operand)))
        {
            return false;
        }

        var info = compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetForEachStatementInfo(syntax);
        if (!HasNoElementConversion(kind, type, info))
        {
            return false;
        }

        collection = operand;
        return true;
    }

    // The written expression, or the one implicit identity or reference conversion without a method over it
    private static IOperation? Unwrap(IOperation collection) =>
        collection is IConversionOperation
        {
            IsImplicit: true,
            Conversion: { MethodSymbol: null } conversion,
            Operand: var operand
        }
            ? conversion.IsIdentity || conversion.IsReference ? operand : null
            : collection;

    private static bool TryKind(ITypeSymbol type, out IrForEachCollection kind)
    {
        switch (type)
        {
            case IArrayTypeSymbol { IsSZArray: true }:
                kind = IrForEachCollection.Array;
                return true;
            case INamedTypeSymbol { Arity: 1, Name: TypeConstants.SpanType } span
                when span.ContainingNamespace.IsSystemNamespace():
                kind = IrForEachCollection.Span;
                return true;
            case INamedTypeSymbol { Arity: 1, Name: TypeConstants.ReadOnlySpanType } span
                when span.ContainingNamespace.IsSystemNamespace():
                kind = IrForEachCollection.ReadOnlySpan;
                return true;
            case { IsValueType: true } when type.HasAttribute(KnownAttributes.InlineArray):
                kind = IrForEachCollection.InlineArray;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static bool TryElement(ILocalSymbol variable, out IrForEachElement element)
    {
        switch (variable.RefKind)
        {
            case RefKind.None:
                element = IrForEachElement.Value;
                return true;
            case RefKind.Ref:
                element = IrForEachElement.Ref;
                return true;
            case RefKind.RefReadOnly:
                element = IrForEachElement.RefReadOnly;
                return true;
            default:
                element = default;
                return false;
        }
    }

    // An inline array is iterated in place, so it must be a variable: a local, a parameter or a field chain over one
    private static bool IsLocation(IOperation operand) => operand switch
    {
        ILocalReferenceOperation or IParameterReferenceOperation => true,
        IFieldReferenceOperation { Field.IsStatic: true } => true,
        IFieldReferenceOperation { Instance: { } instance } => IsLocation(instance),
        _ => false
    };

    // [WHY] Roslyn binds an array through IEnumerable, so the current conversion of an array is an unboxing or a
    // reference conversion on every array; only the element conversion tells a converting loop apart
    private static bool HasNoElementConversion(IrForEachCollection kind, ITypeSymbol type, ForEachStatementInfo info) =>
        kind == IrForEachCollection.Array
            ? info.ElementConversion.IsIdentity && type is IArrayTypeSymbol array &&
              SymbolEqualityComparer.Default.Equals(info.ElementType, array.ElementType)
            : info.ElementConversion.IsIdentity && info.CurrentConversion.IsIdentity;
}

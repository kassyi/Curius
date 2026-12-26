using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The rule for what of the arguments of a call that may suspend (or a warp shuffle) the lowering evaluates once into a
/// temporary before the call, and what the call reads itself, again on every resume.
/// <see cref="WarpInstructionRewriter"/> spills by it, and the liveness of the cross-barrier rules (CURI0039) reads it,
/// so both agree on every argument.
/// </summary>
/// <remarks>
/// [WHY] What C# evaluates once, when it evaluates the argument, must not be evaluated again at the call: the spilled
/// arguments run before it, and a suspended call evaluates what stays in place again on every resume, after the callee
/// may have written through its ref / out arguments. A by-value argument, an index or the array of a by-reference
/// argument stays in place only when it is a literal, a constant, or a local or by-value parameter that no other name
/// reaches (no ref local, ref parameter or taken address) and that no other argument of the call writes, before or
/// after it, also by passing it by ref / out (#788); a span or other ref struct, which no temporary can keep across the
/// split, stays in place unless a later argument writes it. A by-reference argument (ref, out, in, or an in parameter
/// given a variable without the keyword) is not copied: only what selects its location is evaluated once.
/// </remarks>
internal static class SpilledArguments
{
    /// <summary>
    /// Whether the by-value argument at <paramref name="index"/> is evaluated into a temporary before the call; false
    /// for a by-reference argument (<see cref="IsPassedByReference"/>) and an <c>out</c> declaration.
    /// </summary>
    public static bool IsSpilledArgument(SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel? model)
    {
        var argument = arguments[index];
        return argument.Expression is not DeclarationExpressionSyntax &&
               !IsPassedByReference(argument, model) &&
               !CanStayInPlace(argument.Expression, arguments, index, model);
    }

    /// <summary>
    /// Whether <paramref name="use"/>, inside the location of the by-reference argument at <paramref name="index"/>, is
    /// in a part that is evaluated into a temporary before the call: an index, the array or pointer of an element, or
    /// the pointer of <c>*p</c> and <c>p-&gt;F</c>.
    /// </summary>
    public static bool IsInSpilledLocationPart(ExpressionSyntax location, SyntaxNode use,
        SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel? model) =>
        IsInSpilledLocationPart(location, use, ImmutableArray<ExpressionSyntax>.Empty, arguments, index, model);

    private static bool IsInSpilledLocationPart(ExpressionSyntax location, SyntaxNode use,
        ImmutableArray<ExpressionSyntax> laterParts, SeparatedSyntaxList<ArgumentSyntax> arguments, int index,
        SemanticModel? model)
    {
        switch (location)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return IsInSpilledLocationPart(parenthesized.Expression, use, laterParts, arguments, index, model);
            case PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
            } suppressed:
                return IsInSpilledLocationPart(suppressed.Operand, use, laterParts, arguments, index, model);
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member:
                return IsInSpilledLocationPart(member.Expression, use, laterParts, arguments, index, model);
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } pointerMember:
                return !CanPartStayInPlace(pointerMember.Expression, laterParts, arguments, index, model);
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } indirection:
                return !CanPartStayInPlace(indirection.Operand, laterParts, arguments, index, model);
            case ElementAccessExpressionSyntax elementAccess:
                var receiver = elementAccess.Expression;
                if (receiver.Span.Contains(use.Span))
                {
                    var afterReceiver = PartsAfter(elementAccess, -1, laterParts);
                    return (model != null && IsValueReceiver(receiver, model) &&
                            !CanPartStayInPlace(receiver, afterReceiver, arguments, index, model)) ||
                           IsInSpilledLocationPart(receiver, use, afterReceiver, arguments, index, model);
                }

                var indices = elementAccess.ArgumentList.Arguments;
                for (var i = 0; i < indices.Count; i++)
                {
                    if (indices[i].Span.Contains(use.Span))
                    {
                        return !CanPartStayInPlace(indices[i].Expression, PartsAfter(elementAccess, i, laterParts),
                            arguments, index, model);
                    }
                }

                return false;
            default:
                return false;
        }
    }

    /// <summary>
    /// The parts of a location that C# evaluates after the index at <paramref name="position"/> of
    /// <paramref name="elementAccess"/>, or after its receiver when it is -1: the indices that follow, and
    /// <paramref name="laterParts"/>, those that follow the element access in the location that holds it.
    /// </summary>
    public static ImmutableArray<ExpressionSyntax> PartsAfter(ElementAccessExpressionSyntax elementAccess, int position,
        ImmutableArray<ExpressionSyntax> laterParts)
    {
        var indices = elementAccess.ArgumentList.Arguments;
        if (position == indices.Count - 1)
        {
            return laterParts;
        }

        var parts = ImmutableArray.CreateBuilder<ExpressionSyntax>(indices.Count - position - 1 + laterParts.Length);
        for (var i = position + 1; i < indices.Count; i++)
        {
            parts.Add(indices[i].Expression);
        }

        parts.AddRange(laterParts);
        return parts.ToImmutable();
    }

    /// <summary>
    /// Whether <paramref name="part"/> of the location at <paramref name="index"/> can be read at the call
    /// (<see cref="CanStayInPlace"/>): no part of the same location that C# evaluates after it
    /// (<paramref name="laterParts"/>) writes it either, as the index of <c>arr[(arr = b)[0]]</c> writes the array.
    /// </summary>
    public static bool CanPartStayInPlace(ExpressionSyntax part, ImmutableArray<ExpressionSyntax> laterParts,
        SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel? model, bool laterOnly = false) =>
        CanStayInPlace(part, arguments, index, model, laterOnly) &&
        !(part is IdentifierNameSyntax identifier && laterParts
            .AsStackEnumerable()
            .Any((Identifier: identifier, Model: model), static (later, s) => s.Model == null
                ? WritesByName(later, s.Identifier.Identifier.ValueText)
                : ExpressionEffects.Of(s.Identifier, s.Model).InterferesWith(ExpressionEffects.Of(later, s.Model))
            ));

    /// <summary>
    /// Whether <paramref name="name"/>, the ref variable that the location at <paramref name="index"/> goes through, is
    /// bound to another variable by what C# evaluates after it: a part of the same location
    /// (<paramref name="laterParts"/>) or a later argument (<c>(r.F, (r = ref p).F) = ...</c>).
    /// </summary>
    public static bool IsReboundLater(IdentifierNameSyntax name, ImmutableArray<ExpressionSyntax> laterParts,
        SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel model)
    {
        var location = ExpressionEffects.OfLocation(name, model);
        return laterParts
                   .AsStackEnumerable()
                   .Any((Location: location, Model: model), static (later, s) =>
                       s.Location.IsReboundBy(ExpressionEffects.Of(later, s.Model))
                   ) ||
               arguments
                   .AsStackEnumerable()
                   .Skip(index + 1)
                   .Any((Location: location, Model: model), static (later, s) =>
                       s.Location.IsReboundBy(ExpressionEffects.Of(later.Expression, s.Model))
                   );
    }

    /// <summary>
    /// Whether the receiver of an element access is a value that selects the element: an array (a reference) or a
    /// pointer, which C# evaluates once when it evaluates the argument. A stack array, a span, an inline array or a
    /// fixed-size buffer holds the elements and is itself a location.
    /// </summary>
    public static bool IsValueReceiver(ExpressionSyntax receiver, SemanticModel model) =>
        model.GetTypeSymbol(receiver) switch
        {
            IArrayTypeSymbol => !StackArrayLocals.IsStackArrayReference(receiver, model),
            IPointerTypeSymbol => model.GetSymbol(receiver) is not IFieldSymbol { IsFixedSizeBuffer: true },
            _ => false
        };

    /// <summary>
    /// Whether an argument is passed by reference on the CPU paths (<see cref="ClassifyByReference"/>).
    /// </summary>
    public static bool IsPassedByReference(ArgumentSyntax argument, SemanticModel? model) =>
        ClassifyByReference(argument, model) != ByReferencePassing.Value;

    /// <summary>
    /// How the CPU lowering passes an argument of a call that may suspend: by value; as a location that it selects once
    /// before the call (a ref, out or in argument, or a variable given to an in / ref readonly parameter without the
    /// keyword, which C# passes by reference too); or as a location that a call, a property or a ref conditional
    /// selects, which every resume would select again (CURI0062), unless it selects the same variable each time
    /// (<see cref="StableSelection"/>) or the frame keeps its address (<see cref="LaunchMemoryReferences"/>).
    /// </summary>
    // [WHY] One answer for the lowering, the liveness of the cross-barrier rules and CURI0062, so that what the analyzer
    // accepts is what the lowering keeps. The keyword decides nothing: without it C# passes the variable itself too,
    // also an element of a span, and the callee sees what is written to it after the call began (#990)
    public static ByReferencePassing ClassifyByReference(ArgumentSyntax argument, SemanticModel? model)
    {
        if (argument.RefKindKeyword.IsKind(SyntaxKind.None) && !IsVariableOfReadOnlyReference(argument, model))
        {
            return ByReferencePassing.Value;
        }

        if (model == null)
        {
            return ByReferencePassing.Location;
        }

        // [WHY] An element of a span field can be selected again, but only from the variable that holds the span, which
        // the frame cannot keep: the address of the element is kept instead
        var isReselected = IsReselectedLocation(argument.Expression, model);
        if (isReselected ? IsStableArgument(argument, model) : !IsElementOfSpanField(argument.Expression, model))
        {
            return ByReferencePassing.Location;
        }

        if (LaunchMemoryReferences.Contains(PlaceOf(argument, model), model))
        {
            return ByReferencePassing.HeldAddress;
        }

        return isReselected ? ByReferencePassing.ReselectedLocation : ByReferencePassing.Location;
    }

    // [WHY] Roslyn has no operation for the parentheses of 'ref (c ? ref a : ref b)'
    private static IOperation? PlaceOf(ArgumentSyntax argument, SemanticModel model) =>
        model.GetSafeOperation(argument.Expression.UnwrapParenthesesAndNullForgiving());

    // h.Data[i], an element of a span that a field of a variable holds
    private static bool IsElementOfSpanField(ExpressionSyntax location, SemanticModel model) =>
        TryFindSpanReceiver(location, model)?.UnwrapParentheses() is MemberAccessExpressionSyntax receiver &&
        model.GetSymbol(receiver) is IFieldSymbol { IsStatic: false };

    // Whether every resume selects the variable of the argument again: the selection writes nothing, as k++ would once
    // for every resume, and no other argument writes what selects it, also not through a reference that the callee
    // writes. An instance call may change its receiver, so it is refused
    private static bool IsStableArgument(ArgumentSyntax argument, SemanticModel model)
    {
        if (argument.Parent is not ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } list ||
            model.GetSymbol(invocation) is not IMethodSymbol { IsStatic: true } ||
            !StableSelection.TryGetEffects(PlaceOf(argument, model), model, isBranch: true,
                out var effects) ||
            !effects.Writes.IsEmpty)
        {
            return false;
        }

        foreach (var other in list.Arguments)
        {
            if (other != argument && effects.Reads.Overlaps(GetArgumentEffects(other, model).Writes))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="operation"/> calls an ordinary instance <c>[GpuDeviceFunction]</c> on a struct.
    /// </summary>
    internal static bool IsStructInstanceDeviceFunctionCall(IInvocationOperation? operation) =>
        operation?.TargetMethod is
        {
            MethodKind: MethodKind.Ordinary,
            IsStatic: false,
            ReducedFrom: null,
            ContainingType.IsValueType: true
        } method &&
        method.OriginalDefinition.HasAttribute(KnownAttributes.GpuDeviceFunction);

    /// <summary>
    /// Whether the receiver of a struct instance call <paramref name="operation"/> is evaluated as a value or defensive
    /// copy (rvalue, or <c>readonly</c> variable invoking a non-<c>readonly</c> method) rather than by reference.
    /// </summary>
    internal static bool IsCopiedOrValueReceiver(IInvocationOperation operation) =>
        operation.Instance is null ||
        !operation.Instance.IsVariable() ||
        (ReadOnlyReceivers.IsReadOnlyVariable(operation.Instance) &&
         !operation.TargetMethod.IsReadOnly);

    /// <summary>
    /// Whether <paramref name="location"/> is selected by a call, a property, a <c>ref</c> conditional, or an element
    /// of a <c>Span&lt;T&gt;</c> whose own receiver does not resolve to a kept variable or array/pointer value, so a
    /// state machine cannot spill its selection parts without re-evaluating it.
    /// </summary>
    internal static bool IsReselectedLocation(ExpressionSyntax location, SemanticModel model) =>
        IsReselectedLocationRoot(RootOf(location, model), location, model);

    /// <summary>
    /// Whether <paramref name="location"/> is a variable that a call, a property, a <c>ref</c> conditional or an
    /// element of a span selects, so that evaluating it again after another expression could select another variable.
    /// </summary>
    internal static bool SelectsByReference(ExpressionSyntax location, SemanticModel model) =>
        RootOf(location, model) is LocationRoot.SpanElement or LocationRoot.Selected;

    private static bool IsReselectedLocationRoot(LocationRoot root, ExpressionSyntax location, SemanticModel model) =>
        root switch
        {
            LocationRoot.Selected => true,
            LocationRoot.SpanElement => TryFindSpanReceiver(location, model) is not { } spanReceiver ||
                                        RootOf(spanReceiver, model) != LocationRoot.Kept,
            _ => false
        };

    private static ExpressionSyntax? TryFindSpanReceiver(ExpressionSyntax location, SemanticModel model)
    {
        while (true)
        {
            switch (location)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    location = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                } suppressed:
                    location = suppressed.Operand;
                    continue;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member
                    when model.GetSymbol(member) is not IPropertySymbol:
                    location = member.Expression;
                    continue;
                case ElementAccessExpressionSyntax elementAccess
                    when !IsValueReceiver(elementAccess.Expression, model) &&
                         model.GetSymbol(elementAccess) is IPropertySymbol { ContainingType.IsRefLikeType: true }:
                    return elementAccess.Expression;
                default:
                    return null;
            }
        }
    }

    // An argument of an in / ref readonly parameter that names a variable. The operation of the expression is the
    // argument's value only when no conversion sits between them; a field of a value is a value, which is copied.
    // Parentheses and x! have no operation of their own, so the variable inside them is looked up.
    private static bool IsVariableOfReadOnlyReference(ArgumentSyntax argument, SemanticModel? model) =>
        model?.GetSafeOperation(argument.Expression.UnwrapParenthesesAndNullForgiving()) is
        {
            Parent: IArgumentOperation { Parameter.RefKind: RefKind.In or RefKind.RefReadOnlyParameter }
        } operation &&
        operation.IsVariable();

    private enum LocationRoot
    {
        Kept,
        SpanElement,
        Selected
    }

    // What the variable of a location hangs from. A local, a parameter, this, or an array or pointer value (evaluated
    // once) is kept; a call, a property (an indexer included) or a ref conditional selects the variable and would be
    // evaluated again on every resume (#927 is to keep the reference itself instead)
    private static LocationRoot RootOf(ExpressionSyntax location, SemanticModel model) => location switch
    {
        ParenthesizedExpressionSyntax parenthesized => RootOf(parenthesized.Expression, model),
        // x! is the variable x
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
            RootOf(suppressed.Operand, model),
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } => LocationRoot.Kept,
        MemberAccessExpressionSyntax member => model.GetSymbol(member) is IPropertySymbol
            ? LocationRoot.Selected
            : RootOf(member.Expression, model),
        ElementAccessExpressionSyntax elementAccess => RootOfElement(elementAccess, model),
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } => LocationRoot.Kept,
        IdentifierNameSyntax identifier => model.GetSymbol(identifier) is IPropertySymbol
            ? LocationRoot.Selected
            : LocationRoot.Kept,
        ThisExpressionSyntax or BaseExpressionSyntax or DeclarationExpressionSyntax => LocationRoot.Kept,
        _ => LocationRoot.Selected
    };

    private static LocationRoot RootOfElement(ElementAccessExpressionSyntax elementAccess, SemanticModel model)
    {
        if (IsValueReceiver(elementAccess.Expression, model))
        {
            return LocationRoot.Kept;
        }

        return model.GetSymbol(elementAccess) switch
        {
            IPropertySymbol { ContainingType.IsRefLikeType: true } => LocationRoot.SpanElement,
            IPropertySymbol => LocationRoot.Selected,
            _ => RootOf(elementAccess.Expression, model)
        };
    }

    /// <summary>
    /// Whether <paramref name="expression"/> (a by-value argument, an index or the array of a by-reference argument at
    /// <paramref name="index"/>) can be read at the call: a literal, a constant, or an unaliased local or by-value
    /// parameter that no other argument writes.
    /// </summary>
    public static bool CanStayInPlace(ExpressionSyntax expression, SeparatedSyntaxList<ArgumentSyntax> arguments,
        int index, SemanticModel? model, bool laterOnly = false) =>
        expression is LiteralExpressionSyntax ||
        (model != null && model.GetSafeConstantValue(expression).HasValue) ||
        (expression is IdentifierNameSyntax identifier &&
         (IsRefLike(identifier, model)
             ? !IsWrittenByLaterArgument(identifier, arguments, index, model)
             : IsUnaliasedVariable(identifier, model) &&
               !(laterOnly
                   ? IsWrittenByLaterArgument(identifier, arguments, index, model, includeByRefWrites: true)
                   : IsWrittenByOtherArgument(identifier, arguments, index, model))));

    /// <summary>
    /// Whether the left operand of <paramref name="binary"/>, whose right operand holds a call that splits, is
    /// evaluated into a temporary before the split, as C# evaluates it before the right operand (#1535). Not for
    /// <c>&amp;&amp;</c>, <c>||</c> and <c>??</c>, whose right operand runs only on one branch, nor for a left operand
    /// that can be read after the split: a literal, a constant, or a variable that the right operand does not write (an
    /// unaliased local or by-value parameter; a span or other ref struct, which no temporary keeps across the split,
    /// unless the right operand writes it).
    /// </summary>
    public static bool IsSpilledLeftOperand(BinaryExpressionSyntax binary, SemanticModel? model)
    {
        if (binary.IsKind(SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression,
                SyntaxKind.CoalesceExpression))
        {
            return false;
        }

        var left = binary.Left;
        if (left is LiteralExpressionSyntax || (model != null && model.GetSafeConstantValue(left).HasValue))
        {
            return false;
        }

        if (left is not IdentifierNameSyntax identifier)
        {
            return true;
        }

        if (model == null)
        {
            return WritesByName(binary.Right, identifier.Identifier.ValueText);
        }

        var written = ExpressionEffects.Of(identifier, model).InterferesWith(ExpressionEffects.Of(binary.Right, model));
        return IsRefLike(identifier, model) ? written : written || !IsUnaliasedVariable(identifier, model);
    }

    // [WHY] A span or another ref struct cannot be kept in a temporary across the split (it is declared again on every
    // resume, ResumeLocals), so evaluating it into one does not fix its value. It stays in place, and the cross-barrier
    // rule (CURI0039) reports it when it is changed before the split and read by the call when it resumes; only a write
    // by a later argument spills it, as before #850 (#608)
    private static bool IsRefLike(IdentifierNameSyntax identifier, SemanticModel? model) =>
        model?.GetTypeSymbol(identifier) is { IsRefLikeType: true };

    // Whether an argument after index writes the variable of identifier (the rule of #608, kept for ref structs)
    private static bool IsWrittenByLaterArgument(IdentifierNameSyntax identifier,
        SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel? model,
        bool includeByRefWrites = false)
    {
        if (model == null)
        {
            return arguments
                .AsStackEnumerable()
                .Skip(index + 1)
                .Any(identifier.Identifier.ValueText, static (later, name) => WritesByName(later, name));
        }

        var read = ExpressionEffects.Of(identifier, model);
        return arguments
            .AsStackEnumerable()
            .Skip(index + 1)
            .Any((Read: read, Model: model, IncludeByRefWrites: includeByRefWrites), static (later, s) =>
                s.Read.InterferesWith(
                    s.IncludeByRefWrites
                        ? GetArgumentEffects(later, s.Model)
                        : later.RefKindKeyword.IsKind(SyntaxKind.None)
                            ? ExpressionEffects.Of(later.Expression, s.Model)
                            : ExpressionEffects.OfLocation(later.Expression, s.Model)
                ));
    }

    // A local or by-value parameter that has no other name. A name without a symbol is a temporary of lowering.
    internal static bool IsUnaliasedVariable(IdentifierNameSyntax identifier, SemanticModel? model) =>
        model == null ||
        model.GetSymbol(identifier) switch
        {
            null => true,
            ILocalSymbol { IsRef: false } local => !AliasedVariables.Contains(local, model.Compilation),
            IParameterSymbol { RefKind: RefKind.None } parameter =>
                !AliasedVariables.Contains(parameter, model.Compilation),
            _ => false
        };

    // [WHY] C# reads an argument before it evaluates the next one, but an identifier that is not spilled is read at the
    // call, after the spilled arguments, and again on every resume: one whose variable another argument writes
    // ('S(a, Next(ref a))', 'S(ref a[i], i++)', 'S(ref x, x)' with a callee that writes x) is spilled as well, so that
    // it keeps the value C# reads (#608). An argument passed by ref / out writes its variable.
    private static bool IsWrittenByOtherArgument(IdentifierNameSyntax identifier,
        SeparatedSyntaxList<ArgumentSyntax> arguments, int index, SemanticModel? model)
    {
        if (model == null)
        {
            return arguments
                .AsStackEnumerable()
                .Skip(index + 1)
                .Any(identifier.Identifier.ValueText, static (later, name) => WritesByName(later, name));
        }

        var read = ExpressionEffects.Of(identifier, model);
        for (var i = 0; i < arguments.Count; i++)
        {
            if (i != index && read.InterferesWith(GetArgumentEffects(arguments[i], model)))
            {
                return true;
            }
        }

        return false;
    }

    // What evaluating an argument and passing it reads and writes: a ref / out argument also writes its variable, which
    // the callee may change before it suspends
    private static ExpressionEffects GetArgumentEffects(ArgumentSyntax argument, SemanticModel model)
    {
        if (argument.RefKindKeyword.IsKind(SyntaxKind.None) || argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword))
        {
            return argument.RefKindKeyword.IsKind(SyntaxKind.None)
                ? ExpressionEffects.Of(argument.Expression, model)
                : ExpressionEffects.OfLocation(argument.Expression, model);
        }

        return ExpressionEffects.OfLocation(argument.Expression, model)
            .Union(new ExpressionEffects(default, ExpressionEffects.RootOf(argument.Expression, model)));
    }

    // Without a semantic model: whether argument holds a ref / out argument, an assignment or an increment of the
    // variable named name
    private static bool WritesByName(SyntaxNode argument, string name) =>
        argument
            .DescendantNodes()
            .AsStackEnumerable()
            .Any(name, static (node, n) => node switch
            {
                ArgumentSyntax { RefKindKeyword.RawKind: not (int)SyntaxKind.None } byRef =>
                    IsNamed(byRef.Expression, n),
                AssignmentExpressionSyntax assignment => IsNamed(assignment.Left, n),
                PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression,
                    SyntaxKind.PreDecrementExpression) => IsNamed(prefix.Operand, n),
                PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression,
                    SyntaxKind.PostDecrementExpression) => IsNamed(postfix.Operand, n),
                _ => false
            });

    private static bool IsNamed(ExpressionSyntax expression, string name) =>
        expression is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == name;
}

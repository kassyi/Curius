using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the references that name the same variable whenever they are evaluated: the values passed to the selection
/// decide the variable alone. Evaluating one after a split, or again on a resume, gives the variable that C# selects
/// before the split, so the frame of the CPU state machine does not have to hold it.
/// </summary>
/// <remarks>
/// [WHY] A closed list, and anything else is refused: a call or a property of a function that its arguments determine
/// (<see cref="ArgumentDeterminedFunctions"/>), an element of an array or of a span made from one, and a ref
/// conditional between such variables. None of them reads memory, which another thread may write across the split. An
/// element that does not exist still throws, only after the values that C# evaluates later.
/// </remarks>
internal static class StableSelection
{
    /// <summary>
    /// Whether <paramref name="place"/> is such a reference, and what evaluating it reads and writes: locals and by-value
    /// parameters only. The caller refuses it when what is evaluated in between touches one that it writes, or writes
    /// one that it reads.
    /// </summary>
    /// <param name="place">The reference.</param>
    /// <param name="model">The semantic model of <paramref name="place"/>.</param>
    /// <param name="isBranch">
    /// Whether nothing of <paramref name="place"/> may be evaluated ahead of it: a branch of a <c>ref</c> conditional, or
    /// an argument of a call that every resume calls again. Otherwise the values that select the variable are evaluated
    /// once before the split (<c>IrLocationSpills</c>), whatever they read, and are not in <paramref name="effects"/>.
    /// </param>
    /// <param name="effects">What evaluating it after the split reads and writes.</param>
    public static bool TryGetEffects(IOperation? place, SemanticModel model, bool isBranch,
        out ExpressionEffects effects)
    {
        effects = default;
        return IsPlace(place, new Scope(model, InFunction: false, KeepsValues: !isBranch), ref effects);
    }

    /// <summary>
    /// Whether the variable (<paramref name="isPlace"/>) or the value of <paramref name="operation"/>, a part of the body
    /// of a function, depends on the arguments and the receiver of the function alone.
    /// </summary>
    internal static bool IsDeterminedInFunction(IOperation? operation, bool isPlace, SemanticModel model)
    {
        var effects = default(ExpressionEffects);
        var scope = new Scope(model, InFunction: true, KeepsValues: false);
        return isPlace ? IsPlace(operation, scope, ref effects) : IsValue(operation, scope, ref effects);
    }

    // InFunction: the expression is part of the body of a called function. Its locals, parameters and receiver get the
    // same values on every call with the same arguments, so reading and writing them is no obstacle there.
    // KeepsValues: a value is evaluated once before the split and kept, so it does not matter what it reads
    private readonly record struct Scope(SemanticModel Model, bool InFunction, bool KeepsValues);

    private static bool IsPlace(IOperation? place, Scope scope, ref ExpressionEffects effects)
    {
        switch (place)
        {
            case IParenthesizedOperation parenthesized:
                return IsPlace(parenthesized.Operand, scope, ref effects);

            case IFieldReferenceOperation { Field.IsStatic: false, Instance: { Type.IsValueType: true } instance }:
                return IsPlace(instance, scope, ref effects);

            case IInvocationOperation { TargetMethod.RefKind: not RefKind.None } call:
                return IsDeterminedCall(call.TargetMethod, call.Instance, call.Arguments, scope, ref effects);

            case IPropertyReferenceOperation
            {
                Property: { IsIndexer: true, RefKind: not RefKind.None }, Instance: { } span
            } element when span.Type.IsSpanOrReadOnlySpan():
                return IsSpan(span, scope, ref effects) && AreArguments(element.Arguments, scope, ref effects);

            case IPropertyReferenceOperation { Property: { RefKind: not RefKind.None, GetMethod: { } getter } } property:
                return IsDeterminedCall(getter, property.Instance, property.Arguments, scope, ref effects);

            case IArrayElementReferenceOperation element:
                return IsValue(element.ArrayReference, scope, ref effects) &&
                       AreValues(element.Indices, scope, ref effects);

            case IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional:
                var branch = scope with { KeepsValues = false };
                return IsValue(conditional.Condition, scope, ref effects) &&
                       IsPlace(conditional.WhenTrue, branch, ref effects) && IsPlace(whenFalse, branch, ref effects);

            // Naming a variable reads nothing. The binding of a ref variable is known only inside the function
            case ILocalReferenceOperation local:
                return scope.InFunction || !local.Local.IsRef;

            case IParameterReferenceOperation parameter:
                return scope.InFunction || parameter.Parameter.RefKind == RefKind.None;

            default:
                return false;
        }
    }

    private static bool IsValue(IOperation? value, Scope scope, ref ExpressionEffects effects) =>
        (scope.KeepsValues && value?.Type is not { IsRefLikeType: true } && HasIrNodes(value)) ||
        TryAddPlainValue(value, scope, ref effects) || value switch
        {
            IParenthesizedOperation parenthesized => IsValue(parenthesized.Operand, scope, ref effects),
            IConversionOperation { OperatorMethod: null } conversion when !conversion.Type.IsSpanOrReadOnlySpan() =>
                IsValue(conversion.Operand, scope, ref effects),
            IUnaryOperation { OperatorMethod: null } unary => IsValue(unary.Operand, scope, ref effects),
            IBinaryOperation { OperatorMethod: null } binary =>
                IsValue(binary.LeftOperand, scope, ref effects) && IsValue(binary.RightOperand, scope, ref effects),
            IConditionalOperation { IsRef: false, WhenFalse: { } whenFalse } conditional =>
                IsValue(conditional.Condition, scope, ref effects) &&
                IsValue(conditional.WhenTrue, scope, ref effects) && IsValue(whenFalse, scope, ref effects),
            ILocalReferenceOperation { Local.IsRef: false } or
                IParameterReferenceOperation { Parameter.RefKind: RefKind.None } => scope.InFunction,
            IFieldReferenceOperation { Field.IsStatic: false, Instance: { } instance } =>
                IsReceiver(instance, scope, ref effects),
            IPropertyReferenceOperation { Property: { RefKind: RefKind.None, IsIndexer: false } auto, Instance: { } instance }
                when StructAbiMembers.IsAutoProperty(auto) => IsReceiver(instance, scope, ref effects),
            IPropertyReferenceOperation { Property: { RefKind: RefKind.None, GetMethod: { } getter } } property =>
                IsDeterminedCall(getter, property.Instance, property.Arguments, scope, ref effects),
            IInvocationOperation { TargetMethod.RefKind: RefKind.None } call when !call.Type.IsSpanOrReadOnlySpan() =>
                IsDeterminedCall(call.TargetMethod, call.Instance, call.Arguments, scope, ref effects),
            { Type: { } type } when type.IsSpanOrReadOnlySpan() => IsSpan(value, scope, ref effects),
            _ => false
        };

    // Whether value is made of the operations that the IR has nodes for, so that the split pass can evaluate it ahead
    private static bool HasIrNodes(IOperation? value)
    {
        if (value is not (ILiteralOperation or ILocalReferenceOperation or IParameterReferenceOperation or
                IInstanceReferenceOperation or IFieldReferenceOperation or IPropertyReferenceOperation or
                IArrayElementReferenceOperation or IInvocationOperation or IArgumentOperation or
                IParenthesizedOperation or IUnaryOperation or IBinaryOperation or IConditionalOperation or
                IIncrementOrDecrementOperation or ISimpleAssignmentOperation { IsRef: false } or
                ICompoundAssignmentOperation or IConversionOperation))
        {
            return false;
        }

        foreach (var child in value.ChildOperations)
        {
            if (!HasIrNodes(child))
            {
                return false;
            }
        }

        return true;
    }

    // A value whose effects the general walk already knows: no memory, no unknown call
    private static bool TryAddPlainValue(IOperation? value, Scope scope, ref ExpressionEffects effects)
    {
        if (value?.Syntax is not ExpressionSyntax syntax)
        {
            return false;
        }

        var evaluated = ExpressionEffects.Of(syntax, scope.Model);
        var reads = evaluated.Reads;
        if (IsArrayVariable(syntax, scope.Model) && scope.Model.GetSymbol(syntax.UnwrapParentheses()) is { } array)
        {
            // ExpressionEffects counts the elements of an array with its variable; here the variable alone is read
            reads = default;
            reads.Add(array);
        }

        var writes = evaluated.Writes;
        if (reads.Memory || reads.AllLocals || writes.Memory || writes.AllLocals)
        {
            return false;
        }

        effects = effects.Union(new ExpressionEffects(reads, writes, evaluated.MayThrow));
        return true;
    }

    // A span over an array that the arguments name, or a part of such a span
    private static bool IsSpan(IOperation? span, Scope scope, ref ExpressionEffects effects) => span switch
    {
        IParenthesizedOperation parenthesized => IsSpan(parenthesized.Operand, scope, ref effects),
        IConversionOperation { Operand: { Type: IArrayTypeSymbol } array } => IsValue(array, scope, ref effects),
        IConversionOperation { Operand: { } operand } when operand.Type.IsSpanOrReadOnlySpan() =>
            IsSpan(operand, scope, ref effects),
        IInvocationOperation call => SpanWriteClassifier.ClassifyMethod(call.TargetMethod) switch
        {
            SpanMemberKind.AsSpan0 or SpanMemberKind.AsSpan1 or SpanMemberKind.AsSpan2 =>
                call.Instance is null && AreArguments(call.Arguments, scope, ref effects),
            SpanMemberKind.Slice1 or SpanMemberKind.Slice2 =>
                IsSpan(call.Instance, scope, ref effects) && AreArguments(call.Arguments, scope, ref effects),
            _ => false
        },
        ILocalReferenceOperation { Local.IsRef: false } or
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } => scope.InFunction,
        _ => false
    };

    private static bool IsDeterminedCall(IMethodSymbol callee, IOperation? receiver,
        ImmutableArray<IArgumentOperation> arguments, Scope scope, ref ExpressionEffects effects) =>
        ArgumentDeterminedFunctions.Contains(callee, scope.Model.Compilation) &&
        (receiver is null || IsReceiver(receiver, scope, ref effects)) &&
        AreArguments(arguments, scope, ref effects);

    // The struct whose fields a member reads
    private static bool IsReceiver(IOperation receiver, Scope scope, ref ExpressionEffects effects) =>
        receiver is IInstanceReferenceOperation
            ? scope.InFunction && receiver.Type is { IsValueType: true }
            : receiver.Type is { IsValueType: true } && IsValue(receiver, scope, ref effects);

    private static bool AreArguments(ImmutableArray<IArgumentOperation> arguments, Scope scope,
        ref ExpressionEffects effects)
    {
        foreach (var argument in arguments)
        {
            if (argument.ArgumentKind == ArgumentKind.DefaultValue)
            {
                continue;
            }

            if (argument is not { ArgumentKind: ArgumentKind.Explicit, Parameter: { } parameter } ||
                !(parameter.RefKind == RefKind.None
                    ? IsValue(argument.Value, scope, ref effects)
                    : IsPlace(argument.Value, scope, ref effects)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreValues(ImmutableArray<IOperation> values, Scope scope, ref ExpressionEffects effects)
    {
        foreach (var value in values)
        {
            if (!IsValue(value, scope, ref effects))
            {
                return false;
            }
        }

        return true;
    }

    // A local or by-value parameter that holds an array and has no other name
    private static bool IsArrayVariable(ExpressionSyntax expression, SemanticModel model) =>
        expression.UnwrapParentheses() is IdentifierNameSyntax identifier &&
        model.GetTypeSymbol(identifier) is IArrayTypeSymbol &&
        model.GetSymbol(identifier) is ILocalSymbol or IParameterSymbol &&
        SpilledArguments.IsUnaliasedVariable(identifier, model);
}

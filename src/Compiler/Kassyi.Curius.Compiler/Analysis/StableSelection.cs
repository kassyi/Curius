using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the references that name the same variable whenever they are evaluated: the values passed to the selection
/// decide the variable alone. Evaluating one after a split, or again on a resume, gives the variable that C# selects
/// before the split, so the frame of the CPU state machine does not have to hold it.
/// </summary>
/// <remarks>
/// [WHY] A closed list, and anything else is refused: a <c>[GpuDeviceFunction]</c> whose body only returns an element of
/// an array parameter (<c>ref a[i]</c>, <c>ref a[i].F</c>), and an element of <c>array.AsSpan(...)</c>. Neither runs
/// other code or reads memory, which another thread may write across the split. An element that does not exist still
/// throws, only after the values that C# evaluates later.
/// </remarks>
internal static class StableSelection
{
    /// <summary>
    /// Whether <paramref name="place"/> is such a reference, and what evaluating it reads: locals and by-value
    /// parameters only. The caller refuses it when one of them is written before the last evaluation.
    /// </summary>
    public static bool TryGetEffects(IOperation? place, SemanticModel model, out ExpressionEffects effects)
    {
        effects = default;
        switch (place)
        {
            case IParenthesizedOperation parenthesized:
                return TryGetEffects(parenthesized.Operand, model, out effects);

            case IFieldReferenceOperation { Field.IsStatic: false, Instance: { Type.IsValueType: true } instance }:
                return TryGetEffects(instance, model, out effects);

            case IInvocationOperation { TargetMethod: { IsStatic: true, RefKind: not RefKind.None } callee } call:
                return ReturnsElementOfParameter(callee, model.Compilation) &&
                       TryAddValues(call.Arguments, model, ref effects);

            case IPropertyReferenceOperation
            {
                Property: { IsIndexer: true, RefKind: not RefKind.None, ContainingType.IsRefLikeType: true },
                Instance: IInvocationOperation span
            } element:
                return SpanWriteClassifier.ClassifyMethod(span.TargetMethod) is SpanMemberKind.AsSpan0 or
                           SpanMemberKind.AsSpan1 or SpanMemberKind.AsSpan2 &&
                       span.Instance is null &&
                       TryAddValues(span.Arguments, model, ref effects) &&
                       TryAddValues(element.Arguments, model, ref effects);

            default:
                return false;
        }
    }

    private static bool TryAddValues(ImmutableArray<IArgumentOperation> arguments, SemanticModel model,
        ref ExpressionEffects effects)
    {
        foreach (var argument in arguments)
        {
            if (argument.ArgumentKind == ArgumentKind.DefaultValue)
            {
                continue;
            }

            if (argument is not
                {
                    ArgumentKind: ArgumentKind.Explicit, Parameter.RefKind: RefKind.None,
                    Value.Syntax: ExpressionSyntax value
                } ||
                !TryAddValue(value, model, ref effects))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryAddValue(ExpressionSyntax value, SemanticModel model, ref ExpressionEffects effects)
    {
        var evaluated = ExpressionEffects.Of(value, model);
        var reads = evaluated.Reads;
        if (IsArrayVariable(value, model) && model.GetSymbol(value.UnwrapParentheses()) is { } array)
        {
            // ExpressionEffects counts the elements of an array with its variable; here the variable alone is read
            reads = default;
            reads.Add(array);
        }

        if (reads.Memory || reads.AllLocals || !evaluated.Writes.IsEmpty)
        {
            return false;
        }

        effects = effects.Union(new ExpressionEffects(reads, evaluated.Writes, evaluated.MayThrow));
        return true;
    }

    // ref a[i], or ref a[i].F: a is an array parameter that nothing changes, and the indices read no memory
    private static bool ReturnsElementOfParameter(IMethodSymbol callee, Compilation compilation)
    {
        if (DeviceFunctionEffects.Classify(callee, compilation) != DeviceFunctionEffect.None ||
            !DeviceFunctionBodies.TryGet(callee.OriginalDefinition, compilation, out var bodies) ||
            bodies.Length != 1 ||
            GetReturnedReference(bodies[0]) is not { } returned)
        {
            return false;
        }

        var model = compilation.GetCachedSemanticModel(returned.SyntaxTree);
        var place = returned.UnwrapParentheses();
        while (place is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member &&
               model.GetSymbol(member) is IFieldSymbol { IsStatic: false, ContainingType.IsValueType: true })
        {
            place = member.Expression.UnwrapParentheses();
        }

        if (place is not ElementAccessExpressionSyntax element ||
            !IsArrayVariable(element.Expression, model) ||
            model.GetSymbol(element.Expression.UnwrapParentheses()) is not IParameterSymbol)
        {
            return false;
        }

        foreach (var index in element.ArgumentList.Arguments)
        {
            var effects = ExpressionEffects.Of(index.Expression, model);
            if (effects.Reads.Memory || effects.Reads.AllLocals || !effects.Writes.IsEmpty)
            {
                return false;
            }
        }

        return true;
    }

    // The expression after ref in => ref x or { return ref x; }
    private static ExpressionSyntax? GetReturnedReference(SyntaxNode body) => body switch
    {
        ArrowExpressionClauseSyntax { Expression: RefExpressionSyntax arrow } => arrow.Expression,
        BlockSyntax { Statements: { Count: 1 } statements } when
            statements[0] is ReturnStatementSyntax { Expression: RefExpressionSyntax result } => result.Expression,
        _ => null
    };

    // A local or by-value parameter that holds an array and has no other name
    private static bool IsArrayVariable(ExpressionSyntax expression, SemanticModel model) =>
        expression.UnwrapParentheses() is IdentifierNameSyntax identifier &&
        model.GetTypeSymbol(identifier) is IArrayTypeSymbol &&
        model.GetSymbol(identifier) is ILocalSymbol or IParameterSymbol &&
        SpilledArguments.IsUnaliasedVariable(identifier, model);
}

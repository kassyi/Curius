using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>What a device function that returns by reference reads to choose the variable.</summary>
internal static class ReferenceSelection
{
    /// <summary>
    /// Whether a call of <paramref name="method"/> with the same arguments names the same variable whenever it runs and
    /// does nothing else: <c>ref m[i]</c> is an element that the parameters name, while <c>ref m[idx[i]]</c> reads
    /// memory first. The memory that the call only names, by a returned reference, a <c>ref</c> local or a <c>ref</c>
    /// argument, is not read.
    /// </summary>
    /// <remarks>
    /// False for a function without a body here (of another assembly), for a recursive one and for one with an
    /// operation that the walk does not know.
    /// </remarks>
    public static bool NamesByArguments(IMethodSymbol method, Compilation compilation) =>
        DeviceFunctionEffects.Classify(method, compilation) == DeviceFunctionEffect.None &&
        !ReadsMemory(method, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    private static bool ReadsMemory(IMethodSymbol method, Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        var definition = DeviceFunctionEffects.GetDefinition(method);
        if (!DeviceFunctionBodies.TryGet(definition, compilation, out var bodies) || !visiting.Add(definition))
        {
            return true;
        }

        var reads = false;
        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            reads |= Reads(model.GetOperation(body), named: false,
                new CalleeScope(model, visiting, definition.RefKind != RefKind.None));
        }

        visiting.Remove(definition);
        return reads;
    }

    private readonly record struct CalleeScope(
        SemanticModel Model,
        HashSet<IMethodSymbol> Visiting,
        bool ReturnsReference);

    // "named" says that the operation gives a location and its value is not read
    private static bool Reads(IOperation? operation, bool named, in CalleeScope scope)
    {
        switch (operation)
        {
            case null or ILiteralOperation or IDefaultValueOperation or IBranchOperation:
                return false;
            case IReturnOperation result:
                return Reads(result.ReturnedValue, scope.ReturnsReference, scope);
            case IVariableDeclaratorOperation declarator:
                return Reads(declarator.GetVariableInitializer()?.Value, declarator.Symbol.IsRef, scope);
            case ISimpleAssignmentOperation assignment:
                return Reads(assignment.Target, named: true, scope) || Reads(assignment.Value, assignment.IsRef, scope);
            case IArgumentOperation argument:
                return Reads(argument.Value, argument.Parameter is not { RefKind: RefKind.None }, scope);
            case IParenthesizedOperation parenthesized:
                return Reads(parenthesized.Operand, named, scope);
            case IConditionalOperation conditional:
                return Reads(conditional.Condition, named: false, scope) || Reads(conditional.WhenTrue, named, scope) ||
                       Reads(conditional.WhenFalse, named, scope);
            case ILocalReferenceOperation local:
                return !named && (local.Local.IsRef || AliasedVariables.Contains(local.Local, scope.Model.Compilation));
            case IParameterReferenceOperation parameter:
                return !named && (parameter.Parameter.RefKind != RefKind.None ||
                                  AliasedVariables.Contains(parameter.Parameter, scope.Model.Compilation));
            case IInstanceReferenceOperation:
                return !named;
            case IInlineArrayAccessOperation inlineArray:
                return Reads(inlineArray.Instance, named, scope) || Reads(inlineArray.Argument, named: false, scope);
            case IFieldReferenceOperation { Instance: { Type.IsValueType: true } instance }:
                return Reads(instance, named, scope);
            case IArrayElementReferenceOperation or
                IPropertyReferenceOperation { Property.RefKind: not RefKind.None, Instance.Type.IsRefLikeType: true }
                when !named:
                return true;
            case IArrayElementReferenceOperation element:
                return ReadsAny(element, scope);
            // The indexer of a span; one of a ref struct of the user runs its body
            case IPropertyReferenceOperation
                {
                    Property.RefKind: not RefKind.None,
                    Instance.Type: INamedTypeSymbol type
                } element
                when type.IsRefLikeType && !EmittedUserTypes.IsEmittedUserType(type):
                return ReadsAny(element, scope);
            case IInvocationOperation { TargetMethod.RefKind: not RefKind.None } when !named:
                return true;
            case IInvocationOperation call
                when DeviceFunctionBodies.TryGet(DeviceFunctionEffects.GetDefinition(call.TargetMethod),
                    scope.Model.Compilation, out _):
                return ReadsMemory(call.TargetMethod, scope.Model.Compilation, scope.Visiting) || ReadsAny(call, scope);
            case IBlockOperation or IExpressionStatementOperation or IVariableDeclarationGroupOperation or
                IVariableDeclarationOperation or IForLoopOperation or IWhileLoopOperation or
                ICompoundAssignmentOperation { OperatorMethod: null } or
                IIncrementOrDecrementOperation { OperatorMethod: null } or IBinaryOperation { OperatorMethod: null } or
                IUnaryOperation { OperatorMethod: null } or IConversionOperation { OperatorMethod: null }:
                return ReadsAny(operation, scope);
            default:
                return operation.Syntax is not ExpressionSyntax expression ||
                       ExpressionEffects.Of(expression, scope.Model).Reads.Memory;
        }
    }

    private static bool ReadsAny(IOperation operation, in CalleeScope scope)
    {
        foreach (var child in operation.ChildOperations)
        {
            if (Reads(child, named: false, scope))
            {
                return true;
            }
        }

        return false;
    }
}

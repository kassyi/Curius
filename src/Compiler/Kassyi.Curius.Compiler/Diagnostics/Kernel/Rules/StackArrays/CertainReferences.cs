using Kassyi.Curius.Compiler.Analysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// Which variable a <c>ref</c> expression refers to on every path, followed through the calls that return a reference
/// to one of their own arguments (<c>static ref int Self(this ref int x) => ref x</c>).
/// </summary>
/// <remarks>
/// A receiver or an argument that is passed by reference without a keyword may come back from the call, and
/// <see cref="StorageGatherer"/>, which collects what a value may refer to, leaves it out: most such calls return
/// something else (<c>ref other[x]</c>). Only a certain reference is reported, so a callee without a body here, one
/// that returns another reference on some path, and a <c>ref</c> local that is assigned again answer
/// <see langword="null"/>.
/// </remarks>
internal sealed class CertainReferences(Compilation compilation)
{
    // The parameter that each function returns a reference to; null while the function is being read (a recursion) and
    // when there is no such parameter
    private readonly Dictionary<IMethodSymbol, IParameterSymbol?> _returned = new(SymbolEqualityComparer.Default);

    /// <summary>
    /// The stack array of the function around it whose element <paramref name="value"/>, a returned <c>ref</c>
    /// expression, certainly refers to.
    /// </summary>
    public ILocalSymbol? FindReturnedStackArray(ExpressionSyntax value)
    {
        if (value is not RefExpressionSyntax { Expression: { } reference })
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(value.SyntaxTree);

        // An array around the local function or lambda that returns lives longer than the call
        return FindTarget(reference, model) is ILocalSymbol array &&
               SymbolEqualityComparer.Default.Equals(array.ContainingSymbol, model.GetEnclosingSymbol(value.SpanStart))
            ? array
            : null;
    }

    // Roslyn has no operation for the parentheses in ref (c ? ref a[0] : ref a[1])
    private ISymbol? FindTarget(ExpressionSyntax reference, SemanticModel model)
    {
        while (reference is ParenthesizedExpressionSyntax parenthesized)
        {
            reference = parenthesized.Expression;
        }

        return FindTarget(model.GetOperation(reference));
    }

    // The stack array or by-reference parameter that the reference is into on every path, or null
    private ISymbol? FindTarget(IOperation? reference)
    {
        switch (reference)
        {
            case IParameterReferenceOperation { Parameter: { RefKind: not RefKind.None } parameter }:
                return IsReassigned(parameter, reference) ? null : parameter;
            case ILocalReferenceOperation { Local: { IsRef: true } local }:
                return IsReassigned(local, reference) ? null : FindTarget(FindInitializer(local, reference));
            case IArrayElementReferenceOperation { ArrayReference: ILocalReferenceOperation { Local: var array } }:
                return StackArrayLocals.IsStackArray(array, out _) ? array : null;
            // A field of a struct lives inside it
            case IFieldReferenceOperation
            {
                Field: { IsStatic: false, RefKind: RefKind.None }, Instance: { Type.IsValueType: true } instance
            }:
                return FindTarget(instance);
            case IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional:
                return FindTarget(conditional.WhenTrue) is { } target &&
                       SymbolEqualityComparer.Default.Equals(target, FindTarget(whenFalse))
                    ? target
                    : null;
            case IInvocationOperation call:
                return FindTargetOfCall(call);
            default:
                return null;
        }
    }

    private ISymbol? FindTargetOfCall(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (!(method.ReturnsByRef || method.ReturnsByRefReadonly) || call.IsVirtual ||
            FindReturnedParameter((method.ReducedFrom ?? method).OriginalDefinition) is not { } returned)
        {
            return null;
        }

        // The parameter of an extension block receives the receiver
        if (returned.ContainingSymbol is INamedTypeSymbol)
        {
            return FindTarget(call.Instance);
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.Ordinal == returned.Ordinal)
            {
                return FindTarget(argument.Value);
            }
        }

        return null;
    }

    private IParameterSymbol? FindReturnedParameter(IMethodSymbol method)
    {
        if (!_returned.TryGetValue(method, out var returned))
        {
            _returned.Add(method, null);
            returned = ReadReturnedParameter(method);
            _returned[method] = returned;
        }

        return returned;
    }

    private IParameterSymbol? ReadReturnedParameter(IMethodSymbol method)
    {
        if (!DeviceFunctionBodies.TryGet(method, compilation, out var bodies) || bodies is not [var body])
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
        if (body is ArrowExpressionClauseSyntax { Expression: var value })
        {
            return FindTarget(value is RefExpressionSyntax reference ? reference.Expression : value, model)
                as IParameterSymbol;
        }

        IParameterSymbol? returned = null;
        foreach (var statement in body.DescendantNodes(
                     static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (statement is not ReturnStatementSyntax { Expression: var returnedValue })
            {
                continue;
            }

            if (returnedValue is not RefExpressionSyntax { Expression: var target } ||
                FindTarget(target, model) is not IParameterSymbol parameter ||
                (returned != null && !SymbolEqualityComparer.Default.Equals(returned, parameter)))
            {
                return null;
            }

            returned = parameter;
        }

        return returned;
    }

    // Whether the ref local or parameter is made to refer to something else (r = ref other)
    private static bool IsReassigned(ISymbol variable, IOperation use)
    {
        foreach (var operation in RootOf(use).DescendantsAndSelf())
        {
            if (operation is ISimpleAssignmentOperation { IsRef: true, Target: var target } &&
                SymbolEqualityComparer.Default.Equals(ReferencedVariable(target), variable))
            {
                return true;
            }
        }

        return false;
    }

    private static IOperation? FindInitializer(ILocalSymbol local, IOperation use)
    {
        foreach (var operation in RootOf(use).DescendantsAndSelf())
        {
            if (operation is IVariableDeclaratorOperation declarator &&
                SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
            {
                return declarator.Initializer?.Value;
            }
        }

        return null;
    }

    private static ISymbol? ReferencedVariable(IOperation target) => target switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        _ => null
    };

    private static IOperation RootOf(IOperation operation)
    {
        while (operation.Parent is { } parent)
        {
            operation = parent;
        }

        return operation;
    }
}

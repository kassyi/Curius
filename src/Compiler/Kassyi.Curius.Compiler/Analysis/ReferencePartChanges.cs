using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a function may replace a reference inside a ref struct variable (a span field), for
/// <see cref="KeptParameters"/>: a change of its other parts (<c>cursor.Position++</c>), also in a function that takes
/// the variable by reference or in one of its own members, leaves the references as they are.
/// </summary>
/// <remarks>
/// The uses that leave them alone are listed; any other use, and a function whose body the compilation does not have,
/// counts as a change.
/// </remarks>
internal sealed class ReferencePartChanges
{
    private readonly Compilation _compilation;

    // [WHY] A function met before in the same walk adds nothing: its change ended the walk, or it had none
    private readonly HashSet<ISymbol> _visited = new(SymbolEqualityComparer.Default);

    private ReferencePartChanges(Compilation compilation)
    {
        _compilation = compilation;
    }

    /// <summary>
    /// Whether <paramref name="method"/> may replace a reference inside its <paramref name="parameter"/>.
    /// </summary>
    public static bool MayChange(IParameterSymbol parameter, IMethodSymbol method, Compilation compilation) =>
        new ReferencePartChanges(compilation).ChangesIn(method, parameter);

    // Of a parameter of the method, or of the struct that the method runs on when there is none
    private bool ChangesIn(IMethodSymbol method, IParameterSymbol? parameter)
    {
        // [WHY] The parts of a partial method have parameters of their own, and the body names those of its part
        var definition = (method.ReducedFrom ?? method).OriginalDefinition;
        definition = definition.PartialImplementationPart ?? definition;
        ISymbol variable = parameter is null ? definition : definition.Parameters[parameter.Ordinal];
        if (!_visited.Add(variable))
        {
            return false;
        }

        if (!DeviceFunctionBodies.TryGet(definition, _compilation, out var bodies))
        {
            return true;
        }

        foreach (var body in bodies)
        {
            var syntax = body is ArrowExpressionClauseSyntax arrow ? arrow.Expression : body;
            if (_compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is not { } root)
            {
                return true;
            }

            foreach (var operation in root.DescendantsAndSelf())
            {
                if (ReferenceWrites.IsReferenceTo(operation, variable) && MayChange(operation))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool MayChange(IOperation reference)
    {
        var use = reference;
        while (true)
        {
            // What is written below a part without a reference is a value
            if (use.Type is { } type && !KeptParameters.HoldsReference(type))
            {
                return false;
            }

            switch (use.Parent)
            {
                // What is written through an array or another object is not a part of the variable
                case IArrayElementReferenceOperation or IBinaryOperation when use.Type is { IsReferenceType: true }:
                case IMemberReferenceOperation or IInvocationOperation when use.Type is { IsReferenceType: true }:
                    return false;
                case IFieldReferenceOperation field when field.Instance == use && field.Field.RefKind == RefKind.None:
                    use = field;
                    continue;
                case IParenthesizedOperation or IConditionalOperation { IsRef: true }:
                    use = use.Parent;
                    continue;
                case IAssignmentOperation assignment:
                    return assignment.Target == use || assignment is ISimpleAssignmentOperation { IsRef: true };
                case IArgumentOperation { Parameter: { } parameter }:
                    return parameter.RefKind is RefKind.Ref or RefKind.Out &&
                           (parameter.ContainingSymbol is not IMethodSymbol callee || ChangesIn(callee, parameter));
                case IInvocationOperation invocation when invocation.Instance == use:
                    return ChangesReceiver(invocation.TargetMethod);
                case IPropertyReferenceOperation property when property.Instance == use:
                    return ChangesThrough(property);
                case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: false } }:
                case IForEachLoopOperation:
                case IConversionOperation:
                    return false;
                default:
                    return true;
            }
        }
    }

    // Through the accessors, whichever of them the use calls
    private bool ChangesThrough(IPropertyReferenceOperation reference)
    {
        var property = reference.Property;
        if (StructAbiMembers.IsAutoProperty(property))
        {
            return KeptParameters.HoldsReference(property.Type) &&
                   reference.Parent is IAssignmentOperation assignment && assignment.Target == reference;
        }

        return (property.GetMethod is { } getter && ChangesReceiver(getter)) ||
               (property.SetMethod is { } setter && ChangesReceiver(setter));
    }

    private bool ChangesReceiver(IMethodSymbol method) =>
        !method.IsReadOnly && method.ContainingType is not { IsReadOnly: true } && ChangesIn(method, parameter: null);
}

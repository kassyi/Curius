using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the functions whose result, a value or the variable of a <c>ref</c> return, depends on their arguments and
/// their receiver alone: calling one again with the same arguments gives the same result, whatever the other threads
/// wrote in between.
/// </summary>
/// <remarks>
/// [WHY] A closed list of statements and expressions, and anything else is refused. The body writes only its own
/// variables (<see cref="DeviceFunctionEffect.None"/>, which also refuses a call cycle) and reads no memory: no element,
/// no field behind a reference, no static field. A local function that captures a variable is refused, since the
/// variable is not an argument.
/// </remarks>
internal static class ArgumentDeterminedFunctions
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_functions = new();

    /// <summary>Whether the arguments and the receiver of <paramref name="method"/> determine its result.</summary>
    public static bool Contains(IMethodSymbol method, Compilation compilation)
    {
        var definition = DeviceFunctionEffects.GetDefinition(method);
        var functions = s_functions.For(compilation);
        return functions.TryGetValue(definition, out var isDetermined)
            ? isDetermined
            : functions.GetOrAdd(definition, IsDetermined(definition, compilation));
    }

    private static bool IsDetermined(IMethodSymbol method, Compilation compilation)
    {
        var isCalledDirectly = method is
            {
                MethodKind: MethodKind.Ordinary or MethodKind.PropertyGet, ContainingType.TypeKind: not TypeKind.Interface
            } or { MethodKind: MethodKind.LocalFunction, IsStatic: true };
        if (!isCalledDirectly || DeviceFunctionEffects.Classify(method, compilation) != DeviceFunctionEffect.None ||
            !DeviceFunctionBodies.TryGet(method, compilation, out var bodies) || bodies.Length != 1)
        {
            return false;
        }

        var model = compilation.GetCachedSemanticModel(bodies[0].SyntaxTree);
        return IsDeterminedStatement(model.GetSafeOperation(bodies[0]), method.RefKind != RefKind.None, model);
    }

    private static bool IsDeterminedStatement(IOperation? statement, bool returnsPlace, SemanticModel model)
    {
        switch (statement)
        {
            case IBlockOperation block:
                return AreDetermined(block.Operations, returnsPlace, model);

            case IVariableDeclarationGroupOperation group:
                foreach (var declaration in group.Declarations)
                {
                    foreach (var variable in declaration.Declarators)
                    {
                        if (variable.GetVariableInitializer() is { } initializer &&
                            !StableSelection.IsDeterminedInFunction(initializer.Value, variable.Symbol.IsRef, model))
                        {
                            return false;
                        }
                    }
                }

                return true;

            // DeviceFunctionEffects has refused a write to anything but a variable of the function
            case IExpressionStatementOperation { Operation: ISimpleAssignmentOperation assignment }:
                return IsOwnVariable(assignment.Target) &&
                       StableSelection.IsDeterminedInFunction(assignment.Value, assignment.IsRef, model);

            case IExpressionStatementOperation
            {
                Operation: ICompoundAssignmentOperation { OperatorMethod: null } compound
            }:
                return IsOwnVariable(compound.Target) &&
                       StableSelection.IsDeterminedInFunction(compound.Value, isPlace: false, model);

            case IExpressionStatementOperation
            {
                Operation: IIncrementOrDecrementOperation { OperatorMethod: null } increment
            }:
                return IsOwnVariable(increment.Target);

            case IConditionalOperation conditional:
                return StableSelection.IsDeterminedInFunction(conditional.Condition, isPlace: false, model) &&
                       IsDeterminedStatement(conditional.WhenTrue, returnsPlace, model) &&
                       (conditional.WhenFalse is null ||
                        IsDeterminedStatement(conditional.WhenFalse, returnsPlace, model));

            case IForLoopOperation { Condition: { } condition } loop:
                return AreDetermined(loop.Before, returnsPlace, model) &&
                       StableSelection.IsDeterminedInFunction(condition, isPlace: false, model) &&
                       AreDetermined(loop.AtLoopBottom, returnsPlace, model) &&
                       IsDeterminedStatement(loop.Body, returnsPlace, model);

            case IWhileLoopOperation { Condition: { } condition } loop:
                return StableSelection.IsDeterminedInFunction(condition, isPlace: false, model) &&
                       IsDeterminedStatement(loop.Body, returnsPlace, model);

            case IReturnOperation { Kind: OperationKind.Return, ReturnedValue: { } result }:
                return StableSelection.IsDeterminedInFunction(result, returnsPlace, model);

            case IBranchOperation { BranchKind: BranchKind.Break or BranchKind.Continue } or IEmptyOperation:
                return true;

            default:
                return false;
        }
    }

    private static bool AreDetermined(ImmutableArray<IOperation> statements, bool returnsPlace, SemanticModel model)
    {
        foreach (var statement in statements)
        {
            if (!IsDeterminedStatement(statement, returnsPlace, model))
            {
                return false;
            }
        }

        return true;
    }

    // [WHY] Not a member of one: its receiver may be a reference
    private static bool IsOwnVariable(IOperation target) =>
        target is ILocalReferenceOperation or IParameterReferenceOperation { Parameter.RefKind: RefKind.None };
}

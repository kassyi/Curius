using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Whether a constructor gives the same value before and after another part of the expression, so that the CPU state
/// machine may run it after a split in the object initializer, where C# runs it first.
/// </summary>
internal static class ConstructorOrder
{
    /// <summary>
    /// Whether <paramref name="constructor"/> only copies what its by-value parameters give into the fields and the
    /// auto-implemented properties of the new value: it reads and writes no memory, calls nothing and cannot throw.
    /// </summary>
    /// <remarks>
    /// [WHY] A closed list: a constructor without source, a primary constructor, <c>: this(...)</c>, a member
    /// initializer and every operation that is not listed count as dependent.
    /// </remarks>
    public static bool IsIndependent(IMethodSymbol constructor, SemanticModel model)
    {
        if (constructor.OriginalDefinition.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax() is not ConstructorDeclarationSyntax { Initializer: null } declaration ||
            HasMemberInitializer(constructor.ContainingType))
        {
            return false;
        }

        SyntaxNode? body = declaration.Body is { } block ? block : declaration.ExpressionBody?.Expression;
        return body is not null &&
               SemanticModelExtensions.GetSemanticModelForTree(model, declaration.SyntaxTree).GetOperation(body) is
                   { } operation &&
               IsCopy(operation);
    }

    // A field or a property of the type with an initializer, which the constructor runs before its body
    private static bool HasMemberInitializer(INamedTypeSymbol type)
    {
        foreach (var reference in type.OriginalDefinition.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is TypeDeclarationSyntax declaration &&
                declaration.Members
                    .AsStackEnumerable()
                    .Any(static member => member switch
                    {
                        PropertyDeclarationSyntax property => property.Initializer is not null,
                        FieldDeclarationSyntax field => !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                                        !field.Modifiers.Any(SyntaxKind.ConstKeyword) &&
                                                        field.Declaration.Variables
                                                            .AsStackEnumerable()
                                                            .Any(static variable => variable.Initializer is not null),
                        _ => false
                    }))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCopy(IOperation operation)
    {
        var isListed = operation switch
        {
            IBlockOperation or IExpressionStatementOperation or IEmptyOperation or IParenthesizedOperation or
                ILiteralOperation or IDefaultValueOperation or ILocalReferenceOperation or
                IInstanceReferenceOperation or IConditionalOperation { IsRef: false } => true,
            ISimpleAssignmentOperation { IsRef: false } => true,
            IParameterReferenceOperation parameter => parameter.Parameter.RefKind == RefKind.None,
            IFieldReferenceOperation field => field.Field.IsConst ||
                                              field is { Field.IsStatic: false, Instance.Type.IsValueType: true },
            IPropertyReferenceOperation property => property is
            {
                Property: { IsStatic: false, IsIndexer: false, RefKind: RefKind.None },
                Instance: IInstanceReferenceOperation
            } && ExpressionTraps.IsTrapFreeProperty(property.Property),
            IConversionOperation conversion => conversion is { OperatorMethod: null, IsChecked: false },
            IUnaryOperation unary => unary is { OperatorMethod: null, IsChecked: false },
            IBinaryOperation binary => binary is
            {
                OperatorMethod: null,
                IsChecked: false,
                OperatorKind: not (BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder)
            },
            _ => false
        };
        if (!isListed)
        {
            return false;
        }

        foreach (var child in operation.ChildOperations)
        {
            if (!IsCopy(child))
            {
                return false;
            }
        }

        return true;
    }
}

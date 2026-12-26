using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <content>
/// The arrays that the variable of a held reference may lie in
/// (<see cref="Kassyi.Curius.Compiler.Analysis.LaunchMemoryReferences"/>).
/// </content>
internal sealed partial class ManagedExecutionRewriter
{
    private readonly Dictionary<SyntaxNode, bool> _hidesCreatedArray = [];

    public override SyntaxNode? VisitArrayCreationExpression(ArrayCreationExpressionSyntax node) =>
        RememberCreatedArray(node, base.VisitArrayCreationExpression(node));

    public override SyntaxNode? VisitImplicitArrayCreationExpression(ImplicitArrayCreationExpressionSyntax node) =>
        RememberCreatedArray(node, base.VisitImplicitArrayCreationExpression(node));

    // (T[])[a, b], so that the call that remembers the array has its type
    public override SyntaxNode? VisitCollectionExpression(CollectionExpressionSyntax node)
    {
        var visited = base.VisitCollectionExpression(node);
        return visited is CollectionExpressionSyntax collection &&
               semanticModel.GetSafeOperation(node) is { Type: IArrayTypeSymbol type } operation &&
               HidesCreatedArray(operation)
            ? Remember(SyntaxFactory.CastExpression(
                SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
                collection.WithoutTrivia())).WithTriviaFrom(collection)
            : visited;
    }

    // int[] a = { 1, 2 };  ->  int[] a = __curius_created(new int[] { 1, 2 });
    public override SyntaxNode? VisitInitializerExpression(InitializerExpressionSyntax node)
    {
        var visited = base.VisitInitializerExpression(node);
        return node.Parent is EqualsValueClauseSyntax && visited is InitializerExpressionSyntax initializer &&
               GetArrayCreation(node) is { Type: { } type } operation && HidesCreatedArray(operation) &&
               SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)) is
                   ArrayTypeSyntax arrayType
            ? Remember(SyntaxFactory.ArrayCreationExpression(
                SyntaxFactory.Token(SyntaxKind.NewKeyword).WithTrailingTrivia(SyntaxFactory.Space),
                arrayType,
                initializer.WithoutTrivia())).WithTriviaFrom(initializer)
            : visited;
    }

    // __curius_created(new T[n]), in a function that selects from an array that the selection does not name
    // [WHY] PlanOwners cannot name such an array, so the block remembers the arrays instead
    private SyntaxNode? RememberCreatedArray(SyntaxNode node, SyntaxNode? visited)
    {
        return visited is ExpressionSyntax creation &&
               GetArrayCreation(node) is { } operation && HidesCreatedArray(operation)
            ? Remember(creation.WithoutTrivia()).WithTriviaFrom(creation)
            : visited;
    }

    // [WHY] A lowering that spells { 1, 2 } as new int[] { 1, 2 } keeps the span of the initializer
    private IArrayCreationOperation? GetArrayCreation(SyntaxNode node)
    {
        var operation = semanticModel.GetSafeOperation(node);
        return operation as IArrayCreationOperation ??
               (operation as IArrayInitializerOperation)?.Parent as IArrayCreationOperation;
    }

    private static InvocationExpressionSyntax Remember(ExpressionSyntax creation) =>
        SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(CuriusInternalNames.ManagedVersion.CreatedArray),
            SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(creation))));

    // The answer for the whole function that creates the array
    private bool HidesCreatedArray(IOperation creation)
    {
        var root = creation;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        if (!LaunchMemoryReferences.IsKeptArray(creation.Type))
        {
            return false;
        }

        if (!_hidesCreatedArray.TryGetValue(root.Syntax, out var isHidden))
        {
            isHidden = LaunchMemoryReferences.HidesCreatedArray(root, semanticModel.Compilation);
            _hidesCreatedArray[root.Syntax] = isHidden;
        }

        return isHidden;
    }

    // __curius_owner(<array>), for each array that a variable of the selection holds
    // [WHY] The launch pins its arguments, but the garbage collector moves an array that the function or its caller
    // created: the frame then keeps the array and the offset instead of the address
    private ImmutableArray<ArgumentSyntax> PlanOwners(ExpressionSyntax selection)
    {
        var owners = ImmutableArray.CreateBuilder<ArgumentSyntax>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in selection.DescendantNodesAndSelf(static node =>
                     !ContextLocalRewriter.IsContextPointerAccess(node)))
        {
            if (node is not ExpressionSyntax variable || !CanHoldCreatedArray(node) ||
                semanticModel.GetTypeSymbol(node) is not { } type)
            {
                continue;
            }

            if (Visit(variable) is not ExpressionSyntax rewritten)
            {
                throw new InvalidOperationException("Managed execution rewriting removed a variable.");
            }

            var access = rewritten.WithoutTrivia();
            if (seen.Add(access.ToString()))
            {
                AddOwners(access, type, owners);
            }
        }

        return owners.ToImmutable();
    }

    // A local, or a parameter of a function other than a kernel, or its field in the context (__curius_ctx-><name>)
    private bool CanHoldCreatedArray(SyntaxNode node)
    {
        var name = node switch
        {
            MemberAccessExpressionSyntax access when ContextLocalRewriter.IsContextPointerAccess(access) => access.Name,
            IdentifierNameSyntax identifier when identifier.Parent is not MemberAccessExpressionSyntax parent ||
                                                 parent.Name != identifier => identifier,
            _ => null
        };
        return name is not null && semanticModel.GetSymbol(name) switch
        {
            ILocalSymbol => true,
            IParameterSymbol parameter => !parameter.ContainingSymbol.HasAttribute(KnownAttributes.GpuKernel),
            _ => false
        };
    }

    // The array itself, or those in the fields and the auto-implemented properties of a struct that the code can name.
    // One that it cannot name is not found, and a reference into it is refused where it is taken
    private void AddOwners(ExpressionSyntax value, ITypeSymbol type, ImmutableArray<ArgumentSyntax>.Builder owners)
    {
        if (type is IArrayTypeSymbol)
        {
            if (!LaunchMemoryReferences.IsKeptArray(type))
            {
                return;
            }

            owners.Add(SyntaxFactory.Argument(
                SyntaxFactory.InvocationExpression(
                    ManagedNames.CreateMemberAccess(CuriusInternalNames.ManagedVersion.ReferenceOwner),
                    SyntaxFactory.ArgumentList(
                        SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(value))))));
            return;
        }

        if (type is not INamedTypeSymbol { IsValueType: true, IsRefLikeType: false, SpecialType: SpecialType.None } ||
            type.IsSharedMemoryType())
        {
            return;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false, RefKind: RefKind.None } field &&
                (field.AssociatedSymbol ?? field) is var named &&
                (named as IPropertySymbol)?.GetMethod is var getter &&
                semanticModel.Compilation.IsSymbolAccessibleWithin(getter ?? named, semanticModel.Compilation.Assembly))
            {
                AddOwners(
                    SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, value,
                        SyntaxFactory.IdentifierName(named.Name)), field.Type, owners);
            }
        }
    }
}

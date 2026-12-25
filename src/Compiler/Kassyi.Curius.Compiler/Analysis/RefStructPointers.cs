namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the pointer locals that may point into a <c>ref struct</c> local that the CPU state machine cannot keep in its
/// frame (<see cref="FrameRefStructs.TryGetStorage"/>).
/// </summary>
/// <remarks>
/// [WHY] The state machine declares such a struct again on every resume, so a pointer into it that is read after a split
/// reads a dead stack. Only a pointer that is live there is wrong (<see cref="CrossBarrierLocals"/>): code that is done
/// with the pointer before the split is correct and must not be reported. The value is followed through casts, pointer
/// arithmetic, conditional expressions and copies between locals. A pointer that a call returns or that memory holds is
/// not followed, because the call may return another pointer and the code may be correct.
/// </remarks>
internal static class RefStructPointers
{
    /// <summary>Each pointer local of <paramref name="body"/> with a <c>ref struct</c> it may point into.</summary>
    /// <param name="body">The body as the user wrote it.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares the method.</param>
    public static ImmutableArray<(ILocalSymbol Pointer, ILocalSymbol Struct)> Find(SyntaxNode body,
        SemanticModel semanticModel)
    {
        var found = ImmutableArray.CreateBuilder<(ILocalSymbol Pointer, ILocalSymbol Struct)>();
        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax reference &&
                semanticModel.GetSymbol(reference) is ILocalSymbol
                {
                    IsConst: false, RefKind: RefKind.None, Type.IsRefLikeType: true
                } local &&
                AddressExposure.FindPointerTo(reference, semanticModel) is { } address &&
                !FrameRefStructs.TryGetStorage(local.Type, out _, out _))
            {
                AddTargets(address, local, semanticModel, found);
            }
        }

        // The list grows while it is read: a copy of a pointer is a pointer whose copies count as well
        for (var i = 0; i < found.Count; i++)
        {
            var (pointer, target) = found[i];
            foreach (var node in body.DescendantNodes())
            {
                if (node is IdentifierNameSyntax reference && reference.Identifier.ValueText == pointer.Name &&
                    SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbol(reference), pointer))
                {
                    AddTargets(reference, target, semanticModel, found);
                }
            }
        }

        return found.ToImmutable();
    }

    // The pointer locals that the value of expression, a pointer into target, is stored in
    private static void AddTargets(ExpressionSyntax expression, ILocalSymbol target, SemanticModel model,
        ImmutableArray<(ILocalSymbol Pointer, ILocalSymbol Struct)>.Builder found)
    {
        SyntaxNode value = expression;
        while (true)
        {
            switch (value.Parent)
            {
                case ParenthesizedExpressionSyntax or CastExpressionSyntax or SwitchExpressionArmSyntax:
                case BinaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.AddExpression or (int)SyntaxKind.SubtractExpression
                }:
                case PrefixUnaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
                }:
                case PostfixUnaryExpressionSyntax:
                    value = value.Parent;
                    continue;
                case SwitchExpressionSyntax choice when choice.GoverningExpression != value:
                    value = choice;
                    continue;
                case ConditionalExpressionSyntax conditional when conditional.Condition != value:
                    value = conditional;
                    continue;
                case AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment
                    when assignment.Right == value:
                    Add(model.GetSymbol(assignment.Left) as ILocalSymbol, target, found);
                    value = assignment;
                    continue;
                case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator }:
                    Add(model.GetDeclaredSymbol<ILocalSymbol>(declarator), target, found);
                    return;
                default:
                    return;
            }
        }
    }

    private static void Add(ILocalSymbol? pointer, ILocalSymbol target,
        ImmutableArray<(ILocalSymbol Pointer, ILocalSymbol Struct)>.Builder found)
    {
        if (pointer is not { Type: IPointerTypeSymbol })
        {
            return;
        }

        foreach (var known in found)
        {
            if (SymbolEqualityComparer.Default.Equals(known.Pointer, pointer) &&
                SymbolEqualityComparer.Default.Equals(known.Struct, target))
            {
                return;
            }
        }

        found.Add((pointer, target));
    }
}

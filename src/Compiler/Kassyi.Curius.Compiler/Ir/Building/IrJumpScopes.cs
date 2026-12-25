using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>
/// Whether a jump leaves a scope that disposes or restores something on the way out (a <see langword="using"/>, a
/// <see langword="try"/>, a <see langword="lock"/>, a <see langword="fixed"/>, a <see langword="checked"/> block, a
/// <see langword="switch"/>, ...). The builder keeps such a jump opaque: the IR has no exit path for it yet.
/// </summary>
internal static class IrJumpScopes
{
    /// <summary>
    /// Whether <paramref name="branch"/> leaves a scope other than the ones an allow-list lets through on its way to
    /// <paramref name="owner"/>, the loop or labeled operation that owns its target. The walk goes up from the jump:
    /// for a <see langword="break"/> or <see langword="continue"/> to the loop, for a <see langword="goto"/> to the
    /// nearest block that holds the label (through a chain of labels), which is tested too. Every parent not in the
    /// list stops the walk, and so does reaching the top of the body without meeting the owner.
    /// </summary>
    public static bool LeavesDisposeScope(IBranchOperation branch, IOperation owner, Compilation compilation)
    {
        var block = branch.BranchKind == BranchKind.GoTo ? BlockOfLabel(owner) : null;
        if (branch.BranchKind == BranchKind.GoTo && block is null)
        {
            return true;
        }

        IOperation child = branch;
        for (var parent = branch.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (block is null && parent == owner)
            {
                return false;
            }

            if (!LetsThrough(parent, child, compilation))
            {
                return true;
            }

            if (parent == block)
            {
                return false;
            }
        }

        return true;
    }

    // The nearest block that holds a labeled operation, through a chain of labels (A: B: s puts B under A)
    private static IBlockOperation? BlockOfLabel(IOperation owner)
    {
        var parent = owner.Parent;
        while (parent is ILabeledOperation)
        {
            parent = parent.Parent;
        }

        return parent as IBlockOperation;
    }

    private static bool LetsThrough(IOperation parent, IOperation child, Compilation compilation) => parent switch
    {
        IBlockOperation block => IsPlainBlock(block) && !HasUsingDeclarationBefore(block, child),
        IConditionalOperation { Type: null } => true,
        ILabeledOperation => true,
        ILoopOperation loop => IrLoopShape.IsBuilt(loop, compilation),
        _ => false
    };

    // [WHY] An unchecked block has the type CheckedStatementSyntax too, with another kind; only checked stops the walk
    private static bool IsPlainBlock(IBlockOperation block) =>
        block.Syntax is BlockSyntax { Parent: var parent } && parent?.IsKind(SyntaxKind.CheckedStatement) != true;

    // A using declaration before the child disposes its resource when the jump leaves the block
    private static bool HasUsingDeclarationBefore(IBlockOperation block, IOperation child)
    {
        var position = block.Operations.IndexOf(child);
        return position < 0 ||
               block.Operations
                   .AsStackEnumerable()
                   .Take(position)
                   .Any(IsUsingDeclaration);
    }

    // Through a chain of labels: A: B: using var x = ...;
    private static bool IsUsingDeclaration(IOperation operation) =>
        operation is IUsingDeclarationOperation ||
        (operation is ILabeledOperation { Operation: { } labeled } && IsUsingDeclaration(labeled));
}

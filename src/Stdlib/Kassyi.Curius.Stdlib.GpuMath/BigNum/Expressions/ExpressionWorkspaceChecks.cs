using System.Diagnostics;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

// The workspace contract (WorkspaceChecks) for an expression tree: every leaf of the tree, and the target the caller
// chose, belong to the workspace that evaluates it. The check walks the tree once before the evaluation queues any
// work, with a stack of its own like the walks of ExpressionWalk (a tree built in a loop is as deep as the loop). A
// node implemented outside GpuMath is not entered: it evaluates itself and reads its operands through the visitor.
internal static class ExpressionWorkspaceChecks
{
    /// <summary>
    /// Throws when a leaf of the unsigned tree below <paramref name="root"/>, or <paramref name="target"/>, belongs to
    /// another workspace than <paramref name="workspace"/>.
    /// </summary>
    /// <exception cref="ArgumentException">An operand belongs to another workspace.</exception>
    internal static void ThrowIfOther(IGpuBigUIntExpression root, GpuWorkspace workspace, GpuBigUInt? target)
    {
        if (target is { } buffer)
        {
            WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), buffer.Workspace, nameof(target));
        }

        var pending = new PooledStack<IGpuBigUIntExpression>();
        try
        {
            pending.Push(root);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                switch (node)
                {
                    case UnsignedOperatorExpression op:
                        pending.Push(op.FirstOperand);
                        if (op.OperandCount == 2)
                        {
                            pending.Push(op.SecondOperand);
                        }

                        break;
                    case GpuBigUInt leaf:
                        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), leaf.Workspace, "expression");
                        break;
                    default:
                        // A node implemented outside GpuMath (a public expression interface) evaluates itself with the workspace it is
                        // given and reads its operands through the checked entries; it is opaque here. A node GpuMath defines carries
                        // IGpuMathExpressionNode and is handled above, so one that arrives here is a node nobody listed.
                        if (node is IGpuMathExpressionNode)
                        {
                            throw new UnreachableException(
                                $"The GpuMath node {node.GetType().Name} is not handled by the workspace check.");
                        }

                        break;
                }
            }
        }
        finally
        {
            pending.Dispose();
        }
    }

    /// <summary>
    /// Throws when a leaf of the signed tree below <paramref name="root"/>, or <paramref name="target"/>, belongs to
    /// another workspace than <paramref name="workspace"/>.
    /// </summary>
    /// <exception cref="ArgumentException">An operand belongs to another workspace.</exception>
    internal static void ThrowIfOther(IGpuBigIntExpression root, GpuWorkspace workspace, GpuBigUInt? target)
    {
        if (target is { } buffer)
        {
            WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), buffer.Workspace, nameof(target));
        }

        var pending = new PooledStack<IGpuBigIntExpression>();
        try
        {
            pending.Push(root);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                switch (node)
                {
                    case ISignedOperator op:
                        for (var i = 0; i < op.OperandCount; i++)
                        {
                            pending.Push(op.GetOperand(i));
                        }

                        break;
                    case GpuBigIntLeafExpression leaf:
                        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), leaf.Operand.Workspace,
                            "expression");
                        break;
                    case VectorReductionExpressionBase reduction:
                        VectorWorkspaceChecks.ThrowIfOther(reduction.VectorOperand, workspace);
                        break;
                    case VectorCountExpression count:
                        VectorWorkspaceChecks.ThrowIfOther(count.VectorOperand, workspace);
                        break;
                    default:
                        // A node implemented outside GpuMath (a public expression interface) evaluates itself with the workspace it is
                        // given and reads its operands through the checked entries; it is opaque here. A node GpuMath defines carries
                        // IGpuMathExpressionNode and is handled above, so one that arrives here is a node nobody listed.
                        if (node is IGpuMathExpressionNode)
                        {
                            throw new UnreachableException(
                                $"The GpuMath node {node.GetType().Name} is not handled by the workspace check.");
                        }

                        break;
                }
            }
        }
        finally
        {
            pending.Dispose();
        }
    }
}

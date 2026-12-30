using System.Diagnostics;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

/// <summary>A vector node that holds a scalar operand of its own, and so a workspace the walk cannot read from a leaf.</summary>
internal interface IScalarWorkspaceOperand
{
    /// <summary>Throws when the scalar belongs to another workspace than <paramref name="workspace"/>.</summary>
    /// <param name="workspace">The workspace that evaluates the vector expression.</param>
    /// <exception cref="ArgumentException">The scalar belongs to another workspace.</exception>
    void ThrowIfScalarOnOtherWorkspace(GpuWorkspace workspace);
}

// The workspace contract (WorkspaceChecks) for a vector expression: the walk visits every node and leaf once before
// the evaluation queues any work, with a stack of its own (a chain built in a loop is as deep as the loop).
internal static class VectorWorkspaceChecks
{
    /// <summary>
    /// Throws when an array leaf or a scalar operand below <paramref name="root"/> belongs to another workspace than
    /// <paramref name="workspace"/>, or when <paramref name="targetWorkspace"/> does.
    /// </summary>
    /// <exception cref="ArgumentException">An operand belongs to another workspace.</exception>
    internal static void ThrowIfOther(object root, GpuWorkspace workspace, GpuWorkspace? targetWorkspace = null)
    {
        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), targetWorkspace, "targetResult");
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new PooledStack<object>();
        try
        {
            pending.Push(root);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                switch (node)
                {
                    case GpuBigIntVectorLeafExpression intLeaf:
                        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), intLeaf.Workspace, "array");
                        break;
                    case GpuBigFloatVectorLeafExpression floatLeaf:
                        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), floatLeaf.Workspace, "array");
                        break;
                    case IVectorOperator op:
                        if (op is IScalarWorkspaceOperand scalar)
                        {
                            scalar.ThrowIfScalarOnOtherWorkspace(workspace);
                        }

                        // A node that several others share (dag = dag.ZipAdd(dag)) is entered once
                        for (var i = 0; i < op.OperandCount; i++)
                        {
                            var operand = op.GetOperand(i);
                            if (operand is not IVectorOperator || visited.Add(operand))
                            {
                                pending.Push(operand);
                            }
                        }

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

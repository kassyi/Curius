namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

/// <summary>
/// Marks a node class that GpuMath itself defines, so that the workspace walks (<see cref="ExpressionWorkspaceChecks"/>,
/// <see cref="VectorWorkspaceChecks"/>) can tell a node nobody listed (a bug in GpuMath) from a node a caller implemented
/// through a public expression interface (opaque to the walks).
/// </summary>
internal interface IGpuMathExpressionNode
{
}

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

/// <summary>A vector node that holds a scalar operand of its own, and so a workspace the walk cannot read from a leaf.</summary>
internal interface IScalarWorkspaceOperand
{
    /// <summary>Throws when the scalar belongs to another workspace than <paramref name="workspace"/>.</summary>
    /// <param name="workspace">The workspace that evaluates the vector expression.</param>
    /// <exception cref="ArgumentException">The scalar belongs to another workspace.</exception>
    void ThrowIfScalarOnOtherWorkspace(GpuWorkspace workspace);
}

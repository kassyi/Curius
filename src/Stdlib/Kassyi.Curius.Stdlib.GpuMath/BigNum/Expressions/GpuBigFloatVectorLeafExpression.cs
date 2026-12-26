namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

internal sealed class GpuBigFloatVectorLeafExpression(GpuBigFloatArray array) : IGpuBigFloatVectorExpression, IGpuMathExpressionNode
{
    public int Length => array.Length;

    /// <summary>Gets the workspace of the array.</summary>
    public GpuWorkspace Workspace => array.Workspace;
    public int WordsPerElement => array.WordsPerElement;

    public GpuBigFloatArrayView Evaluate(
        GpuWorkspace workspace,
        int elementOffset = 0,
        int? elementCount = null,
        GpuBigFloatArrayView targetResult = default) =>
        CaptureGate.Run(workspace, this, workspace, elementOffset, elementCount, targetResult,
            static (self, workspace, elementOffset, elementCount, targetResult) =>
                self.EvaluateCore(workspace, elementOffset, elementCount, targetResult));

    private GpuBigFloatArrayView EvaluateCore(GpuWorkspace workspace, int elementOffset, int? elementCount,
        GpuBigFloatArrayView targetResult)
    {
        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), array.Workspace, "array",
            targetResult.Workspace, nameof(targetResult));
        DeviceCounted.ThrowIfCpuFallback(workspace);
        var count = elementCount ?? (Length - elementOffset);

        // The user's array is lent as a view, never handed out as an owner
        var slice = array.Slice(elementOffset, count);
        if (!VectorResultCache.HasTarget(targetResult))
        {
            return slice;
        }

        // As every node: a target is checked, and its first elements receive the values
        var destination = VectorResultCache.TargetFloat(targetResult, count, WordsPerElement);
        // A target that overlaps the array (a shifted view of it) is copied through a temporary, component by component.
        // A target component over another component of the input (significands over exponents) is not handled: the
        // public API cannot build one (a float view of arbitrary components needs the internal constructor)
        return VectorResultCache.Deliver(workspace, slice, destination);
    }

    public void Dispose()
    {
        // Does not own the source array
    }
}

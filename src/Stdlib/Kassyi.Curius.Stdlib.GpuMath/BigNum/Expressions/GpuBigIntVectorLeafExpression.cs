namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

internal class GpuBigIntVectorLeafExpression(GpuBigIntArray array) : IGpuBigIntVectorExpression, IGpuMathExpressionNode
{
    public int Length => array.Length;

    /// <summary>Gets the workspace of the array.</summary>
    internal GpuWorkspace Workspace => array.Values.Workspace;
    public int WordsPerElement => array.WordsPerElement;

    // The signs, kept when a target overwrites the input's own signs (#864); allocated only then
    private readonly VectorResultCache _cache = new();

    public GpuBigIntArrayView Evaluate(GpuWorkspace workspace, int elementOffset = 0, int? elementCount = null,
        GpuBigUIntArrayView targetResult = default) =>
        CaptureGate.Run(workspace, this, workspace, elementOffset, elementCount, targetResult,
            static (self, workspace, elementOffset, elementCount, targetResult) =>
                self.EvaluateCore(workspace, elementOffset, elementCount, targetResult));

    private GpuBigIntArrayView EvaluateCore(GpuWorkspace workspace, int elementOffset, int? elementCount,
        GpuBigUIntArrayView targetResult)
    {
        WorkspaceChecks.ThrowIfDifferent(workspace, nameof(workspace), array.Values.Workspace, "array",
            targetResult.Workspace, nameof(targetResult));
        DeviceCounted.ThrowIfCpuFallback(workspace);
        var count = elementCount ?? (Length - elementOffset);

        // The user's array is lent as a view, never handed out as an owner
        var slice = array.Slice(elementOffset, count);
        if (!VectorResultCache.HasTarget(targetResult))
        {
            return slice;
        }

        // As every node: a target is checked, its first elements receive the values, and the result is a view of them
        // with the signs of the input
        var values = VectorResultCache.TargetValues(targetResult, count, WordsPerElement);
        var signs = slice.Signs;
        if (DeviceRanges.Overlaps(values, slice.Signs))
        {
            // A target over the input's own signs (1-word elements) would overwrite the signs the result returns: they
            // are copied into the cache first
            var cachedSigns = _cache.Signs(workspace, count);
            VectorResultCache.CopyValues(workspace, cachedSigns, slice.Signs);
            signs = cachedSigns;
        }

        // A target that overlaps the array (a shifted view of it) is copied through a temporary
        VectorResultCache.CopyValues(workspace, values, slice.Values);

        return new GpuBigIntArrayView(values, signs);
    }

    public void Dispose()
    {
        // Does not own the array; returns only the signs it cached
        _cache.Dispose();
    }
}

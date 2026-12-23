namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

internal class VectorCountExpression([TakesOwnership] IGpuBigIntVectorExpression vector)
    : IGpuBigIntExpression, IGpuMathExpressionNode, IDisposable
{
    public int NumWords => 1;

    /// <summary>The vector counted, for the workspace walk of the tree that holds the count.</summary>
    internal IGpuBigIntVectorExpression VectorOperand => vector;

    // A length known on the host travels in a memset, which also works under the CPU fallback and in a CUDA graph (a
    // host copy would leave the graph with the address of a freed array) for a chain that cannot throw; the vector is
    // evaluated first only when it can, since System.Linq runs every projection it counts. A device count (after
    // Where) evaluates the vector and lets a kernel write the count, so that no host synchronization is needed and a
    // CUDA graph counts again on every launch
    public GpuBigInt Evaluate(GpuWorkspace workspace, GpuBigUInt? targetResult = null) =>
        CaptureGate.Run(workspace, this, workspace, targetResult,
            static (self, workspace, targetResult) => self.EvaluateCore(workspace, targetResult));

    private GpuBigInt EvaluateCore(GpuWorkspace workspace, GpuBigUInt? targetResult)
    {
        // A count known on the host evaluates no node below it, so nothing else checks their workspaces
        VectorWorkspaceChecks.ThrowIfOther(vector, workspace, targetResult?.Workspace);
        if (vector.TryGetLength(out var length))
        {
            DeviceCounted.EvaluateIfMayThrow(vector, workspace);
            return WriteHostCount(workspace, targetResult, length);
        }

        var count = DeviceCounted.Evaluate(vector, workspace).Count;
        var destination = targetResult ?? new GpuBigUInt(workspace, NumWords);
        try
        {
            var ctx = new GpuBigIntVectorKernels.AotContexts.ElementCountWrite
            {
                Destination = destination.ToProxy(),
                DestinationWords = destination.NumWords,
                Count = count.ToContext()
            };
            GpuBigIntVectorKernels.LaunchWriteElementCountKernelPtr(ctx, 1, 1, 1, 32, 1, 1, 0, workspace.OperationStream);
            return new GpuBigInt(destination, false);
        }
        catch when (!targetResult.HasValue)
        {
            destination.Dispose();
            throw;
        }
    }

    private static GpuBigInt WriteHostCount(GpuWorkspace workspace, GpuBigUInt? targetResult, int length)
    {
        var destination = targetResult ?? new GpuBigUInt(workspace, 1);
        try
        {
            destination.Clear();
            workspace.Provider.WriteWord(destination.DevicePointer, 0, (uint)length, workspace.OperationStream);
            return new GpuBigInt(destination, false);
        }
        catch when (!targetResult.HasValue)
        {
            destination.Dispose();
            throw;
        }
    }

    public void Dispose() => vector.Dispose();
}

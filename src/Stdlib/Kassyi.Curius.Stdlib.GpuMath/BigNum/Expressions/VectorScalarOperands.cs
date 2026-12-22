namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

internal readonly ref struct VectorScalarOperands
{
    public VectorScalarOperands(GpuBigIntArrayView vector, GpuBigInt scalar, GpuBigIntArrayView destination)
    {
        WorkspaceChecks.ThrowIfDifferent(vector.Workspace, nameof(vector), scalar.Workspace, nameof(scalar),
            destination.Workspace, nameof(destination));
        Vector = vector;
        Scalar = scalar;
        Destination = destination;
    }

    public GpuBigIntArrayView Vector { get; }

    public GpuBigInt Scalar { get; }

    public GpuBigIntArrayView Destination { get; }
}

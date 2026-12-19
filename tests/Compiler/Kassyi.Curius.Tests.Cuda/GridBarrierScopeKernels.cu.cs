using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// Kernels for <see cref="GridBarrierScopeTests"/>: <c>Gpu.SyncGrid()</c> in a <c>using</c> statement and in a
/// <c>fixed</c> statement. CUDA runs the barrier where it stands, so these are correct there; the CPU paths cannot
/// split them (CURI0062), so the kernels live in this project only.
/// </summary>
[SkipSnapshotConsistency]
public static unsafe partial class GridBarrierScopeKernels
{
    /// <summary>A resource that counts its disposals.</summary>
    public struct DisposeCounter(int[] counter) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose()
        {
            Interlocked.Add(ref counter[0], 1);
        }
    }

    // Every thread writes before the barrier and reads the value of the same thread of the next block after it
    [GpuKernel(Cooperative = true)]
    public static void UsingStatementKernel(int[] values, int[] result, int[] disposed)
    {
        int threads = GridDimension.X * BlockDimension.X;
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        values[tid] = tid + 1;
        using (var scope = new DisposeCounter(disposed))
        {
            Gpu.SyncGrid();
            result[tid] = values[(tid + BlockDimension.X) % threads];
        }
    }

    [GpuKernel(Cooperative = true)]
    public static void UsingDeclarationKernel(int[] values, int[] result, int[] disposed)
    {
        int threads = GridDimension.X * BlockDimension.X;
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        values[tid] = tid + 1;
        using var scope = new DisposeCounter(disposed);
        Gpu.SyncGrid();
        result[tid] = values[(tid + BlockDimension.X) % threads];
    }

    [GpuKernel(Cooperative = true)]
    public static void FixedStatementKernel(int[] values, int[] result)
    {
        int threads = GridDimension.X * BlockDimension.X;
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        values[tid] = tid + 1;
        fixed (int* pinned = &values[0])
        {
            Gpu.SyncGrid();
            result[tid] = values[(tid + BlockDimension.X) % threads];
        }
    }
}

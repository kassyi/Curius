#nullable enable
#undef NETCOREAPP
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A struct whose property is copied into the generated managed file, because its getter unrolls a loop; the call in the
/// setter would divide by zero.
/// </summary>
public partial struct RemovedCallCopiedProperty
{
    public int[] Log;
    public int Index;
    public int Zero;

    public int Cell
    {
        [GpuDeviceFunction]
        readonly get
        {
            int sum = 0;
            Gpu.ForUnroll(0, 2, k => sum = sum * 10 + k + 1);
            return sum;
        }

        [GpuDeviceFunction]
        set => value.TraceNumberWhenDefined(Log, Index, 1 / Zero);
    }
}

/// <summary>
/// Calls that C# removes because this file undefines a symbol of the project. The generated managed file has the symbol,
/// so a call that is copied there would run.
/// </summary>
[SkipSnapshotConsistency("Verified by RemovedCallDifferentialTests on the managed, native and CUDA paths")]
public static partial class RemovedCallUndefinedSymbolKernels
{
    [GpuKernel]
    public static void UndefinedSymbolKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 3;
        for (int c = 0; c < 3; c++)
        {
            dst[col + c] = 0;
        }

        RemovedCallCopiedProperty property = default;
        property.Log = dst;
        property.Index = col;
        property.Zero = 0;
        property.Cell = a[t];
        dst[col + 0] += property.Cell;

        int? number = (a[t] & 1) == 0 ? null : 5;
        Gpu.ForUnroll(0, 2, k => number?.TraceNumberWhenDefined(dst, col + 1, k));
        dst[col + 1] += 1;

        void Local(int value) => number?.TraceNumberWhenDefined(dst, col + 2, value);
        Local(3);
        dst[col + 2] += 2;
    }
}

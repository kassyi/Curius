#nullable enable
#undef NETCOREAPP
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A number whose <c>+</c> is an operator macro, which the managed path expands in a copy.</summary>
public partial struct RemovedCallMacroNumber
{
    public int Value;

    [GpuOperatorMacro(typeof(RemovedCallMacroNumber), nameof(Add))]
    public static RemovedCallMacroNumber operator +(RemovedCallMacroNumber left, RemovedCallMacroNumber right) =>
        new() { Value = left.Value + right.Value };

    [GpuDeviceFunction]
    public static void Add(ref RemovedCallMacroNumber result, RemovedCallMacroNumber left,
        RemovedCallMacroNumber right) =>
        result.Value = left.Value + right.Value;
}

/// <summary>
/// A struct whose property is copied into the generated managed file, because its getter uses an operator macro; the
/// call in the setter would divide by zero.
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
            RemovedCallMacroNumber number = default;
            number.Value = 6;
            RemovedCallMacroNumber sum = default;
            sum = number + number;
            return sum.Value;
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
    // The receiver of the removed calls below: it adds 100 to log[i] when it runs
    [GpuDeviceFunction]
    private static int? CountNumber(int[] log, int i)
    {
        log[i] += 100;
        return log[i];
    }

    // Its accesses to dst are reported as races, so the managed path runs a copy of it that is not lowered
    [GpuDeviceFunction]
    private static void WriteAroundRemovedCalls(int[] dst, int col)
    {
        Gpu.ForUnroll(0, 2, k => CountNumber(dst, col + 0)?.TraceNumberWhenDefined(dst, col + 0, k));
        dst[col + 0] += 3;

        void Local(int value) =>
            CountNumber(dst, col + 1)?.TraceNumberWhenDefined(dst, col + 1, value);
        Local(3);
        dst[col + 1] += 4;
    }

    [GpuKernel]
    public static void UndefinedSymbolKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 5;
        for (int c = 0; c < 5; c++)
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
        WriteAroundRemovedCalls(dst, col + 3);
    }
}

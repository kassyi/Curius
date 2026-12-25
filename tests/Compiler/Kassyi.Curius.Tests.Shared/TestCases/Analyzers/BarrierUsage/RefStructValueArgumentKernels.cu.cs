// BarrierUsageAnalyzerTests.RefStructValueArgument puts other calls in the place of Read(cells.AsSpan())
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage.RefStructValueArgument;

public ref struct Holder { public Span<int> Cells; }

public ref struct Numbers { public int A; }

public static partial class RefStructValueArgumentKernels
{
    [GpuDeviceFunction]
    private static int Read(Span<int> cells) { Gpu.SyncThreads(); return cells[0]; }

    [GpuDeviceFunction]
    private static int ReadHolder(Holder holder) { Gpu.SyncThreads(); return holder.Cells[0]; }

    [GpuDeviceFunction]
    private static int ReadHolderIn(in Holder holder) { Gpu.SyncThreads(); return holder.Cells[0]; }

    [GpuDeviceFunction]
    private static int ReadNumbers(Numbers numbers) { Gpu.SyncThreads(); return numbers.A; }

    [GpuDeviceFunction]
    private static int ReadAtOnce(Span<int> cells) => cells[0];

    [GpuKernel]
    public static void Pick(int[] cells, int[] result)
    {
        Span<int> span = cells;
        result[ThreadIndex.X] = Read(cells.AsSpan());
        Gpu.SyncThreads();
    }
}

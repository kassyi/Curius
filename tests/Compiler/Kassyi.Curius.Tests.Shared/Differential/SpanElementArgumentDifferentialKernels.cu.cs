#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An element of a span passed to an <c>in</c> parameter of a device function that waits on a barrier (#990): C# passes
/// the element itself, with or without the keyword, so the callee reads what is written to it while it runs.
/// </summary>
public static partial class SpanElementArgumentDifferentialKernels
{
    [GpuDeviceFunction]
    public static void WriteThenRead(in int value, Span<int> cells, int[] result)
    {
        cells[ThreadIndex.X] = 5;
        Gpu.SyncThreads();
        result[ThreadIndex.X] = value;
    }

    [GpuKernel]
    public static void WithoutKeywordKernel(Span<int> cells, int[] result) =>
        WriteThenRead(cells[ThreadIndex.X], cells, result);

    [GpuKernel]
    public static void WithKeywordKernel(Span<int> cells, int[] result) =>
        WriteThenRead(in cells[ThreadIndex.X], cells, result);
}

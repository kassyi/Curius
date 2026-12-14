using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public static class SYN13_DynamicStackAllocSadPathCase
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void DynamicStackAllocKernel(int dynamicSize, int[] result)
    {
        // Sad Path: stackalloc with a dynamic variable size is not supported in CUDA C++ stack arrays
        Span<int> buffer = stackalloc int[dynamicSize];
        result[0] = buffer[0];
    }
}

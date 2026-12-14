using System;
using System.Numerics;
using System.Threading;
using static System.Numerics.BitOperations;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public static partial class BclIntrinsicMappedKernels
{
    // Mapped by [BclIntrinsicMap]: accepted
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MappedInterlockedKernel(int[] counter)
    {
        Interlocked.Add(ref counter[0], 1);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MappedBitOperationsKernel(uint[] data, int[] output)
    {
        output[ThreadIndex.X] = BitOperations.PopCount(data[ThreadIndex.X]);
    }

    // Not mapped: CURI0109
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnmappedBitOperationsKernel(uint[] data)
    {
        data[0] = BitOperations.Crc32C(data[0], 1u);
    }

    // Not mapped for long and ulong operands of Or: CURI0109
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnmappedInterlockedOverloadKernel(long[] counter)
    {
        Interlocked.Or(ref counter[0], 1L);
    }

    // A mapped method used as a method group: CURI0003
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MappedMethodGroupKernel(uint[] data, int[] output)
    {
        Func<uint, int> popCount = BitOperations.PopCount;
        output[0] = popCount(data[0]);
    }

    // A mapped method named without its type (using static) and used as a method group: CURI0003
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UsingStaticMethodGroupKernel(uint[] data, int[] output)
    {
        Func<uint, int> popCount = PopCount;
        output[0] = popCount(data[0]);
    }

    // Mapped for nuint, which is a 64-bit unsigned integer in GPU code: no diagnostic
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NuintOverloadKernel(ulong[] data, int[] output)
    {
        output[0] = BitOperations.PopCount((nuint)data[0]);
    }
}

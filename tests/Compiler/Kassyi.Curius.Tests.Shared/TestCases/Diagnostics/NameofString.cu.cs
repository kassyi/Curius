using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// CURI0002 where the value of nameof stays a string on the device; none where its length or a comparison is used
public static partial class NameofStringKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NameofStringKernel(int[] r)
    {
        ReadOnlySpan<char> c = nameof(NameofStringKernels);
        r[0] = c.Length + nameof(NameofStringKernels)[0];
        r[1] = nameof(r).Length + (nameof(r) == "r" ? 1 : 0);
    }

    private const string Missing = null;

    // The Length of a null constant string throws in C#, known at compile time: CURI0003, not nullptr.length
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullConstantLengthKernel(int[] r)
    {
        r[0] = Missing.Length;
    }
}

using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// CURI0003: pointer arithmetic in a checked context, written as an operand that is evaluated into a temporary because the
// other operand changes what it reads
public static unsafe partial class CheckedPointerOperandKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PointerSumBeforeCallKernel(int[] data)
    {
        int* p = stackalloc int[4];
        // The sum is evaluated before the call on the right, which changes data[0] as well
        checked
        {
            data[1] = (Advance(data, p) + Next(data)) == Advance(data, p) ? 1 : 0;
        }
    }

    [GpuDeviceFunction]
    private static int Next(int[] data) => ++data[0];

    [GpuDeviceFunction]
    private static int* Advance(int[] data, int* p)
    {
        data[0]++;
        return p;
    }
}

using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// Parameters that change before a split in a checked or unchecked block, which the state machine takes apart
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterAcrossCheckedStatesKernels
{
    public struct Pair
    {
        public int X;
        public int Y;
    }

    [GpuDeviceFunction]
    private static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    // Reported: bound and read in the block
    [GpuDeviceFunction]
    private static int InChecked(ref Pair x, ref Pair y, int[] values)
    {
        checked
        {
            values[(x = ref y).X] = Suspend(5);
            return x.Y + 1;
        }
    }

    // Reported: read after the block
    [GpuDeviceFunction]
    private static int AfterUnchecked(ref Pair x, ref Pair y, int[] values)
    {
        unchecked
        {
            values[(x = ref y).X] = Suspend(5);
        }

        return x.Y;
    }

    // Reported: read by the operand after the call
    [GpuDeviceFunction]
    private static void OperandInChecked(ref Pair x, ref Pair y, int[] values)
    {
        checked
        {
            values[(x = ref y).X] = Suspend(5) + x.Y;
        }
    }

    // Bound again before the read
    [GpuDeviceFunction]
    private static int BoundAgainInChecked(ref Pair x, ref Pair y, int[] values)
    {
        checked
        {
            values[(x = ref y).X] = Suspend(5);
            x = ref y;
            return x.Y;
        }
    }

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        var a = new Pair { X = r[0], Y = r[1] };
        var b = new Pair { X = r[2], Y = r[3] };
        int sum = InChecked(ref a, ref b, r);
        sum += AfterUnchecked(ref a, ref b, r);
        OperandInChecked(ref a, ref b, r);
        sum += BoundAgainInChecked(ref a, ref b, r);
        r[ThreadIndex.X] = sum;
    }
}

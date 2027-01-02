using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Opening;

// Deconstructing assignments whose result tells in which order their parts ran
[SkipSnapshotConsistency("Run by the tests of the opening, which turn it on")]
public static partial class DeconstructionValues
{
    [GpuDeviceFunction]
    public static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    public static int Note(int[] r, int value)
    {
        r[ThreadIndex.X] = value;
        return value;
    }

    // p is read before the call that writes it
    [GpuKernel]
    public static void ValueBeforeLaterWriteKernel(int[] r)
    {
        int p = 1;
        int x, y;
        (x, y) = (p, Suspend(p = 3));
        r[ThreadIndex.X] = x * 100 + y * 10 + p;
    }

    // Both values are read before the first store
    [GpuKernel]
    public static void SwapKernel(int[] r)
    {
        int x = 1;
        int y = Suspend(2);
        (x, y) = (y, x);
        r[ThreadIndex.X] = x * 10 + y;
    }

    // The element is selected with the index that the statement changes later
    [GpuKernel]
    public static void IndexBeforeValueKernel(int[] r)
    {
        int i = ThreadIndex.X;
        int y;
        (r[i], y) = (5, Suspend(i = 0));
        r[ThreadIndex.X] += y * 10 + i;
    }

    // The first value is read and converted before the second one changes the variable
    [GpuKernel]
    public static void ConvertedKernel(int[] r)
    {
        int p = 7;
        long x;
        double y;
        (x, y) = (p, Suspend(p = 2));
        r[ThreadIndex.X] = (int)(x * 100) + (int)(y * 10) + p;
    }

    // One element is out of range: no value is computed
    [GpuKernel]
    public static void RangeBeforeValuesKernel(int[] r)
    {
        int y;
        (r[r.Length], y) = (1, Note(r, 9));
        r[ThreadIndex.X] = y;
    }

    [GpuDeviceFunction]
    public static int GetLine([CallerLineNumber] int line = 0)
    {
        Gpu.SyncThreads();
        return line;
    }

    // Each call tells its own line, as the compiler of C# does
    [GpuKernel]
    public static void LineOfEachCallKernel(int[] r)
    {
        int x, y;
        (x,
            y) = (GetLine(),
            GetLine());
        int after = GetLine();
        r[ThreadIndex.X] = (y - x) * 10 + after - x;
    }

    public static void RunLineOfEachCall(int[] r) => LaunchLineOfEachCallKernel(r, blockDimX: 4);

    public static void RunValueBeforeLaterWrite(int[] r) => LaunchValueBeforeLaterWriteKernel(r, blockDimX: 4);

    public static void RunSwap(int[] r) => LaunchSwapKernel(r, blockDimX: 4);

    public static void RunIndexBeforeValue(int[] r) => LaunchIndexBeforeValueKernel(r, blockDimX: 4);

    public static void RunConverted(int[] r) => LaunchConvertedKernel(r, blockDimX: 4);

    public static void RunRangeBeforeValues(int[] r) => LaunchRangeBeforeValuesKernel(r, blockDimX: 4);
}

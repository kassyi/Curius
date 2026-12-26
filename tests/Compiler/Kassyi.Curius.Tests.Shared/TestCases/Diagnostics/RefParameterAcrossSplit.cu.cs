using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// By-reference parameters that a device function binds to another variable (x = ref y) around a barrier. The state
// machine passes the reference of the caller again when it resumes, so a binding that is used after the barrier is lost
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class RefParameterAcrossSplitKernels
{
    // Reported: written through after the barrier
    [GpuDeviceFunction]
    public static void WrittenAfter(ref int x, ref int y)
    {
        x = ref y;
        Gpu.SyncThreads();
        x = 5;
    }

    // Reported: read after the barrier
    [GpuDeviceFunction]
    public static int ReadAfter(ref int x, ref int y)
    {
        x = ref y;
        Gpu.SyncThreads();
        return x;
    }

    // Reported: bound inside an expression
    [GpuDeviceFunction]
    public static int BoundInExpression(ref int x, ref int y)
    {
        int first = (x = ref y) + 1;
        Gpu.SyncThreads();
        return first + x;
    }

    // Reported: bound to one of two variables, the target in parentheses
    [GpuDeviceFunction]
    public static int BoundToEither(ref int x, ref int y, ref int z, bool c)
    {
        (x) = ref c ? ref y : ref z;
        Gpu.SyncThreads();
        return x;
    }

    // Reported: bound on one of two paths
    [GpuDeviceFunction]
    public static int BoundOnOnePath(ref int x, ref int y, bool c)
    {
        if (c)
        {
            x = ref y;
        }

        Gpu.SyncThreads();
        return x;
    }

    // Reported: bound at the end of an iteration, read after the barrier of the next one
    [GpuDeviceFunction]
    public static int BoundInALoop(ref int x, ref int y, int n)
    {
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            Gpu.SyncThreads();
            sum += x;
            x = ref y;
        }

        return sum;
    }

    // Reported: passed on by reference after the barrier
    [GpuDeviceFunction]
    public static void PassedAfter(ref int x, ref int y)
    {
        x = ref y;
        Gpu.SyncThreads();
        Bump(ref x);
    }

    // Not reported: used before the barrier only
    [GpuDeviceFunction]
    public static int UsedBefore(ref int x, ref int y)
    {
        x = ref y;
        x += 1;
        Gpu.SyncThreads();
        return y;
    }

    // Not reported: bound again after the barrier
    [GpuDeviceFunction]
    public static int BoundAgain(ref int x, ref int y)
    {
        x = ref y;
        x += 1;
        Gpu.SyncThreads();
        x = ref y;
        return x;
    }

    // Not reported: the barrier comes first, so the resume passes what the caller passed
    [GpuDeviceFunction]
    public static int BoundAfter(ref int x, ref int y)
    {
        x += 1;
        Gpu.SyncThreads();
        x += 1;
        x = ref y;
        return x;
    }

    // Not reported: values are written through the parameter, its binding stays
    [GpuDeviceFunction]
    public static int NeverBound(ref int x, ref int y, bool c)
    {
        x = c ? 1 : 2;
        x += y;
        Gpu.SyncThreads();
        return x;
    }

    // Not reported: a value is written before the barrier, the parameter is bound after it
    [GpuDeviceFunction]
    public static int ValueWrittenBefore(ref int x, ref int y)
    {
        x = 5;
        Gpu.SyncThreads();
        int first = x;
        x = ref y;
        return first + x;
    }

    // Not reported: the same with a value that the graph computes on two paths
    [GpuDeviceFunction]
    public static int EitherValueWrittenBefore(ref int x, ref int y, bool c)
    {
        x = c ? 1 : 2;
        Gpu.SyncThreads();
        int first = x;
        x = ref y;
        return first + x;
    }

    // Not reported: bound again after the barrier, to one of two variables
    [GpuDeviceFunction]
    public static int BoundAgainToEither(ref int x, ref int y, ref int z, bool c)
    {
        x = ref y;
        x += 1;
        Gpu.SyncThreads();
        x = ref c ? ref y : ref z;
        return x;
    }

    [GpuDeviceFunction]
    public static void Bump(ref int x)
    {
        x += 1;
    }

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        int a = r[0];
        int b = r[1];
        int c = r[2];
        WrittenAfter(ref a, ref b);
        int sum = ReadAfter(ref a, ref b);
        sum += BoundInExpression(ref a, ref b);
        sum += BoundToEither(ref a, ref b, ref c, true);
        sum += BoundOnOnePath(ref a, ref b, true);
        sum += BoundInALoop(ref a, ref b, 2);
        PassedAfter(ref a, ref b);
        sum += UsedBefore(ref a, ref b);
        sum += BoundAgain(ref a, ref b);
        sum += BoundAfter(ref a, ref b);
        sum += NeverBound(ref a, ref b, true);
        sum += ValueWrittenBefore(ref a, ref b);
        sum += EitherValueWrittenBefore(ref a, ref b, true);
        sum += BoundAgainToEither(ref a, ref b, ref c, true);
        r[ThreadIndex.X] = sum + a + b + c;
    }
}

#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels that create a <c>SharedMemory&lt;int&gt;</c> inside an expression whose other operands have effects. C#
/// evaluates the count of the creation where it stands: after the operands on its left, before those on its right, and
/// not at all in the branch of a conditional that is not taken. Every thread works on its own copy of the counters, and
/// no kernel reaches a barrier, so the C# of one thread defines the result.
/// </summary>
public static partial class SharedCountOrderDifferentialKernels
{
    [GpuDeviceFunction]
    public static int Next(ref int x)
    {
        x++;
        return x;
    }

    [GpuDeviceFunction]
    public static int Sum(int a, SharedMemory<int> m, int b, int i)
    {
        m[i] = a * 10 + 100;
        return m[i] + b;
    }

    [GpuDeviceFunction]
    public static int Pair(SharedMemory<int> a, SharedMemory<int> b, int i)
    {
        a[i] = 1;
        b[i] = 2;
        return a[i] * 100 + b[i];
    }

    // The first argument is 31, the count 32, the last argument 33: 31 * 10 + 100 + 33
    [GpuKernel]
    public static void CountInArgumentKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int x = 30;
        result[t] = Sum(Next(ref x), new SharedMemory<int>(Next(ref x)), Next(ref x), t);
    }

    // A constant count is a __shared__ declaration on CUDA, which no expression can be: 31 * 10 + 100 + 32
    [GpuKernel]
    public static void ConstantCountInArgumentKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int x = 30;
        result[t] = Sum(Next(ref x), new SharedMemory<int>(32), Next(ref x), t);
    }

    // The counts are 33 and 34, so the element of every thread is in range
    [GpuKernel]
    public static void TwoCountsInArgumentsKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int x = 32;
        result[t] = Pair(new SharedMemory<int>(Next(ref x)), new SharedMemory<int>(Next(ref x)), t);
    }

    // Only the branch that is taken evaluates its count: x ends at 41. The condition is a parameter, the same for every
    // thread
    [GpuKernel]
    public static void CountInAnUntakenBranchKernel(int[] result, int first)
    {
        int t = ThreadIndex.X;
        int x = 40;
        var m = first != 0 ? new SharedMemory<int>(Next(ref x)) : new SharedMemory<int>(Next(ref x) + 1);
        m[t] = 1;
        result[t] = x * 100 + m[t];
    }
}

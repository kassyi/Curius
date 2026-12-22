using Kassyi.ZeroAlloc.Linq;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

/// <summary>A struct that holds the address of an int.</summary>
public unsafe struct UniformityPointerHolder
{
    public int* Target;
}

[SkipSnapshotConsistency("Whether the sum is shared by the block is checked by EmissionShapeTests")]
public static partial class UniformityWritePointerKernels
{
    // Writes the thread index through the address it is given
    [GpuDeviceFunction]
    public static unsafe void SetThroughPointer(int* p)
    {
        *p = ThreadIndex.X;
    }

    [GpuDeviceFunction]
    public static unsafe void SetThroughHolder(UniformityPointerHolder holder)
    {
        *holder.Target = ThreadIndex.X;
    }

    [GpuDeviceFunction]
    public static int Twice(int a) => a * 2;

    // Written through a pointer to k: the write is not followed to a variable, so k, and the copy of it that the lambda reads, are thread-variant
    [GpuKernel]
    public static unsafe void ThroughPointerKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int* p = &k;
        *p = ThreadIndex.X + n * 0;
        int v = k;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    // The address of k is passed to a call: the callee writes through it, which no summary follows, so k is thread-variant
    [GpuKernel]
    public static unsafe void ThroughPointerArgumentKernel(int[] s, int[] o, int n)
    {
        int k = n;
        SetThroughPointer(&k);
        int v = k;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    // The address is held by a struct that the call receives
    [GpuKernel]
    public static unsafe void ThroughPointerHolderKernel(int[] s, int[] o, int n)
    {
        int k = n;
        var holder = new UniformityPointerHolder { Target = &k };
        SetThroughHolder(holder);
        int v = k;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    // The cost guard: the address is taken and read through, never written, and the calls get values: the sum stays shared
    [GpuKernel]
    public static unsafe void ReadThroughPointerKernel(int[] s, int[] o, int n)
    {
        int k = n;
        int* p = &k;
        int v = Twice(*p);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }
}

using Kassyi.ZeroAlloc.Linq;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Whether the sum is shared by the block is checked by EmissionShapeTests")]
public static partial class UniformityWriteKernels
{
    // The target of the assignment is captured before the conditional branches: k is thread-variant
    [GpuKernel]
    public static void ThroughConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        k = n > 3 ? ThreadIndex.X : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Written through a ref local that is bound to k
    [GpuKernel]
    public static void ThroughRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        r = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The same conditional of kernel arguments only: k is the same in every thread and the sum stays shared
    [GpuKernel]
    public static void UniformConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        k = n > 3 ? n : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The same through a ref local
    [GpuKernel]
    public static void UniformRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        r = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Written in a branch that only the threads above 3 take: k is thread-variant even for a value every thread computes alike
    [GpuKernel]
    public static void ThroughConditionalInBranchKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        if (ThreadIndex.X > 3)
        {
            k = n > 3 ? 5 : 1;
        }

        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // k is written, and the lambda reads the copy that was made through the ref local
    [GpuKernel]
    public static void ReadThroughRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        k = ThreadIndex.X + n * 0;
        int v = r;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    // Written through the reference that a call returns
    [GpuKernel]
    public static void ThroughRefReturnKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int Pick(ref int a) => ref a;
        Pick(ref k) = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Written through a ref conditional
    [GpuKernel]
    public static void ThroughRefConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int j = 0;
        (n > 3 ? ref k : ref j) = ThreadIndex.X;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum() + j - j;
    }

    // The pattern declares m with the value it tests, the thread index: the sum that reads m is not shared
    [GpuKernel]
    public static void PatternDeclarationKernel(int[] s, int[] o, int n)
    {
        int v = ThreadIndex.X + n * 0;
        bool seen = v is int m;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > m).AsParallel().Sum() + (seen ? 0 : 1);
    }

    // The same for a kernel argument: m is the same in every thread and the sum stays shared
    [GpuKernel]
    public static void UniformPatternDeclarationKernel(int[] s, int[] o, int n)
    {
        int v = n;
        bool seen = v is int m;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > m).AsParallel().Sum() + (seen ? 0 : 1);
    }

    // The pattern is in the lambda: m holds the thread index of the captured v
    [GpuKernel]
    public static void PatternInLambdaKernel(int[] s, int[] o, int n)
    {
        int v = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => v is int m && x > m).AsParallel().Sum();
    }

    // The same for a kernel argument: the lambda reads its own parameter as uniform and m is uniform
    [GpuKernel]
    public static void UniformPatternInLambdaKernel(int[] s, int[] o, int n)
    {
        int v = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => v is int m && x > m).AsParallel().Sum();
    }

    // The pattern tests the parameter of the lambda: m holds a uniform value (the lambda reads its parameter as uniform)
    [GpuKernel]
    public static void UniformPatternOnLambdaParameterKernel(int[] s, int[] o, int n)
    {
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x is int m && m > n).AsParallel().Sum();
    }
}

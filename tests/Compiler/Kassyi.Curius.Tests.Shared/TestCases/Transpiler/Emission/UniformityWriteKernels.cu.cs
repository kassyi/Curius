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

    // Each ref local names the one before it on both branches: 2^30 paths to k, and one ref local to follow at each step
    [GpuKernel]
    public static void ThroughRefLocalChainKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r0 = ref k;
        ref int r1 = ref (n > 1 ? ref r0 : ref r0);
        ref int r2 = ref (n > 2 ? ref r1 : ref r1);
        ref int r3 = ref (n > 3 ? ref r2 : ref r2);
        ref int r4 = ref (n > 4 ? ref r3 : ref r3);
        ref int r5 = ref (n > 5 ? ref r4 : ref r4);
        ref int r6 = ref (n > 6 ? ref r5 : ref r5);
        ref int r7 = ref (n > 7 ? ref r6 : ref r6);
        ref int r8 = ref (n > 8 ? ref r7 : ref r7);
        ref int r9 = ref (n > 9 ? ref r8 : ref r8);
        ref int r10 = ref (n > 10 ? ref r9 : ref r9);
        ref int r11 = ref (n > 11 ? ref r10 : ref r10);
        ref int r12 = ref (n > 12 ? ref r11 : ref r11);
        ref int r13 = ref (n > 13 ? ref r12 : ref r12);
        ref int r14 = ref (n > 14 ? ref r13 : ref r13);
        ref int r15 = ref (n > 15 ? ref r14 : ref r14);
        ref int r16 = ref (n > 16 ? ref r15 : ref r15);
        ref int r17 = ref (n > 17 ? ref r16 : ref r16);
        ref int r18 = ref (n > 18 ? ref r17 : ref r17);
        ref int r19 = ref (n > 19 ? ref r18 : ref r18);
        ref int r20 = ref (n > 20 ? ref r19 : ref r19);
        ref int r21 = ref (n > 21 ? ref r20 : ref r20);
        ref int r22 = ref (n > 22 ? ref r21 : ref r21);
        ref int r23 = ref (n > 23 ? ref r22 : ref r22);
        ref int r24 = ref (n > 24 ? ref r23 : ref r23);
        ref int r25 = ref (n > 25 ? ref r24 : ref r24);
        ref int r26 = ref (n > 26 ? ref r25 : ref r25);
        ref int r27 = ref (n > 27 ? ref r26 : ref r26);
        ref int r28 = ref (n > 28 ? ref r27 : ref r27);
        ref int r29 = ref (n > 29 ? ref r28 : ref r28);
        ref int r30 = ref (n > 30 ? ref r29 : ref r29);
        r30 = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The same chain, written with a kernel argument
    [GpuKernel]
    public static void UniformRefLocalChainKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r0 = ref k;
        ref int r1 = ref (n > 1 ? ref r0 : ref r0);
        ref int r2 = ref (n > 2 ? ref r1 : ref r1);
        ref int r3 = ref (n > 3 ? ref r2 : ref r2);
        ref int r4 = ref (n > 4 ? ref r3 : ref r3);
        ref int r5 = ref (n > 5 ? ref r4 : ref r4);
        ref int r6 = ref (n > 6 ? ref r5 : ref r5);
        ref int r7 = ref (n > 7 ? ref r6 : ref r6);
        ref int r8 = ref (n > 8 ? ref r7 : ref r7);
        ref int r9 = ref (n > 9 ? ref r8 : ref r8);
        ref int r10 = ref (n > 10 ? ref r9 : ref r9);
        ref int r11 = ref (n > 11 ? ref r10 : ref r10);
        ref int r12 = ref (n > 12 ? ref r11 : ref r11);
        ref int r13 = ref (n > 13 ? ref r12 : ref r12);
        ref int r14 = ref (n > 14 ? ref r13 : ref r13);
        ref int r15 = ref (n > 15 ? ref r14 : ref r14);
        ref int r16 = ref (n > 16 ? ref r15 : ref r15);
        ref int r17 = ref (n > 17 ? ref r16 : ref r16);
        ref int r18 = ref (n > 18 ? ref r17 : ref r17);
        ref int r19 = ref (n > 19 ? ref r18 : ref r18);
        ref int r20 = ref (n > 20 ? ref r19 : ref r19);
        ref int r21 = ref (n > 21 ? ref r20 : ref r20);
        ref int r22 = ref (n > 22 ? ref r21 : ref r21);
        ref int r23 = ref (n > 23 ? ref r22 : ref r22);
        ref int r24 = ref (n > 24 ? ref r23 : ref r23);
        ref int r25 = ref (n > 25 ? ref r24 : ref r24);
        ref int r26 = ref (n > 26 ? ref r25 : ref r25);
        ref int r27 = ref (n > 27 ? ref r26 : ref r26);
        ref int r28 = ref (n > 28 ? ref r27 : ref r27);
        ref int r29 = ref (n > 29 ? ref r28 : ref r28);
        ref int r30 = ref (n > 30 ? ref r29 : ref r29);
        r30 = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }
}

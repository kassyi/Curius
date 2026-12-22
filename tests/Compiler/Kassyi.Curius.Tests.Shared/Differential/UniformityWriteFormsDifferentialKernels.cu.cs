// ReSharper disable All
using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose field a kernel writes through a conditional value.</summary>
public struct UniformityWriteHolder
{
    public int Value;
}

/// <summary>
/// Kernels that write the local <c>k</c> in one form of the write table of the uniformity analysis and then sum the
/// elements above it with <c>AsParallel()</c>. The sum is shared by the block only when <c>k</c> is the same in every
/// thread, so a write that the analysis does not follow gives every thread the sum of thread 0 or 31.
/// </summary>
public static partial class UniformityWriteFormsDifferentialKernels
{
    /// <summary>The number of threads of one block.</summary>
    public const int BlockSize = 32;

    // A device function that writes the thread index through the address it is given
    [GpuDeviceFunction]
    public static unsafe void SetThroughPointer(int* target)
    {
        *target = ThreadIndex.X;
    }

    // A device function that writes its out parameter
    [GpuDeviceFunction]
    public static void SetOut(out int target, int value)
    {
        target = value;
    }

    // k = c ? t : 1 : the target of the assignment is captured before the conditional value branches
    [GpuKernel]
    public static void ThroughConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        k = n > 3 ? ThreadIndex.X : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughConditionalCompoundKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        k += n > 3 ? ThreadIndex.X : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughConditionalDeconstructionKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int j = 0;
        (k, j) = n > 3 ? (ThreadIndex.X, 0) : (1, 0);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum() + j;
    }

    [GpuKernel]
    public static void ThroughConditionalOutArgumentKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        SetOut(out k, n > 3 ? ThreadIndex.X : 1);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughCoalesceAssignmentKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int? m = null;
        m ??= ThreadIndex.X + n * 0;
        k = m.Value;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The conditional is written in a branch that only the threads above 3 take: the branch makes k thread-variant even
    // for a value that is the same in every thread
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

    [GpuKernel]
    public static void ThroughRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        r = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughRefLocalCompoundKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        r += ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughRefLocalInBranchKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        if (ThreadIndex.X > 3)
        {
            r = 5 + n * 0;
        }

        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // k is written and then read through the ref local, and the lambda reads the copy
    [GpuKernel]
    public static void ReadThroughRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        k = ThreadIndex.X + n * 0;
        int v = r;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    [GpuKernel]
    public static void ThroughRefConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int j = 0;
        (n > 3 ? ref k : ref j) = ThreadIndex.X;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum() + j - j;
    }

    [GpuKernel]
    public static void ThroughRefReturnKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int Pick(ref int a) => ref a;
        Pick(ref k) = ThreadIndex.X + n * 0;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The by-value parameter is written through a conditional
    [GpuKernel]
    public static void ThroughConditionalParameterKernel(int[] s, int[] o, int n, int k)
    {
        k = n > 3 ? ThreadIndex.X : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The field of a struct local is written through a conditional
    [GpuKernel]
    public static void ThroughConditionalStructFieldKernel(int[] s, int[] o, int n)
    {
        UniformityWriteHolder holder = default;
        holder.Value = n > 3 ? ThreadIndex.X : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > holder.Value).AsParallel().Sum();
    }

    // The cost guard: the conditional is the same in every thread, so the sum stays shared by the block
    [GpuKernel]
    public static void UniformConditionalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        k = n > 3 ? n : 1;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void UniformRefLocalKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        ref int r = ref k;
        r = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The pattern declares m with the value it tests, the thread index: the sum that reads m is not shared
    [GpuKernel]
    public static void ThroughPatternDeclarationKernel(int[] s, int[] o, int n)
    {
        int v = ThreadIndex.X;
        bool seen = v is int m;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > m).AsParallel().Sum() + (seen ? 0 : 1);
    }

    // The pattern is in the lambda, and tests a captured thread index
    [GpuKernel]
    public static void ThroughPatternInLambdaKernel(int[] s, int[] o, int n)
    {
        int v = ThreadIndex.X;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => v is int m && x > m).AsParallel().Sum();
    }

    // The callee of a call that is given &k writes the thread index through it
    [GpuKernel]
    public static unsafe void ThroughPointerArgumentKernel(int[] s, int[] o, int n)
    {
        int k = n;
        SetThroughPointer(&k);
        int v = k;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > v).AsParallel().Sum();
    }

    // The cost guards: the pattern tests a kernel argument, so m is the same in every thread
    [GpuKernel]
    public static void UniformPatternDeclarationKernel(int[] s, int[] o, int n)
    {
        int v = n;
        bool seen = v is int m;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > m).AsParallel().Sum() + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void UniformPatternInLambdaKernel(int[] s, int[] o, int n)
    {
        int v = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => v is int m && x > m).AsParallel().Sum();
    }
}

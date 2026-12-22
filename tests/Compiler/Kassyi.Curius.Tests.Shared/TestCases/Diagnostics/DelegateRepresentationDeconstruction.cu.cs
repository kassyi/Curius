using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct DelegateDeconstructionHolder
{
    public Func<int, int> Callback;
}

// CURI0003: a deconstruction that assigns a delegate local assigns each leaf like 'd = other'
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationDeconstructionKernels
{
    [GpuDeviceFunction]
    private static int Twice(int x) => x * 2;

    [GpuDeviceFunction]
    private static int Thrice(int x) => x * 3;

    [GpuDeviceFunction]
    private static (Func<int, int>, int) MakePair() => (x => x, 0);

    [GpuKernel]
    public static void SimpleKernel(int[] dst)
    {
        Func<int, int> d = v => v + 1;
        Func<int, int> other = v => v + 2;
        int y;
        (d, y) = (other, 0);
        dst[0] = d(1) + y;
    }

    [GpuKernel]
    public static void NestedKernel(int[] dst)
    {
        Func<int, int> d = v => v + 1;
        Func<int, int> other = v => v + 2;
        int y;
        int z;
        ((d, y), z) = ((other, 0), 1);
        dst[0] = d(1) + y + z;
    }

    [GpuKernel]
    public static void SwapKernel(int[] dst)
    {
        Func<int, int> a = v => v + 1;
        Func<int, int> b = v => v + 2;
        (a, b) = (b, a);
        dst[0] = a(1) + b(1);
    }

    [GpuKernel]
    public static void NonLiteralValueKernel(int[] dst)
    {
        Func<int, int> d = v => v + 1;
        int y;
        (d, y) = MakePair();
        var pair = (d, 0);
        (d, y) = pair;
        dst[0] = d(1) + y;
    }

    [GpuKernel]
    public static void StaticMethodsKernel(int[] dst)
    {
        Func<int, int> s = Twice;
        int y;
        (s, y) = (Thrice, 1);
        ((s, y), _) = ((Twice, 1), 2);
        dst[0] = s(1) + y;
    }

    [GpuKernel]
    public static void StaticVariableGivenLambdaKernel(int[] dst)
    {
        Func<int, int> s = Twice;
        int y;
        (s, y) = (v => v, 1);
        dst[0] = s(1) + y;
    }

    [GpuKernel]
    public static void NotReportedKernel(int[] dst)
    {
        Func<int, int> d = v => v + 1;
        Func<int, int> other = v => v + 2;
        int y;
        (_, y) = (other, 0);
        var (a, b) = (other, 1);
        (Func<int, int> c, int e) = (other, 2);
        int plain = 0;
        int more = 0;
        (plain, more) = (1, 2);
        DelegateDeconstructionHolder holder = default;
        (holder.Callback, y) = (other, 3);
        dst[0] = d(1) + a(1) + b + c(1) + e + plain + more + y;
    }

    [GpuKernel]
    public static void WithoutInitialValueKernel(int[] dst)
    {
        Func<int, int> declaredLater;
        int y;
        (declaredLater, y) = (v => v, 0);
        dst[0] = declaredLater(1) + y;
    }

    [GpuKernel]
    public static void StaticVariableGivenUnseenValueKernel(int[] dst)
    {
        Func<int, int> s = Twice;
        int y;
        (s, y) = MakePair();
        dst[0] = s(1) + y;
    }
}

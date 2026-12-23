using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct CapturedTargetPoint
{
    public int X;
    public int Y;
}

/// <summary>
/// An assignment whose value branches: the control flow graph captures its target before the branches, and the write
/// goes through that capture. Each kernel writes a value that differs between threads (or a reference to another array)
/// with such an assignment and branches on it; the kernels marked "not reported" write the same value in every thread.
/// </summary>
[SkipSnapshotConsistency("Analyzer case")]
public static partial class CapturedAssignmentTargetKernels
{
    [GpuKernel]
    public static void ConditionalAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        x = n > 3 ? ThreadIndex.X : 1;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void ConditionalAssignInLoopKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        for (int i = 0; i < n; i++)
        {
            x = i > 3 ? ThreadIndex.X : 1;
        }

        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void CoalesceAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int? x = null;
        x ??= ThreadIndex.X;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void SwitchAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        x = n switch { 0 => ThreadIndex.X, _ => 1 };
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void CompoundAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        x += n > 3 ? ThreadIndex.X : 1;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void TupleAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        int y = 0;
        (x, y) = (n > 3 ? ThreadIndex.X : 1, 2);
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void StructFieldAssignKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = default;
        point.X = n > 3 ? ThreadIndex.X : 1;
        if (point.X < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void StructInitializerInLoopKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = default;
        for (int i = 0; i < n; i++)
        {
            point = new CapturedTargetPoint { X = ThreadIndex.X };
        }

        if (point.X < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void StructWithInLoopKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = default;
        for (int i = 0; i < n; i++)
        {
            point = point with { X = ThreadIndex.X };
        }

        if (point.X < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void AliasAssignKernel(int[] a, int[] b, int n)
    {
        Gpu.SyncThreads();
        int[] alias = a;
        alias = n > 3 ? a : b;
        alias[ThreadIndex.X] = 1;
        if (b[0] > 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void AliasAssignInLoopKernel(int[] a, int[] b, int n)
    {
        Gpu.SyncThreads();
        int[] alias = a;
        for (int i = 0; i < n; i++)
        {
            alias = n > 3 ? a : b;
            alias[ThreadIndex.X] = 1;
        }

        if (b[0] < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    public static void AliasAssignAfterLoopKernel(int[] a, int[] b, int n)
    {
        Gpu.SyncThreads();
        int[] alias = a;
        for (int i = 0; i < n; i++)
        {
            alias = n > 3 ? a : b;
        }

        alias[ThreadIndex.X] = 1;
        if (b[0] < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The write happens in a region that only some threads reach: the other threads keep the old value
    [GpuKernel]
    public static void AssignInDivergentRegionKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        if (ThreadIndex.X > 3)
        {
            x = n > 3 ? 1 : 2;
        }

        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The target of the assignment is chosen by a ref conditional, so each of the two variables may keep its old value
    [GpuKernel]
    public static void RefConditionalTargetKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        int y = 0;
        (n > 3 ? ref x : ref y) = ThreadIndex.X;
        if (y < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: the second assignment replaces the thread-dependent value in every thread
    [GpuKernel]
    public static void OverwrittenAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = ThreadIndex.X;
        x = n > 3 ? 0 : 1;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: both values are the same in every thread
    [GpuKernel]
    public static void UniformAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int x = 0;
        x = n > 3 ? 1 : 2;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: an object initializer with a value that is the same in every thread
    [GpuKernel]
    public static void UniformStructInitializerKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = default;
        for (int i = 0; i < n; i++)
        {
            point = new CapturedTargetPoint { X = n };
        }

        if (point.X < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: the alias is written, and the other array is read
    [GpuKernel]
    public static void UnrelatedArrayKernel(int[] a, int[] b, int[] c, int n)
    {
        Gpu.SyncThreads();
        int[] alias = a;
        alias = n > 3 ? a : b;
        alias[ThreadIndex.X] = 1;
        if (c[0] > 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The element of an array that a conditional chooses (already followed before this change)
    [GpuKernel]
    public static void ElementAssignKernel(int[] a, int[] b, int n)
    {
        Gpu.SyncThreads();
        a[n > 3 ? 0 : 1] = n > 3 ? 1 : 2;
        if (a[0] > 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: the element is in another array than the one the condition reads
    [GpuKernel]
    public static void ElementAssignOtherArrayKernel(int[] a, int[] b, int n)
    {
        Gpu.SyncThreads();
        a[n > 3 ? 0 : 1] = n > 3 ? 1 : 2;
        if (b[0] > 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // ??= keeps the value a thread already holds, so the thread index stays in the variable
    [GpuKernel]
    public static void CoalesceAssignKeepsOldKernel(int n)
    {
        Gpu.SyncThreads();
        int? x = ThreadIndex.X;
        x ??= n;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: the old value is the same in every thread, and so is the new one
    [GpuKernel]
    public static void UniformCoalesceAssignKernel(int n)
    {
        Gpu.SyncThreads();
        int? x = n;
        x ??= 5;
        if (x < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The ref local names itself or another variable at every turn, and is written and read after the loop
    [GpuKernel]
    public static void RefLocalReboundInLoopKernel(int n, bool c)
    {
        Gpu.SyncThreads();
        int x = 0;
        int y = 0;
        ref int r = ref x;
        for (int i = 0; i < n; i++)
        {
            r = ref (c ? ref r : ref y);
        }

        r = ThreadIndex.X;
        if (r < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The other variable holds a per-thread value before the loop, so the ref local may name it after the loop
    [GpuKernel]
    public static void RefLocalReboundToPerThreadKernel(int n, bool c)
    {
        Gpu.SyncThreads();
        int x = 0;
        int y = ThreadIndex.X;
        ref int r = ref x;
        for (int i = 0; i < n; i++)
        {
            r = ref (c ? ref r : ref y);
        }

        if (r < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: a with expression writes the member of a copy, and the variable it copied keeps its value
    [GpuKernel]
    public static void WithLeavesOperandKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = new CapturedTargetPoint { X = n };
        CapturedTargetPoint moved = point with { X = ThreadIndex.X };
        CapturedTargetPoint movedAgain = ((point)) with { Y = moved.X };
        if (point.X + point.Y < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The copy that the with expression makes holds the value that differs between threads
    [GpuKernel]
    public static void WithResultKernel(int n)
    {
        Gpu.SyncThreads();
        CapturedTargetPoint point = new CapturedTargetPoint { X = n };
        CapturedTargetPoint moved = point with { X = ThreadIndex.X };
        if (moved.X < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // Not reported: a conditional and a switch expression copy the variable they choose, and the call changes the copy
    [GpuKernel]
    public static void CallOnChosenCopyKernel(int n, bool c)
    {
        Gpu.SyncThreads();
        CapturedTargetCounter first = default;
        CapturedTargetCounter second = default;
        (c ? first : second).Add(ThreadIndex.X);
        (n switch { 0 => first, _ => second }).Add(ThreadIndex.X);
        if (first.Total + second.Total < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // A ref conditional names the variable itself, so the call changes one of the two
    [GpuKernel]
    public static void CallOnChosenVariableKernel(int n, bool c)
    {
        Gpu.SyncThreads();
        CapturedTargetCounter first = default;
        CapturedTargetCounter second = default;
        (c ? ref first : ref second).Add(ThreadIndex.X);
        if (second.Total < 2)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }
}

public struct CapturedTargetCounter
{
    public int Total;

    public void Add(int value) => Total += value;
}

using System;
using System.Diagnostics;
using Kassyi.Curius.Core;

namespace IrClassifierCases;

public struct Counter
{
    public int Count;

    // A getter that changes its receiver
    public int NextInt
    {
        get
        {
            Count += 1;
            return Count;
        }
    }

    // Count is read, then the getter of NextInt changes it through the implicit this
    public int ReadThenNext => Count + NextInt;
}

// Each case method holds 'var result = <expression>;' or the statement the test looks at
public static class Cases
{
    [GpuDeviceFunction]
    public static int Pure(int x) => x + 1;

    [GpuDeviceFunction]
    public static void SetRef(ref int x) => x = 1;

    [GpuDeviceFunction]
    public static void WriteArray(int[] data) => data[0] = 1;

    [GpuDeviceFunction]
    public static int SuspendingValue(int x)
    {
        Gpu.SyncThreads();
        return x;
    }

    [GpuDeviceFunction]
    public static void SuspendingVoid() => Gpu.SyncThreads();

    [GpuKernel]
    public static void BlockBarrier() => Gpu.SyncThreads();

    [GpuKernel]
    public static void GridBarrier() => Gpu.SyncGrid();

    [GpuKernel]
    public static void SyncWarp() => Gpu.SyncWarp(0xffffffffu);

    [GpuKernel]
    public static void ShuffleDown(int x)
    {
        var result = Warp.ShuffleDownSync(0xffffffffu, x, 1);
    }

    [GpuKernel]
    public static void ActiveMask()
    {
        var result = Warp.ActiveMask();
    }

    [GpuKernel]
    public static void Fence() => Gpu.ThreadFence();

    [GpuKernel]
    public static void CallsSuspendingValue(int x)
    {
        var result = SuspendingValue(x);
    }

    [GpuKernel]
    public static void CallsSuspendingVoid() => SuspendingVoid();

    [GpuKernel]
    public static void CallsPure(int x)
    {
        var result = Pure(x);
    }

    [GpuKernel]
    public static void CallsSetRef(int x) => SetRef(ref x);

    [GpuKernel]
    public static void CallsWriteArray(int[] data) => WriteArray(data);

    [GpuKernel]
    public static void ScalarMath(int a, int b)
    {
        var result = Math.Max(a, b);
    }

    [GpuKernel]
    public static void NestedSplit(int x)
    {
        var result = Pure(SuspendingValue(x)) + Warp.ShuffleXorSync(0xffffffffu, x, 2);
    }

    [GpuKernel]
    public static void NoCall(int a, int b)
    {
        var result = a + b;
    }

    [GpuKernel]
    public static void LocalPlusSetRef(int x)
    {
        var result = x + Read(ref x);
    }

    [GpuKernel]
    public static void ElementPlusWriteArray(int[] data)
    {
        var result = data[0] + Write(data);
    }

    [GpuKernel]
    public static void DiscardOut()
    {
        var result = Out(out _);
    }

    [GpuKernel]
    public static void AsSpanView(int[] data)
    {
        var result = data.AsSpan();
    }

    // The loops below convert each element, a foreach shape that the IR keeps opaque
    [GpuKernel]
    public static void BarrierInLoop(int[] data)
    {
        foreach (long value in data)
        {
            Gpu.SyncThreads();
        }

        data[0] = 1;
    }

    // Not GPU methods, so that the tests over every GPU method of the test cases do not see them: a discard
    // assigned the result of a call that writes memory, and of one that does not; a tree four levels deep
    public static void DiscardWrite(int[] data) => _ = Write(data);

    public static void DiscardPure(int x) => _ = Pure(x);

    public static void Nested(int a, int b, int c, int d)
    {
        var result = (a + b) * c - d;
    }

    [GpuKernel]
    public static void FenceInLoop(int[] data)
    {
        foreach (long value in data)
        {
            Gpu.ThreadFence();
        }

        data[0] = 1;
    }

    // A barrier that never runs: C# removes every call of it, so neither kernel below splits
    [Conditional("CURIUS_PROBE_NEVER_DEFINED")]
    [GpuDeviceFunction]
    public static void RemovedBarrier() => Gpu.SyncThreads();

    [GpuKernel]
    public static void RemovedBarrierDirect(int[] data)
    {
        RemovedBarrier();
        data[0] = 1;
    }

    [GpuKernel]
    public static void RemovedBarrierInLoop(int[] data)
    {
        foreach (long value in data)
        {
            RemovedBarrier();
            data[0] = (int)value;
        }
    }

    [GpuDeviceFunction]
    public static int Read(ref int x) => x++;

    [GpuDeviceFunction]
    public static int Write(int[] data) => data[0]++;

    [GpuDeviceFunction]
    public static int Out(out int x)
    {
        x = 1;
        return 0;
    }
}

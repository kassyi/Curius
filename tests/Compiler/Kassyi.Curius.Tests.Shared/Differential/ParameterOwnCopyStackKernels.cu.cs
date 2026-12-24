#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The caller changes a parameter while it passes it, or passes a value that no variable of its own holds. The copy of
/// the argument lives across the suspending call, which a state machine cannot hold, so the kernels are built only
/// where the CPU paths can run them on stacks.
/// </summary>
[SkipSnapshotConsistency("Built only where the CPU paths can run the kernels on stacks, and on CUDA")]
public static partial class OwnCopyArgumentOrderKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    private const int Threads = 32;

    [GpuDeviceFunction]
    private static int Next(ref int value) => ++value;

    [GpuDeviceFunction]
    private static int ReadWithValue(OwnCopyCursor x, int value)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value;
    }

    [GpuDeviceFunction]
    private static int ChangedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, Next(ref c.Position));
    }

    [GpuDeviceFunction]
    private static int ReadSpanWithValue(OwnCopyReader x, int value, int t)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int SpanChangedByALaterArgument(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReadSpanWithValue(c, Next(ref c.Position), t);
    }

    [GpuDeviceFunction]
    private static int IncrementedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, c.Position++);
    }

    [GpuDeviceFunction]
    private static int ReadAt(Span<int> s, int i)
    {
        Gpu.SyncThreads();
        return s[i];
    }

    // The loop walks a span that no local names
    [GpuDeviceFunction]
    private static int SumOfASlice(int[] data, int t)
    {
        int sum = 0;
        foreach (int e in data.AsSpan(t & 15, 2))
        {
            sum += e;
            Gpu.SyncThreads();
        }

        return sum;
    }

    [GpuKernel]
    public static void ArgumentOrderKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ChangedByALaterArgument(default);
        o[Threads + t] = IncrementedByALaterArgument(default);
        o[2 * Threads + t] = SpanChangedByALaterArgument(data, t);
        o[3 * Threads + t] = ReadWithValue(new OwnCopyCursor { Position = t }, 1);
        o[4 * Threads + t] = ReadAt(data.AsSpan(1), t & 15);
        o[5 * Threads + t] = SumOfASlice(data, t);
    }
#endif
}

/// <summary>
/// Changes of a by-value parameter that a state machine cannot keep: a pointer held across a barrier, an array or a
/// span replaced as a whole, a <c>ref</c> local bound again.
/// </summary>
[SkipSnapshotConsistency("Built only where the CPU paths can run the kernels on stacks, and on CUDA")]
public static unsafe partial class OwnCopyStackKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    private const int Threads = 32;

    // C# allows this form of a by-value parameter only in an unsafe context (CS8167)
    [GpuDeviceFunction]
    private static int RefAssignment(OwnCopyCursor c, int t)
    {
        ref int z = ref c.Cells[1];
        (z = ref c.Cells[0]) = t + 1;
        Gpu.SyncThreads();
        return c.Cells[0] * 10 + c.Cells[1];
    }

    [GpuDeviceFunction]
    private static int HeldPointer(OwnCopyCursor c, int t)
    {
        int* q = c.Buffer;
        q[0] = t + 1;
        Gpu.SyncThreads();
        q[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int ReplacedArray(OwnCopyArrayCursor c, int[] other, int t)
    {
        c.Position = t;
        c.Data = other;
        Gpu.SyncThreads();
        return c.Position + c.Data[t];
    }

    [GpuDeviceFunction]
    private static int ReplaceAfterWrite(OwnCopyReader x, ref int p, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        int r = x.Position * 10 + p + x.Data[t];
        x.Data = default;
        return r + x.Data.Length;
    }

    [GpuDeviceFunction]
    private static int ReplacedSpanOfAnAlias(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReplaceAfterWrite(c, ref c.Position, t);
    }

    [GpuKernel]
    public static void StackKernel(int[] data, int[] other, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = HeldPointer(default, t);
        o[Threads + t] = ReplacedArray(new OwnCopyArrayCursor { Data = data, Position = 0 }, other, t);
        o[2 * Threads + t] = ReplacedSpanOfAnAlias(data, t);
        o[3 * Threads + t] = RefAssignment(default, t);
    }
#endif
}

#nullable enable
using System.Diagnostics;
using System.Text;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose <c>[Conditional]</c> method is called through <c>?.</c>.</summary>
public partial struct RemovedCallPoint
{
    public int X;

    [GpuDeviceFunction]
    [Conditional("REMOVED_CALL_NEVER_DEFINED")]
    public readonly void Trace(int[] log, int i, int value) => log[i] += X + value;

    // NETCOREAPP is defined by the target framework of both test projects, so C# keeps this call
    [GpuDeviceFunction]
    [Conditional("NETCOREAPP")]
    public readonly void TraceWhenDefined(int[] log, int i, int value) => log[i] += X + value;
}

/// <summary>A struct that reaches the point through a second <c>?.</c>.</summary>
public struct RemovedCallHolder
{
    public RemovedCallPoint? Point;
}

/// <summary>A struct with removed calls as the bodies of its members; the calls would divide by zero.</summary>
public partial struct RemovedCallMembers
{
    public int[] Log;
    public int Index;
    public int Zero;

    public int Setter
    {
        [GpuDeviceFunction]
        set => value.TraceNumber(Log, Index, 1 / Zero);
    }

    [GpuDeviceFunction]
    public readonly void Arrow(int value) => value.TraceNumber(Log, Index, 1 / Zero);

    [GpuDeviceFunction]
    public readonly void ConditionalArrow(RemovedCallPoint? point) => point?.Trace(Log, Index, 1 / Zero);

    [GpuDeviceFunction]
    public readonly int KeepsVariable(int value)
    {
        value.TraceNumber(Log, Index, RemovedCallDifferentialKernels.Assign(out int z, value));
        z = value + 1;
        return z;
    }
}

/// <summary>Extension methods that C# removes.</summary>
internal static partial class RemovedCallExtensions
{
    [GpuDeviceFunction]
    [Conditional("REMOVED_CALL_NEVER_DEFINED")]
    public static void TraceNumber(this int number, int[] log, int i, int value) => log[i] += number + value;

    // Defined by the target framework of both test projects
    [GpuDeviceFunction]
    [Conditional("NETCOREAPP")]
    public static void TraceNumberWhenDefined(this int number, int[] log, int i, int value) =>
        log[i] += number + value;

    [GpuDeviceFunction]
    [Conditional("REMOVED_CALL_NEVER_DEFINED")]
    public static void TraceArray(this int[] array, int[] log, int i, int value) => log[i] += array[0] + value;
}

/// <summary>
/// Kernels with calls of <c>[Conditional]</c> methods that C# removes: through <c>?.</c>, where neither the receiver
/// nor an argument is evaluated, and with arguments that declare variables, which stay declared.
/// </summary>
[SkipSnapshotConsistency("Verified by RemovedCallDifferentialTests on the managed, native and CUDA paths")]
public static partial class RemovedCallDifferentialKernels
{
    [GpuDeviceFunction]
    [Conditional("REMOVED_CALL_NEVER_DEFINED")]
    public static void Trace(int[] log, int i, int value) => log[i] += value;

    [GpuDeviceFunction]
    public static int Count(int[] log, int i) => ++log[i];

    [GpuDeviceFunction]
    public static int CountAfterBarrier(int[] log, int i)
    {
        Gpu.SyncThreads();
        return ++log[i];
    }

    [GpuDeviceFunction]
    public static int Assign(out int target, int value)
    {
        target = value;
        return value + 1;
    }

    [GpuDeviceFunction]
    public static RemovedCallPoint? CountPoint(int[] log, int i, int value)
    {
        log[i] += 1;
        return (value & 1) == 0 ? null : new RemovedCallPoint { X = value };
    }

    [GpuDeviceFunction]
    public static RemovedCallPoint? AssignPoint(out int target, int value)
    {
        target = value;
        return new RemovedCallPoint { X = value };
    }

    [GpuDeviceFunction]
    public static RemovedCallPoint? AssignPointAfterBarrier(out int target, int value)
    {
        Gpu.SyncThreads();
        target = value;
        return new RemovedCallPoint { X = value };
    }

    // Host code: a removed call may name a type that no device has
    private static int AssignText(out StringBuilder text)
    {
        text = new StringBuilder();
        return text.Length;
    }

    [GpuDeviceFunction]
    public static void TraceText(int[] log, int i) => Trace(log, i, AssignText(out StringBuilder text));

    [GpuDeviceFunction]
    public static void TraceBody(RemovedCallPoint? point, int[] log, int i) => point?.Trace(log, i, Count(log, i));

    [GpuKernel]
    public static void ConditionalAccessKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 6;
        for (int c = 0; c < 6; c++)
        {
            dst[col + c] = 0;
        }

        RemovedCallPoint? point = (a[t] & 1) == 0 ? null : new RemovedCallPoint { X = 5 };
        point?.Trace(dst, col + 0, Count(dst, col + 0));
        CountPoint(dst, col + 1, a[t])?.Trace(dst, col + 1, Count(dst, col + 1));

        RemovedCallHolder? holder = new RemovedCallHolder { Point = point };
        holder?.Point?.Trace(dst, col + 2, Count(dst, col + 2));

        int[]? array = (a[t] & 1) == 0 ? null : a;
        array?.TraceArray(dst, col + 3, Count(dst, col + 3));

        TraceBody(point, dst, col + 4);
        point?.TraceWhenDefined(dst, col + 5, Count(dst, col + 5));
    }

    [GpuKernel]
    public static void ConditionalAccessPlacesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 6;
        for (int c = 0; c < 6; c++)
        {
            dst[col + c] = 0;
        }

        RemovedCallPoint? point = (a[t] & 1) == 0 ? null : new RemovedCallPoint { X = 5 };
        Gpu.ForUnroll(0, 2, k => point?.Trace(dst, col + 0, Count(dst, col + 0) + k));

        void Local(int value) => point?.Trace(dst, col + 1, Count(dst, col + 1) + value);
        Local(3);

        int i;
        for (i = 0, point?.Trace(dst, col + 2, Count(dst, col + 2));
             i < 2;
             i++, point?.Trace(dst, col + 2, Count(dst, col + 2)))
        {
            dst[col + 2] += 10;
        }

        if (a[t] > 0) point?.Trace(dst, col + 3, Count(dst, col + 3));
        else point?.Trace(dst, col + 3, Count(dst, col + 3));

        int rounds = 0;
        do point?.Trace(dst, col + 4, Count(dst, col + 4)); while (++rounds < 3);
        dst[col + 4] += rounds;

        int jumps = 0;
        Again: point?.Trace(dst, col + 5, Count(dst, col + 5));
        if (++jumps < 3)
        {
            goto Again;
        }

        dst[col + 5] += jumps;
    }

    [GpuKernel]
    public static void DeclaredVariablesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 11;
        for (int c = 0; c < 11; c++)
        {
            dst[col + c] = 0;
        }

        Trace(dst, col + 0, Assign(out int typed, 5) + Assign(out var inferred, 6));
        typed = 3;
        inferred = 4;
        dst[col + 0] += typed * 10 + inferred;

        int? nullable = (a[t] & 1) == 0 ? null : a[t];
        Trace(dst, col + 1, nullable is int pattern ? pattern : 0);
        pattern = 2;
        dst[col + 1] += pattern;

        nullable?.TraceNumber(dst, col + 2, Assign(out int conditional, 5));
        conditional = 7;
        dst[col + 2] += conditional;

        if (a[t] > 1000)
        {
            goto Labeled;
        }

        dst[col + 3] = 1;
        Labeled: Trace(dst, col + 3, Assign(out int labeled, 5));
        labeled = 3;
        dst[col + 3] += labeled;

        switch (a[t] & 1)
        {
            case 0:
                Trace(dst, col + 4, Assign(out int shared, 5));
                shared = 3;
                dst[col + 4] += shared;
                break;
            default:
                shared = 4;
                dst[col + 4] += shared;
                break;
        }

        int i;
        for (Trace(dst, col + 5, Assign(out int loop, 5)), i = 0; i < 2; i++)
        {
            loop = i + 1;
            dst[col + 5] = dst[col + 5] * 10 + loop;
        }

        Gpu.ForUnroll(0, 2, k =>
        {
            Trace(dst, col + 6, Assign(out int inLambda, 5));
            inLambda = k + 1;
            dst[col + 6] = dst[col + 6] * 10 + inLambda;
        });

        int Local()
        {
            Trace(dst, col + 7, Assign(out int inLocal, 5));
            inLocal = 9;
            return inLocal;
        }

        dst[col + 7] += Local();

        // Neither pattern writes the type of its variable
        Trace(dst, col + 8, nullable is var whole && whole == null ? 1 : 0);
        whole = 2;
        Trace(dst, col + 8, CountPoint(dst, col + 8, a[t]) is { } structure ? structure.X : 0);
        structure = new RemovedCallPoint { X = 3 };
        dst[col + 8] += whole.Value * 10 + structure.X;

        for (i = 0; i < 2; i++, Trace(dst, col + 9, Assign(out int step, 5)), step = i + 2, dst[col + 9] += step)
        {
            dst[col + 9] = dst[col + 9] * 10 + i;
        }

        // The variable of the incrementor and the local of the body are two variables
        for (i = 0; i < 2; i++, Trace(dst, col + 10, Assign(out int same, 5)))
        {
            int same = i + 1;
            dst[col + 10] = dst[col + 10] * 10 + same;
        }
    }

    // The receiver of ?. is removed too, but C# lets the code after it read its variables, which are zero
    [GpuKernel]
    public static void ReadableVariablesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 7;
        for (int c = 0; c < 7; c++)
        {
            dst[col + c] = 1;
        }

        AssignPoint(out int read, 5)?.Trace(dst, col + 0, 1);
        dst[col + 0] += read * 10;

        int i;
        for (AssignPoint(out int loop, 5)?.Trace(dst, col + 1, 1), i = 0; i < 2; i++)
        {
            dst[col + 1] += loop + i;
            loop = 4;
        }

        switch (a[t] & 1)
        {
            case 0:
                AssignPoint(out int shared, 5)?.Trace(dst, col + 2, 1);
                dst[col + 2] += shared * 10 + 2;
                break;
            default:
                shared = 4;
                dst[col + 2] += shared;
                break;
        }

        int? nullable = (a[t] & 1) == 0 ? null : a[t];
        for (Trace(dst, col + 3, nullable is var whole && whole == null ? 1 : 0), i = 0; i < 2; i++)
        {
            whole = i + 2;
            dst[col + 3] = dst[col + 3] * 10 + whole.Value;
        }

        switch (a[t] & 1)
        {
            case 0:
                Trace(dst, col + 4, nullable is var either && either == null ? 1 : 0);
                Trace(dst, col + 4, CountPoint(dst, col + 4, a[t]) is { } structure ? structure.X : 0);
                either = 3;
                structure = new RemovedCallPoint { X = 5 };
                dst[col + 4] += either.Value * 10 + structure.X;
                break;
            default:
                either = 4;
                structure = new RemovedCallPoint { X = 6 };
                dst[col + 4] += either.Value * 10 + structure.X;
                break;
        }

        TraceText(dst, col + 5);
        dst[col + 5] += 1;

        for (Trace(dst, col + 6, AssignText(out StringBuilder text)), i = 0; i < 2; i++)
        {
            dst[col + 6] += 3;
        }
    }

    [GpuKernel]
    public static void MemberBodiesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 4;
        RemovedCallMembers members = default;
        members.Log = dst;
        members.Index = col;
        members.Zero = 0;
        dst[col] = 1;
        members.Setter = 5;
        dst[col + 1] = dst[col] + 1;
        members.Arrow(6);
        dst[col + 2] = dst[col] + 2;
        members.ConditionalArrow(new RemovedCallPoint { X = a[t] });
        dst[col + 3] = dst[col] + members.KeepsVariable(7);
    }

    [GpuKernel]
    public static void SuspendingArgumentKernel(int[] a, int[] dst)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int col = t * 5;
        for (int c = 0; c < 5; c++)
        {
            dst[col + c] = 0;
        }

        // Every other receiver is null: were the argument kept, half the block would wait
        RemovedCallPoint? point = (a[t] & 1) == 0 ? null : new RemovedCallPoint { X = 5 };
        point?.Trace(dst, col + 0, CountAfterBarrier(dst, col + 0));
        TraceBody(point, dst, col + 1);
        dst[col + 2] += CountAfterBarrier(dst, col + 1);

        // An extension method: the managed path writes these accesses as statements
        int? number = (a[t] & 1) == 0 ? null : 5;
        void Local(int value) => number?.TraceNumber(dst, col + 3, Count(dst, col + 3) + value);
        Local(3);
        Gpu.ForUnroll(0, 2, k => number?.TraceNumber(dst, col + 4, Count(dst, col + 4) + k));
    }

    [GpuKernel]
    public static void DeclaredVariablesAcrossBarrierKernel(int[] a, int[] dst)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int col = t * 7;
        for (int c = 0; c < 7; c++)
        {
            dst[col + c] = 0;
        }

        Trace(dst, col + 0, Assign(out int first, 5));
        first = a[t];
        dst[col + 0] = CountAfterBarrier(dst, col + 0);
        dst[col + 0] += first;

        for (int i = 0; i < 2; i++)
        {
            Trace(dst, col + 1, Assign(out int inLoop, 5));
            inLoop = i + 1;
            Gpu.SyncThreads();
            dst[col + 1] = dst[col + 1] * 10 + inLoop;
        }

        int k;
        for (Trace(dst, col + 2, Assign(out int initializer, 5)), k = 0; k < 2; k++)
        {
            initializer = k + 3;
            Gpu.SyncThreads();
            dst[col + 2] = dst[col + 2] * 10 + initializer;
        }

        RemovedCallPoint? point = (a[t] & 1) == 0 ? null : new RemovedCallPoint { X = 5 };
        point?.Trace(dst, col + 3, Assign(out int conditional, 5));
        conditional = 7;
        Gpu.SyncThreads();
        dst[col + 3] += conditional;

        int? nullable = (a[t] & 1) == 0 ? null : a[t];
        Trace(dst, col + 4, nullable is var whole && whole == null ? 1 : 0);
        whole = 2;
        Trace(dst, col + 4, CountPoint(dst, col + 4, a[t]) is { } structure ? structure.X : 0);
        structure = new RemovedCallPoint { X = 3 };
        Gpu.SyncThreads();
        dst[col + 4] += whole.Value * 10 + structure.X;

        for (k = 0; k < 2; k++, Trace(dst, col + 5, Assign(out int step, 5)), step = k + 2, dst[col + 5] += step)
        {
            Gpu.SyncThreads();
            dst[col + 5] = dst[col + 5] * 10 + k;
        }

        AssignPointAfterBarrier(out int read, 5)?.Trace(dst, col + 6, 1);
        Gpu.SyncThreads();
        dst[col + 6] = read * 10 + 1;
    }
}

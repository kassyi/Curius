#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Device functions that change a by-value <see cref="Span{T}"/> parameter before a barrier and give it a new value on
/// every path that reads it afterwards, or change one field and read another one. The CPU state machine passes the
/// argument again after the barrier, which no read sees. The kernel syncs the grid, so its native form is always a
/// state machine.
/// </summary>
[SkipSnapshotConsistency("Verified by ParameterReplacedAfterBarrierDifferentialTests on every path")]
public static partial class ParameterReplacedAfterBarrierDifferentialKernels
{
    [GpuDeviceFunction]
    private static int BothBranches(Span<int> s, int[] v, int t)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        if (t % 2 == 0)
        {
            s = v.AsSpan(3, 2);
        }
        else
        {
            s = v.AsSpan(5, 2);
        }

        return a + s[0];
    }

    [GpuDeviceFunction]
    private static int AllSections(Span<int> s, int[] v, int t)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        switch (t % 3)
        {
            case 0:
                s = v.AsSpan(3, 2);
                break;
            case 1:
                s = v.AsSpan(5, 2);
                break;
            default:
                s = v.AsSpan(7, 1);
                break;
        }

        return a + s[0];
    }

    [GpuDeviceFunction]
    private static int BranchOrReturn(Span<int> s, int[] v, int t)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        if (t % 2 == 0)
        {
            s = v.AsSpan(3, 2);
        }
        else
        {
            return a;
        }

        return a + s[0];
    }

    [GpuDeviceFunction]
    private static int BeforeAGotoLoop(Span<int> s, int[] v)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        s = v.AsSpan(3, 2);
        int i = 0;
    again:
        a += s[i];
        i++;
        if (i < 2)
        {
            goto again;
        }

        return a;
    }

    [GpuDeviceFunction]
    private static int ForInitializer(Span<int> s, int[] v)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        int i = 0;
        for (s = v.AsSpan(5, 2); i < 2; i++)
        {
            a += s[i];
        }

        return a;
    }

    [GpuDeviceFunction]
    private static int BothArms(Span<int> s, int[] v, int t)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        a += t % 2 == 0 ? (s = v.AsSpan(3, 2))[0] : (s = v.AsSpan(5, 2))[0];
        return a + s[1];
    }

    [GpuDeviceFunction]
    private static int DoBody(Span<int> s, int[] v)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        int i = 0;
        do
        {
            s = v.AsSpan(3, 2);
            i++;
        }
        while (i < 2);

        return a + s[0];
    }

    [GpuDeviceFunction]
    private static int CheckedBlock(Span<int> s, int[] v)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        checked
        {
            s = v.AsSpan(3, 2);
        }

        return a + s[0];
    }

    // The branch that changes the span returns before the barrier
    [GpuDeviceFunction]
    private static int ChangeThatReturns(Span<int> s, bool leave)
    {
        if (leave)
        {
            s = s.Slice(1);
            return s[0];
        }

        Gpu.SyncThreads();
        return s[0];
    }

    [GpuDeviceFunction]
    private static int RightOfAnd(Span<int> s, int[] v, int t)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        if (t % 2 == 0 && (s = v.AsSpan(3, 2))[0] > 0)
        {
            return a + s[1];
        }

        return a;
    }

    [GpuDeviceFunction]
    private static int EndlessLoop(Span<int> s, int[] v)
    {
        s = s.Slice(1);
        int a = s[0];
        Gpu.SyncThreads();
        int i = 0;
        while (true)
        {
            s = v.AsSpan(i + 3, 2);
            i++;
            if (i == 2)
            {
                break;
            }
        }

        return a + s[0];
    }

    private ref partial struct Parts
    {
        public Span<int> D;
        public int X;
        public Pair P;

        public int Z { get; set; }

        // A resume passes the argument again: the array is kept in the frame and converted again, a Parts local is not
        public static implicit operator Parts(int[] v) =>
            new() { D = v.AsSpan(4, 3), X = 5, P = new Pair { A = 1, B = 2 }, Z = 3 };

        [GpuDeviceFunction]
        public int AddToX()
        {
            X += Z;
            return X;
        }

        public int NextOfX
        {
            get
            {
                X++;
                return X;
            }
        }

        public readonly int TwiceX => X * 2;
    }

    private struct Pair
    {
        public int A;
        public int B;
    }

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Add(int a, int b) => a + b;

    // The index is evaluated before the call that waits, in the state before the barrier
    [GpuDeviceFunction]
    private static int OtherField(Parts c, int[] result, int t)
    {
        result[(c.X = 7) - 7 + t] = Wait(100) + c.D[0];
        return result[t];
    }

    [GpuDeviceFunction]
    private static int FieldReplacedAgain(Parts c, int[] result, int t)
    {
        result[(c.X = 7) - 7 + t] = Wait(100) + (c.X = 9) + c.X;
        return result[t];
    }

    [GpuDeviceFunction]
    private static int OtherFieldInALaterStatement(Parts c, int[] result, int t)
    {
        result[(c.X = 7) - 7 + t] = Wait(100);
        return result[t] + c.D[0];
    }

    [GpuDeviceFunction]
    private static int OtherFieldThanTheArgument(Parts c) => Add(c.X = 7, Wait(100)) + c.D[0];

    [GpuDeviceFunction]
    private static int OtherScalarField(Parts c) => Add(c.P.A = 7, Wait(100)) + c.X;

    [GpuDeviceFunction]
    private static int OtherNestedField(Parts c) => Add(c.P.A = 7, Wait(100)) + c.P.B;

    [GpuDeviceFunction]
    private static int OtherAutoProperty(Parts c) => Add(c.Z = 7, Wait(100)) + c.X;

    [GpuDeviceFunction]
    private static int OtherFieldThanTheMethodChanges(Parts c) => Add(c.AddToX(), Wait(100)) + c.Z;

    [GpuDeviceFunction]
    private static int OtherFieldThanTheGetterChanges(Parts c) => Add(c.NextOfX, Wait(100)) + c.Z;

    [GpuDeviceFunction]
    private static int OtherFieldThanTheGetterReads(Parts c) => Add(c.Z = 7, Wait(100)) + c.TwiceX;

    [GpuKernel(Cooperative = true)]
    public static void ReplacedKernel(int[] result, int[] v, int form)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        Gpu.SyncGrid();
        int r = 0;
        switch (form)
        {
            case 0:
                r = BothBranches(v, v, t);
                break;
            case 1:
                r = AllSections(v, v, t);
                break;
            case 2:
                r = BranchOrReturn(v, v, t);
                break;
            case 3:
                r = BeforeAGotoLoop(v, v);
                break;
            case 4:
                r = ForInitializer(v, v);
                break;
            case 5:
                r = BothArms(v, v, t);
                break;
            case 6:
                r = DoBody(v, v);
                break;
            case 7:
                r = CheckedBlock(v, v);
                break;
            case 8:
                r = ChangeThatReturns(v, true);
                break;
            case 9:
                r = ChangeThatReturns(v, false);
                break;
            case 10:
                r = RightOfAnd(v, v, t);
                break;
            case 11:
                r = EndlessLoop(v, v);
                break;
            case 12:
                r = OtherField(v, result, t);
                break;
            case 13:
                r = FieldReplacedAgain(v, result, t);
                break;
            case 14:
                r = OtherFieldInALaterStatement(v, result, t);
                break;
            case 15:
                r = OtherFieldThanTheArgument(v);
                break;
            case 16:
                r = OtherNestedField(v);
                break;
            case 17:
                r = OtherAutoProperty(v);
                break;
            case 18:
                r = OtherScalarField(v);
                break;
            case 19:
                r = OtherFieldThanTheMethodChanges(v);
                break;
            case 20:
                r = OtherFieldThanTheGetterChanges(v);
                break;
            case 21:
                r = OtherFieldThanTheGetterReads(v);
                break;
        }

        result[t] = r;
    }
}

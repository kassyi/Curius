using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>
/// References that a call selects before a split. A function that its arguments determine selects the same variable again
/// after the split, from the values of the arguments. The body of another one may select another variable; the frame keeps
/// the address when it lies in memory that the launch passed in.
/// </summary>
public static partial class StableSelectionKernels
{
    public struct Pair
    {
        public int A;
        public int B;
    }

    [GpuDeviceFunction]
    public static int Reduce(int[] log)
    {
        log[ThreadIndex.X] = 100;
        Gpu.SyncThreads();
        return 1;
    }

    [GpuDeviceFunction]
    public static ref int Slot(int[] cells, int i) => ref cells[i];

    [GpuDeviceFunction]
    public static ref int FieldSlot(Pair[] cells, int i)
    {
        return ref cells[i + 0].B;
    }

    [GpuDeviceFunction]
    public static ref int IndirectSlot(int[] cells, int i) => ref cells[cells[i]];

    [GpuDeviceFunction]
    public static ref int LoggedSlot(int[] cells, int i)
    {
        cells[i] = 1;
        return ref cells[i];
    }

    [GpuDeviceFunction]
    public static int Next(ref int i) => i++;

    [GpuDeviceFunction]
    public static void Add(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static void AddThenStep(ref int target, ref int i, int[] log)
    {
        i++;
        Gpu.SyncThreads();
        target += log[0];
    }

    [GpuDeviceFunction]
    public static void WriteThenRead(in int value, int[] cells, int[] result)
    {
        cells[ThreadIndex.X] = 5;
        Gpu.SyncThreads();
        result[ThreadIndex.X] = value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void StableKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Add(ref Slot(r, i), Reduce(z));
        Gpu.AtomicAdd(ref Slot(r, i + 1), Reduce(z));
        Add(ref FieldSlot(p, ThreadIndex.X), Reduce(z));
        Add(ref r.AsSpan(i)[0], Reduce(z));
        Gpu.AtomicAdd(ref r.AsSpan(i, 1)[0], Reduce(z));
        WriteThenRead(r.AsSpan()[i], r, z);
        WriteThenRead(in Slot(r, i), r, z);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void MayChangeKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Add(ref IndirectSlot(r, i), Reduce(z));
        Add(ref LoggedSlot(r, i), Reduce(z));
        Add(ref Slot(r, z[i]), Reduce(z));
        Add(ref Slot(r, i), Reduce(z) + i++);
        Add(ref Slot(r, i), Next(ref i) + Reduce(z));
        AddThenStep(ref Slot(r, i), ref i, z);
        WriteThenRead(in IndirectSlot(r, i), r, z);
    }

    // A window of an array: the members select an element by the fields alone
    public partial struct Window
    {
        public int[] Cells;
        public int Start { get; set; }

        public ref int First => ref Cells[Start];

        [GpuDeviceFunction]
        public ref int At(int i) => ref Cells[Start + i];
    }

    [GpuDeviceFunction]
    public static ref int GuardedSlot(int[] cells, int i)
    {
        if (i > 100)
        {
            return ref cells[0];
        }

        int k = Half(i * 2);
        return ref Slot(cells, k);
    }

    [GpuDeviceFunction]
    public static ref int CountedSlot(Span<int> cells, int i)
    {
        int k = 0;
        for (int j = 0; j < i; j++)
        {
            k++;
        }

        ref int cell = ref cells.Slice(k)[0];
        return ref cell;
    }

    [GpuDeviceFunction]
    public static ref int Same(ref int cell) => ref cell;

    [GpuDeviceFunction]
    public static int Half(int i) => i / 2;

    [GpuDeviceFunction]
    public static ref int LastPositive(int[] cells, int i)
    {
        int k = i;
        while (k > 0 && cells[k] == 0)
        {
            k--;
        }

        return ref cells[k];
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void DeterminedByArgumentsKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        var window = new Window { Cells = r, Start = i };
        Add(ref GuardedSlot(r, i), Reduce(z));
        Add(ref CountedSlot(r, i), Reduce(z));
        Add(ref Same(ref r[i]), Reduce(z));
        Add(ref window.First, Reduce(z));
        Add(ref window.At(1), Reduce(z));
        Add(ref (i > 3 ? ref Slot(r, i) : ref GuardedSlot(z, i)), Reduce(z));
        WriteThenRead(in GuardedSlot(r, Half(i)), r, z);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ArgumentsMayChangeKernel(int[] r, int[] z, Pair[] p, Window[] windows)
    {
        int i = ThreadIndex.X;
        var window = new Window { Cells = r, Start = i };
        Add(ref LastPositive(r, i), Reduce(z));
        Add(ref GuardedSlot(r, i), Reduce(z) + i++);
        Add(ref window.First, Reduce(z) + (window.Start = 0));
        Add(ref windows[i].First, Reduce(z));
        Add(ref Same(ref IndirectSlot(r, i)), Reduce(z));
        Add(ref (i > 3 ? ref Slot(r, i) : ref IndirectSlot(r, i)), Reduce(z));
        Add(ref (i > 3 ? ref Slot(r, z[i]) : ref z[i]), Reduce(z));
        Add(ref Slot(r, (z[i], 1).Item1), Reduce(z));
    }

    [GpuDeviceFunction]
    public static ref int Pick(ref Pair pair, int i)
    {
        if (i > 3)
        {
            return ref pair.A;
        }

        return ref pair.B;
    }

    [GpuDeviceFunction]
    public static ref int PickByMemory(ref Pair pair, int[] cells, int i)
    {
        if (cells[i] > 3)
        {
            return ref pair.A;
        }

        return ref pair.B;
    }

    [GpuDeviceFunction]
    public static ref int PickAndLog(ref Pair pair, int[] log, int i)
    {
        log[i] = 1;
        return ref pair.A;
    }

    [GpuDeviceFunction]
    public static ref int PickByLoop(ref Pair pair, int[] cells, int i)
    {
        int k = i;
        while (k > 0 && cells[k] == 0)
        {
            k--;
        }

        return ref Pick(ref pair, k);
    }

    // The variable is one of the kernel: no frame can keep its address, so only a selection that the arguments determine
    // is accepted
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void VariableOfTheKernelKernel(int[] r, int[] z)
    {
        int i = ThreadIndex.X;
        Pair pair = default;
        Add(ref Pick(ref pair, i), Reduce(z));
        Add(ref Pick(ref pair, z[i]), Reduce(z));
        Add(ref PickByMemory(ref pair, r, i), Reduce(z));
        Add(ref PickAndLog(ref pair, r, i), Reduce(z));
        Add(ref PickByLoop(ref pair, r, i), Reduce(z));
        Add(ref (i > 3 ? ref pair.A : ref PickByMemory(ref pair, r, i)), Reduce(z));
        Add(ref (i > 3 ? ref pair.A : ref Pick(ref pair, z[i])), Reduce(z));
        Add(ref Pick(ref pair, (z[i], 1).Item1), Reduce(z));
        AddThenStep(ref Pick(ref pair, i), ref i, z);
        WriteThenRead(in PickByMemory(ref pair, r, i), r, z);
        r[i] = pair.A + pair.B;
    }
}

using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>
/// References that a call selects before a split. The first kernel holds the forms that name the same variable whenever
/// they are evaluated; in the others a memory read or a later write may select another one.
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
}

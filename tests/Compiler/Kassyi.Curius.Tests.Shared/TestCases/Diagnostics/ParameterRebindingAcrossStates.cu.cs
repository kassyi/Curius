using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// An operand changes an element inside a by-value ref struct parameter through the value of a ref assignment, before a
// suspending call. Each function marked "Reported" reads that element after the call and is CURI0039
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterRebindingAcrossStatesKernels
{
    private partial struct Keyed
    {
        public int Key;
        public int[] Data;
    }

    // Its elements contain a reference, so the frame cannot keep it
    [InlineArray(2)]
    private struct KeyedArray
    {
        private Keyed _item;
    }

    private ref struct ArrayParts
    {
        public Span<int> X;
        public KeyedArray Items;
    }

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Add(int a, int b) => a + b;

    [GpuDeviceFunction]
    private static int Set(ref int value) => value = 9;

    [GpuDeviceFunction]
    private static int Get(ref int value) => value;

    // Reported
    [GpuDeviceFunction]
    private static int RebindingPassedByRef(ArrayParts c)
    {
        int first = 0;
        ref int z = ref first;
        return Add(Set(ref (z = ref c.Items[1].Key)), Wait(100)) + c.Items[1].Key;
    }

    // Reported: the assignment is only read, and the local writes later
    [GpuDeviceFunction]
    private static int RebindingWrittenLater(ArrayParts c)
    {
        int first = 0;
        ref int z = ref first;
        return Add(Get(ref (z = ref c.Items[1].Key)) + Set(ref z), Wait(100)) + c.Items[1].Key;
    }

    // Not reported
    [GpuDeviceFunction]
    private static int RebindingOnlyRead(ArrayParts c)
    {
        int first = 0;
        ref int z = ref first;
        return Add(Get(ref (z = ref c.Items[1].Key)), Wait(100)) + c.Items[1].Key;
    }

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        r[ThreadIndex.X] = RebindingPassedByRef(default) + RebindingWrittenLater(default) + RebindingOnlyRead(default);
    }
}

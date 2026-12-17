using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct RefLocalData
{
    public uint[] Data;
}

public struct RefLocalOuter
{
    public RefLocalData Inner;
}

// GSH0118 through a ref local: one that is bound once stands for the variable it is bound to, one that is bound to an
// element is written where the element is
public static partial class ReadOnlyArrayWriteRefLocalKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StructFieldAliasKernel([GpuReadOnly] uint[] r)
    {
        var w = new RefLocalOuter();
        w.Inner.Data = r;
        ref var i = ref w.Inner;
        i.Data[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void LocalArrayAliasKernel([GpuReadOnly] uint[] r)
    {
        var a = r;
        ref var d = ref a;
        d[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ParameterAliasKernel([GpuReadOnly] uint[] r)
    {
        ref uint[] d = ref r;
        d[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ChainedAliasKernel([GpuReadOnly] uint[] r)
    {
        var w = new RefLocalOuter();
        w.Inner.Data = r;
        ref var a1 = ref w;
        ref var a2 = ref a1.Inner;
        a2.Data[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StoresReadOnlyKernel([GpuReadOnly] uint[] r)
    {
        uint[] a = null;
        ref var d = ref a;
        d = r;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StoresReadOnlyIntoWritableKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a = o;
        ref var d = ref a;
        d = r;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StructCopyOfAliasKernel([GpuReadOnly] uint[] r)
    {
        var w = new RefLocalOuter();
        w.Inner.Data = r;
        ref var d = ref w.Inner;
        var c = d;
        c.Data[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DeconstructionThroughAliasKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var w = new RefLocalOuter();
        uint[] x;
        ref var d = ref w.Inner;
        (d.Data, x) = (r, o);
        w.Inner.Data[0] = 1u;
        x[0] = 2u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalTargetKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a = r;
        var b = r;
        ref uint[] d = ref (o[0] == 0u ? ref a : ref b);
        d = o;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReboundKernel([GpuReadOnly] uint[] r)
    {
        var a = r;
        var b = r;
        ref var d = ref a;
        d = ref b;
        d[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyConditionalTargetsKernel([GpuReadOnly] uint[] r)
    {
        var a = r;
        var b = r;
        ref readonly uint[] d = ref (r[0] == 0u ? ref a : ref b);
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementWrittenKernel([GpuReadOnly] uint[] r)
    {
        ref uint x = ref r[0];
        x = 1u;
        x++;
        x += 2u;
        Increment(ref x);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementReboundKernel([GpuReadOnly] uint[] r)
    {
        ref uint x = ref r[0];
        x = ref r[1];
        x = 2u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementConditionalKernel([GpuReadOnly] uint[] r, [GpuReadOnly] uint[] q)
    {
        ref uint x = ref (r[0] == 0u ? ref r[1] : ref q[1]);
        x = 2u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void SpanElementKernel([GpuReadOnly] uint[] r)
    {
        ref uint x = ref r.AsSpan()[0];
        x = 3u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementAliasedByAnotherRefKernel([GpuReadOnly] uint[] r)
    {
        ref uint x = ref r[0];
        ref uint y = ref x;
        y = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementOnlyReadKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        ref uint x = ref r[0];
        o[0] = x;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementReboundWritableKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        ref uint x = ref o[0];
        x = ref r[1];
        x = 2u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ElementConditionalWritableKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        ref uint x = ref (r[0] == 0u ? ref r[1] : ref o[1]);
        x = 2u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefReadOnlyLocalsKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        ref readonly uint x = ref r[0];
        ref readonly uint y = ref (r[0] == 0u ? ref r[1] : ref o[1]);
        o[0] = x + y;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefReadOnlyParameterKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        o[0] = ReadOnly(ref r[0]);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefParameterKernel([GpuReadOnly] uint[] r)
    {
        Increment(ref r[0]);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefReturnKernel([GpuReadOnly] uint[] r)
    {
        First(r) = 4u;
    }

    private static void Increment(ref uint value) => value++;

    private static uint ReadOnly(ref readonly uint value) => value;

    private static ref uint First(uint[] a) => ref a[0];
}

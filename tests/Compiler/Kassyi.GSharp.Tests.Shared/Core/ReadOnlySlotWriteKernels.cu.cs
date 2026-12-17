#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>A struct argument with one <c>[GpuReadOnly]</c> array field and one writable array field.</summary>
public struct ReadOnlySlotHolder
{
    [GpuReadOnly] public uint[] Fixed;
    public uint[] Free;
}

/// <summary>
/// Kernels that write through a <c>[GpuReadOnly]</c> slot (a parameter, a local initialized from one, a struct field)
/// after the slot was given a writable array. The promise of <c>[GpuReadOnly]</c> is about the array the host passed:
/// the slot has const elements on the device, but a write through it reaches the writable array, so GSH0118 does not
/// report it and the generated code has to build and run.
/// </summary>
public static partial class ReadOnlySlotWriteKernels
{
    [GpuKernel]
    public static void ReassignedParameterKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        r[0] = 15u;
    }

    [GpuKernel]
    public static void VarLocalFromReadOnlyKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a = r;
        a = o;
        a[0] = 1u;
    }

    [GpuKernel]
    public static void ParameterStructReadOnlyFieldKernel(ReadOnlySlotHolder h, uint[] o)
    {
        h.Fixed = o;
        h.Fixed[0] = 1u;
    }

    [GpuKernel]
    public static void CopiedStructReadOnlyFieldKernel(ReadOnlySlotHolder h, uint[] o)
    {
        var w = h;
        w.Fixed = o;
        w.Fixed[0]++;
    }

    // Every index type C# allows on an array, a compound assignment and a decrement
    [GpuKernel]
    public static void IndexTypesAndCompoundKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        r[0] = 1u;
        r[1u] = 2u;
        r[2L] = 3u;
        r[3UL] = 4u;
        r[4] += 5u;
        r[5]--;
    }

    [GpuKernel]
    public static void SpanFillKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        r.AsSpan().Fill(7u);
    }

    [GpuKernel]
    public static void SpanReverseClearKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        r.AsSpan().Reverse();
        r.AsSpan().Slice(4, 2).Clear();
    }

    [GpuKernel]
    public static void RefArgumentKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        Increment(ref r[0]);
    }

    [GpuKernel]
    public static void RefLocalElementKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        r = o;
        ref uint x = ref r[1];
        x = 3u;
    }

    [GpuDeviceFunction]
    private static void Increment(ref uint value) => value++;
}

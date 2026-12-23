#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>A struct with a <c>[GpuReadOnly]</c> scalar member.</summary>
public struct ReadOnlySlotScalar
{
    [GpuReadOnly] public uint Scale;
    public uint N;
}

/// <summary>A plain struct that a <c>[GpuReadOnly]</c> member holds.</summary>
public struct ReadOnlySlotPlain
{
    public uint A;
    public uint B;
}

/// <summary>A struct whose <c>[GpuReadOnly]</c> member holds a struct.</summary>
public struct ReadOnlySlotNested
{
    [GpuReadOnly] public ReadOnlySlotPlain P;
    public uint N;
}

/// <summary>A struct with a <c>[GpuReadOnly]</c> auto-property.</summary>
public struct ReadOnlySlotProperty
{
    [GpuReadOnly] public uint Scale { get; set; }
    public uint N;
}

/// <summary>A struct with one <c>[GpuReadOnly]</c> array member and one writable array member.</summary>
public struct ReadOnlySlotArrays
{
    [GpuReadOnly] public uint[] Fixed;
    public uint[] Free;
}

/// <summary>
/// Kernels that assign a <c>[GpuReadOnly]</c> slot (a struct member, a scalar parameter, a pinned array) or copy a struct
/// that has one. A <c>[GpuReadOnly]</c> promise is about the array the host passed, not about the slot, so each
/// assignment is valid C# and the generated code has to build and give the result C# gives.
/// </summary>
public static partial class ReadOnlySlotWriteKernels
{
    [GpuKernel]
    public static void AssignScalarMemberKernel(uint[] o, ReadOnlySlotScalar s)
    {
        s.Scale = 7u;
        o[0] = s.Scale;
    }

    [GpuKernel]
    public static void AssignNestedMemberKernel(uint[] o, ReadOnlySlotNested s)
    {
        s.P.A = 7u;
        o[0] = s.P.A + s.P.B;
    }

    [GpuKernel]
    public static void InitializeScalarMemberKernel(uint[] o)
    {
        var s = new ReadOnlySlotScalar { Scale = 7u, N = 1u };
        o[0] = s.Scale + s.N;
    }

    [GpuKernel]
    public static void AssignPropertyKernel(uint[] o, ReadOnlySlotProperty s)
    {
        s.Scale = 7u;
        o[0] = s.Scale;
    }

    [GpuKernel]
    public static void AssignStructKernel(uint[] o, ReadOnlySlotScalar s, ReadOnlySlotScalar t)
    {
        var c = s;
        c = t;
        o[0] = c.Scale;
    }

    [GpuKernel]
    public static void SwapStructKernel(uint[] o, ReadOnlySlotScalar s, ReadOnlySlotScalar t, int n)
    {
        if (n > 0)
        {
            (s, t) = (t, s);
        }

        o[0] = s.Scale;
        o[1] = t.Scale;
    }

    [GpuKernel]
    public static void AssignElementKernel(uint[] o, ReadOnlySlotScalar s, ReadOnlySlotScalar t)
    {
        Span<ReadOnlySlotScalar> a = stackalloc ReadOnlySlotScalar[2];
        a[0] = s;
        a[1] = t;
        a[0] = a[1];
        o[0] = a[0].Scale + a[0].N;
    }

    [GpuKernel]
    public static void AssignArrayStructKernel(uint[] o, ReadOnlySlotArrays h, ReadOnlySlotArrays g)
    {
        var c = h;
        c = g;
        o[0] = c.Fixed[0];
    }

    [GpuKernel]
    public static void WithOtherMemberKernel(uint[] o, ReadOnlySlotScalar s)
    {
        var c = s with { N = 3u };
        o[0] = c.Scale + c.N;
    }

    [GpuKernel]
    public static void WithReadOnlyMemberKernel(uint[] o, ReadOnlySlotScalar s)
    {
        var c = s with { Scale = 7u };
        o[0] = c.Scale + c.N;
    }

    [GpuKernel]
    public static void AssignScalarParameterKernel(uint[] o, [GpuReadOnly] uint scale)
    {
        scale = 7u;
        o[0] = scale;
    }

    [GpuKernel]
    public static void IncrementScalarParameterKernel(uint[] o, [GpuReadOnly] uint scale)
    {
        scale++;
        o[0] = scale;
    }

    [GpuKernel]
    public static void RefScalarParameterKernel(uint[] o, [GpuReadOnly] uint scale)
    {
        Set(ref scale);
        o[0] = scale;
    }

    [GpuKernel]
    public static void ReadLoopKernel(uint[] o, [GpuReadOnly] uint[] r, int n)
    {
        for (int i = 0; i < n; i++)
        {
            o[i] = r[i] + r[i + 1];
        }
    }

    [GpuKernel]
    public static void AssignSharedMemoryMemberKernel(int[] data)
    {
        int t = ThreadIndex.X;
        ReadOnlySharedHolder h = default;
        h.Tile = new SharedMemory<int>(8);
        h.Tile[t] = t + 1;
        data[t] = h.Tile[t];
    }

    [GpuDeviceFunction]
    private static void Set(ref uint x)
    {
        x = 9u;
    }
}

/// <summary>
/// Kernels that write through a <c>[GpuReadOnly]</c> slot after the slot was given a writable array. The slot is
/// assigned in generated code, so it must not be const there.
/// </summary>
public static partial class ReadOnlySlotArrayWriteKernels
{
    [GpuKernel]
    public static void ReassignedKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        r = o;
        r[0] = 15u;
        r[1]++;
        r[2] += 2u;
    }

    [GpuKernel]
    public static void WithKernel(uint[] o, ReadOnlySlotArrays h)
    {
        h = h with { Fixed = o };
        h.Fixed[0] = 1u;
    }

    [GpuKernel]
    public static void ObjectInitializerKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        var h = new ReadOnlySlotArrays { Fixed = o, Free = r };
        h.Fixed[0] = h.Free[1];
    }

    [GpuKernel]
    public static void OutIntoFieldKernel(uint[] o, ReadOnlySlotArrays h)
    {
        Get(o, out h.Fixed);
        h.Fixed[0] = 1u;
    }

    [GpuKernel]
    public static void RefIntoSlotKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        Swap(ref r, o);
        r[0] = 1u;
    }

    [GpuKernel]
    public static void RefLocalSlotKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        ref var d = ref r;
        d = o;
        r[0] = 1u;
    }

    [GpuKernel]
    public static void CopyToKernel(uint[] o, ReadOnlySlotArrays h)
    {
        var s = h.Fixed;
        h.Fixed = o;
        s.AsSpan(0, 2).CopyTo(h.Fixed);
    }

    [GpuKernel]
    public static void TryCopyToKernel(uint[] o, ReadOnlySlotArrays h)
    {
        var s = h.Fixed;
        h.Fixed = o;
        o[7] = s.AsSpan(0, 2).TryCopyTo(h.Fixed) ? 1u : 0u;
    }

    [GpuKernel]
    public static void FillKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        r = o;
        r.AsSpan(1, 3).Fill(8u);
    }

    [GpuKernel]
    public static void RefArgumentKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        r = o;
        Add(ref r[1]);
    }

    [GpuKernel]
    public static void ConditionalKernel(uint[] o, [GpuReadOnly] uint[] r, bool c)
    {
        var d = c ? o : r;
        d[0] = 4u;
    }

    [GpuKernel]
    public static unsafe void FixedKernel(uint[] o, [GpuReadOnly] uint[] r)
    {
        r = o;
        fixed (uint* p = r)
        {
            p[0] = 6u;
        }
    }

    [GpuDeviceFunction]
    private static void Get(uint[] o, out uint[] x)
    {
        x = o;
    }

    [GpuDeviceFunction]
    private static void Swap(ref uint[] x, uint[] o)
    {
        x = o;
    }

    [GpuDeviceFunction]
    private static void Add(ref uint x)
    {
        x += 5u;
    }
}

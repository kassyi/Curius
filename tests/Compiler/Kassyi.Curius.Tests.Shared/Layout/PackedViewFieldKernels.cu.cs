#nullable enable
using System;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Shared.Layout;

// An array proxy at offset 1 of a packed struct: the pointer and the length are read at an odd address
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct PackedViewArray
{
    public byte B;
    public int[] A;

    // The bare name of a field of this
    [GpuDeviceFunction]
    public readonly int Sum() => A[0] + A.Length;
}

// A volatile array proxy at offset 1
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewVolatileArray
{
    public byte B;
    public volatile int[] A;
}

public struct PackedViewInner
{
    public int Tag;
    public int[] A;
}

// The array lies in a struct that lies at offset 1: it is unaligned at two levels
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewNest
{
    public byte B;
    public PackedViewInner In;
}

// The array proxy lies at offset 4, which a 4-byte alignment divides but its own 8-byte alignment does not
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PackedViewPackFour
{
    public int I;
    public int[] A;
}

// The array proxy lies at offset 8: aligned, so nothing is copied
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct PackedViewPackEight
{
    public long L;
    public int[] A;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewSegment
{
    public byte B;
    public ArraySegment<int> S;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewMemory
{
    public byte B;
    public Memory<int> M;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewOptionalMemory
{
    public byte B;
    public Memory<int>? M;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewImmutable
{
    public byte B;
    public ImmutableArray<int> A;
}

public struct PackedViewPair
{
    public int X;
    public int Y;
}

[InlineArray(3)]
public struct PackedViewInts
{
    private int _element;
}

// A struct, a nullable and an inline array after a byte: each lies at an odd offset
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewValues
{
    public byte B;
    public PackedViewPair N;
    public PackedViewPair? O;
    public int? M;
    public PackedViewInts Arr;
}

// An array in a struct that lies in a nullable at an odd offset: the nullable is unaligned, its Value is read through
public struct PackedViewBag
{
    public int Tag;
    public int[] Data;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedViewBagHolder
{
    public byte B;
    public PackedViewBag? Bag;
}

public static partial class PackedViewFieldKernels
{
    // ---- an array in a field at an odd offset

    [GpuKernel]
    public static void ElementAndLengthKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A[0] + p[k].A.Length;
    }

    [GpuKernel]
    public static void VolatileArrayKernel(PackedViewVolatileArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A[0] + p[k].A.Length;
        p[k].A[1] = k + 100;
    }

    [GpuDeviceFunction]
    private static int SumOfVolatile(in PackedViewVolatileArray p) => p.A[0] + p.A.Length;

    // The argument check reads the array field as well. By in: C++ cannot copy a struct with a volatile view
    [GpuKernel]
    public static void VolatileArrayArgumentKernel(PackedViewVolatileArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = SumOfVolatile(in p[k]);
    }

    [GpuKernel]
    public static void ElementWriteKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A[1] = k + 100;
    }

    [GpuKernel]
    public static void ElementRefKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        ref int r = ref p[k].A[2];
        r += 7;
        o[k] = r;
    }

    [GpuKernel]
    public static void SegmentElementWriteKernel(PackedViewSegment[] p, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].S[0] = k + 100;
        o[k] = p[k].S[0] + p[k].S.Count;
    }

    [GpuKernel]
    public static void ForEachKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        int sum = 0;
        foreach (var v in p[k].A)
        {
            sum += v;
        }

        o[k] = sum;
    }

    [GpuKernel]
    public static void LocalCopyKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        var l = p[k];
        o[k] = l.A[0] + l.A.Length;
    }

    [GpuDeviceFunction]
    public static int ReadByValue(PackedViewArray s) => s.A[0] + s.A.Length;

    [GpuDeviceFunction]
    public static int ReadByIn(in PackedViewArray s) => s.A[0] + s.A.Length;

    [GpuDeviceFunction]
    public static int ReadByRef(ref PackedViewArray s) => s.A[0] + s.A.Length;

    [GpuKernel]
    public static void ValueParameterKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = ReadByValue(p[k]);
    }

    [GpuKernel]
    public static void InParameterKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = ReadByIn(p[k]);
    }

    [GpuKernel]
    public static void RefParameterKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = ReadByRef(ref p[k]);
    }

    [GpuKernel]
    public static void MemberFunctionKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].Sum();
    }

    [GpuKernel]
    public static void NestedKernel(PackedViewNest[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].In.A[0] + p[k].In.A.Length;
    }

    [GpuKernel]
    public static void SegmentKernel(PackedViewSegment[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].S[0] + p[k].S.Count;
    }

    [GpuKernel]
    public static void MemoryKernel(PackedViewMemory[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].M.Span[0] + p[k].M.Length;
    }
#pragma warning disable CS8629 // Value of a nullable field read through an array element is the form under test
    [GpuKernel]
    public static void OptionalMemoryKernel(PackedViewOptionalMemory[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].M.HasValue ? p[k].M.Value.Span[0] + p[k].M.Value.Length : -1;
    }
#pragma warning restore CS8629
    [GpuKernel]
    public static void ImmutableArrayKernel(PackedViewImmutable[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A[0] + p[k].A.Length;
    }

    [GpuDeviceFunction]
    public static int First(int[] a) => a[0];

    // An array field of an in parameter, passed by value
    [GpuDeviceFunction]
    public static int FirstOfInParameter(in PackedViewArray s) => First(s.A);

    [GpuKernel]
    public static void ArgumentKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = FirstOfInParameter(p[k]);
    }

    [GpuDeviceFunction]
    public static int FirstOfSpan(in PackedViewArray s)
    {
        Span<int> span = s.A;
        return span[0] + span.Length;
    }

    [GpuKernel]
    public static void SpanConversionKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = FirstOfSpan(p[k]);
    }

    [GpuKernel]
    public static void AsSpanKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A.AsSpan(1).Length;
    }

    [GpuKernel]
    public static void KernelParameterKernel(PackedViewArray h, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = h.A[0] + h.A.Length;
    }

    [GpuKernel]
    public static void ObjectCreationKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = new PackedViewArray { B = 1, A = p[k].A }.A[0];
    }

    [GpuDeviceFunction]
    public static int FusedSumOfInParameter(in PackedViewArray s) => s.A.AsStackEnumerable().Sum();

    [GpuKernel]
    public static void FusedSourceInParameterKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = FusedSumOfInParameter(p[k]);
    }

    // The target of the assignment is the field, not a copy of it
    [GpuKernel]
    public static void FieldAssignmentKernel(PackedViewArray[] p, PackedViewArray[] q, int[] o)
    {
        int k = ThreadIndex.X;
        p[k].A = q[k].A;
        o[k] = p[k].A[0] + 1000 * p[k].A.Length;
    }

    [GpuKernel]
    public static void PackFourKernel(PackedViewPackFour[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A[0] + p[k].A.Length;
    }

    [GpuKernel]
    public static void PackEightKernel(PackedViewPackEight[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].A[0] + p[k].A.Length;
    }

    [GpuKernel]
    public static void EmptyArrayKernel(PackedViewArray[] p, int[] o)
    {
        int k = ThreadIndex.X;
        int sum = 0;
        foreach (var v in p[k].A)
        {
            sum += 1;
        }

        o[k] = sum + p[k].A.Length;
    }

    // ---- a struct in a field at an odd offset

    [GpuDeviceFunction]
    public static int SumOfCopiedPair(in PackedViewValues d)
    {
        var c = d.N;
        return c.X + c.Y;
    }

    [GpuDeviceFunction]
    public static int SumOfPair(PackedViewPair n) => n.X + n.Y;

    [GpuDeviceFunction]
    public static int SumOfPassedPair(in PackedViewValues d) => SumOfPair(d.N);

    [GpuKernel]
    public static void StructValueKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = SumOfCopiedPair(d[k]);
    }

    [GpuKernel]
    public static void StructArgumentKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = SumOfPassedPair(d[k]);
    }

    // The field of a struct is read in place, and the struct is copied only when it is read as a whole
    [GpuKernel]
    public static void StructFieldKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        d[k].N.X += 1;
        o[k] = d[k].N.X + d[k].N.Y;
    }

    // A struct is assigned from another, and read after the assignment
    [GpuKernel]
    public static void StructAssignmentKernel(PackedViewValues[] d, PackedViewValues[] q, int[] o)
    {
        int k = ThreadIndex.X;
        var before = d[k].N;
        d[k].N = q[k].N;
        o[k] = before.X * 100 + d[k].N.X;
    }

    [GpuDeviceFunction]
    public static int SumOfInlineArray(in PackedViewValues d)
    {
        int sum = 0;
        foreach (var v in d.Arr)
        {
            sum += v;
        }

        return sum;
    }

    [GpuKernel]
    public static void InlineArrayForEachKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = SumOfInlineArray(d[k]);
    }
#pragma warning disable CS8629 // Value of a nullable field read through an array element is the form under test
    [GpuKernel]
    public static void NullableReadKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        o[k * 4] = d[k].M.HasValue ? d[k].M.Value : -1;
        o[k * 4 + 1] = d[k].M ?? 3;
        o[k * 4 + 2] = d[k].M.GetValueOrDefault() + 1;
        o[k * 4 + 3] = d[k].O.Value.X + (d[k].O?.Y ?? 0);
    }

    [GpuKernel]
    public static void NullableAssignKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        d[k].M = 5;
        o[k * 2] = d[k].M.Value;
        if (k == 0)
        {
            d[k].M = null;
        }

        o[k * 2 + 1] = d[k].M.HasValue ? 1 : 0;
    }

    [GpuKernel]
    public static void NullableCompoundKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        d[k].M = 5;
        d[k].M += 2;
        o[k] = d[k].M.Value;
    }

    [GpuKernel]
    public static void NullableCoalesceAssignKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        if (k == 0)
        {
            d[k].M = null;
        }

        d[k].M ??= 8;
        d[k].M ??= 1;
        o[k] = d[k].M.Value;
    }
#pragma warning restore CS8629
    // ---- the Value of a nullable at an odd offset
#pragma warning disable CS8629 // Value of a nullable at an odd offset, without a HasValue check, is the form under test
    [GpuDeviceFunction]
    public static int ValueOfOptionalPair(in PackedViewValues d)
    {
        var v = d.O.Value;
        return v.X * 100 + v.Y;
    }
#pragma warning restore CS8629
    [GpuKernel]
    public static void NullableStructValueKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = ValueOfOptionalPair(d[k]);
    }
#pragma warning disable CS8629 // Value of a nullable at an odd offset, without a HasValue check, is the form under test
    [GpuKernel]
    public static void NullableBagKernel(PackedViewBagHolder[] p, int[] o)
    {
        int k = ThreadIndex.X;
        o[k] = p[k].Bag.Value.Data[0] + p[k].Bag.Value.Data.Length;
    }
#pragma warning restore CS8629
    // ---- an inline array that is iterated while the body writes it

    // The loop runs over the variable: the elements after the write are the written ones
    [GpuKernel]
    public static void InlineArrayForEachWriteKernel(PackedViewValues[] d, int[] o)
    {
        int k = ThreadIndex.X;
        PackedViewInts written = default;
        written[0] = 100;
        written[1] = 100;
        written[2] = 100;
        int sum = 0;
        foreach (var v in d[k].Arr)
        {
            sum += v;
            d[k].Arr = written;
        }

        o[k] = sum;
    }
}

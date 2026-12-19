using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Tests.Shared.TestCases.Layout;

// The reads of a field at an odd offset of a packed struct that UnalignedValueRead plans or leaves alone: each
// statement is one case, named by the comment above it
public struct ReadCaseInner
{
    public int Tag;
    public int[] A;

    public void Touch() { Tag++; }

    public int Prop { get => Tag; set => Tag = value; }
}

public struct ReadCaseValue
{
    public int X;

    public int Twice => X * 2;

    public int Auto { get; set; }

    public void Bump() { X++; }

    public readonly int Sum() => X;

    public static ReadCaseValue operator +(ReadCaseValue a, ReadCaseValue b) => new() { X = a.X + b.X };

    public static ReadCaseValue operator ++(ReadCaseValue a) => new() { X = a.X + 1 };
}

public struct ReadCaseBag
{
    public int Tag;
    public int[] Data;
}

[InlineArray(3)]
public struct ReadCaseInts
{
    private int _element;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct ReadCasePacked
{
    public byte B;
    public int[] A;
    public ArraySegment<int> S;
    public ReadCaseInner In;
    public ReadCaseValue V;
    public ReadCaseValue? O;
    public ReadCaseBag? Bag;
    public ReadCaseInts Arr;
    public int I;

    public readonly int Bare()
    {
        // BareField
        return A[0];
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct ReadCaseAligned
{
    public long L;
    public int[] A;
}

public struct ReadCaseDefault
{
    public byte B;
    public int[] A;
}

public static class ReadCaseExtensions
{
    public static void RefExt(this ref ArraySegment<int> s) { s = default; }

    public static void InExt(this in ArraySegment<int> s) { }

    extension(ref ArraySegment<int> s)
    {
        public void BlockRef() { s = default; }

        public int BlockProp { get => s.Count; set { s = default; } }
    }

    extension(ArraySegment<int> s)
    {
        public int BlockValProp => s.Count;
    }
}

public static class ReadCases
{
    private static void Bump(ref int[] a) { }

    private static void Out(out int[] a) { a = []; }

    private static int ReadIn(in int[] a) => a[0];

    private static int Value(int[] a) => a[0];

    private static int UseValue(ReadCaseValue v) => v.X;

    private static ref int[] ReturnsRef(ReadCasePacked[] p, int k)
    {
        // RefReturn
        return ref p[k].A;
    }

    private static void Reads(
        ReadCasePacked[] p,
        ReadCasePacked[] q,
        ReadCaseAligned[] aligned,
        ReadCaseDefault[] plain,
        int k)
    {
        // ElementRead
        var x0 = p[k].A[0];
        // LengthRead
        var x1 = p[k].A.Length;
        // ForEachSource
        foreach (var v in p[k].A) { }
        // ValueArgument
        var x2 = Value(p[k].A);
        // ImplicitSpanConversion
        Span<int> s = p[k].A;
        // NestedPath
        var x3 = p[k].In.A[0];
        // ReadOnlyMemberReceiver
        var x4 = p[k].S.Slice(1);
        // ReadOnlyIndexerSetter
        p[k].S[0] = 5;
        // ValueExtensionBlockReceiver
        var x5 = p[k].S.BlockValProp;
        // UserStructValueRead
        var c0 = p[k].V;
        // UserStructArgument
        var x6 = UseValue(p[k].V);
        // NullableMethodReceiver
        var g0 = p[k].O.GetValueOrDefault();
        // NullableCoalesce
        var h0 = p[k].O ?? default;
        // AssignmentValue
        p[k].A = q[k].A;
        // InlineArrayForEach
        foreach (var e in p[k].Arr) { }
        // NullableStructValue
        var nullableValue = p[k].O.Value;
        // NullableBagData
        var bagData = p[k].Bag.Value.Data;

        // AssignmentTarget
        p[k].A = q[k].A;
        // CompoundAssignmentTarget
        p[k].V += q[k].V;
        // IncrementTarget
        p[k].V++;
        // DeconstructionTarget
        (p[k].A, var y) = (q[k].A, 1);
        // CoalesceAssignmentTarget
        p[k].A ??= q[k].A;
        // RefArgument
        Bump(ref p[k].A);
        // ParenthesizedRefArgument
        Bump(ref (p[k].A));
        // OutArgument
        Out(out p[k].A);
        // ImplicitInArgument
        var x7 = ReadIn(p[k].A);
        // RefThisExtensionReceiver
        p[k].S.RefExt();
        // InThisExtensionReceiver
        p[k].S.InExt();
        // RefExtensionBlockReceiver
        p[k].S.BlockRef();
        // RefExtensionBlockSetter
        p[k].S.BlockProp = 3;
        // RefLocalInitializer
        ref var r0 = ref p[k].A;
        // ParenthesizedRefLocalInitializer
        ref var r1 = ref (p[k].A);
        // RefReassignment
        r0 = ref p[k].A;
        // RefConditional
        ref var r2 = ref (k > 0 ? ref p[k].A : ref q[k].A);
        // AlignedField
        var x8 = aligned[k].A[0];
        // DefaultLayoutField
        var x9 = plain[k].A[0];
        // ScalarField
        var x10 = p[k].I;
        // FieldOfAUserStructField
        var x11 = p[k].V.X;
        // FieldOfAUserStructFieldNested
        var x12 = p[k].In.Tag;
        // UserStructDeviceFunctionReceiver
        p[k].V.Bump();
        // UserStructReadOnlyDeviceFunctionReceiver
        var x13 = p[k].V.Sum();
        // UserStructAccessorReceiver
        var x14 = p[k].V.Twice;
        // UserStructAutoPropertyReceiver
        var x15 = p[k].V.Auto;
        // InlineArrayElement
        var x16 = p[k].Arr[1];
        // NullableHasValue
        var x17 = p[k].O.HasValue;
        // NullableValueField
        var x18 = p[k].O.Value.X;
        // NullableConditionalAccess
        var x19 = p[k].O?.X;
        // NonReadOnlyMemberReceiver
        p[k].In.Touch();
        // SetterReceiver
        p[k].In.Prop = 4;
        // ReceiverOfAnAssignedField
        p[k].In.Tag = 4;
    }
}

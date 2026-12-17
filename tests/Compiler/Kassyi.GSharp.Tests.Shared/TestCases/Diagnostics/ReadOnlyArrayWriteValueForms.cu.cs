using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct ValueFormHolder
{
    [GpuReadOnly] public uint[] Fixed;
    public uint[] Free;
}

// GSH0118 through values that are not an array of their own: null, a with expression, and a long chain of conditionals
public static partial class ReadOnlyArrayWriteValueFormKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullFormsThenReadOnlyKernel([GpuReadOnly] uint[] r)
    {
        uint[] a = null;
        a = r;
        a[0] = 1u;
        uint[] b = default;
        b = r;
        b[0] = 1u;
        uint[] c = default(uint[]);
        c = r;
        c[0] = 1u;
        uint[] d = null!;
        d = r;
        d[0] = 1u;
        uint[] e = (uint[])null;
        e = r;
        e[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalWithNullKernel([GpuReadOnly] uint[] r)
    {
        var a = r[0] == 0u ? r : null;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalNullFirstKernel([GpuReadOnly] uint[] r)
    {
        var a = r[0] == 0u ? null : r;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyParameterGivenNullKernel([GpuReadOnly] uint[] r)
    {
        r = null;
        r[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullOnlyCycleKernel()
    {
        uint[] a = null;
        uint[] b = a;
        a = b;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullThenWritableKernel(uint[] o)
    {
        uint[] a = null;
        a = o;
        a[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PatternVariableGivenReadOnlyKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        if (o is { } a)
        {
            a[0] = 1u;
            a = r;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ForeachVariableGivenReadOnlyKernel([GpuReadOnly] uint[] r, uint[][] arrays)
    {
        foreach (var a in arrays)
        {
            a[0] = 1u;
            var b = a;
            b = r;
            b[1] = 2u;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void TupleTargetsKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        (r[0], o[0]) = (1u, 2u);
        (o[1], (r[1], o[2])) = (3u, (4u, 5u));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithFieldGivenWritableKernel(ValueFormHolder h, uint[] o)
    {
        var w = h with { Fixed = o };
        w.Fixed[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithCopyOfFieldKernel(ValueFormHolder h, uint[] o)
    {
        var w = h with { Fixed = o };
        var x = w.Fixed;
        x[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithMemberGivenWritableKernel(ValueFormHolder h, uint[] o)
    {
        (h with { Fixed = o }).Fixed[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithMemberUnnamedKernel(ValueFormHolder h, uint[] o)
    {
        (h with { Free = o }).Fixed[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithFieldGivenReadOnlyKernel(ValueFormHolder h, [GpuReadOnly] uint[] r)
    {
        var w = h with { Free = r };
        w.Free[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithUnnamedFieldKernel(ValueFormHolder h, uint[] o)
    {
        var w = h with { Free = o };
        w.Fixed[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithUnreadReceiverKernel(uint[] o)
    {
        var w = Make() with { Free = o };
        w.Fixed[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithNamedFieldReplacesReceiverFieldKernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var h = new ValueFormHolder { Free = o };
        h.Free = o;
        var w = h with { Free = r };
        w.Free[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithNestedFieldOverwrittenKernel(ValueFormHolder h, [GpuReadOnly] uint[] r)
    {
        var w = (h with { Free = r }) with { Free = null };
        w.Free[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WithDefaultReceiverKernel([GpuReadOnly] uint[] r)
    {
        var w = default(ValueFormHolder) with { Free = r };
        w.Free[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalChain12Kernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a0 = r;
        var a1 = o[0] == 1u ? a0 : a0;
        var a2 = o[0] == 2u ? a1 : a1;
        var a3 = o[0] == 3u ? a2 : a2;
        var a4 = o[0] == 4u ? a3 : a3;
        var a5 = o[0] == 5u ? a4 : a4;
        var a6 = o[0] == 6u ? a5 : a5;
        var a7 = o[0] == 7u ? a6 : a6;
        var a8 = o[0] == 8u ? a7 : a7;
        var a9 = o[0] == 9u ? a8 : a8;
        var a10 = o[0] == 10u ? a9 : a9;
        var a11 = o[0] == 11u ? a10 : a10;
        var a12 = o[0] == 12u ? a11 : a11;
        a12[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalChain18Kernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a0 = r;
        var a1 = o[0] == 1u ? a0 : a0;
        var a2 = o[0] == 2u ? a1 : a1;
        var a3 = o[0] == 3u ? a2 : a2;
        var a4 = o[0] == 4u ? a3 : a3;
        var a5 = o[0] == 5u ? a4 : a4;
        var a6 = o[0] == 6u ? a5 : a5;
        var a7 = o[0] == 7u ? a6 : a6;
        var a8 = o[0] == 8u ? a7 : a7;
        var a9 = o[0] == 9u ? a8 : a8;
        var a10 = o[0] == 10u ? a9 : a9;
        var a11 = o[0] == 11u ? a10 : a10;
        var a12 = o[0] == 12u ? a11 : a11;
        var a13 = o[0] == 13u ? a12 : a12;
        var a14 = o[0] == 14u ? a13 : a13;
        var a15 = o[0] == 15u ? a14 : a14;
        var a16 = o[0] == 16u ? a15 : a15;
        var a17 = o[0] == 17u ? a16 : a16;
        var a18 = o[0] == 18u ? a17 : a17;
        a18[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalChain64Kernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a0 = r;
        var a1 = o[0] == 1u ? a0 : a0;
        var a2 = o[0] == 2u ? a1 : a1;
        var a3 = o[0] == 3u ? a2 : a2;
        var a4 = o[0] == 4u ? a3 : a3;
        var a5 = o[0] == 5u ? a4 : a4;
        var a6 = o[0] == 6u ? a5 : a5;
        var a7 = o[0] == 7u ? a6 : a6;
        var a8 = o[0] == 8u ? a7 : a7;
        var a9 = o[0] == 9u ? a8 : a8;
        var a10 = o[0] == 10u ? a9 : a9;
        var a11 = o[0] == 11u ? a10 : a10;
        var a12 = o[0] == 12u ? a11 : a11;
        var a13 = o[0] == 13u ? a12 : a12;
        var a14 = o[0] == 14u ? a13 : a13;
        var a15 = o[0] == 15u ? a14 : a14;
        var a16 = o[0] == 16u ? a15 : a15;
        var a17 = o[0] == 17u ? a16 : a16;
        var a18 = o[0] == 18u ? a17 : a17;
        var a19 = o[0] == 19u ? a18 : a18;
        var a20 = o[0] == 20u ? a19 : a19;
        var a21 = o[0] == 21u ? a20 : a20;
        var a22 = o[0] == 22u ? a21 : a21;
        var a23 = o[0] == 23u ? a22 : a22;
        var a24 = o[0] == 24u ? a23 : a23;
        var a25 = o[0] == 25u ? a24 : a24;
        var a26 = o[0] == 26u ? a25 : a25;
        var a27 = o[0] == 27u ? a26 : a26;
        var a28 = o[0] == 28u ? a27 : a27;
        var a29 = o[0] == 29u ? a28 : a28;
        var a30 = o[0] == 30u ? a29 : a29;
        var a31 = o[0] == 31u ? a30 : a30;
        var a32 = o[0] == 32u ? a31 : a31;
        var a33 = o[0] == 33u ? a32 : a32;
        var a34 = o[0] == 34u ? a33 : a33;
        var a35 = o[0] == 35u ? a34 : a34;
        var a36 = o[0] == 36u ? a35 : a35;
        var a37 = o[0] == 37u ? a36 : a36;
        var a38 = o[0] == 38u ? a37 : a37;
        var a39 = o[0] == 39u ? a38 : a38;
        var a40 = o[0] == 40u ? a39 : a39;
        var a41 = o[0] == 41u ? a40 : a40;
        var a42 = o[0] == 42u ? a41 : a41;
        var a43 = o[0] == 43u ? a42 : a42;
        var a44 = o[0] == 44u ? a43 : a43;
        var a45 = o[0] == 45u ? a44 : a44;
        var a46 = o[0] == 46u ? a45 : a45;
        var a47 = o[0] == 47u ? a46 : a46;
        var a48 = o[0] == 48u ? a47 : a47;
        var a49 = o[0] == 49u ? a48 : a48;
        var a50 = o[0] == 50u ? a49 : a49;
        var a51 = o[0] == 51u ? a50 : a50;
        var a52 = o[0] == 52u ? a51 : a51;
        var a53 = o[0] == 53u ? a52 : a52;
        var a54 = o[0] == 54u ? a53 : a53;
        var a55 = o[0] == 55u ? a54 : a54;
        var a56 = o[0] == 56u ? a55 : a55;
        var a57 = o[0] == 57u ? a56 : a56;
        var a58 = o[0] == 58u ? a57 : a57;
        var a59 = o[0] == 59u ? a58 : a58;
        var a60 = o[0] == 60u ? a59 : a59;
        var a61 = o[0] == 61u ? a60 : a60;
        var a62 = o[0] == 62u ? a61 : a61;
        var a63 = o[0] == 63u ? a62 : a62;
        var a64 = o[0] == 64u ? a63 : a63;
        a64[0] = 1u;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ConditionalChain200Kernel([GpuReadOnly] uint[] r, uint[] o)
    {
        var a0 = r;
        var a1 = o[0] == 1u ? a0 : a0;
        var a2 = o[0] == 2u ? a1 : a1;
        var a3 = o[0] == 3u ? a2 : a2;
        var a4 = o[0] == 4u ? a3 : a3;
        var a5 = o[0] == 5u ? a4 : a4;
        var a6 = o[0] == 6u ? a5 : a5;
        var a7 = o[0] == 7u ? a6 : a6;
        var a8 = o[0] == 8u ? a7 : a7;
        var a9 = o[0] == 9u ? a8 : a8;
        var a10 = o[0] == 10u ? a9 : a9;
        var a11 = o[0] == 11u ? a10 : a10;
        var a12 = o[0] == 12u ? a11 : a11;
        var a13 = o[0] == 13u ? a12 : a12;
        var a14 = o[0] == 14u ? a13 : a13;
        var a15 = o[0] == 15u ? a14 : a14;
        var a16 = o[0] == 16u ? a15 : a15;
        var a17 = o[0] == 17u ? a16 : a16;
        var a18 = o[0] == 18u ? a17 : a17;
        var a19 = o[0] == 19u ? a18 : a18;
        var a20 = o[0] == 20u ? a19 : a19;
        var a21 = o[0] == 21u ? a20 : a20;
        var a22 = o[0] == 22u ? a21 : a21;
        var a23 = o[0] == 23u ? a22 : a22;
        var a24 = o[0] == 24u ? a23 : a23;
        var a25 = o[0] == 25u ? a24 : a24;
        var a26 = o[0] == 26u ? a25 : a25;
        var a27 = o[0] == 27u ? a26 : a26;
        var a28 = o[0] == 28u ? a27 : a27;
        var a29 = o[0] == 29u ? a28 : a28;
        var a30 = o[0] == 30u ? a29 : a29;
        var a31 = o[0] == 31u ? a30 : a30;
        var a32 = o[0] == 32u ? a31 : a31;
        var a33 = o[0] == 33u ? a32 : a32;
        var a34 = o[0] == 34u ? a33 : a33;
        var a35 = o[0] == 35u ? a34 : a34;
        var a36 = o[0] == 36u ? a35 : a35;
        var a37 = o[0] == 37u ? a36 : a36;
        var a38 = o[0] == 38u ? a37 : a37;
        var a39 = o[0] == 39u ? a38 : a38;
        var a40 = o[0] == 40u ? a39 : a39;
        var a41 = o[0] == 41u ? a40 : a40;
        var a42 = o[0] == 42u ? a41 : a41;
        var a43 = o[0] == 43u ? a42 : a42;
        var a44 = o[0] == 44u ? a43 : a43;
        var a45 = o[0] == 45u ? a44 : a44;
        var a46 = o[0] == 46u ? a45 : a45;
        var a47 = o[0] == 47u ? a46 : a46;
        var a48 = o[0] == 48u ? a47 : a47;
        var a49 = o[0] == 49u ? a48 : a48;
        var a50 = o[0] == 50u ? a49 : a49;
        var a51 = o[0] == 51u ? a50 : a50;
        var a52 = o[0] == 52u ? a51 : a51;
        var a53 = o[0] == 53u ? a52 : a52;
        var a54 = o[0] == 54u ? a53 : a53;
        var a55 = o[0] == 55u ? a54 : a54;
        var a56 = o[0] == 56u ? a55 : a55;
        var a57 = o[0] == 57u ? a56 : a56;
        var a58 = o[0] == 58u ? a57 : a57;
        var a59 = o[0] == 59u ? a58 : a58;
        var a60 = o[0] == 60u ? a59 : a59;
        var a61 = o[0] == 61u ? a60 : a60;
        var a62 = o[0] == 62u ? a61 : a61;
        var a63 = o[0] == 63u ? a62 : a62;
        var a64 = o[0] == 64u ? a63 : a63;
        var a65 = o[0] == 65u ? a64 : a64;
        var a66 = o[0] == 66u ? a65 : a65;
        var a67 = o[0] == 67u ? a66 : a66;
        var a68 = o[0] == 68u ? a67 : a67;
        var a69 = o[0] == 69u ? a68 : a68;
        var a70 = o[0] == 70u ? a69 : a69;
        var a71 = o[0] == 71u ? a70 : a70;
        var a72 = o[0] == 72u ? a71 : a71;
        var a73 = o[0] == 73u ? a72 : a72;
        var a74 = o[0] == 74u ? a73 : a73;
        var a75 = o[0] == 75u ? a74 : a74;
        var a76 = o[0] == 76u ? a75 : a75;
        var a77 = o[0] == 77u ? a76 : a76;
        var a78 = o[0] == 78u ? a77 : a77;
        var a79 = o[0] == 79u ? a78 : a78;
        var a80 = o[0] == 80u ? a79 : a79;
        var a81 = o[0] == 81u ? a80 : a80;
        var a82 = o[0] == 82u ? a81 : a81;
        var a83 = o[0] == 83u ? a82 : a82;
        var a84 = o[0] == 84u ? a83 : a83;
        var a85 = o[0] == 85u ? a84 : a84;
        var a86 = o[0] == 86u ? a85 : a85;
        var a87 = o[0] == 87u ? a86 : a86;
        var a88 = o[0] == 88u ? a87 : a87;
        var a89 = o[0] == 89u ? a88 : a88;
        var a90 = o[0] == 90u ? a89 : a89;
        var a91 = o[0] == 91u ? a90 : a90;
        var a92 = o[0] == 92u ? a91 : a91;
        var a93 = o[0] == 93u ? a92 : a92;
        var a94 = o[0] == 94u ? a93 : a93;
        var a95 = o[0] == 95u ? a94 : a94;
        var a96 = o[0] == 96u ? a95 : a95;
        var a97 = o[0] == 97u ? a96 : a96;
        var a98 = o[0] == 98u ? a97 : a97;
        var a99 = o[0] == 99u ? a98 : a98;
        var a100 = o[0] == 100u ? a99 : a99;
        var a101 = o[0] == 101u ? a100 : a100;
        var a102 = o[0] == 102u ? a101 : a101;
        var a103 = o[0] == 103u ? a102 : a102;
        var a104 = o[0] == 104u ? a103 : a103;
        var a105 = o[0] == 105u ? a104 : a104;
        var a106 = o[0] == 106u ? a105 : a105;
        var a107 = o[0] == 107u ? a106 : a106;
        var a108 = o[0] == 108u ? a107 : a107;
        var a109 = o[0] == 109u ? a108 : a108;
        var a110 = o[0] == 110u ? a109 : a109;
        var a111 = o[0] == 111u ? a110 : a110;
        var a112 = o[0] == 112u ? a111 : a111;
        var a113 = o[0] == 113u ? a112 : a112;
        var a114 = o[0] == 114u ? a113 : a113;
        var a115 = o[0] == 115u ? a114 : a114;
        var a116 = o[0] == 116u ? a115 : a115;
        var a117 = o[0] == 117u ? a116 : a116;
        var a118 = o[0] == 118u ? a117 : a117;
        var a119 = o[0] == 119u ? a118 : a118;
        var a120 = o[0] == 120u ? a119 : a119;
        var a121 = o[0] == 121u ? a120 : a120;
        var a122 = o[0] == 122u ? a121 : a121;
        var a123 = o[0] == 123u ? a122 : a122;
        var a124 = o[0] == 124u ? a123 : a123;
        var a125 = o[0] == 125u ? a124 : a124;
        var a126 = o[0] == 126u ? a125 : a125;
        var a127 = o[0] == 127u ? a126 : a126;
        var a128 = o[0] == 128u ? a127 : a127;
        var a129 = o[0] == 129u ? a128 : a128;
        var a130 = o[0] == 130u ? a129 : a129;
        var a131 = o[0] == 131u ? a130 : a130;
        var a132 = o[0] == 132u ? a131 : a131;
        var a133 = o[0] == 133u ? a132 : a132;
        var a134 = o[0] == 134u ? a133 : a133;
        var a135 = o[0] == 135u ? a134 : a134;
        var a136 = o[0] == 136u ? a135 : a135;
        var a137 = o[0] == 137u ? a136 : a136;
        var a138 = o[0] == 138u ? a137 : a137;
        var a139 = o[0] == 139u ? a138 : a138;
        var a140 = o[0] == 140u ? a139 : a139;
        var a141 = o[0] == 141u ? a140 : a140;
        var a142 = o[0] == 142u ? a141 : a141;
        var a143 = o[0] == 143u ? a142 : a142;
        var a144 = o[0] == 144u ? a143 : a143;
        var a145 = o[0] == 145u ? a144 : a144;
        var a146 = o[0] == 146u ? a145 : a145;
        var a147 = o[0] == 147u ? a146 : a146;
        var a148 = o[0] == 148u ? a147 : a147;
        var a149 = o[0] == 149u ? a148 : a148;
        var a150 = o[0] == 150u ? a149 : a149;
        var a151 = o[0] == 151u ? a150 : a150;
        var a152 = o[0] == 152u ? a151 : a151;
        var a153 = o[0] == 153u ? a152 : a152;
        var a154 = o[0] == 154u ? a153 : a153;
        var a155 = o[0] == 155u ? a154 : a154;
        var a156 = o[0] == 156u ? a155 : a155;
        var a157 = o[0] == 157u ? a156 : a156;
        var a158 = o[0] == 158u ? a157 : a157;
        var a159 = o[0] == 159u ? a158 : a158;
        var a160 = o[0] == 160u ? a159 : a159;
        var a161 = o[0] == 161u ? a160 : a160;
        var a162 = o[0] == 162u ? a161 : a161;
        var a163 = o[0] == 163u ? a162 : a162;
        var a164 = o[0] == 164u ? a163 : a163;
        var a165 = o[0] == 165u ? a164 : a164;
        var a166 = o[0] == 166u ? a165 : a165;
        var a167 = o[0] == 167u ? a166 : a166;
        var a168 = o[0] == 168u ? a167 : a167;
        var a169 = o[0] == 169u ? a168 : a168;
        var a170 = o[0] == 170u ? a169 : a169;
        var a171 = o[0] == 171u ? a170 : a170;
        var a172 = o[0] == 172u ? a171 : a171;
        var a173 = o[0] == 173u ? a172 : a172;
        var a174 = o[0] == 174u ? a173 : a173;
        var a175 = o[0] == 175u ? a174 : a174;
        var a176 = o[0] == 176u ? a175 : a175;
        var a177 = o[0] == 177u ? a176 : a176;
        var a178 = o[0] == 178u ? a177 : a177;
        var a179 = o[0] == 179u ? a178 : a178;
        var a180 = o[0] == 180u ? a179 : a179;
        var a181 = o[0] == 181u ? a180 : a180;
        var a182 = o[0] == 182u ? a181 : a181;
        var a183 = o[0] == 183u ? a182 : a182;
        var a184 = o[0] == 184u ? a183 : a183;
        var a185 = o[0] == 185u ? a184 : a184;
        var a186 = o[0] == 186u ? a185 : a185;
        var a187 = o[0] == 187u ? a186 : a186;
        var a188 = o[0] == 188u ? a187 : a187;
        var a189 = o[0] == 189u ? a188 : a188;
        var a190 = o[0] == 190u ? a189 : a189;
        var a191 = o[0] == 191u ? a190 : a190;
        var a192 = o[0] == 192u ? a191 : a191;
        var a193 = o[0] == 193u ? a192 : a192;
        var a194 = o[0] == 194u ? a193 : a193;
        var a195 = o[0] == 195u ? a194 : a194;
        var a196 = o[0] == 196u ? a195 : a195;
        var a197 = o[0] == 197u ? a196 : a196;
        var a198 = o[0] == 198u ? a197 : a197;
        var a199 = o[0] == 199u ? a198 : a198;
        var a200 = o[0] == 200u ? a199 : a199;
        a200[0] = 1u;
    }

    private static ValueFormHolder Make() => default;
}

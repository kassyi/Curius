#nullable enable
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

[InlineArray(4)]
public struct AliasInlineBuffer
{
    private int _element;
}

public unsafe struct AliasFixedBuffer
{
    public fixed int Items[4];
}

public partial struct AliasCell
{
    public int Value;
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition wins
    [UnscopedRef]
    public ref int Reference => ref Value;

    [UnscopedRef, GpuDeviceFunction]
    public ref int GetReference() => ref Value;
}
#pragma warning restore CS0436
internal static partial class AliasCellExtensions
{
    [GpuDeviceFunction]
    public static ref int Self(this ref int value) => ref value;
}

/// <summary>A member reads and writes the parameter of the primary constructor, a field of the struct.</summary>
public partial struct AliasSeed(int seed)
{
    [GpuDeviceFunction]
    private static int Join(int a, int b) => (a * 10000) + b;

    [GpuDeviceFunction]
    private int Bump() => ++seed;

    [GpuDeviceFunction]
    public int ThroughMember() => Join(seed, Bump());

    [GpuDeviceFunction]
    public int ThroughReference()
    {
        ref int r = ref seed;
        return Join(r, seed++);
    }

    [GpuDeviceFunction]
    public int WrittenByReference()
    {
        ref int r = ref seed;
        return Join(seed, r = 9);
    }

    [GpuDeviceFunction]
    public int ThroughReferenceChecked()
    {
        ref int r = ref seed;
        return Join(r, checked(seed)++);
    }
}

public struct AliasSetter
{
    public int Sum;

    public int Plain
    {
        get => Sum;
        set
        {
            ref int r = ref value;
            Sum = (r * 10000) + value++;
        }
    }

    public int Checked
    {
        get => Sum;
        set
        {
            ref int r = ref value;
            Sum = (r * 10000) + checked(value)++;
        }
    }

    public int WrittenByReference
    {
        get => Sum;
        set
        {
            ref int r = ref value;
            Sum = VariableAliasDifferentialKernels.Join(value, r = 9);
        }
    }
}

/// <summary>
/// Differential kernels for a variable that gets a second name without <c>ref</c> before it or without the variable
/// being an argument with a keyword: the read through the second name keeps its place before a later write of the
/// variable, written plainly or through <c>checked</c>.
/// </summary>
[SkipSnapshotConsistency("Verified by VariableAliasDifferentialTests on the managed, native and CUDA paths")]
public static partial class VariableAliasDifferentialKernels
{
    public static readonly string[] CallColumns =
    [
        "unscoped_ref_receiver",
        "unscoped_ref_receiver_checked",
        "in_without_keyword",
        "in_without_keyword_checked",
        "extension_receiver",
        "extension_receiver_checked",
        "null_forgiving",
        "read_variable_write_alias",
    ];

    public static readonly string[] StorageColumns =
    [
        "foreach_ref",
        "foreach_ref_checked",
        "pointer",
        "pointer_checked",
        "ref_property",
        "ref_property_checked",
        "fixed_buffer",
        "read_variable_write_pointer",
        "returned_pointer",
    ];

    public static readonly string[] MemberColumns =
    [
        "primary_constructor_member",
        "primary_constructor_reference",
        "primary_constructor_reference_checked",
        "setter_value",
        "setter_value_checked",
    ];

    public static readonly string[] WriteColumns =
    [
        "fixed_buffer_pointer",
        "unscoped_ref",
        "in_without_keyword",
        "foreach_ref",
        "extension_receiver",
        "setter_value",
        "primary_constructor_reference",
        "checked_receiver",
    ];

    [GpuDeviceFunction]
    internal static int Join(int a, int b) => (a * 10000) + b;

    [GpuDeviceFunction]
    private static int JoinThree(int a, int b, int c) => (a * 1000000) + (b * 1000) + c;

    [GpuDeviceFunction]
    private static unsafe int SetNine(int* p)
    {
        p[0] = 9;
        return 1;
    }

    [GpuDeviceFunction]
    private static unsafe int JoinFixed(AliasFixedBuffer items, int b) => (items.Items[0] * 10000) + b;

    [GpuDeviceFunction]
    private static int JoinInline(AliasInlineBuffer buffer, int b) => (buffer[0] * 10000) + b;

    [GpuDeviceFunction]
    private static int Bump(ref int x)
    {
        x += 1;
        return x;
    }

    [GpuDeviceFunction]
    private static ref readonly int Pick(in int a) => ref a;

    [GpuDeviceFunction]
    private static unsafe int* AddressOf(ref int x)
    {
        fixed (int* p = &x)
        {
            return p;
        }
    }

    [GpuKernel]
    public static void AliasOfCallKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        AliasCell cell = default;
        cell.Value = x;
        ref int a = ref cell.GetReference();
        r[t * 8] = Join(a, cell.Value++);
        cell.Value = x;
        r[t * 8 + 1] = Join(a, checked(cell.Value)++);
        int v = x;
        ref readonly int b = ref Pick(v);
        r[t * 8 + 2] = Join(b, v++);
        v = x;
        r[t * 8 + 3] = Join(b, checked(v)++);
        int w = x;
        ref int c = ref w.Self();
        r[t * 8 + 4] = Join(c, w++);
        w = x;
        r[t * 8 + 5] = Join(c, checked(w)++);
        int p = x;
        ref int d = ref p!;
        r[t * 8 + 6] = Join(d, p++);
        cell.Value = x;
        r[t * 8 + 7] = Join(cell.Value, Bump(ref a));
    }

    [GpuKernel]
    public static unsafe void AliasOfStorageKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        AliasInlineBuffer buffer = default;
        buffer[0] = x;
        foreach (ref int e in buffer)
        {
            r[t * 9] = Join(e, buffer[0]++);
            break;
        }

        buffer[0] = x;
        foreach (ref int e in buffer)
        {
            r[t * 9 + 1] = Join(e, checked(buffer[0])++);
            break;
        }

        int v = x;
        int* address = &v;
        r[t * 9 + 2] = Join(address[0], v++);
        v = x;
        r[t * 9 + 3] = Join(address[0], checked(v)++);
        AliasCell cell = default;
        cell.Value = x;
        ref int p = ref cell.Reference;
        r[t * 9 + 4] = Join(p, cell.Value++);
        cell.Value = x;
        r[t * 9 + 5] = Join(p, checked(cell.Value)++);
        AliasFixedBuffer items = default;
        items.Items[0] = x;
        int* q = items.Items;
        r[t * 9 + 6] = Join(q[0], items.Items[0]++);
        v = x;
        r[t * 9 + 7] = Join(v, Bump(ref address[0]));
        int w = x;
        int* returned = AddressOf(ref w);
        r[t * 9 + 8] = Join(returned[0], w++);
    }

    [GpuKernel]
    public static void AliasOfMemberParameterKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        var a = new AliasSeed(x);
        r[t * 5] = a.ThroughMember();
        var b = new AliasSeed(x);
        r[t * 5 + 1] = b.ThroughReference();
        var c = new AliasSeed(x);
        r[t * 5 + 2] = c.ThroughReferenceChecked();
        AliasSetter s = default;
        s.Plain = x;
        r[t * 5 + 3] = s.Sum;
        s.Checked = x;
        r[t * 5 + 4] = s.Sum;
    }

    // The first argument reads the variable, the second one writes it through the other name
    [GpuKernel]
    public static unsafe void WriteThroughAliasKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        AliasFixedBuffer items = default;
        items.Items[0] = x;
        int* p = items.Items;
        r[t * 8] = JoinFixed(items, SetNine(p));
        AliasCell cell = default;
        cell.Value = x;
        ref int a = ref cell.GetReference();
        r[t * 8 + 1] = JoinThree(cell.Value, Bump(ref a), cell.Value);
        int v = x;
        ref readonly int b = ref Pick(v);
        r[t * 8 + 2] = JoinThree(b, Bump(ref v), b);
        AliasInlineBuffer buffer = default;
        buffer[0] = x;
        foreach (ref int e in buffer)
        {
            r[t * 8 + 3] = JoinInline(buffer, Bump(ref e));
            break;
        }

        int w = x;
        ref int c = ref w.Self();
        r[t * 8 + 4] = Join(w, c = 9);
        AliasSetter s = default;
        s.WrittenByReference = x;
        r[t * 8 + 5] = s.Sum;
        var seed = new AliasSeed(x);
        r[t * 8 + 6] = seed.WrittenByReference();
        cell.Value = x;
        r[t * 8 + 7] = Join(checked(cell).Value, Bump(ref a));
    }
}

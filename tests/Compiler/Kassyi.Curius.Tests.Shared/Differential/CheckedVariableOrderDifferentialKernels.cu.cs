#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for <c>checked(x)</c> and <c>unchecked(x)</c> next to an operand that reads <c>x</c>: C# takes
/// them as the variable <c>x</c>, so a write through them is a write to <c>x</c>, and a getter read inside them still
/// runs where it is written.
/// </summary>
[SkipSnapshotConsistency("Verified by CheckedVariableOrderDifferentialTests on the managed, native and CUDA paths")]
public static partial class CheckedVariableOrderDifferentialKernels
{
    public static readonly string[] WriteColumns =
    [
        "join_p_checked_increment",
        "p_plus_bump_ref_checked",
        "p_plus_checked_assignment",
        "p_plus_checked_compound",
        "join_p_unchecked_increment",
        "p_plus_bump_ref_unchecked",
    ];

    public static readonly string[] AliasColumns =
    [
        "join_alias_checked_increment",
        "alias_plus_checked_assignment",
        "alias_plus_bump_ref_checked",
        "join_checked_increment_alias",
        "join_returned_alias_checked_increment",
        "join_field_alias_checked_increment",
        "join_rebound_alias_unchecked_decrement",
        "join_alias_plain_increment",
    ];

    public static readonly string[] GetterColumns =
    [
        "join_count_checked_next_value",
        "join_checked_next_value_count",
    ];

    [GpuDeviceFunction]
    private static int Bump(ref int x)
    {
        x += 1;
        return x;
    }

    [GpuDeviceFunction]
    private static int Join(int a, int b) => (a * 10000) + b;

    [GpuDeviceFunction]
    private static ref int Choose(ref int a, ref int b) => ref a;

    // The left operand reads p before the right operand writes it through the wrapper
    [GpuKernel]
    public static void WriteThroughCheckedKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        int p = x;
        r[t * 6] = Join(p, checked(p)++);
        p = x;
        r[t * 6 + 1] = p + Bump(ref checked(p));
        p = x;
        r[t * 6 + 2] = (p * 10000) + (checked(p) = 3);
        p = x;
        r[t * 6 + 3] = (p * 10000) + (checked(p) += 1);
        p = x;
        r[t * 6 + 4] = Join(p, unchecked(p)++);
        p = x;
        r[t * 6 + 5] = p + Bump(ref unchecked((p)));
    }

    // b is a second name of the variable, bound through the wrapper: a read of b and a write of the variable keep the
    // order of C#
    [GpuKernel]
    public static void AliasBoundThroughCheckedKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        int p = x;
        ref int b = ref checked(p);
        r[t * 8] = Join(b, checked(p)++);
        p = x;
        r[t * 8 + 1] = (b * 10000) + (checked(p) = 3);
        p = x;
        r[t * 8 + 2] = b + Bump(ref checked(p));
        p = x;
        r[t * 8 + 3] = Join(checked(p)++, b);
        int q = x;
        int other = 0;
        ref int c = ref Choose(ref checked(q), ref other);
        r[t * 8 + 4] = Join(c, checked(q)++);
        var s = new RecvGetCounter { Count = x };
        ref int d = ref checked(s).Count;
        r[t * 8 + 5] = Join(d, checked(s.Count)++);
        int u = x;
        ref int e = ref other;
        e = ref unchecked((u));
        r[t * 8 + 6] = Join(e, unchecked(u)--);
        int v = x;
        ref int f = ref checked(v);
        r[t * 8 + 7] = Join(f, v++);
    }

    // Next is a getter that increments Count: it runs once, between the reads of Count on its two sides
    [GpuKernel]
    public static void GetterInsideCheckedKernel(int[] data, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = data[t] & 0x3FF;
        var s = new RecvGetCounter { Count = x };
        r[t * 2] = Join(s.Count, checked(s.Next).Value);
        s.Count = x;
        r[t * 2 + 1] = Join(checked(s.Next).Value, s.Count);
    }
}
